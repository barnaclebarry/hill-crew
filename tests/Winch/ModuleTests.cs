using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests.Winch;

internal static partial class Program
{
    private static WinchReadback line => new(T1,7,true,11,.8f,false,false);
    private static WinchReadback free => new(T1,0,false,0,0,false,false);
    private static readonly Target tree = new(1, TargetKind.Tree, new Vec(0,1,8));

    private sealed class Port : IWinchPort
    {
        public WinchReadback State = line;
        public bool Missing;
        public int Clips, Releases;
        public bool TryRead(Truck truck, out WinchReadback value)
        {
            value = State;
            return !Missing && truck == State.Truck;
        }
        public bool TryClip(Truck truck, Target target)
        {
            Check(truck == State.Truck && target == tree && !State.Attached, "correct clip");
            Clips++;
            return true;
        }
        public bool TryDetach(Truck truck, uint cable)
        {
            Check(truck == State.Truck && cable == State.Cable && State.Attached, "correct cable release");
            Releases++;
            return true;
        }
    }

    private sealed class Peer : IDisposable
    {
        public readonly CrewBus Bus;
        public readonly WinchModule D = new();
        public readonly List<Intent> Sent = new();
        public readonly List<WinchReadback> Seen = new();
        public readonly List<string> Reports = new();
        public Peer(int player, IWinchPort? port = null, int driver = 1)
        {
            Bus = new CrewBus(new Frame(1,player,player == 1,1000,.02f), (_,message) => Reports.Add(message));
            if (port != null) Bus.Register<IWinchPort>(port);
            D.Bind(Bus);
            Bus.On<Intent>(Sent.Add);
            Bus.On<WinchReadback>(Seen.Add);
            Bus.Emit(new TruckView(T1,driver,default,0));
            Bus.Emit(new TruckView(T2,3-driver,new Vec(0,0,-5),0));
            Bus.Emit(driver == player
                ? new CrewState(player,Mode.Driving,T1,T1,0,default)
                : new CrewState(player,Mode.Walking,T2,T1,-1,tree.World));
            Tick(1000);
        }
        public void Tick(long now) => Bus.Advance(Bus.Current with { NowMs = now });
        public void Press(ActionKind action, bool held = true) => Bus.Emit(new Input(action,held));
        public void Tap(ActionKind action) { Press(action); Press(action,false); }
        public WinchButtons Merge(long now, WinchButtons original = default, uint cable = 7) =>
            D.MergeInput(T1,cable,original,now);
        public void Dispose() { D.Dispose(); Bus.Dispose(); }
    }

    private static void Relay(bool swapped)
    {
        int driver = swapped ? 2 : 1;
        int op = 3-driver;
        using var d = new Peer(driver, new Port(),driver);
        using var o = new Peer(op,null,driver);
        o.Bus.Emit(d.Seen.Single());
        o.Press(ActionKind.ReelIn);
        o.Press(ActionKind.ReelIn);
        var first = new Intent(ActionKind.ReelIn,T1,Cable:7);
        Check(o.Sent.Single() == first,"direction starts a stroke without a preliminary command");
        o.Tick(1100);
        Check(o.Sent.Count == 1,"no token-free refresh");
        var control = grant with { Operator = op };
        o.Bus.Emit(control);
        d.Bus.Emit(control);
        d.Bus.Emit(Drive(Direction.In));
        o.Bus.Emit(Drive(Direction.In));
        Check(o.Merge(1100) == default && d.Merge(1100) == pull,"input owner only");
        o.Tick(1124);
        var request = first with { Ref = 11 };
        Check(o.Sent.Count == 1,"no refresh at 124 ms");
        o.Tick(1125);
        Check(o.Sent.Count == 2 && o.Sent.Last() == request,"125 ms refresh identifies the first stroke");
        o.Press(ActionKind.PayOut);
        Check(o.Sent.Last() == request with { Kind = ActionKind.Stop },"opposing presses stop");
        d.Bus.Emit(Drive(Direction.Neutral));
        Check(d.Merge(1126) == default, "first tick neutral");
        o.Press(ActionKind.PayOut,false);
        o.Tick(1250);
        Check(o.Sent.Count == 3,"release one after opposed inputs stays neutral");
        o.Press(ActionKind.ReelIn,false);
        o.Press(ActionKind.PayOut);
        Check(o.Sent.Last() == first with { Kind = ActionKind.PayOut },"new payout press starts a fresh stroke");
        var next = control with { Grant = 12 };
        o.Bus.Emit(next);
        d.Bus.Emit(next);
        d.Bus.Emit(Drive(Direction.Out,1650) with { Grant = 12 });
        Check(d.Merge(1251) == pay, "extend");
        o.Press(ActionKind.PayOut,false);
        Check(o.Sent.Last() == request with { Kind = ActionKind.Stop, Ref = 12 } &&
            o.Sent.Count == 5,"key-up sends one immediate stop");
        o.Tap(ActionKind.Detach);
        Check(o.Sent.Last() == first with { Kind = ActionKind.Detach }, "separate detach without control");
        o.Press(ActionKind.ReelIn);
        o.Tick(1400);
        Check(o.Sent.Count == 6, "no motion after detach request");
    }

