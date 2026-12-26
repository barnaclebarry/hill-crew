using System;
using System.Linq;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static readonly Target Socket = new(1,TargetKind.None,new Vec(1,0,1));
    static readonly Target Tree = new(1,TargetKind.Tree,new Vec(8,0,1));

    static void Tour(bool swapped)
    {
        using var s = new Session();
        var driver = swapped ? s.Guest : s.Host;
        var walker = swapped ? s.Host : s.Guest;
        var truck = swapped ? B : A;
        int player = walker.Current.Me;
        void Send(Intent i,long when)
        {
            s.Step(when);
            walker.Emit(i);
            s.Step(when);
        }
        Send(new Intent(ActionKind.Board,truck,1),1);
        Check(walker.Last<CrewState>().Mode == Mode.Riding && driver.Last<CrewState>() == walker.Last<CrewState>(),
            "one input boards the passenger");
        var exit = new Intent(ActionKind.Exit,truck,1);
        Send(exit,5);
        Check(!walker.Last<Decision>().Accepted && walker.Last<CrewState>().Mode == Mode.Riding,"blocked exit stays seated");
        s.Host.Emit(new ExitCheck(truck,1,true,new Vec(1,0,0)));
        Send(exit,6);
        Check(walker.Last<CrewState>().Mode == Mode.Walking,"walking confirmed");

        var pickup = new Intent(ActionKind.TakeHook,truck,Target:Socket);
        var point = swapped ? Tree with { Kind=TargetKind.Portable,ObjectId=71 } : Tree;
        var clip = new Intent(ActionKind.Clip,truck,Target:point);
        Send(clip,7);
        Check(!walker.Last<Decision>().Accepted,"no phantom hook");
        Send(pickup,8);
        Check(walker.Last<Decision>().Accepted && driver.Last<Decision>().Request.Intent == pickup,"socket pickup delivered");
        Send(clip,9);
        Check(!walker.Last<Decision>().Accepted,"cannot clip out of reach");
        var spectator = s.Client(3);
        s.Step(10);
        spectator.At(10);
        s.Step(11);
        spectator.At(11);
        Check(spectator.Last<Decision>().Request.Intent == pickup &&
            spectator.All<CrewState>().Single(x=>x.Player==player).Mode == Mode.Walking,
            "late join has carrier and seat snapshot");

        var pose = new Pose(player,point.World,90,4,false);
        s.Step(650);
        walker.Emit(new LocalPose(pose));
        walker.Emit(new LocalPose(pose));
        var inbox = (swapped ? s.G : s.H).Inbox;
        Check(inbox.Count == 1 && inbox.Peek().Pose && inbox.Peek().Bytes.Length < 48,
            "compact pose lane capped at 10 Hz");
        s.Step(651);
        Check(driver.Last<RemotePose>().Value == pose with { Carrying=true },"host validates position and supplies carrying");
        var plant = new Intent(ActionKind.Plant,truck,Target:Tree with {Kind=TargetKind.Ground});
        Send(plant,652);
        Send(plant,653);
        Check(!walker.Last<Decision>().Accepted && driver.All<Decision>().All(d=>d.Request.Intent.Kind!=ActionKind.Plant),
            "the stock tool never spends inventory through a network command");
        Send(clip with {Target=point with { ObjectId = swapped ? 0u : 71u }},654);
        Check(!walker.Last<Decision>().Accepted,"tree and portable identities cannot be interchanged");
        Send(clip,655);
        Check(driver.Last<Decision>().Accepted && driver.Last<Decision>().Request.Intent == clip,"clip delivered to owner");
        var pull = new Intent(ActionKind.ReelIn,truck,Cable:7);
        Send(pull,657);
        Check(!walker.Last<Decision>().Accepted,"a selection cannot substitute for a cable");
        driver.Emit(Cable with {Truck=truck});
        s.Step(658);
        Check(walker.Last<WinchReadback>().Attached &&
            walker.Last<Decision>().Request.Intent.Kind == ActionKind.CancelHook,"native readback retires carry");

        Send(pull,660);
        var token = walker.Last<Control>().Grant;
        Check(driver.Last<DriveWinch>().Direction == Direction.In && token != 0,"one press reels in");
        Send(pull with {Ref=token},700);
        Check(driver.Last<DriveWinch>().Grant == token,"matching refresh");
        Send(pull with { Kind=ActionKind.Stop,Ref=token },710);
        Check(driver.Last<DriveWinch>().Direction == Direction.Neutral && walker.Last<Control>().Grant == 0,"release");
        Send(pull with { Kind=ActionKind.PayOut },720);
        Check(driver.Last<DriveWinch>().Direction == Direction.Out && walker.Last<Control>().Grant != token,
            "fresh payout uses a new token");
        Send(pull with { Kind=ActionKind.Stop },730);
        Send(pull,1000);
        token = walker.Last<Control>().Grant;
        s.Step(1399);
        Check(driver.Last<DriveWinch>().Direction == Direction.In,"1000 to 1399 holds");
        s.Step(1400);
        Check(driver.Last<DriveWinch>().Direction == Direction.Neutral && walker.Last<Control>().Grant == 0 &&
            walker.Last<WinchReadback>().Attached,"1400 neutral leaves attached");
        Send(pull with {Ref=token},1401);
        Check(!walker.Last<Decision>().Accepted,"expired pulse cannot rearm");
        Send(pull with {Kind=ActionKind.Detach},1404);
        Check(driver.Last<Decision>().Accepted && driver.Last<Decision>().Request.Intent.Kind == ActionKind.Detach,
            "direct detach after release");
        driver.Emit(new WinchReadback(truck,0,false,0,0,false,false));
        s.Step(1405);
        Check(!walker.Last<WinchReadback>().Attached,"native release visible on both peers");
        spectator.At(1405);
        var late = s.Client(4);
        s.Step(1406);
        late.At(1406);
        s.Step(1407);
        late.At(1407);
        Check(!late.All<Decision>().Any() && !late.All<DriveWinch>().Any(),
            "late snapshot never replays attachment, placement or movement");
        Console.WriteLine($"P{driver.Current.Me} driver + P{player} operator, direct seat, {point.Kind}, 400 ms cutoff and release PASS");
    }
}
