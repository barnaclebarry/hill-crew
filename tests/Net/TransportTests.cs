#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;
using HillCrew.Net;

namespace NetworkTests;

internal sealed class Link : INetworkTransport
{
    internal readonly record struct Datagram(int From, byte[] Bytes, bool Pose);
    internal readonly Queue<Datagram> Inbox = new();
    internal Dictionary<int,Link> Network;
    private readonly int id;

    internal Link(int id, Dictionary<int,Link> network)
    {
        this.id = id;
        Network = network;
        Network[id] = this;
    }

    public int HostId { get; set; } = 1;
    public IReadOnlyCollection<int> Peers => Network.Keys;
    public void Send(int peer, byte[] packet, bool pose)
        => Network[peer].Inbox.Enqueue(new Datagram(id,packet,pose));
    public bool TryReceive(out int peer, out byte[] packet, out bool pose)
    {
        bool found = Inbox.TryDequeue(out var datagram);
        (peer,packet,pose) = datagram;
        return found;
    }
}

internal sealed class Session : IDisposable
{
    internal Dictionary<int,Link> Network = new();
    internal Bus Host, Guest;
    internal Link H => Network[1];
    internal Link G => Network[2];
    internal List<NetworkModule> Modules = new();
    internal Session(bool connect=true)
    {
        Host = Client(1);
        Guest = Client(2);
        if (connect) Step(0);
    }
    internal Bus Client(int id)
    {
        var local = new Bus(id,id==1) { Network = new Link(id,Network) };
        var mod = new NetworkModule();
        mod.Bind(local);
        Modules.Add(mod);
        local.Emit(new TruckView(new Truck(101,1),1,default,0));
        local.Emit(new TruckView(new Truck(102,1),2,new Vec(2,0,0),0));
        return local;
    }
    // Deliberately different local clocks.
    internal void Step(long now)
    {
        Host.At(now); Guest.At(now+70000);
        Host.At(now); Guest.At(now+70000);
    }
    public void Dispose()
    {
        foreach(var module in Modules) module.Dispose();
    }
}

internal static partial class Program
{
    static void TransportTests()
    {
        using (var s = new Session(false))
        {
            s.Host.At(0);
            s.G.Inbox.Peek().Bytes[0]++;
            s.Guest.At(0);
            s.Guest.Emit(new Intent(ActionKind.Board,A,1));
            Check(!s.Guest.Last<Decision>().Accepted && !s.H.Inbox.Any(),"version mismatch skips shared play");
        }
        using (var s = new Session())
        {
            Check(s.Host.All<CrewState>().SequenceEqual(s.Guest.All<CrewState>()),"guest gets authoritative snapshot");
            var board = new Intent(ActionKind.Board,A,1);
            s.Guest.Emit(board);
            var datagram = s.H.Inbox.Peek();
            s.H.Inbox.Enqueue(datagram);
            s.Step(1);
            Check(s.Host.All<Pending>().Length == 1 && !s.Guest.All<Pending>().Any(),"one pending despite replay");
            s.Host.Emit(new Intent(ActionKind.Deny,A,Ref:s.Host.Last<Pending>().Id));
            s.Step(2);
            Check(!s.Guest.Last<Decision>().Accepted,"guest sees denial");
            s.Guest.Emit(board);
            s.Step(3);
            s.Host.Emit(new Intent(ActionKind.Approve,A,Ref:s.Host.Last<Pending>().Id));
            s.Step(4);
            Check(s.Host.Last<CrewState>() == s.Guest.Last<CrewState>() && s.Guest.Last<CrewState>().Mode == Mode.Riding,
                "guest sees approval");
            s.Host.Emit(Cable);
            s.Step(5);
            Check(s.Guest.Last<WinchReadback>() == Cable,"driver readback relayed");
            s.Guest.Emit(new Intent(ActionKind.RequestControl,A,Cable:7));
            s.Step(6);
            s.Host.Emit(new Intent(ActionKind.Approve,A,Ref:s.Host.Last<Pending>().Id));
            s.Step(7);
            var grant = s.Guest.Last<Control>();
            var pull = new Intent(ActionKind.ReelIn,A,Ref:grant.Grant,Cable:7);
            s.Guest.Emit(pull);
            s.Step(1000);
            Check(s.Host.Last<DriveWinch>().ExpiresLocalMs == 1400 && !s.Guest.All<DriveWinch>().Any(),
                "host motor local clock, only owner receives pulse");
            s.Guest.Emit(pull);
            s.Step(1400);
            Check(s.Host.Last<DriveWinch>().Direction == Direction.Neutral && s.Guest.Last<Control>().Grant == 0,
                "expiry before stale queued refresh");
        }
        using (var s = new Session())
        {
            var cable = Cable with { Truck=B };
            s.Guest.Emit(cable);
            s.Step(1);
            Check(s.Host.Last<WinchReadback>() == cable,"guest driver readback relayed to host");
            s.Host.Emit(new Intent(ActionKind.Board,B,1));
            s.Step(2);
            s.Guest.Emit(new Intent(ActionKind.Approve,B,Ref:s.Guest.Last<Pending>().Id));
            s.Step(3);
            Check(s.Host.Last<CrewState>().Mode == Mode.Riding,"guest driver accepts host rider");
            s.Host.Emit(new Intent(ActionKind.RequestControl,B,Cable:7));
            s.Step(4);
            s.Guest.Emit(new Intent(ActionKind.Approve,B,Ref:s.Guest.Last<Pending>().Id));
            s.Step(5);
            var pull = new Intent(ActionKind.PayOut,B,Ref:s.Host.Last<Control>().Grant,Cable:7);
            s.Host.At(1000);
            s.Host.Emit(pull);
            s.Step(1000);
            Check(s.Guest.Last<DriveWinch>().ExpiresLocalMs == 71400 && !s.Host.All<DriveWinch>().Any(),
                "guest motor uses local clock");
            s.Host.At(1100);
            s.Host.Emit(pull);
            // Driver stalls while a valid refresh waits in the inbox.
            s.Guest.At(71400);
            Check(s.Guest.Last<DriveWinch>().Direction == Direction.Neutral &&
                s.Guest.Last<Control>().Grant == 0,"delayed refresh cannot rearm expired local motor");
            s.Host.At(1200);
            Check(s.Host.Last<Control>().Grant == 0,"driver expiry clears authority grant");
        }
        Console.WriteLine("Two-peer transport: deny, approve, duplicate, expiry and reversed driver PASS");
    }
}