    private static void LossTests()
    {
        var port = new Port();
        using var d = new Peer(1,port);
        d.Bus.Emit(grant);
        d.Bus.Emit(Drive(Direction.In));
        Check(d.Merge(1399) == pull && d.Merge(1400) == default, "lost stop expires on first eligible tick");
        d.Bus.Emit(grant);
        d.Bus.Emit(Drive(Direction.In,1500));
        Check(d.Merge(1401) == default && d.Sent.Single().Kind == ActionKind.Revoke, "no revival");
        void Start(uint id)
        {
            d.Bus.Emit(grant with { Grant = id });
            d.Bus.Emit(Drive(Direction.In,1800) with { Grant = id });
            Check(d.Merge(1410) == pull, "fresh grant");
        }
        d.Tick(1402);
        Start(12);
        d.D.Suspend();
        d.D.Suspend();
        Check(d.Merge(1411) == default && d.Sent.Count == 2, "focus loss immediate revoke once");
        d.D.Resume();
        d.Bus.Emit(Drive(Direction.In,1900) with { Grant = 12 });
        Check(d.Merge(1411) == default, "no resume on focus");
        Start(13);
        port.Missing = true;
        d.Tick(1412);
        Check(d.Merge(1412) == default && d.Seen.Count == 1,"unavailable read stops without fake detach");
        port.Missing = false;
        d.Tick(1413);
        Start(14);
        d.Bus.Emit(new Control(T1,7,0,0));
        Check(d.Merge(1413) == default, "disconnect host revoke");
        Start(15);
        Check(d.Merge(1413,release) == release && d.Sent.Last().Ref == 15, "stock release overrides");
        Start(16);
        d.Tap(ActionKind.Stop);
        Check(d.Merge(1413) == default && d.Sent.Last().Ref == 16, "driver stop");
        Start(17);
        d.Bus.Emit(new TruckView(new Truck(101,2),1,default,0));
        d.Bus.Emit(new TruckView(T1,1,default,0));
        d.Bus.Emit(line);
        d.Bus.Emit(grant);
        d.Bus.Emit(Drive(Direction.In,1900));
        Check(d.Merge(1414) == default, "old truck cannot return");
        d.Bus.Restart(new Frame(2,1,true,0,0),"host changed");
        Check(d.Merge(0,pay) == pay, "scene reset preserves driver stock input");

        using var o = new Peer(2);
        o.Bus.Emit(line);
        o.Press(ActionKind.ReelIn);
        o.Bus.Emit(grant);
        o.D.Suspend();
        o.D.Resume();
        o.Tick(1130);
        Check(o.Sent.Count == 2 && o.Sent.Last().Kind == ActionKind.Stop,"operator loss stops and inhibits held");
        o.Press(ActionKind.ReelIn,false);
        o.Press(ActionKind.ReelIn);
        o.Bus.Emit(grant with { Grant = 12 });
        o.Tick(1530);
        Check(o.Sent.Count == 4 && o.Sent.Last().Kind == ActionKind.Revoke,"stalled client cuts instead of refreshing");
    }

