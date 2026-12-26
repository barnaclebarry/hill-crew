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

    private static void NetworkReplay(int driver, bool lateTruck = false)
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
            if (me == driver || !lateTruck) bus.Emit(new TruckView(T1,driver,default,0));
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

        Step(0);
        if (lateTruck)
        {
            // The first handshake can complete before the next remote car scan.
            // A guest may see the owner's snapshot before having a rig. A host
            // cannot accept a guest's report before it knows the input owner.
            var helper = o.Module<WinchModule>();
            var pulses = new List<DriveWinch>();
            d.Bus.On<DriveWinch>(pulses.Add);
            host.Bus.Emit(new ExitCheck(T2,0,true,new Vec(2,0,0)));
            o.Bus.Emit(new Intent(ActionKind.Exit,T2,Seat:0));
            Step(1);
            Check(observed.Count == (driver == 1 ? 1 : 0) && helper.SelectedTruck == default,
                "no active remote rig before truck discovery");
            o.Bus.Emit(new TruckView(T1,driver,default,0));
            Step(500);
            int initial = observed.Count;
            Step(999);
            Check(helper.SelectedTruck == default && observed.Count == initial,
                "a newly discovered truck needs a fresh reading from its owner");
            Step(1000);
            Check(helper.SelectedTruck == T1 && observed.Count == initial + 1 && observed.Last() == line,
                $"P{driver} stationary cable reaches a walker after late truck discovery");
            Step(1999);
            Check(observed.Count == initial + 1, "unchanged cable refresh is rate limited");
            Step(2000);
            Check(observed.Count == initial + 2 && controls.Count == 0 && pulses.Count == 0 &&
                port.Clips == 0 && port.Releases == 0 && Tick(2000) == default,
                "periodic state never repeats an attachment, release, grant or motor input");
            Input(ActionKind.ReelIn);
            Step(2001);
            Check(Tick(2001) == pull && controls.Single().Operator == op, "only a fresh press moves the recovered rig");
            Input(ActionKind.ReelIn,false);
            Step(2002);
            port.State = line with { LengthM = 9 };
            Step(2124);
            Check(observed.Count == initial + 2, "changed length retains the 125 ms throttle");
            Step(2125);
            Check(observed.Count == initial + 3 && observed.Last() == port.State,
                "moving cable updates do not wait for the stationary refresh");
            port.State = free;
            Step(2126);
            Check(observed.Count == initial + 4 && observed.Last() == free && helper.SelectedTruck == default,
                "detach clears selection immediately");
            Step(4126);
            Check(observed.Count == initial + 4, "the detached cable stays quiet");
            Console.WriteLine($"PASS stationary cable after late truck discovery, driver P{driver}, walker P{op}");
            return;
        }
        Check(observed.LastOrDefault() == line, "paired attached readback");
        o.Bus.Emit(new Intent(ActionKind.Board,T1,Seat:1));
        Step(1);
        Step(1000);
        Input(ActionKind.ReelIn);
        Step(1000);
        var first = controls.Last();
        Check(first.Grant != 0 && first.Operator == op && Tick(1000) == pull && prompts.Count == 0,
            "first remote direction operates the cable without a prompt");
        Input(ActionKind.ReelIn,false);
        Check(peers[driver].Incoming.Count != 0, "stop queued to driver");
        peers[driver].Incoming.Clear(); // Simulate a lost stop, then a driver tick with no network dispatch.
        Check(Tick(1399) == pull && Tick(1400) == default && port.Releases == 0, "local deadline independent of both buses");
        Step(1400);
        Check(controls.Last().Grant == 0, "expiry invalidates the stroke");
        Step(1410);
        Input(ActionKind.PayOut);
        Step(1412);
        Check(controls.Last().Grant != first.Grant && Tick(1412) == pay, "fresh press can extend");
        for (int time = 1537; time <= 2037; time += 125)
        {
            Step(time);
            Check(Tick(time) == pay, "held refresh sustains motor");
        }
        Input(ActionKind.PayOut,false);
        Step(2040);
        Check(Tick(2040) == default && controls.Last().Grant == 0 && port.Releases == 0,
            "key release retires the stroke and retains the cable");
        d.Bus.Emit(new Input(ActionKind.ReelIn,true));
        Step(2050);
        Check(Tick(2050) == pull && controls.Last().Operator == driver, "driver can take the next stroke");
        d.Bus.Emit(new Input(ActionKind.ReelIn,false));
        Step(2060);
        Check(Tick(2060) == default && controls.Last().Grant == 0, "driver release stops promptly");
        d.Bus.Emit(new Input(ActionKind.PayOut,true));
        Step(2070);
        Check(Tick(2070) == pay, "second driver operation pays out");
        Input(ActionKind.Stop);
        Input(ActionKind.Stop,false);
        Step(2080);
        Check(Tick(2080) == default && controls.Last().Grant == 0 && port.Releases == 0,
            "passenger can stop the observed driver operation without detaching");
        Input(ActionKind.ReelIn);
        Step(2090);
        d.Bus.Emit(new Input(ActionKind.PayOut,false));
        Step(2100);
        Check(Tick(2100) == pull && controls.Last().Operator == op,
            "old driver key-up leaves the passenger's new operation alone");
        Input(ActionKind.ReelIn,false);
        Step(2110);
        port.State = line with { LengthM = 14, Stalled = true, NormalizedTension = .99f };
        Step(2165);
        Check(observed.Last() == port.State, "operator sees stalled cable");
        Input(ActionKind.Detach);
        Input(ActionKind.Detach);
        Step(2170);
        Check(port.Releases == 1 && Tick(2170) == default && observed.Last().Attached && prompts.Count == 0,
            "direct detach under load issued once");
        port.State = free;
        Step(2171);
        Check(observed.Last() == free, "peer sees native release");
        Console.WriteLine($"PASS paired winch replay, driver P{driver}, operator P{op}, local expiry {Time(driver,1400)} ms");
    }
}
