#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static Intent Pulling(Session s)
    {
        s.Host.Emit(Cable);
        s.Guest.Emit(new Intent(ActionKind.Board,A,1));
        s.Step(1);
        s.Host.Emit(new Intent(ActionKind.Approve,A,Ref:s.Host.Last<Pending>().Id));
        s.Step(2);
        s.Guest.Emit(new Intent(ActionKind.RequestControl,A,Cable:7));
        s.Step(3);
        s.Host.Emit(new Intent(ActionKind.Approve,A,Ref:s.Host.Last<Pending>().Id));
        s.Step(4);
        var pull = new Intent(ActionKind.ReelIn,A,Ref:s.Guest.Last<Control>().Grant,Cable:7);
        s.Guest.Emit(pull);
        s.Step(5);
        return pull;
    }

    static void LifecycleTests()
    {
        using (var s = new Session())
        {
            var pull = Pulling(s);
            s.Guest.Emit(pull);
            var stale = s.H.Inbox.Dequeue();
            s.Network.Remove(2);
            s.Host.At(10);
            Check(s.Host.Last<DriveWinch>().Direction == Direction.Neutral &&
                s.Host.Last<Control>().Grant == 0,"disconnect revokes operator on next frame");
            var returning = s.Client(2);
            s.Host.At(11);
            returning.At(11);
            s.Host.At(12);
            returning.At(12);
            Check(returning.Last<CrewState>().Mode == Mode.Driving && !returning.All<Control>().Any(),
                "rejoin starts at home without grant");
            int before = s.Host.All<Decision>().Length;
            s.H.Inbox.Enqueue(stale);
            s.Host.At(13);
            Check(s.Host.All<Decision>().Length == before &&
                s.Host.Last<DriveWinch>().Direction == Direction.Neutral,"old link rejected");
            returning.Emit(new Intent(ActionKind.Board,A,1));
            s.Host.At(14);
            Check(s.Host.All<Pending>().Length == 3,"new connection can request vacated seat");
        }
        using (var s = new Session())
        {
            var pull = Pulling(s);
            s.Host.Emit(new Intent(ActionKind.Revoke,A,Cable:7));
            Check(s.Host.Last<DriveWinch>().Direction == Direction.Neutral,"immediate override");
            s.Guest.Emit(pull);
            s.Step(6);
            Check(s.Guest.Last<Control>().Grant == 0 && !s.Guest.Last<Decision>().Accepted,"late pull after override");
            s.Host.Emit(new TruckView(new Truck(101,2),1,default,0));
            s.Step(7);
            Check(s.Guest.All<CrewState>().Last(x=>x.Player==2).Mode == Mode.Driving,"replacement returns passenger home");
            s.Guest.Emit(new Intent(ActionKind.Board,A,1));
            s.Step(8);
            Check(!s.Guest.Last<Decision>().Accepted,"old truck generation rejected");
        }
        using (var s = new Session())
        {
            Pulling(s);
            // A reset can preserve epoch 1 and the Fusion roster on a fresh local plugin.
            s.Guest.Emit(new Reset(5,"local reload"));
            s.Guest.At(70010);
            s.Guest.Emit(new TruckView(A,1,default,0));
            s.Guest.Emit(new TruckView(B,2,new Vec(2,0,0),0));
            s.Step(1010);
            s.Step(1011);
            s.Step(1012);
            Check(s.Guest.Last<CrewState>().Mode == Mode.Driving && s.Guest.Last<Control>().Grant == 0,
                "guest-only reload negotiates new session and revokes old assignment");
            s.Guest.Emit(new Intent(ActionKind.Board,A,1));
            s.Step(1013);
            Check(s.Host.All<Pending>().Length == 3,"guest-only reload can board");
        }
        using (var s = new Session())
        {
            var pull = Pulling(s);
            s.Guest.Emit(pull);
            var prior = s.H.Inbox.Dequeue();
            s.H.HostId = s.G.HostId = 2;
            s.Host.Emit(new Reset(6,"host migration"));
            s.Guest.Emit(new Reset(6,"host migration"));
            s.Host.Emit(new Frame(6,1,false,6,0));
            s.Guest.Emit(new Frame(6,2,true,70006,0));
            Check(s.Host.Last<DriveWinch>().Direction == Direction.Neutral,"host migration stops former owner");
            foreach (var local in new[] {s.Host,s.Guest})
            {
                local.Emit(new TruckView(A,1,default,0));
                local.Emit(new TruckView(B,2,new Vec(2,0,0),0));
            }
            s.Step(7);
            s.G.Inbox.Enqueue(prior);
            s.Step(8);
            Check(s.Host.All<CrewState>().Last(x=>x.Player==2).Mode == Mode.Driving &&
                s.Guest.Last<Control>().Grant == 0,"migration drops assignments and stale epoch");
            s.Host.Emit(new Intent(ActionKind.Board,B,1));
            s.Step(9);
            Check(s.Guest.Last<Pending>().Request.Epoch == 6,"new host accepts fresh traffic");
        }
        using (var s = new Session())
        {
            s.Guest.Emit(new Intent(ActionKind.Board,A,1));
            s.Step(1);
            // Keep the link healthy while the driver leaves the prompt unanswered.
            for (int ms=1000;ms<=10000;ms+=1000) s.Step(ms);
            s.Step(10001);
            Check(!s.Guest.Last<Decision>().Accepted,"unanswered request times out");
            s.Host.Emit(new Intent(ActionKind.Approve,A,Ref:s.Host.Last<Pending>().Id));
            Check(!s.Host.Last<Decision>().Accepted,"expired approval cannot act");
        }
        var sent = new List<object>();
        var auth = new CrewAuthority(5,(_,message)=>sent.Add(message));
        auth.Observe(new TruckView(A,1,default,0));
        auth.Observe(new TruckView(B,2,default,0));
        auth.Observe(new TruckView(new Truck(103,1),3,default,0));
        var board = new Request(5,2,1,new Intent(ActionKind.Board,A,1));
        auth.Submit(2,board,0);
        var prompt = sent.OfType<Pending>().Last();
        Check(!auth.Submit(3,board with {Sender=3},1),"one pending request per driver");
        auth.Submit(1,new Request(5,1,1,new Intent(ActionKind.Approve,A,Ref:prompt.Id)),2);
        Check(!auth.Submit(3,board with {Sender=3,Sequence=2},3),"one rider per seat");
        Check(!auth.Walk(2,new Pose(2,default,0,0,false)),"rider cannot move by pose");
        auth.Observe(new ExitCheck(A,1,true,default));
        auth.Submit(2,new Request(5,2,2,new Intent(ActionKind.Exit,A,1)),4);
        Check(!auth.Walk(2,new Pose(3,default,0,0,false)) &&
              !auth.Walk(2,new Pose(2,new Vec(200,0,0),0,0,false)) &&
              !auth.Walk(2,new Pose(2,default,float.NaN,0,false)),"spoofed pose, teleport, NaN rejected");
        Check(auth.Walk(2,new Pose(2,new Vec(1,0,0),0,1,false)),"valid pose still works");
        var pickup = new Intent(ActionKind.TakeHook,A,Target:Socket);
        Check(auth.Submit(2,new Request(5,2,3,pickup),5),"nearby pickup");
        auth.Observe(new TruckView(A,1,new Vec(80,0,0),0));
        auth.Tick(6);
        Check(sent.OfType<Decision>().Last().Request.Intent.Kind == ActionKind.CancelHook,
            "moving out of range releases unfastened hook");
        auth.Observe(new TruckView(A,1,default,0));
        auth.Observe(Cable);
        Check(auth.Submit(2,new Request(5,2,4,new Intent(ActionKind.RequestControl,A,Cable:7)),7),
            "request after automatic cancel preserves client sequence");
        auth.Submit(1,new Request(5,1,2,new Intent(ActionKind.Approve,A,Ref:sent.OfType<Pending>().Last().Id)),8);
        var granted = sent.OfType<Control>().Last();
        Check(granted.Operator == 2 && granted.Grant != 0,"guest assigned");
        auth.Observe(new TruckView(A,1,new Vec(80,0,0),0));
        auth.Tick(9);
        Check(sent.OfType<Control>().Last().Grant == 0,"range revokes winch grant");
        auth.Observe(new TruckView(A,1,default,0));
        auth.Submit(1,new Request(5,1,3,new Intent(ActionKind.RequestControl,A,Cable:7)),10);
        Check(!auth.Submit(1,new Request(5,1,4,new Intent(ActionKind.Stop,A,Ref:granted.Grant,Cable:7)),11)
              && sent.OfType<Control>().Last().Operator == 1,"old stop cannot revoke a replacement assignment");
        auth.Observe(new WinchReadback(A,0,false,0,0,false,false));
        auth.Observe(new ExitCheck(B,0,true,default));
        auth.Submit(2,new Request(5,2,5,new Intent(ActionKind.ReturnHome,B)),12);
        auth.Submit(2,new Request(5,2,6,new Intent(ActionKind.Exit,B)),13);
        auth.Submit(2,new Request(5,2,7,pickup),14);
        var nearby = Tree with {World=Socket.World};
        auth.Submit(2,new Request(5,2,8,new Intent(ActionKind.Clip,A,Target:nearby)),15);
        Check(sent.OfType<Pending>().Last().Request.Intent.Kind == ActionKind.Clip,
            "non-passenger requires driver consent before clipping");
        auth.Submit(2,new Request(5,2,9,new Intent(ActionKind.CancelHook,A)),16);
        Check(!auth.Submit(1,new Request(5,1,5,new Intent(ActionKind.Approve,A,Ref:sent.OfType<Pending>().Last().Id)),17),
            "cancel releases pending clip");
        var bytes = Wire.Encode(new Wire.Packet(5,23,1,new Decision(board,true,"test")));
        Check(Enumerable.Range(0,bytes.Length).All(i => !Wire.TryDecode(bytes[..i],out _)) &&
              !Wire.TryDecode(bytes.Append((byte)0).ToArray(),out _) &&
              !Wire.TryDecode(new byte[Wire.MaxBytes+1],out _),"packet bounds and framing");
        Console.WriteLine("Disconnect, local reload, driver override, host migration, generation, spoof and packet tests PASS");
    }
}
