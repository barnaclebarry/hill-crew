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
        Solo();
        TransportTests();
        BridgeTests();
        LifecycleTests();
        GrantTests();
        Tour();
        Tour();
        Console.WriteLine($"PASS {count} offline network assertions");
    }

    static void Decisions()
    {
        var sent = new List<(int? recipient, object payload)>();
        var auth = new CrewAuthority(5,(to,payload) => sent.Add((to,payload)));
        var first = new TruckView(A,1,default,0);
        auth.Observe(first);
        auth.Observe(new TruckView(B,2,new Vec(2,0,0),0));
        auth.Observe(Cable);
        T Last<T>() => sent.Select(p => p.payload).OfType<T>().Last();
        Request Board(uint seq) => new(5,2,seq,new Intent(ActionKind.Board,A,1));
        Request Answer(uint seq,ActionKind kind) => new(5,1,seq,new Intent(kind,A,Ref:Last<Pending>().Id));
        Check(!auth.Submit(1,Board(1),1),"forged sender rejected");
        Check(!auth.Submit(2,Board(1) with { Epoch=4 },2),"stale epoch rejected");
        Check(auth.Submit(2,Board(1),3) && sent.Last().recipient == 1,"driver approval only");
        Check(auth.Submit(1,Answer(1,ActionKind.Deny),4) && !Last<Decision>().Accepted,"denied");
        Check(auth.Submit(2,Board(2),5),"second board");
        Check(auth.Submit(1,Answer(2,ActionKind.Approve),6),"approved");
        Check(Last<CrewState>() == new CrewState(2,Mode.Riding,B,A,1,default),"seat and home");
        int before = sent.Count;
        Check(!auth.Submit(2,Board(2),7) && sent.Count == before,"duplicate no side effects");
        var exit = new Request(5,2,3,new Intent(ActionKind.Exit,A,1));
        Check(!auth.Submit(2,exit,10),"cannot force blocked exit");
        auth.Observe(new ExitCheck(A,1,true,new Vec(1,0,0)));
        Check(auth.Submit(2,exit with {Sequence=4},20) && Last<CrewState>().Mode == Mode.Walking,"safe exit");
        Check(auth.Submit(2,new Request(5,2,5,new Intent(ActionKind.RequestControl,A,Cable:7)),50),"operator asks");
        Request Pull(uint seq,uint grant) => new(5,2,seq,new Intent(ActionKind.ReelIn,A,Ref:grant,Cable:7));
        Check(!auth.Submit(2,Pull(6,0),60),"unauthorized pull");
        Check(auth.Submit(1,Answer(3,ActionKind.Approve),80),"operator approved");
        var permit = Last<Control>();
        Check(permit.Operator == 2 && permit.Grant != 0,"grant to guest");
        Check(auth.Submit(2,Pull(7,permit.Grant),1000),"pull permitted");
        Check(sent.Single(i=>i.payload is DriveWinch).recipient == 1,"driver only");
        auth.Tick(1399);
        Check(Last<DriveWinch>().Direction == Direction.In,"holds until deadline");
        auth.Tick(1400);
        Check(Last<DriveWinch>().Direction == Direction.Neutral && Last<Control>().Grant == 0,"deadman at deadline");
        Check(!auth.Submit(2,Pull(8,permit.Grant),1401),"stale refresh rejected");
        Check(auth.Submit(1,new Request(5,1,4,new Intent(ActionKind.RequestControl,A,Cable:7)),1402),"driver override");
        auth.Observe(Cable with { Cable=8 });
        Check(Last<Control>().Grant == 0,"cable change revokes");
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
        local.Emit(new Intent(ActionKind.RequestControl,A,Cable:7));
        var grant = local.Last<Control>();
        local.Emit(new Intent(ActionKind.PayOut,A,Ref:grant.Grant,Cable:7));
        Check(local.Last<DriveWinch>().Direction == Direction.Out,"loopback payout");
        local.Emit(new Intent(ActionKind.Stop,A,Ref:grant.Grant,Cable:7));
        Check(local.Last<DriveWinch>().Direction == Direction.Neutral,"stop holds");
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
    public void Report(string component,string message) => Console.WriteLine(component+" "+message);
}
