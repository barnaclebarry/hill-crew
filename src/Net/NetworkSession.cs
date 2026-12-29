#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Net;

public sealed partial class NetworkModule
{
    private const int KeepAliveMs = 1000, SilentLinkMs = 5000;
    // Separate counters keep a delayed pose from suppressing a subsequent stop.
    private sealed class Link
    {
        internal long Session, NextChallenge, Proof, LastCommand, NextKeepAlive;
        internal uint Out, In, PoseIn;
        // One host link carries several walkers. Only the latest on-foot
        // assignment for this player can invalidate a queued stride.
        private readonly Dictionary<int,uint> walkingSince = new();
        internal bool Ready, VersionReported;

        internal bool CurrentWalk(Wire.Packet packet)
        {
            switch (packet.Value)
            {
                case CrewState { Mode:Mode.Walking } walk: walkingSince[walk.Player]=packet.Sequence; break;
                case CrewState seated: walkingSince.Remove(seated.Player); break;
                case MemberLeft left: walkingSince.Remove(left.Player); break;
                case Pose p: return walkingSince.TryGetValue(p.Player,out uint start) && packet.Sequence>start;
            }
            return true;
        }
    }

    private int hostId;
    private readonly Dictionary<int,Link> links = new();
    private readonly Dictionary<Truck,Control> strokes = new();
    private readonly Dictionary<Truck,DriveWinch> running = new();
    private long nextAudit;

    private bool Paired(int peer) => links.TryGetValue(peer,out var link) && link.Ready;
    public bool HasHost => started && (host || Paired(hostId));
    private static long Nonce() => Random.Shared.NextInt64(1,long.MaxValue);

    private void Send(int to,object payload)
    {
        if (!links.TryGetValue(to,out var link) || (!link.Ready && payload is not Wire.Hello)) return;
        var packet = new Wire.Packet(epoch,link.Session,checked(++link.Out),payload);
        if (transport is HillNetTransport bridge) bridge.SendPacket(to,packet,crew.Current.NowMs);
        else transport!.Send(to,Wire.Encode(packet),payload is Pose);
        if (payload is not Pose) link.NextKeepAlive = crew.Current.NowMs + KeepAliveMs;
    }

    private void Broadcast(object value, int? except = null)
    {
        foreach (int peer in links.Keys)
            if (peer != except) Send(peer,value);
    }

    private void Pump(INetworkTransport network,long now)
    {
        var peers = network.Peers;
        var bridge = network as HillNetTransport;
        bool validRole = host == (hostId == me);
        foreach (int peer in links.Keys.ToArray())
            if (!validRole || !peers.Contains(peer) ||
                links[peer].Ready && now - links[peer].LastCommand >= SilentLinkMs)
            {
                links.Remove(peer);
                bridge?.ForgetPeer(peer);
                authority?.Leave(peer);
                if (!host) StopAll();
            }
        if (!validRole) return;
        foreach (int peer in peers)
        {
            if (peer == me || (!host && peer != hostId)) continue;
            if (!links.TryGetValue(peer,out var link))
                links[peer] = link = host ? new Link() : new Link {Proof=Nonce(), NextChallenge=now+1000};
            if (link.Ready)
            {
                // A player may remain in the game's roster long after their mod stops
                // responding. Walking poses do not prove the command channel works.
                if (now >= link.NextKeepAlive) Send(peer,new Wire.Hello(Wire.Phase.KeepAlive));
                continue;
            }
            if (now < link.NextChallenge) continue;
            // An opaque connection generation, not authentication. Sender comes from the runner.
            if (link.Session == 0) link.Session = Nonce();
            link.NextChallenge = now + 1000;
            Send(peer,host ? new Wire.Hello(Wire.Phase.Challenge) : new Wire.Hello(Wire.Phase.Probe,link.Proof));
        }

        for (int n = 0; n < 128 && network.TryReceive(out int from,out var bytes,out bool pose); n++)
        {
            if (!links.TryGetValue(from,out var link)) continue;
            if (bytes is { Length: >=18 and <= Wire.MaxBytes } && bytes[0] != Wire.Version)
            {
                if (!link.VersionReported)
                    crew.Report("Network","Different Hill Crew versions. Use the same build on both PCs.");
                link.VersionReported = true;
                continue;
            }
            if (!Wire.TryDecode(bytes,out var packet) ||
                packet.Epoch != epoch || pose != (packet.Value is Pose)) continue;
            if (host && packet.Value is Wire.Hello {Phase:Wire.Phase.Probe} probe)
            {
                // A client can reset while its Fusion PlayerRef remains in the roster.
                if (link.Ready && probe.Token != link.Proof)
                {
                    bridge?.ForgetPeer(from);
                    links[from] = new Link();
                    authority!.Leave(from);
                }
                continue;
            }
            if (!host && packet.Value is Wire.Hello {Phase:Wire.Phase.Challenge} && packet.Session != link.Session)
            {
                if (link.Ready)
                {
                    StopAll();
                    bridge?.ForgetPeer(from);
                    links[from] = link = new Link {Proof=Nonce(),NextChallenge=now+1000};
                }
                link.Session = packet.Session;
                link.In = 0;
            }
            if (packet.Session != link.Session) continue;
            if (!host && packet.Value is Wire.Hello {Phase:Wire.Phase.Ready} ready && ready.Token != link.Proof)
                continue;
            if (!link.Ready && packet.Value is not Wire.Hello) continue;
            ref uint last = ref (pose ? ref link.PoseIn : ref link.In);
            if (packet.Sequence <= last) continue;
            last = packet.Sequence;
            if (!pose) link.LastCommand = now;
            if (!link.Ready)
            {
                Handshake(from,link,packet.Value);
                continue;
            }
            if (packet.Value is Wire.Audit audit) Reconcile(from,audit);
            else if (host && packet.Value is Request request)
            {
                // This direction has only one walker per link. A rejected
                // request must not discard that walker's pending motion.
                if (authority!.Submit(from,request,now) &&
                    request.Intent.Kind is ActionKind.Board or ActionKind.Exit or ActionKind.ReturnHome)
                    link.PoseIn=Math.Max(link.PoseIn,packet.Sequence);
            }
            else if (host) FromPeer(from,packet.Value,now);
            // The bridge drains reliable commands before poses. A board and
            // another exit can both have arrived during one observer hitch.
            else if (packet.Value is not Request && link.CurrentWalk(packet)) Deliver(packet.Value);
        }
        bridge?.FlushDue(now);
    }

