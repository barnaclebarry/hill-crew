#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;
using HillCrew.Net;

namespace NetworkTests;

internal static partial class Program
{
    static readonly Truck A = new(101,1), B = new(102,1);
    static readonly WinchReadback Cable = new(A,7,true,12,.2f,false,false);
    static int count;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL: " + name);
        count++;
    }
    static void Main()
    {
        Decisions();
        ValidateExitAndStance();
        ActivityChecks();
        OutsideTests();
        RiderTests();
        FallTests();
        PoseTests();
        ManualSelection();
        Solo();
        TransportTests();
        BridgeTests();
        LifecycleTests();
        StrokeTests();
        SharedStroke();
        Tour(false);
        Tour(true);
        Console.WriteLine($"PASS {count} offline network assertions");
    }

    static void ValidateExitAndStance()
    {
        var sent = new List<object>();
        var auth = new CrewAuthority(4,(_,m) => sent.Add(m));
        var truck = new TruckView(A,1,new Vec(0,1,0),0);
        auth.Observe(truck);
        auth.Observe(new ExitCheck(A,0,true,new Vec(2,0,0)));
        var foot = new Vec(-2,1,0);
        int calls=0;
        auth.ValidateExit=(player,key,seat,point,emergency) =>
        {
            ++calls;
            return player==1 && key==A && seat==0 && point==foot && emergency;
        };
        uint seq=0;
        bool Exit(Vec point,uint kind) => auth.Submit(1,new Request(4,1,++seq,
            new Intent(ActionKind.Exit,A,Target:new Target(0,TargetKind.None,point),Ref:kind)),10);
        Check(!Exit(foot,0) && calls==1,"a stale positive exit cannot override an obstructed point");
        Check(!Exit(new Vec(7,1,0),1) && !Exit(foot,2) && !Exit(new Vec(float.NaN,0,0),1) &&
              calls==1,"reject unsafe exit payloads before geometry");
        auth.Observe(truck with {SpeedMps=5});
        Check(!Exit(foot,1) && calls==1,"cannot use emergency exit while driving");
        auth.Observe(truck);
        Check(Exit(foot,1) && calls==2 && sent.OfType<CrewState>().Last().Position==foot,
            "commit exactly the rechecked emergency point");
        var crouch=new Pose(1,foot,44,0,false){Crouched=true};
        Check(auth.Walk(1,crouch),"accept an idle lowered stance");
        sent.Clear();
        auth.Join(3);
        Check(sent.OfType<Pose>().Single()==crouch,"late join sees the confirmed stance");
        var bytes=Wire.Encode(new Wire.Packet(4,42,11,crouch));
        Check(Wire.TryDecode(bytes,out var decoded) && (Pose)decoded.Value==crouch,
            "stance survives the transport");
        Check(!Wire.TryDecode(bytes[..^1],out _),"truncated stance is rejected");
        bytes[0]=7;
        Check(!Wire.TryDecode(bytes,out _),"previous protocol cannot silently lose stance");
    }

    static void Decisions()
    {
        var sent = new List<(int? recipient, object payload)>();
        var auth = new CrewAuthority(5,(to,payload) => sent.Add((to,payload)));
        var first = new TruckView(A,1,default,0);
        auth.Observe(first);
        auth.Observe(new TruckView(B,2,new Vec(2,0,0),0));
        Check(!auth.Observe(2,Cable) && auth.Observe(1,Cable),"only the truck owner reports its cable");
        T Last<T>() => sent.Select(p => p.payload).OfType<T>().Last();
        Request Board(uint seq) => new(5,2,seq,new Intent(ActionKind.Board,A,1));
        Check(!auth.Submit(1,Board(1),1),"forged sender rejected");
        Check(!auth.Submit(2,Board(1) with { Epoch=4 },2),"stale epoch rejected");
        Check(auth.Submit(2,Board(1),3) && sent.Last().recipient == null && Last<Decision>().Accepted,
            "direct boarding with no driver action");
        Check(Last<CrewState>() == new CrewState(2,Mode.Riding,B,A,1,default),"seat and home");
        int before = sent.Count;
        Check(!auth.Submit(2,Board(1),7) && sent.Count == before,"duplicate no side effects");
        var exit = new Request(5,2,3,new Intent(ActionKind.Exit,A,1));
        Check(!auth.Submit(2,exit,10),"cannot force blocked exit");
        auth.Observe(new ExitCheck(A,1,true,new Vec(1,0,0)));
        Check(auth.Submit(2,exit with {Sequence=4},20) && Last<CrewState>().Mode == Mode.Walking,"safe exit");
        Request Pull(uint seq,uint token) => new(5,2,seq,new Intent(ActionKind.ReelIn,A,Ref:token,Cable:7));
        Check(!auth.Submit(2,Pull(5,999),60),"a refresh cannot start a pull");
        Check(auth.Submit(2,Pull(6,0),1000),"first press starts a pull");
        var stroke = Last<Control>();
        Check(stroke.Operator == 2 && stroke.Grant != 0 && sent[^3].payload is Control &&
              sent[^2].payload is DriveWinch && sent[^1].payload is Decision { Accepted:true },
              "operator, owner pulse, then decision in order");
        Check(sent.Single(i=>i.payload is DriveWinch).recipient == 1,"driver only");
        auth.Tick(1399);
        Check(Last<DriveWinch>().Direction == Direction.In,"holds until deadline");
        auth.Tick(1400);
        Check(Last<DriveWinch>().Direction == Direction.Neutral && Last<Control>().Grant == 0,"deadman at deadline");
        Check(!auth.Submit(2,Pull(8,stroke.Grant),1401),"stale refresh rejected");
        Check(auth.Submit(1,new Request(5,1,4,new Intent(ActionKind.PayOut,A,Cable:7)),1402),"driver direct payout");
        auth.Observe(1,Cable with { Cable=8 });
        Check(Last<Control>().Grant == 0,"cable change retires stroke");
        auth.Leave(1);
        Check(Last<CrewState>().Current == B,"driver departure returns guest home");
    }

    static void Solo()
    {
        var local = new Bus(1,true);
        using var module = new NetworkModule();
        module.Bind(local);
        local.Emit(new TruckView(A,1,default,0));
        local.Emit(Cable);
        local.Emit(new Intent(ActionKind.PayOut,A,Cable:7));
        var stroke = local.Last<Control>();
        Check(local.Last<DriveWinch>().Direction == Direction.Out,"loopback payout");
        local.Emit(new Intent(ActionKind.Stop,A,Ref:stroke.Grant,Cable:7));
        Check(local.Last<DriveWinch>().Direction == Direction.Neutral && local.Last<Control>().Grant == 0,
            "stop ends local stroke");
        module.Dispose();
        Check(local.Subscriptions == 0,"subscription cleanup");
    }
}

