using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;

internal static partial class EffectsTests
{
    private sealed class Steps : ISurfaceProbe
    {
        public bool TrySurface(Vec boot, out BootSurface surface)
        {
            surface = new(boot.X < 0 ? GroundKind.Wood : GroundKind.Metal, default, 0, default);
            return true;
        }
    }

    private static void Contacts(Action<bool, string> check)
    {
        foreach (int fps in new[] { 30, 60, 120 })
        {
            float dt = 1f / fps;
            using var crew = new CrewBus(new(1, 3, false, 0, dt));
            var recorded = new Record();
            using var effects = new FieldEffects(crew, recorded);
            crew.Register<ISurfaceProbe>(new Steps());
            var walker = new CrewState(3, Mode.Walking, new(1, 1), default, -1, default);
            crew.Emit(walker);
            crew.Emit(walker with { Player = 6 });
            var generated = new List<Footstep>();
            using var tap = crew.On<Footstep>(generated.Add);
            var self = new HumanRig(3);
            var partner = new HumanRig(6);
            for (int frame = 1; frame <= 2 * fps; frame++)
            {
                crew.Advance(crew.Current with { NowMs = frame * 1000 / fps });
                void Walk(HumanRig actor)
                {
                    var pose = new Pose(actor.Player, new(0, 0, 2.15f * frame * dt), 0, 2.15f, false);
                    effects.Prepare(actor, pose, true, 0);
                    actor.Walk(pose, dt);
                    effects.Observe(actor);
                    effects.Observe(actor);
                }
                Walk(partner);
                Walk(self);
            }
            check(generated.Count is >= 6 and <= 7 && generated.All(s => s.Kind ==
                (s.Left ? GroundKind.Wood : GroundKind.Metal)) && recorded.Sounds.Count == 0,
                $"only local sole contacts publish before playback at {fps} Hz");
            for (int i = 0; i < generated.Count; i++)
            {
                var heard = new StepHeard(3, generated[i], (uint)(i + 1));
                crew.Emit(heard);
                crew.Emit(heard);
            }
            check(recorded.Sounds.Count == generated.Count && effects.StepCount == generated.Count,
                "no double sound on the local echo");
            crew.Emit(new StepHeard(6, generated[0], 1));
            check(effects.StepCount == generated.Count + 1 && effects.LastStep?.Player == 6,
                "a different walker can use the same sequence");
            crew.Emit(walker with { Player = 6, Mode = Mode.Riding, Seat = 1 });
            crew.Emit(new StepHeard(6, generated[0], 2));
            crew.Emit(new MemberLeft(6, default));
            crew.Emit(new StepHeard(6, generated[0], 3));
            crew.Emit(new StepHeard(3, generated[0] with { Strength = float.NaN }, 200));
            check(effects.StepCount == generated.Count + 1, "seated, departed and invalid samples stay silent");
        }
    }
}
