using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private sealed class StepFloor : ISurfaceProbe
    {
        internal GroundKind Material;
        internal float Depth;
        internal Vec Velocity;
        internal Vec Last;
        internal int Probes;
        internal bool Supported = true;
        public bool TrySurface(Vec boot, out BootSurface surface)
        {
            Last = boot;
            ++Probes;
            surface = new(Material, Velocity, Depth, default);
            return Supported;
        }
    }

    private static void FootstepChecks()
    {
        foreach (int fps in new[] { 30, 60, 120 })
        {
            float dt = 1f / fps;
            var contacts = new BootContacts();
            var rig = new HumanRig(3);
            var floor = new StepFloor();
            var pos = Vector3.Zero;
            bool Touch(float speed, bool down, bool air, out Footstep seen)
            {
                pos += new Vector3(0, 0, speed * dt);
                var actor = new Pose(3, Game(pos), 0, speed, false) { Crouched = down };
                rig.Walk(actor, dt, new(0, 0, speed * dt), air);
                return contacts.Sample(rig, actor, dt, floor, out seen);
            }
            float Travel(float speed, bool low, float depth = 0, bool mixed = false)
            {
                rig = new HumanRig(3);
                contacts.Clear();
                floor.Depth = depth;
                floor.Material = depth > 0 ? GroundKind.ShallowWater : GroundKind.Dirt;
                var kinds = Enum.GetValues<GroundKind>();
                var hits = new List<Footstep>();
                bool matched = true;
                for (int i = 0; i < fps * 4; ++i)
                {
                    if (mixed) floor.Material = kinds[hits.Count % kinds.Length];
                    if (!Touch(speed, low, false, out var step)) continue;
                    var sole = (step.Left ? rig.LeftBoot : rig.RightBoot).World;
                    matched &= step.World == sole && floor.Last == sole && sole.Y <= .0041f &&
                        step.Kind == floor.Material && !step.Landing && step.Strength is > 0 and <= 1 &&
                        (hits.Count == 0 || hits[^1].Left != step.Left);
                    hits.Add(step);
                }
                // Standard speed / cycle distance, or one low step every .249 s.
                float expected = low ? 4 / .249f : 8 * speed / (speed > 3 ? 2.13f : 1.24f);
                Test(matched && Math.Abs(hits.Count - expected) < 2,
                    $"audible boot strikes follow solved feet at {fps} Hz speed {speed}, {hits.Count} contacts");
                return hits.Count > 0 ? hits[^1].Strength : 0;
            }
            float soft = Travel(1.25f, true);
            float walk = Travel(2.15f, false, mixed:true);
            float sprint = Travel(5.4f, false);
            float shallow = Travel(2.15f, false, .025f);
            float deep = Travel(2.15f, false, .4f);
            Test(soft < walk && walk < sprint && shallow < deep,
                $"stance, sprint and wading strength at {fps} Hz");

            floor.Material = GroundKind.Metal;
            floor.Velocity = new(0, 0, 2.15f);
            int count = 0;
            for (int i = 0; i < fps; ++i) if (Touch(2.15f, false, false, out _)) ++count;
            Test(count == 0, "riding a moving support without relative movement stays silent");
            floor.Velocity = default;
            floor.Supported = false;
            for (int i = 0; i < fps; ++i) if (Touch(2.15f, false, false, out _)) ++count;
            Test(count == 0, "a boot over a missing floor stays silent");
            floor.Supported = true;
            for (int i = 0; i < fps; ++i) if (Touch(0, false, false, out _)) ++count;
            int before = floor.Probes;
            for (int i = 0; i < fps; ++i) if (Touch(0, false, false, out _)) ++count;
            for (int i = 0; i < fps / 2; ++i) if (Touch(0, false, true, out _)) ++count;
            Test(count == 0 && floor.Probes == before, "idle and airborne poses neither sound nor poll support");
            bool heavy = false;
            for (int i = 0; i < fps; ++i)
            {
                if (!Touch(0, false, false, out var land)) continue;
                ++count;
                heavy = land.Landing && land.Strength > walk && land.Kind == GroundKind.Metal;
            }
            Test(heavy && count == 1, $"one two-boot landing at {fps} Hz");
            rig.Sit(new SeatPose(T1, 0, default, default), dt);
            Test(!contacts.Sample(rig, new Pose(3, default, 0, 0, false), dt, floor, out _),
                "a seated pose never makes a footstep");
        }
    }
}