internal sealed class Bus : ICrew, IServiceProvider
{
    private sealed class Sub : IDisposable
    {
        internal Action? Remove;
        public void Dispose(){ Remove?.Invoke(); Remove=null; }
    }
    readonly Dictionary<Type,List<Delegate>> routes = new();
    readonly Queue<Action> pending = new();
    readonly List<object> history = new();
    bool dispatching;
    public Frame Current {get;private set;}
    public Bus(int me,bool host) { Current=new Frame(5,me,host,0,0); }
    public INetworkTransport? Network;
    public object? GetService(Type type) => type == typeof(INetworkTransport) ? Network : null;
    public void At(long now) => Emit(Current with {NowMs=now});
    public int Subscriptions => routes.Values.Sum(x => x.Count);
    public T Last<T>() => history.OfType<T>().Last();
    public T[] All<T>() => history.OfType<T>().ToArray();
    public IDisposable On<T>(Action<T> callback)
    {
        if (!routes.TryGetValue(typeof(T),out var handlers)) routes[typeof(T)] = handlers = new();
        handlers.Add(callback);
        return new Sub {Remove=() => handlers.Remove(callback)};
    }
    public void Emit<T>(T value)
    {
        pending.Enqueue(() =>
        {
            if (value is Frame f) Current=f;
            history.Add(value!);
            if (routes.TryGetValue(typeof(T),out var handlers))
                foreach (var d in handlers.ToArray()) ((Action<T>)d)(value);
        });
        if (dispatching) return;
        dispatching=true;
        try { while(pending.TryDequeue(out var next)) next(); }
        finally {dispatching=false;}
    }
    public object FindTruck(Truck truck) => null!;
    public void Report(string component,string message)
    {
        history.Add((component,message));
        Console.WriteLine(component+" "+message);
    }
}
