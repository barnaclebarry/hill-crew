#nullable enable
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static void PoseTests()
    {
        PoseAcrossSeats();
        PoseAcrossLinks();
        // Both field roles share the reliable transport with the winch. A direct
        // pull produced 35 identical stationary observations in just over 3.6 s.
        foreach (bool host in new[] { true, false })
        {
            using var s = new Session();
            var walker = host ? s.Host : s.Guest;
            var remote = host ? s.Guest : s.Host;
            var inbox = host ? s.G.Inbox : s.H.Inbox;
            var truck = host ? A : B;
            var feet = new Vec(1,0,0);
            var idle = new Pose(walker.Current.Me,feet,130,0,false);
            void Exit(long at)
            {
                s.Step(at);
                s.Host.Emit(new ExitCheck(truck,0,true,feet));
                walker.Emit(new Intent(ActionKind.Exit,truck));
                s.Step(at);
                Check(walker.Last<CrewState>().Mode == Mode.Walking,"pose route left the truck");
            }
            int Count() => remote.All<RemotePose>().Length;
            void PoseAt(long at, Pose value)
            {
                s.Step(at);
                walker.Emit(new LocalPose(value));
                s.Step(at);
            }

            Exit(0);
            for (int t = 0; t <= 3600; t += 20)
                PoseAt(t,idle);
            Check(Count() == 10 && remote.Last<RemotePose>().Value == idle,
                "one stationary pose and nine periodic refreshes during 3.6 seconds of winching");
            var turn = idle with { Yaw=129.9f };
            PoseAt(3699,turn);
            Check(Count() == 10,"turn respects the normal 100 ms interval");
            PoseAt(3700,turn);
            Check(Count() == 11 && remote.Last<RemotePose>().Value == turn,"idle turn at the first motion interval");
            var raised = turn with { Position=feet with { Y=.01f } };
            PoseAt(3800,raised);
            Check(Count() == 12 && remote.Last<RemotePose>().Value == raised,"vertical motion with zero ground speed");
            var moving = raised with { SpeedMps=2 };
            PoseAt(3900,moving);
            PoseAt(4000,moving);
            Check(Count() == 14 && remote.Last<RemotePose>().Value == moving,"moving samples keep their full rate");
            PoseAt(4100,idle);
            Check(Count() == 15 && remote.Last<RemotePose>().Value == idle,"first stopped sample is prompt");

            walker.Emit(new Intent(ActionKind.TakeHook,truck,Target:Socket));
            s.Step(4100);
            PoseAt(4200,idle with { Carrying=true });
            Check(Count() == 16 && remote.Last<RemotePose>().Value.Carrying,"pickup reaches the stationary peer");
            walker.Emit(new Intent(ActionKind.CancelHook,truck));
            s.Step(4200);
            PoseAt(4300,idle);
            Check(Count() == 17 && !remote.Last<RemotePose>().Value.Carrying,"stationary cancellation is immediate");
            PoseAt(4400,idle with { Carrying=true });
            Check(Count() == 18 && !remote.Last<RemotePose>().Value.Carrying,"only the host can confirm the carry");

            s.Step(4500);
            walker.Emit(new LocalPose(idle));
            Check(inbox.Count == 1 && inbox.Dequeue().Pose,"drop a single pose in flight");
            PoseAt(4899,idle);
            Check(Count() == 18,"no burst after packet loss");
            PoseAt(4900,idle);
            Check(Count() == 19 && remote.Last<RemotePose>().Value == idle,"idle heartbeat recovers a lost pose");
            walker.Emit(new Intent(ActionKind.ReturnHome,truck));
            s.Step(4901);
            Exit(4902);
            PoseAt(4902,idle);
            Check(Count() == 20,"a new trip starts fresh even at an identical exit");
            PoseAt(5202,idle);
            var step = idle with { Position=feet with { X=1.25f }, SpeedMps=2 };
            PoseAt(5203,step);
            Check(Count() == 21 && remote.Last<RemotePose>().Value == step,
                "walking after an idle interval does not wait for the next heartbeat");
            PoseAt(5303,step with { Position=new Vec(200,0,0) });
            Check(Count() == 21,"resumed movement still needs host travel approval");
            PoseAt(5403,idle with { Crouched=true });
            Check(Count()==22 && remote.Last<RemotePose>().Value.Crouched,"crouching while stopped reaches the peer");
            PoseAt(5503,idle);
            Check(Count()==23 && !remote.Last<RemotePose>().Value.Crouched,"standing resumes without waiting for idle refresh");
        }
    }

    private static void PoseAcrossSeats()
    {
        using var s=new Session();
        var observer=s.Client(3);
        var inbox=s.Network[3].Inbox;
        s.Modules[0].SetRiders(t=>t==A ? 4 : 2,null,null);
        s.Host.Emit(new TruckView(new Truck(103,1),3,default,0));
        void Tick(long now) { s.Step(now); observer.At(now); }
        Tick(10); Tick(20);
        s.Host.Emit(new ExitCheck(A,0,true,default));
        s.Host.Emit(new ExitCheck(B,0,true,new Vec(1,0,0)));
        s.Host.Emit(new Intent(ActionKind.Exit,A));
        s.Guest.Emit(new Intent(ActionKind.Exit,B));
        Tick(30);
        var other=new Pose(1,default,15,0,false);
        var old=new Pose(2,new Vec(1,0,0),20,0,false);
        var fresh=old with {Position=new Vec(-.65f,0,0)};
        s.Host.Emit(new LocalPose(other));
        s.Guest.Emit(new LocalPose(old));
        s.Step(75);
        s.Guest.Emit(new Intent(ActionKind.Board,A,3));
        s.Step(255);
        s.Host.Emit(new ExitCheck(A,3,true,fresh.Position));
        s.Guest.Emit(new Intent(ActionKind.Exit,A,3));
        s.Step(300);
        // One hitch at the observer. HillNet drains commands before poses,
        // preserving FIFO order within each channel, including other walkers.
        var queued=inbox.ToArray();
        Check(queued.Take(2).All(p=>p.Pose) && queued.Count(p=>p.Pose)==2,"both poses arrived before boarding");
        inbox.Clear();
        foreach(var p in queued.OrderBy(p=>p.Pose)) inbox.Enqueue(p);
        Tick(320);
        Check(observer.All<CrewState>().TakeLast(2).Select(c=>c.Seat).SequenceEqual(new[]{3,-1}) &&
            observer.Last<CrewState>().Position==fresh.Position,"rear passenger got out before the next observer frame");
        Check(observer.All<RemotePose>().Select(p=>p.Value).SequenceEqual(new[]{other}),
            "never apply a previous walk after re-exit, preserve an unrelated walk on the same link");
        s.Guest.Emit(new LocalPose(fresh));
        Tick(340);
        Check(observer.Last<RemotePose>().Value==fresh,"first new stride after a rear seat reaches the observer");

        // Delay only the guest pose channel through a second visit. No
        // stale foot position may be re-authorized after the new exit.
        Tick(460);
        s.Guest.Emit(new LocalPose(old));
        var delayed=s.H.Inbox.Dequeue();
        Check(delayed.Pose,"held a pose, not the seat request");
        s.Guest.Emit(new Intent(ActionKind.Board,A,3)); Tick(480);
        s.Host.Emit(new ExitCheck(A,3,true,fresh.Position));
        s.Guest.Emit(new Intent(ActionKind.Exit,A,3)); Tick(510);
        Check(s.Guest.Last<Decision>().Accepted && s.Guest.Last<CrewState>().Position==fresh.Position,
            "same rider completed a second exit after the delayed stride");
        int count=s.Host.All<RemotePose>().Length;
        s.H.Inbox.Enqueue(delayed); Tick(530);
        Check(s.Host.All<RemotePose>().Length==count && observer.Last<RemotePose>().Value==fresh,
            "approved re-entry fences the old walk at the authority too");
        s.Guest.Emit(new LocalPose(fresh));
        var valid=s.H.Inbox.Dequeue();
        s.Guest.Emit(new Intent(ActionKind.Board,A,0));
        s.H.Inbox.Enqueue(valid); Tick(550);
        Check(!s.Guest.Last<Decision>().Accepted && s.Host.All<RemotePose>().Length==count+1 &&
            s.Host.Last<RemotePose>().Value==fresh,"denied boarding preserves an in-flight stride");

        // A departing walker can leave a final update queued at the observer.
        Tick(670);
        s.Guest.Emit(new LocalPose(old)); s.Host.At(670);
        var last=inbox.Dequeue();
        Check(last.Pose,"delayed last stride before disconnect");
        s.Network.Remove(2); s.Host.At(690);
        int seen=observer.All<RemotePose>().Length;
        inbox.Enqueue(last); observer.At(690);
        Check(observer.Last<MemberLeft>().Player==2 && observer.All<RemotePose>().Length==seen,
            "a retired player has no active walk");
    }

    private static void PoseAcrossLinks()
    {
        using var s=new Session();
        s.Host.Emit(new ExitCheck(A,0,true,default));
        s.Host.Emit(new Intent(ActionKind.Exit,A));
        s.Host.Emit(new LocalPose(new Pose(1,default,12,0,false)));
        var last=s.G.Inbox.Last();
        s.G.Inbox.Clear();
        Check(Wire.TryDecode(last.Bytes,out var packet) && last.Pose,"real walk to exercise the sequence boundary");
        void Send(uint n,object value)=>s.G.Inbox.Enqueue(last with {
            Bytes=Wire.Encode(packet with {Sequence=n,Value=value}),Pose=value is Pose });
        Send(uint.MaxValue-1,s.Host.Last<CrewState>());
        Send(uint.MaxValue,packet.Value);
        Send(0,packet.Value);
        Send(1,packet.Value);
        s.Step(1);
        Check(s.Guest.All<RemotePose>().Length==1,"accept the last valid stride without admitting wrapped replay");
        s.Guest.Emit(new Reset(5,"reload")); s.Guest.At(70002);
        s.Guest.Emit(new TruckView(A,1,default,0));
        s.Guest.Emit(new TruckView(B,2,new Vec(2,0,0),0));
        s.Step(1010); s.Step(1011); s.Step(1012);
        Check(s.Guest.All<RemotePose>().Length==2,"fresh link accepts low snapshot numbers");
        Send(uint.MaxValue,packet.Value); s.Step(1013);
        Check(s.Guest.All<RemotePose>().Length==2,"max-sequence pose from a retired link stays retired");
        s.H.HostId=s.G.HostId=2;
        s.Host.Emit(new Reset(6,"migration")); s.Guest.Emit(new Reset(6,"migration"));
        s.Host.Emit(new Frame(6,1,false,1014,0)); s.Guest.Emit(new Frame(6,2,true,71014,0));
        foreach(var peer in new[]{s.Host,s.Guest})
        {
            peer.Emit(new TruckView(A,1,default,0));
            peer.Emit(new TruckView(B,2,new Vec(2,0,0),0));
        }
        s.Step(1015);
        s.Guest.Emit(new ExitCheck(B,0,true,default));
        s.Guest.Emit(new Intent(ActionKind.Exit,B));
        s.Guest.Emit(new LocalPose(new Pose(2,default,22,0,false))); s.Step(1016);
        Check(s.Host.Last<RemotePose>().Value.Player==2,"new host and epoch publish a fresh walk");
    }
}
