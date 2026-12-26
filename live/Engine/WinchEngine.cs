#nullable enable
using System;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Lab;

/// <summary>Private projected value types only. No runner, player, native winch or input callback.</summary>
public sealed class WinchEngine : IEngineCase
{
    private static readonly (string Id, string Detail)[] Checks =
    {
        ("engine-winch-struct", "Projected input, nested buttons and copied value round-trip"),
        ("engine-winch-axes", "Axis guard cleared steering and throttle only"),
        ("engine-winch-reel", "Pull bit set alone with all unrelated inputs intact"),
        ("engine-winch-pay", "Extend bit set alone with all unrelated inputs intact"),
        ("engine-winch-stop", "Stop held the cable and a fresh press began payout"),
        ("engine-winch-release", "Stock release won and cleared the previous pull"),
        ("engine-winch-timeout", "Pull at 399 ms, neutral at 400 ms, stale renewal rejected"),
        ("engine-winch-loss", "Lost cable stopped pull and replacement stayed neutral")
    };

    private sealed class Projection
    {
        private readonly Type type;
        public readonly uint Pull, Pay, Release;
        private readonly uint mask;

        public Projection()
        {
            type = Live.TypeOf("Il2Cpp.NetworkInputData");
            Require(type != null && type.IsValueType && !type.IsEnum);
            var actions = type!.GetNestedType("VehicleButtons", BindingFlags.Public | BindingFlags.NonPublic);
            Require(actions != null && actions.IsEnum);
            uint Bit(string name)
            {
                int n = Convert.ToInt32(Enum.Parse(actions!, name));
                Require((uint)n < 32);
                return 1u << n;
            }
            Pull = Bit(nameof(WinchButtons.AttachAndPullWinch));
            Pay = Bit(nameof(WinchButtons.ExtendWinch));
            Release = Bit(nameof(WinchButtons.ReleaseWinch));
            Require(Pull != Pay && Pull != Release && Pay != Release);
            mask = Pull | Pay | Release;
        }

        private static void Verify(object value, uint expected, bool suppressed)
        {
            Require(Live.Get(value, "Steering") is float steering && steering == (suppressed ? 0f : -.625f) &&
                Live.Get(value, "Throttle") is float throttle && throttle == (suppressed ? 0f : .75f) &&
                Live.Get(value, "Brake") is .125f && Live.Get(value, "Clutch") is .375f);
            var bits = Live.Get(value, "Buttons");
            for (int n = 0; n < 32; ++n)
                Require(Live.Call(bits, "IsSet", n) is bool set && set == ((expected & (1u << n)) != 0));
        }

        // Force a genuine unbox/rebox boundary before and after the production filter.
        // A boxed mutation alone would not demonstrate that write-back survives.
        public void Check(uint original, uint expected, Action<object> filter, bool suppress = false, bool invert = false)
        {
            uint unrelated = (invert ? 0x5A5A5A5Au : 0xA5A5A5A5u) & ~mask;
            var value = Activator.CreateInstance(type)!;
            Require(Live.Set(value, "Steering", -.625f) && Live.Set(value, "Throttle", .75f) &&
                Live.Set(value, "Brake", .125f) && Live.Set(value, "Clutch", .375f));
            var bits = Live.Get(value, "Buttons");
            Require(bits.GetType().IsValueType && bits.GetType().FullName == "Il2CppFusion.NetworkButtons");
            for (int n = 0; n < 32; ++n)
                Require(Live.Invoke(bits, "Set", out _, n, ((original | unrelated) & (1u << n)) != 0));
            Require(Live.Set(value, "Buttons", bits));
            var slot = Array.CreateInstance(type, 1);
            slot.SetValue(value, 0);
            var copy = slot.GetValue(0)!;
            Verify(copy, original | unrelated, false);
            filter(copy);
            Verify(slot.GetValue(0)!, original | unrelated, false);
            slot.SetValue(copy, 0);
            Verify(slot.GetValue(0)!, expected | unrelated, suppress);
        }
    }

    // This local bus has one subscriber module, a read-only synthetic line and no transport.
    private sealed class Rig : IWinchPort, IDisposable
    {
        private readonly Truck truck = new(1,1);
        private readonly CrewBus bus;
        private readonly WinchModule motor = new();
        private bool fault;
        private int revokes, reads;
        public uint Cable = 7;