    // A lost revoke may leave either side displaying an old operator after the driver has
    // already stopped. Check only active records, never replay a motor pulse.
    private void AuditStrokes(long now)
    {
        if (strokes.Count == 0 || now < nextAudit) return;
        nextAudit = now + 250;
        foreach (var c in strokes.Values)
        {
            var audit = new Wire.Audit(c);
            if (!host) Send(hostId,audit);
            else
            {
                if (c.Operator != me) Send(c.Operator,audit);
                if (views.TryGetValue(c.Truck,out var truck) && truck.Driver != me && truck.Driver != c.Operator)
                    Send(truck.Driver,audit);
            }
        }
    }

    private void Reconcile(int from, Wire.Audit audit)
    {
        var c = audit.Expected;
        if (c.Grant == 0 || c.Cable == 0 || c.Truck.Generation == 0 || c.Operator <= 0) return;
        bool same = strokes.TryGetValue(c.Truck,out var actual) && actual == c;
        if (host)
        {
            // An audit only reconciles the sender's view. It cannot stop someone else's stroke.
            if (!audit.Retired && !same) Send(from,audit with { Retired = true });
            return;
        }
        if (from != hostId) return;
        if (audit.Retired)
        {
            if (same) Deliver(new Control(c.Truck,c.Cable,0,0));
            return;
        }
        if (!same && (c.Operator == me || views.TryGetValue(c.Truck,out var view) && view.Driver == me))
            LocalIntent(new Intent(ActionKind.Revoke,c.Truck,Ref:c.Grant,Cable:c.Cable));
    }

    private void Handshake(int peer, Link link, object value)
    {
        if (!host && value is Wire.Hello {Phase:Wire.Phase.Challenge})
            Send(peer,new Wire.Hello(Wire.Phase.Reply,link.Proof));
        if (host && value is Wire.Hello {Phase:Wire.Phase.Reply,Token:>0} reply)
        {
            link.Proof = reply.Token;
            link.Ready = true;
            Send(peer,new Wire.Hello(Wire.Phase.Ready,link.Proof));
            authority!.Join(peer);
            foreach (var view in views.Values)
                if (view.Driver == peer) authority.Observe(view);
        }
        if (!host && value is Wire.Hello {Phase:Wire.Phase.Ready})
        {
            link.Ready = true;
            foreach (var reading in latest.Values) Send(peer,reading);
        }
    }

    private void FromPeer(int sender, object value,long now)
    {
        // Peers submit their own inputs and the cable state of their own truck.
        switch (value)
        {
            case Pose p: authority!.Walk(sender,p); break;
            case FallStart or FallSample or FallRecovery: authority!.Fall(sender,value); break;
            case Wear or WheelSpray:
            case LampAim or Footstep or Shove or ToolUse or IgnitionRequest or RadioChoice or TrailSignal or BrakeHold:
                authority!.Activity(sender,value,now);
                break;
            case WinchReadback w when views.TryGetValue(w.Truck,out var v) &&
                    v.Driver == sender && authority!.Observe(sender,w):
                Deliver(w);
                Broadcast(w,sender);
                break;
        }
    }

    private void Motor(DriveWinch value)
    {
        if (!strokes.TryGetValue(value.Truck,out var c) || c.Cable != value.Cable || c.Grant != value.Grant ||
            !views.TryGetValue(value.Truck,out var truck) || truck.Driver != me) return;
        long now = crew.Current.NowMs;
        value = value with { ExpiresLocalMs = now + CrewAuthority.DeadmanMs };
        if (value.Direction == Direction.Neutral) running.Remove(value.Truck);
        else running[value.Truck] = value;
        crew.Emit(value);
    }

    private void ExpireMotors(long now)
    {
        foreach (var motor in running.Values.ToArray())
            if (now >= motor.ExpiresLocalMs)
            {
                LocalStop(motor);
                LocalIntent(new Intent(ActionKind.Revoke,motor.Truck,Ref:motor.Grant,Cable:motor.Cable));
            }
    }

    private void LocalStop(DriveWinch motor)
    {
        running.Remove(motor.Truck);
        strokes.Remove(motor.Truck);
        crew.Emit(motor with { Direction = Direction.Neutral, ExpiresLocalMs = crew.Current.NowMs });
        crew.Emit(new Control(motor.Truck,motor.Cable,0,0));
    }

    private void StopAll()
    {
        foreach (var motor in running.Values.ToArray()) LocalStop(motor);
        foreach (var c in strokes.Values) crew.Emit(new Control(c.Truck,c.Cable,0,0));
        strokes.Clear();
    }
}
