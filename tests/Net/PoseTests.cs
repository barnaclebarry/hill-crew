#nullable enable
using System.Linq;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static void PoseTests()
    {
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
}
