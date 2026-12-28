using System;
using System.Linq;
using HillCrew.Effects;
using HillCrew.Hands;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.Rendering;

internal static class RiderPoseTests
{
    public static int Run()
    {
        int count = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Rider presentation " + label);
            ++count;
        }
        Bed(Check);
        Hold(Check);
        Cabin(Check);
        return count;
    }

    private sealed class Quiet : IImpactPlayer
    {
        public bool Play(Hit _) => true;
        public void Clear() { }
        public void Dispose() { }
    }

    private static void Cabin(Action<bool, string> check)
    {
        var handle = Equipment.Handle();
        check(handle.Vertices.All(v => float.IsFinite(v.LengthSquared())) &&
            handle.Vertices.Max(v => v.Z) is > .084f and < .086f &&
            handle.Vertices.Min(v => v.Z) is < -.248f and > -.252f,
            "grip, handle and pivot share metres after mesh upload");
        using var bus = new CrewBus(new(1, 6, false, 0, .02f));
        using var gear = new Equipment(bus);
        using var fx = new FieldEffects(bus, new Quiet());
        var truck = new Truck(54, 3);
        var car = new GameObject("Long cab");
        var saved = Camera.main;
        bus.Track(truck, car);
        try
        {
            Camera.main = new Camera();
            var eye = Camera.main.transform;
            eye.position = new(3,2,1);
            eye.rotation = new(0,0,0,1);
            uint seq = 0;
            foreach (int seat in new[] { 1, 2, 3 })
            {
                int side = seat == 2 ? -1 : 1;
                float z = seat > 1 ? -.91f : .64f;
                var local = new CabinSeat(truck,seat,new(.43f*side,.5f,z),new(.94f*side,.2f,z),default);
                bus.Emit(local);
                var passenger = new CrewState(6,Mode.Riding,new(53,1),truck,seat,default);
                bus.Emit(passenger);
                bus.Emit(new DoorClosed(6,truck,seat,true,(uint)seat));
                check(fx.DoorCount == seat && fx.DoorPosition.X == local.LocalDoor.X &&
                    fx.DoorPosition.Z == z, "door at measured sill " + seat);
                bus.Emit(new LampState(6,new(true,new(0,0,1)),true));
                bus.Emit(new SeatPose(truck,seat,local.LocalPosition,default));
                fx.RenderPassenger(true);
                var light = fx.Lamps[6];
                check(light.Eye && MathF.Abs(light.World.P.X - 1.045f*side) < .001f &&
                    light.Display.P.X < eye.position.x, "torch at correct window and projected left hand " + seat);
                var press = new BrakeHold(truck,seat,++seq,true);
                bus.Emit(new BrakeState(7,press));
                bus.Emit(new BrakeState(6,press with { Truck = truck with { Generation = 4 } }));
                bus.Emit(new BrakeState(6,press with { Seat = 0 }));
                gear.RenderBrake(true);
                check(!gear.BrakeVisible,"unconfirmed and other-player hands stay hidden");
                bus.Emit(new BrakeState(6,press));
                gear.RenderBrake(true);
                check(gear.BrakeVisible && gear.BrakePalm.X > eye.position.x &&
                    gear.BrakePalm != gear.BrakeHandle && light.Eye,
                    "passenger reaches right while holding the flashlight left");
                for (int i = 0; i < 3; ++i)
                {
                    bus.Advance(bus.Current with { NowMs = bus.Current.NowMs + 100 });
                    bus.Emit(new BrakeState(6,press with { Sequence = ++seq }));
                    gear.RenderBrake(true);
                }
                var still = gear.BrakeHandle;
                gear.RenderBrake(true);
                check(still == gear.BrakeHandle && still.Y > 1.84f &&
                    System.Numerics.Vector3.Distance(Skeleton.V(still),Skeleton.V(gear.BrakePalm)) < .001f,
                    "accepted renewals and duplicate late draws retain the pulled handle");
                gear.RenderBrake(false);
                check(!gear.BrakeVisible && light.Eye, "orbit clears only the right sleeve");
                eye.rotation = new(0,1,0,0);
                gear.RenderBrake(true);
                check(gear.BrakeVisible && gear.BrakePalm.X < eye.position.x &&
                    gear.BrakePalm.Z < eye.position.z, "brake turns with the actual passenger camera");
                eye.rotation = new(0,0,0,1);
                if (seat == 1)
                {
                    bus.Emit(new BrakeState(6,press with { Held = false, Sequence = ++seq }));
                    bus.Emit(new BrakeState(6,press));
                }
                else if (seat == 2)
                {
                    bus.Advance(bus.Current with { NowMs = bus.Current.NowMs + 350 });
                }
                else bus.Emit(new TruckLost(truck));
                gear.RenderBrake(true);
                check(!gear.BrakeVisible,"release, timeout and truck loss all hide " + seat);
                bus.Emit(passenger with { Mode = Mode.Driving, Seat = 0, Home = truck });
                bus.Emit(new BrakeState(6,press with { Sequence = ++seq }));
                gear.RenderBrake(true);
                check(!gear.BrakeVisible, "driver never receives a passenger hand");
            }
            bus.Emit(new Reset(2,"session"));
            check(GameObject.All.All(o => o.Dead || o.Name != "HillCrew.PassengerBrake"), "reset removes brake arm");
        }
        finally { Camera.main = saved; UnityEngine.Object.Destroy(car); }
    }

    private static void Hold(Action<bool, string> check)
    {
        using var bus = new CrewBus(new(1, 6, false, 0, .02f));
        using var gear = new Equipment(bus);
        var vehicle = new Truck(53, 2);
        var slot = new GripContact(vehicle, GripPart.Door, new(.84f, 1, 0), new(1,0,0));
        var actor = new Pose(6, default, 0, 0, false);
        bus.Emit(new CrewState(6, Mode.Walking, vehicle, default, -1, default));
        bus.Emit(new WinchReadback(vehicle, 13, true, 5, 0, false, false));
        bus.Emit(new Decision(new Request(1, 6, 8, new Intent(ActionKind.Clip, vehicle)), true, ""));
        HandPose Advance(Pose value)
        {
            bus.Advance(bus.Current with { NowMs = bus.Current.NowMs + 20 });
            return gear.Prepare(value, true, 0, false);
        }
        for (int i = 0; i < 16; ++i) Advance(actor);
        check(Advance(actor).Raised == 1, "idle controller is ready before grabbing");
        var hold = Advance(actor with { Grip = slot });
        check(hold.Raised == 0 && hold.CarryDisplay == null && !gear.InUse(6), "both gloves available at a handhold");
        check(Advance(actor).Raised is >0 and <1, "remote redraws instead of teleporting after release");
    }

    private static void Bed(Action<bool, string> check)
    {
        using var bus = new CrewBus(new(1, 6, false, 0, .02f));
        using var effects = new FieldEffects(bus);
        using var view = new UnityHumanView();
        var truck = new Truck(53, 2);
        var go = new GameObject("Exterior");
        bus.Track(truck, go);
        var rider = new HumanRig(6);
        var pose = new Pose(6, new(0,.85f,0), 180, 0, false)
        {
            Crouched = true, BedSeated = true, Support = new(truck, new(0,.85f,0), new(0,1,0))
        };
        effects.Prepare(rider, pose, true, 0);
        rider.Walk(pose, .02f);
        effects.Observe(rider);
        view.Draw(rider);
        var actor = GameObject.All.Single(o => o.Name == "HillCrew.Human.6" && !o.Dead);
        var skins = actor.transform.Children.Select(o => (SkinnedMeshRenderer)o.GetComponent(typeof(SkinnedMeshRenderer))).ToArray();
        view.SetEyeView(6, true);
        check(rider.BedWeight == 1 && !rider.Seated && skins.Length == 4 && skins.All(s => s.enabled &&
            s.shadowCastingMode == (s.owner.Name == "Head" ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On)),
            "bed sitter retains own coat, hands and full shadow");
        view.SetEyeView(6, false);
        check(skins.All(s => s.enabled && s.shadowCastingMode == ShadowCastingMode.On),
            "visible outside in follow and peer views");
        bus.Forget(truck);
        bus.Track(truck with { Generation = 3 }, go);
        effects.Prepare(rider, pose, false, 0);
        rider.Walk(pose, .02f);
        check(!rider.OnDeck && rider.BedWeight == 0, "new truck generation cannot retain an old bed");
        for (int seat = 0; seat < 4; ++seat)
        {
            rider.Sit(new(truck, seat, default, default), .02f);
            view.Draw(rider);
            view.SetEyeView(6, true);
            check(rider.Seated && skins.All(s => !s.enabled), "closed cabin hides body and shadow at seat " + seat);
        }
        UnityEngine.Object.Destroy(go);
    }
}
