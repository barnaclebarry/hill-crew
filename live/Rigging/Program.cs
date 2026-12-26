#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.Net;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.RiggingTests;

internal static class Program
{
    private static readonly Truck Rig = new(101, 1);
    private static readonly Truck Other = new(102, 1);
    private static int checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        checks++;
    }

    private sealed class Fixture : IHookPort, IWinchPort, IDisposable
    {
        public readonly CrewBus Bus = new(new Frame(1,1,true,1000,0));
        public readonly HookModule Hook = new();
        public readonly WinchModule Motor = new();
        private readonly NetworkModule? network;
        public readonly Rigging Observer = new();
        public readonly Dictionary<string,bool> Results = new();
        public readonly List<Intent> Actions = new();
        public WinchReadback Cable = new(Rig,0,false,0,0,false,false);
        public HookAnchor Anchor = new(TargetKind.Tree, new Vec(0,1,8));
        public bool Available = true;
        public bool Issue = true;
        public int Samples = 0;
        public bool Bound = true;
        private uint sequence;

        public Fixture(bool loopback = false)
        {
            Bus.Register<IHookPort>(this);
            Bus.Register<IWinchPort>(this);
            Bus.Track(Rig, new object());
            if (loopback) { network = new NetworkModule(); network.Bind(Bus); }
            Motor.Bind(Bus);
            Hook.Bind(Bus);
            Bus.On<Intent>(Actions.Add);
            Observer.Observe(Bus,Hook,Motor,() => Bound ? Samples : null,Record);
            Bus.Emit(new TruckView(Rig,1,default,0));
            Bus.Emit(new CrewState(1,Mode.Walking,Rig,Rig,-1,default));
            At(1000);
        }

        private void Record(string id, bool pass, string detail)
        {
            Check(id.Length <= 48 && Regex.IsMatch(id,"^rig-[a-z0-9]+(-[a-z0-9]+)*$"),"stable label");
            Check(detail.Length <= 160 && !detail.Contains("PRIVATE") && !detail.Contains("Truck") &&
                !detail.Contains("Vec"),"safe detail");
            Check(Results.TryAdd(id,pass), $"duplicate {id}");
        }

        public void At(long ms)
        {
            Bus.Advance(Bus.Current with { NowMs = ms });
            Observer.Tick(ms);
        }
        public void Tap(ActionKind kind)
        {
            Bus.Emit(new Input(kind,true));
            Bus.Emit(new Input(kind,false));
        }
        public void Decide(Intent action, bool accepted = true, int sender = 1) =>
            Bus.Emit(new Decision(new Request(1,sender,++sequence,action),accepted,"PRIVATE"));
        public void Take()
        {
            Bus.Emit(new Hand(1,new Vec(0,1,0)));
            Tap(ActionKind.TakeHook);
            Check(Actions.Last().Kind == ActionKind.TakeHook,"real pickup request");
            Decide(Actions.Last());
        }
        public Intent Clip()
        {
            Bus.Emit(new Hand(1,Anchor.World));
            Tap(ActionKind.Clip);
            Check(Actions.Last().Kind == ActionKind.Clip,"real clip request");
            return Actions.Last();
        }
        public void Attach(long ms = 1010)
        {
            Cable = new(Rig,7,true,10,.3f,false,false);
            At(ms);
        }
        public void Start(int op = 1)
        {
            Attach();
            if (op == 1) Bus.Emit(new Input(ActionKind.ReelIn,true));
            Bus.Emit(new Control(Rig,7,11,op));
            Bus.Emit(new DriveWinch(Rig,7,11,Direction.In,1410));
        }
        public void Reel(int op = 1)
        {
            Start(op);
            Check(Motor.MergeInput(Rig,7,default,1100).AttachAndPullWinch,"real motor latched");
            Samples++;
            Cable = Cable with { LengthM = 9 };
            At(1140);
            Check(Results["rig-reel-in"],"observed reel");
        }
        public bool TryRead(Truck truck, out WinchReadback w) { w = Cable; return Available && truck == Rig; }
        public bool TryClip(Truck truck, Target target) => Issue;
        public bool TryDetach(Truck truck, uint cable) => Issue;
        public IReadOnlyList<HookSocket> Sockets(int player) => new[] { new HookSocket(Rig,1,new Vec(0,1,0),15) };
        public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => new[] { Anchor };
        public void Show(HookLine line) { }
        public void Hide(int player) { }
        public void Dispose()
        {
            Observer.Dispose();
            Motor.Dispose();
            Hook.Dispose();
            network?.Dispose();
            Bus.Dispose();
        }
    }

    private static void Hooks()
    {
        using (var f = new Fixture())
        {
            f.Decide(new Intent(ActionKind.TakeHook,Rig,Target:new Target(1,TargetKind.None,default)));
            Check(!f.Results.Any(),"no preview, no pickup credit");
            f.Take();
            Check(f.Results["rig-pickup"],"pickup observed");
            f.Tap(ActionKind.CancelHook);
            Check(!f.Results.ContainsKey("rig-cancel"),"preview loss alone insufficient");
            f.Decide(f.Actions.Last());
            Check(f.Results["rig-cancel"],"accepted manual cancel");
            f.Take();
            Check(f.Results.Count == 2,"one event per milestone");
        }
        foreach (bool portable in new[] { false,true })
        {
            using var f = new Fixture();
            if (portable) f.Anchor = new(TargetKind.Portable,new Vec(0,1,8),23);
            f.Take();
            var clip = f.Clip();
            f.Decide(clip);
            f.Bus.Emit(new WinchReadback(Other,2,true,4,0,false,false));
            f.Bus.Emit(new WinchReadback(Rig,7,true,10,0,false,false));
            Check(f.Results.Count == 1,"decision and wrong or unbacked readback insufficient");
            f.Attach();
            Check(f.Results[portable ? "rig-clip-portable" : "rig-clip-tree"],"confirmed target type");
            f.Decide(new Intent(ActionKind.Detach,Rig,Cable:7));
            Check(f.Results.Count == 2,"no predicted release");
            f.Cable = new(Rig,0,false,0,0,false,false);
            f.At(1020);
            Check(f.Results["rig-detach"],"confirmed release");
        }
        for (int i = 0; i < 3; i++)
        {
            using var f = new Fixture();
            f.Take();
            f.Issue = i != 1;
            f.Decide(f.Clip(),i != 0);
            f.Attach(i == 2 ? 4001 : 1020);
            Check(f.Results.Count == 1,"denied, failed or late clip");
        }
    }

    private static void Direct()
    {
        for (int scenario = 0; scenario < 4; scenario++)
        {
            using var f = new Fixture();
            f.Decide(new Intent(ActionKind.TakeHook,Rig,Target:new Target(1,TargetKind.None,default)),sender:2);
            var request = new Request(1,2,2,new Intent(ActionKind.Clip,Rig,Target:new Target(1,TargetKind.Tree,new Vec(0,1,8))));
            if (scenario == 1) f.Bus.Emit(new Pending(13,request));
            if (scenario == 2) request = request with { Sender = 3 };
            f.Bus.Emit(new Decision(request,true,"PRIVATE"));
            Check(!f.Results.Any(),"clip must await attachment");
            if (scenario == 3)
                f.Bus.Emit(new Decision(new Request(1,2,3,new Intent(ActionKind.CancelHook,Rig)),true,"PRIVATE"));
            f.Attach();
            Check(f.Results.ContainsKey("rig-clip-direct") == (scenario == 0),"direct remote clip and cancellation");
        }
        for (int scenario = 0; scenario < 4; scenario++)
        {
            using var f = new Fixture();
            if (scenario == 1)
                f.Bus.Emit(new Pending(42,new Request(1,2,17,new Intent(ActionKind.ReelIn,Rig,Cable:7))));
            f.Start(scenario == 2 ? 1 : 2);
            Check(!f.Results.Any(),"a control token alone cannot establish remote movement");
            if (scenario != 3) f.Samples++;
            f.Cable = f.Cable with { LengthM = 9 };
            f.At(1140);
            Check(f.Results.ContainsKey("rig-remote-control") == (scenario == 0),"direct remote movement only");
        }
    }

    private static void Movement()
    {
        using (var f = new Fixture(loopback:true))
        {
            f.Bus.Emit(new ExitCheck(Rig,0,true,default));
            f.Bus.Emit(new Intent(ActionKind.Exit,Rig));
            f.Bus.Emit(new Hand(1,new Vec(0,1,0)));
            f.Tap(ActionKind.TakeHook);
            f.Tap(ActionKind.CancelHook);
            Check(f.Results["rig-pickup"] && f.Results["rig-cancel"],"real loopback pickup and cancel");
        }
        using (var f = new Fixture())
        {
            f.Reel();
            f.Bus.Emit(new Input(ActionKind.ReelIn,false));
            f.Bus.Emit(new DriveWinch(Rig,7,11,Direction.Neutral,1540));
            f.Bus.Emit(new Control(Rig,7,0,0));
            f.Decide(new Intent(ActionKind.Stop,Rig,Ref:11,Cable:7));
            f.Bus.Emit(new Input(ActionKind.PayOut,true));
            f.Bus.Emit(new Control(Rig,7,12,1));
            f.Bus.Emit(new DriveWinch(Rig,7,12,Direction.Out,1540));
            f.Samples++;
            f.Cable = f.Cable with { LengthM = 9.75f };
            f.At(1270);
            Check(f.Results["rig-pay-out"],"observed extend");
            f.Bus.Emit(new Input(ActionKind.PayOut,false));
            f.Bus.Emit(new DriveWinch(Rig,7,12,Direction.Neutral,1670));
            f.Bus.Emit(new Control(Rig,7,0,0));
            f.Decide(new Intent(ActionKind.Stop,Rig,Ref:12,Cable:7));
            f.At(1520);
            Check(!f.Results.ContainsKey("rig-stop"),"no new driver sample");
            f.Samples++;
            f.At(1521);
            Check(f.Results["rig-key-release"] && f.Results["rig-stop"],"release confirmed by held cable");
            f.At(1522);
        }
        for (int scenario = 0; scenario < 6; scenario++)
        {
            using var f = new Fixture();
            f.Start();
            if (scenario != 0) f.Samples++;
            if (scenario == 4) f.Bound = false;
            f.Cable = f.Cable with { LengthM = scenario == 1 ? 11 : 9, Slipping = scenario == 2,
                Stalled = scenario == 3, Cable = scenario == 5 ? 8u : 7u };
            f.At(1140);
            Check(f.Results.Count == 0,"sample, direction, slip, stall, binding and cable guards");
        }
        using (var f = new Fixture())
        {
            f.Reel(2);
            f.Bus.Emit(new DriveWinch(Rig,7,11,Direction.Neutral,1540));
            f.Bus.Emit(new Control(Rig,7,0,0));
            f.Decide(new Intent(ActionKind.Stop,Rig,Ref:11,Cable:7),sender:2);
            f.Samples++;
            f.Cable = f.Cable with { LengthM = 8.9f };
            f.At(1270);
            f.At(1519);
            Check(!f.Results.ContainsKey("rig-stop"),"length still settling");
            f.At(1520);
            Check(f.Results["rig-stop"] && !f.Results.ContainsKey("rig-key-release"),"driver cannot assert remote key release");
        }
    }

    private static void Expiry()
    {
        using (var f = new Fixture())
        {
            f.Reel(2);
            f.Bus.Emit(new DriveWinch(Rig,7,11,Direction.Neutral,1540));
            f.Decide(new Intent(ActionKind.Stop,Rig,Ref:11,Cable:7),sender:2);
            f.Samples++;
            f.At(1390);
            Check(!f.Results.ContainsKey("rig-stop") && !f.Results.ContainsKey("rig-timeout"),"stop must retire active control");
        }
        using (var f = new Fixture())
        {
            f.Reel(2);
            f.At(1409);
            Check(f.Results.Count == 2 && f.Results["rig-remote-control"] && !f.Results.ContainsKey("rig-timeout"),"no early timeout");
            f.At(1410);
            f.Bus.Emit(new DriveWinch(Rig,7,11,Direction.Neutral,1410));
            f.Bus.Emit(new Control(Rig,7,0,0));
            f.Samples++;
            f.At(1659);
            Check(!f.Results.ContainsKey("rig-timeout"),"hold interval not yet reached");
            f.At(1660);
            Check(f.Results["rig-timeout"] && !f.Results.ContainsKey("rig-revoke"),"observed local expiry");
        }
        using (var f = new Fixture())
        {
            f.Reel();
            // Deliberately starve the synthetic motor frame while the observer still sees new samples.
            f.Observer.Tick(1411);
            f.Samples++;
            f.Observer.Tick(1536);
            Check(!f.Results["rig-timeout"],"detect motor running after deadline");
        }
        using (var f = new Fixture())
        {
            f.Reel();
            f.Bus.Emit(new TruckLost(Rig));
            f.Bus.Emit(new Control(Rig,7,0,0));
            f.At(1410);
            f.Bus.Restart(new Frame(2,1,true,0,0),"PRIVATE");
            f.Observer.Tick(2000);
            Check(f.Results.Count == 1,"loss and reset discard observations");
        }
    }

    public static void Main()
    {
        Hooks();
        Direct();
        Movement();
        Expiry();
        Console.WriteLine($"{checks} managed assertions");
    }
}
