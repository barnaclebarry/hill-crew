using System;
using System.Linq;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static readonly Target Socket = new(1,TargetKind.None,new Vec(1,0,1));
    static readonly Target Tree = new(1,TargetKind.Tree,new Vec(8,0,1));

    static void Tour()
    {
        using var s = new Session();
        var driver = s.Host;
        var guest = s.Guest;
        void Ask(Intent i,long when)
        {
            guest.Emit(i);
            s.Step(when);
        }
        void Answer(bool yes,long when)
        {
            driver.Emit(new Intent(yes ? ActionKind.Approve : ActionKind.Deny,A,Ref:driver.Last<Pending>().Id));
            s.Step(when);
        }
        var board = new Intent(ActionKind.Board,A,1);
        Ask(board,1);
        Answer(false,2);
        Ask(board,3);
        Answer(true,4);
        var exit = new Intent(ActionKind.Exit,A,1);
        Ask(exit,5);
        Check(!guest.Last<Decision>().Accepted && guest.Last<CrewState>().Mode == Mode.Riding,"blocked exit stays seated");
        driver.Emit(new ExitCheck(A,1,true,new Vec(1,0,0)));
        Ask(exit,6);
        Check(guest.Last<CrewState>().Mode == Mode.Walking,"walking confirmed");
        var pickup = new Intent(ActionKind.TakeHook,A,Target:Socket);
        var clip = new Intent(ActionKind.Clip,A,Target:Tree);
        Ask(clip,7);
        Check(!guest.Last<Decision>().Accepted,"no phantom hook");
        Ask(pickup,8);
        Check(guest.Last<Decision>().Accepted && driver.Last<Decision>().Request.Intent == pickup,"S1 pickup delivered");
        Ask(clip,9);
        Check(!guest.Last<Decision>().Accepted,"cannot clip out of reach");
        var spectator = s.Client(3);
        s.Step(10);
        spectator.At(10);
        s.Step(11);
        spectator.At(11);
        Check(spectator.Last<Decision>().Request.Intent == pickup &&
            spectator.Last<CrewState>().Mode == Mode.Walking,"late join has carrier and seat snapshot");
        var pose = new Pose(2,Tree.World,90,4,false);
        s.Step(650);
        guest.Emit(new LocalPose(pose));
        guest.Emit(new LocalPose(pose));
        Check(s.H.Inbox.Count == 1 && s.H.Inbox.Peek().Pose && s.H.Inbox.Peek().Bytes.Length < 48,
            "compact pose lane capped at 10 Hz");
        s.Step(651);
        Check(driver.Last<RemotePose>().Value == pose with { Carrying=true },"host validates position and supplies carrying");
        var plant = new Intent(ActionKind.Plant,A,Target:Tree with {Kind=TargetKind.Ground});
        Ask(plant,652);
        Check(driver.Last<Pending>().Request.Intent == plant,"driver must approve anchor placement");
        Answer(false,653);
        Check(!guest.Last<Decision>().Accepted,"decline has no placement");
        Ask(plant,654);
        Answer(true,655);
        Check(driver.Last<Decision>().Request.Intent == plant && driver.Last<Decision>().Accepted,"placement authorized once");
        Ask(clip,656);
        Check(driver.Last<Decision>().Accepted && driver.Last<Decision>().Request.Intent == clip,"tree clip accepted");
        var request = new Intent(ActionKind.RequestControl,A,Cable:7);
        Ask(request,657);
        Check(!guest.Last<Decision>().Accepted,"clip alone cannot authorize motor");
        driver.Emit(Cable);
        s.Step(658);
        Check(guest.Last<WinchReadback>().Attached &&
            guest.Last<Decision>().Request.Intent.Kind == ActionKind.CancelHook,"native readback retires carry");
        Ask(request,659);
        var pull = new Intent(ActionKind.ReelIn,A,Cable:7);
        Ask(pull,660);
        Check(!guest.Last<Decision>().Accepted && !driver.All<DriveWinch>().Any(),"unauthorized winch stopped");
        Answer(true,661);
        pull = pull with {Ref=guest.Last<Control>().Grant};
        Ask(pull,700);
        Check(driver.Last<DriveWinch>().Direction == Direction.In,"reel in");
        Ask(pull with { Kind=ActionKind.Stop },710);
        Check(driver.Last<DriveWinch>().Direction == Direction.Neutral,"stop");
        Ask(pull with { Kind=ActionKind.PayOut },720);
        Check(driver.Last<DriveWinch>().Direction == Direction.Out,"pay out");
        Ask(pull with { Kind=ActionKind.Stop },730);
        Ask(pull,1000);
        s.Step(1399);
        Check(driver.Last<DriveWinch>().Direction == Direction.In,"1000 to 1399 holds");
        s.Step(1400);
        Check(driver.Last<DriveWinch>().Direction == Direction.Neutral && guest.Last<Control>().Grant == 0 &&
            guest.Last<WinchReadback>().Attached,"1400 neutral leaves attached");
        Ask(pull,1401);
        Check(!guest.Last<Decision>().Accepted,"expired grant cannot rearm");
        Ask(request,1402);
        Answer(true,1403);
        Ask(pull with {Ref=guest.Last<Control>().Grant,Kind=ActionKind.Detach},1404);
        Check(driver.Last<Decision>().Accepted && driver.Last<Decision>().Request.Intent.Kind == ActionKind.Detach,
            "authorized detach");
        driver.Emit(new WinchReadback(A,0,false,0,0,false,false));
        s.Step(1405);
        Check(!guest.Last<WinchReadback>().Attached,"native release visible on both peers");
        spectator.At(1405);
        var late = s.Client(4);
        s.Step(1406);
        late.At(1406);
        s.Step(1407);
        late.At(1407);
        Check(!late.All<Decision>().Any(),"late snapshot never replays attachment or placement");
        Console.WriteLine("P1 driver + P2 operator: seat, exit, S1, A1, controls, 1000->1400 neutral, release PASS");
    }
}