    private static void DecisionTests()
    {
        var port = new Port { State = free };
        using var d = new Peer(1,port);
        using var o = new Peer(2);
        var clip = new Decision(new Request(1,2,1,new Intent(ActionKind.Clip,T1,Target:tree)),true,"ok");
        d.Bus.Emit(clip with { Accepted = false });
        d.Bus.Emit(clip with { Request = clip.Request with { Epoch = 2 } });
        Check(port.Clips == 0,"denied or wrong epoch");
        d.Bus.Emit(clip);
        d.Bus.Emit(clip);
        d.Bus.Emit(clip with { Request = clip.Request with { Sequence = 51 } });
        Check(port.Clips == 1 && d.Seen.Single() == free,"one issue, still awaiting physical attachment");
        d.D.Diagnostics = true;
        port.State = line;
        d.Tick(1001);
        Check(d.Seen.Last() == line,"confirmed on native read");
        Check(d.Reports.Any(r => r.Contains("Clip readback") && r.Contains("1 ms")) &&
            d.Reports.Any(r => r.Contains("owner readback")), "attachment diagnostic delay and readback");
        port.State = line with { LengthM = 10, NormalizedTension = 1, Stalled = true, Slipping = true };
        d.Tick(1002);
        Check(d.Seen.Last() == port.State,"load, slip and stall telemetry");
        d.Bus.Emit(grant);
        d.Bus.Emit(Drive(Direction.In));
        var detach = new Decision(new Request(1,2,2,new Intent(ActionKind.Detach,T1,Ref:11,Cable:7)),true,"ok");
        d.Bus.Emit(detach with { Request = detach.Request with { Sequence = 3,
            Intent = detach.Request.Intent with { Cable = 99 } } });
        Check(port.Releases == 0 && d.Merge(1010) == pull,"wrong cable untouched");
        Check(d.Reports.Any(r => r.Contains("t=1010") && r.Contains("output=")), "diagnostic input projection");
        d.Bus.Emit(detach);
        d.Bus.Emit(detach);
        d.Bus.Emit(detach with { Request = detach.Request with { Sequence = 52 } });
        Check(port.Releases == 1 && d.Merge(1011) == default && d.Seen.Last().Attached,
            "release under load once, no predicted detach");
        port.State = free;
        d.Tick(1012);
        Check(d.Seen.Last() == free,"confirmed detach");
        port.State = line with { Cable = 8 };
        d.Tick(1013);
        d.Bus.Emit(Drive(Direction.In,1513));
        Check(d.Merge(1014,cable:8) == default,"no automatic acquisition after replacement");
        d.D.Dispose();
        d.Bus.Emit(clip with { Request = clip.Request with { Sequence = 4 } });
        d.Tick(1015);
        Check(port.Clips == 1 && d.Merge(1016,pull) == pull,"clean unload");

        using var timed = new Peer(1,new Port { State = free });
        timed.Bus.Emit(clip);
        timed.Tick(3000);
        Check(timed.Seen.Single() == free && timed.Reports.Any(r => r.Contains("unconfirmed")),
            "timeout never confirms or automatically retries selection");
        timed.Bus.Emit(clip with { Request = clip.Request with { Sequence = 53 } });
        Check(timed.Reports.Count(r => r.Contains("Clip issued")) == 2, "fresh action can retry");
    }

    private static void SelectionTests()
    {
        using var walker = new Peer(2);
        Check(walker.D.SelectedTruck == default, "no attached truck selected on foot");
        walker.Bus.Emit(line);
        walker.Bus.Emit(line with { Truck = T2, Cable = 9 });
        Check(walker.D.SelectedTruck == T1 && walker.Sent.Count == 0, "show nearest friend's existing cable before input");
        walker.Press(ActionKind.ReelIn);
        walker.Bus.Emit(new CrewState(2,Mode.Walking,T2,T1,-1,new Vec(0,0,-5)));
        Check(walker.D.SelectedTruck == walker.Sent.Single().Truck && walker.D.SelectedTruck == T1,
            "keep the pending stroke selected while moving closer to a second cable");
        walker.Bus.Emit(grant);
        Check(walker.D.SelectedTruck == T1, "show the operating truck during a stroke");
        walker.Press(ActionKind.ReelIn,false);
        Check(walker.Sent.Last().Truck == T1 && walker.D.SelectedTruck == T2, "release first cable then show nearest");
        walker.Bus.Emit(free);
        walker.Bus.Emit(new Decision(new Request(1,2,1,new Intent(ActionKind.Clip,T1,Target:tree)),true,"ok"));
        walker.Bus.Emit(line with { Cable = 12 });
        Check(walker.D.SelectedTruck == T1 && walker.D.SelectedDriver == 1, "show the last rigged truck and its driver");
        walker.Bus.Emit(new LocalPose(new Pose(2,new Vec(0,0,-60),0,0,false)));
        Check(walker.D.SelectedTruck == T1, "the existing range boundary is inclusive");
        walker.Bus.Emit(new LocalPose(new Pose(2,new Vec(0,0,-61),0,0,false)));
        Check(walker.D.SelectedTruck == T2 && walker.D.SelectedDriver == 2, "an out-of-range clip does not mask a usable cable");
        walker.Bus.Emit(new LocalPose(new Pose(2,new Vec(0,0,-66),0,0,false)));
        Check(walker.D.SelectedTruck == default && walker.D.SelectedDriver == 0, "hide distant cables");
        walker.Bus.Emit(new LocalPose(new Pose(2,new Vec(0,0,-5),0,0,false)));
        walker.Bus.Emit(free);
        walker.Tap(ActionKind.Detach);
        Check(walker.D.SelectedTruck == T2 && walker.Sent.Last() == new Intent(ActionKind.Detach,T2,Cable:9),
            "fall back to the same attached truck for display and detach");
        walker.Bus.Emit(new CrewState(2,Mode.Riding,T2,T1,1,default));
        Check(walker.D.SelectedTruck == T1, "a passenger sees the occupied rig");
    }

    static partial void ModuleTests()
    {
        Relay(false);
        Relay(true);
        LossTests();
        MotorInputTests();
        DecisionTests();
        SelectionTests();
    }
}