        public Rig()
        {
            bus = new CrewBus(new Frame(1,1,true,1000,0), (_,_) => fault = true);
            bus.Register<IWinchPort>(this);
            bus.On<Intent>(i =>
            {
                if (i.Kind == ActionKind.Revoke && i.Truck == truck && i.Cable == 7 && i.Ref == 11) revokes++;
                else fault = true;
            });
            motor.Bind(bus);
            bus.Emit(new TruckView(truck,1,default,0));
            bus.Advance(bus.Current);
            bus.Emit(new Control(truck,7,11,2));
        }

        public void Pulse(Direction direction, long expiry = 1400, uint id = 11) =>
            bus.Emit(new DriveWinch(truck,7,id,direction,expiry));

        public void Restart() => bus.Emit(new Control(truck,7,12,2));

        public void Merge(Projection input, uint expected, long now = 1000, uint original = 0,
            bool invert = false, bool revoked = false, bool stopped = false)
        {
            int before = reads;
            input.Check(original, expected, v => motor.MergeNative(truck,v,now), invert:invert);
            Require(!fault && revokes == (revoked ? 1 : 0));
            if (!stopped && (!revoked || original != 0)) Require(reads > before);
        }

        public bool TryRead(Truck id, out WinchReadback value)
        {
            reads++;
            value = new(truck,Cable,Cable != 0,Cable == 0 ? 0 : 10,.25f,false,false);
            return id == truck;
        }

        public bool TryClip(Truck id, Target target) { fault = true; return false; }
        public bool TryDetach(Truck id, uint cable) { fault = true; return false; }
        public void Dispose() { motor.Dispose(); bus.Dispose(); }
    }

    private static void Require(bool success)
    {
        if (!success) throw new InvalidOperationException();
    }

    private static void Run(int index, Projection p)
    {
        if (index == 0)
        {
            p.Check(p.Release, p.Release, _ => { });
            p.Check(p.Pull | p.Pay, p.Pull | p.Pay, _ => { }, invert:true);
            return;
        }
        if (index == 1)
        {
            p.Check(p.Release,p.Release,InputCapture.SuppressAxes,suppress:true);
            return;
        }
        using var rig = new Rig();
        rig.Pulse(index == 3 ? Direction.Out : Direction.In);
        switch (index)
        {
            case 2: rig.Merge(p,p.Pull); break;
            case 3: rig.Merge(p,p.Pay,invert:true); break;
            case 4:
                rig.Merge(p,p.Pull);
                rig.Pulse(Direction.Neutral);
                rig.Merge(p,0,1010,stopped:true);
                rig.Pulse(Direction.Out,1420);
                rig.Merge(p,0,1015,stopped:true);
                rig.Restart();
                rig.Pulse(Direction.Out,1420,id:12);
                rig.Merge(p,p.Pay,1020);
                break;
            case 5:
                rig.Merge(p,p.Pull);
                // A conflicting original pull forces a real write of the surviving release bit.
                rig.Merge(p,p.Release,1010,p.Pull | p.Release,revoked:true);
                rig.Pulse(Direction.In,1420);
                rig.Merge(p,0,1020,revoked:true);
                break;
            case 6:
                rig.Merge(p,p.Pull,1399);
                rig.Merge(p,0,1400,revoked:true);
                rig.Pulse(Direction.In,1801);
                rig.Merge(p,0,1401,revoked:true);
                break;
            case 7:
                rig.Merge(p,p.Pull);
                rig.Cable = 0;
                rig.Merge(p,0,1010,revoked:true);
                rig.Cable = 8;
                rig.Pulse(Direction.In,1420);
                rig.Merge(p,0,1020,revoked:true);
                break;
            default: throw new InvalidOperationException();
        }
    }

    private int next;
    public bool Step(int frame, Action<string,bool,string> report)
    {
        if (next == Checks.Length) return true;
        var check = Checks[next];
        bool passed;
        try { Run(next, new Projection()); passed = true; }
        catch (Exception) { passed = false; }
        next++;
        report(check.Id, passed, passed ? check.Detail : "Projected input binding or value assertion failed");
        return next == Checks.Length;
    }

    public void Dispose() => next = Checks.Length;
}
