using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests.Winch;

internal static partial class Program
{
    private sealed class Pipe : INetworkTransport
    {
        private readonly int id;
        private readonly Dictionary<int, Pipe> endpoints;
        public readonly Queue<(int,byte[],bool)> Incoming = new();
        public Pipe(int me, Dictionary<int, Pipe> peers) { id = me; endpoints = peers; peers.Add(me,this); }
        public int HostId => 1;
        public IReadOnlyCollection<int> Peers => endpoints.Keys;
        public void Send(int peer, byte[] packet, bool pose) => endpoints[peer].Incoming.Enqueue((id,packet,pose));
        public bool TryReceive(out int peer, out byte[] packet, out bool pose)
        {
            bool result = Incoming.TryDequeue(out var envelope);
            (peer,packet,pose) = envelope;
            return result;
        }
    }

    private static void NetworkReplay(int driver)
    {
        int op = 3-driver;
        var peers = new Dictionary<int, Pipe>();
        var port = new Port();
        var prompts = new List<Pending>();
        var controls = new List<Control>();
        var observed = new List<WinchReadback>();
        long Time(int me, long offset) => me == 1 ? offset : offset+70000;

        CrewHost Create(int me)
        {
            var host = new CrewHost(new Frame(1,me,me == 1,Time(me,0),.01f));
            var bus = host.Bus;
            bus.Register<INetworkTransport>(new Pipe(me,peers));
            if (me == driver) bus.Register<IWinchPort>(port);
            host.Start(new IModule[] { new NetworkModule(), new WinchModule() });
            bus.On<Pending>(prompts.Add);
            if (me == op)
            {
                bus.On<Control>(controls.Add);
                bus.On<WinchReadback>(value => { if (value.Truck == T1) observed.Add(value); });
            }
            bus.Emit(new TruckView(T1,driver,default,0));
            bus.Emit(new TruckView(T2,op,new Vec(2,0,0),0));
            return host;
        }
        using var host = Create(1);
        using var guest = Create(2);
        var d = driver == 1 ? host : guest;
        var o = driver == 1 ? guest : host;
        var winch = d.Module<WinchModule>();
        void Step(long time)
        {
            for (int i = 0; i < 3; i++)
            {
                host.Bus.Advance(host.Bus.Current with { NowMs = Time(1,time) });
                guest.Bus.Advance(guest.Bus.Current with { NowMs = Time(2,time) });
            }
        }
        WinchButtons Tick(long offset) => winch.MergeInput(T1,port.State.Cable,default,Time(driver,offset));
        void Input(ActionKind action, bool down = true) => o.Bus.Emit(new Input(action,down));
        void Approve(ActionKind kind, long t)
        {
            Step(t);
            Check(prompts.Count == 1 && prompts[0].Request.Intent.Kind == kind, $"one driver prompt for {kind}");
            d.Bus.Emit(new Intent(ActionKind.Approve,T1,Ref:prompts[0].Id));
            prompts.Clear();
            Step(t+1);
        }
        void Delegate(long t)
        {
            Input(ActionKind.RequestControl);
            Input(ActionKind.RequestControl,false);
            Approve(ActionKind.RequestControl,t);
            Check(controls.Last().Grant != 0 && controls.Last().Operator == op, "approved remote cable control");
        }

        Step(0);
        Check(observed.LastOrDefault() == line, "paired attached readback");
        o.Bus.Emit(new Intent(ActionKind.Board,T1,Seat:1));
        Approve(ActionKind.Board,1);
        Delegate(10);
        Step(1000);
        Input(ActionKind.ReelIn);
        Step(1000);
        Check(Tick(1000) == pull, "approved remote pull");
        Input(ActionKind.ReelIn,false);
        Check(peers[driver].Incoming.Count != 0, "stop queued to driver");
        peers[driver].Incoming.Clear(); // Simulate a lost stop, then a driver tick with no network dispatch.
        Check(Tick(1399) == pull && Tick(1400) == default && port.Releases == 0, "local deadline independent of both buses");
        Step(1400);
        Check(controls.Last().Grant == 0, "expiry invalidates remote permission");
        Delegate(1410);
        Input(ActionKind.PayOut);
        Step(1412);
        Check(Tick(1412) == pay, "new grant and fresh press can extend");
        for (int time = 1537; time <= 2037; time += 125)
        {
            Step(time);
            Check(Tick(time) == pay, "held refresh sustains motor");
        }
        Input(ActionKind.PayOut,false);
        Step(2040);
        Check(Tick(2040) == default && port.Releases == 0, "explicit stop retains cable");
        port.State = line with { LengthM = 14, Stalled = true, NormalizedTension = .99f };
        Step(2165);
        Check(observed.Last() == port.State, "operator sees stalled cable");
        Input(ActionKind.Detach);
        Input(ActionKind.Detach);
        Step(2170);
        Check(port.Releases == 1 && Tick(2170) == default && observed.Last().Attached, "approved release under load issued once");
        port.State = free;
        Step(2171);
        Check(observed.Last() == free, "peer sees native release");
        Console.WriteLine($"PASS paired winch replay, driver P{driver}, operator P{op}, local expiry {Time(driver,1400)} ms");
    }
}
