using System.Linq;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests.Winch;

internal static partial class Program
{
    private static void MotorInputTests()
    {
        var press = new Intent(ActionKind.ReelIn,T1,Cable:7);
        var stop = press with { Kind = ActionKind.Stop };
        using var pending = new Peer(2);
        pending.Bus.Emit(line);
        pending.Tap(ActionKind.ReelIn);
        Check(pending.Sent.SequenceEqual(new[] { press, stop }), "release before a reply stops the same cable");
        pending.Bus.Emit(grant);
        pending.Bus.Emit(grant);
        pending.Tick(1125);
        Check(pending.Sent.Count == 3 && pending.Sent.Last() == stop with { Kind = ActionKind.Revoke, Ref = 11 },
            "late operation cancelled once, without a stale refresh");
        pending.Press(ActionKind.ReelIn);
        pending.Bus.Emit(grant with { Grant = 12 });
        pending.Tick(1250);
        Check(pending.Sent.Last() == press with { Ref = 12 }, "fresh press refreshes its own token");
        pending.Bus.Emit(new Control(T1,7,13,1));
        int sent = pending.Sent.Count;
        pending.Press(ActionKind.ReelIn,false);
        Check(pending.Sent.Count == sent, "old operator's release cannot stop the next person");
        pending.Tap(ActionKind.Stop);
        Check(pending.Sent.Last() == stop with { Ref = 13 }, "explicit stop names the observed operation");

        using var noReply = new Peer(2);
        noReply.Bus.Emit(line);
        noReply.Press(ActionKind.ReelIn);
        noReply.Tick(1399);
        Check(noReply.Sent.Single() == press, "leading edge never repeated without a token");
        noReply.Tick(1400);
        noReply.Tick(1401);
        noReply.Press(ActionKind.ReelIn);
        Check(noReply.Sent.SequenceEqual(new[] { press, stop }), "missing reply cuts at 400 ms and inhibits repeat");
        noReply.Bus.Emit(grant);
        noReply.Press(ActionKind.ReelIn,false);
        noReply.Press(ActionKind.PayOut);
        Check(noReply.Sent.Last() == press with { Kind = ActionKind.PayOut },
            "fresh direction after a dropped response");

        using var denied = new Peer(2);
        denied.Bus.Emit(line);
        denied.Press(ActionKind.ReelIn);
        denied.Bus.Emit(new Decision(new Request(1,2,1,press),false,"busy"));
        denied.Tick(1450);
        denied.Press(ActionKind.ReelIn);
        Check(denied.Sent.Single() == press, "a held key cannot acquire a previously busy cable");
        denied.Press(ActionKind.ReelIn,false);
        denied.Press(ActionKind.ReelIn);
        denied.Bus.Emit(grant);
        denied.Bus.Emit(line with { Cable = 8 });
        denied.Tick(1575);
        denied.Press(ActionKind.ReelIn,false);
        Check(denied.Sent.Count == 2, "replacement receives neither held input nor old release");
        denied.Tap(ActionKind.Detach);
        Check(denied.Sent.Last() == new Intent(ActionKind.Detach,T1,Cable:8),
            "walker's explicit detach needs only the live cable");
        denied.Tap(ActionKind.Detach);
        Check(denied.Sent.Count == 3, "no duplicate detach while awaiting readback");

        using var driver = new Peer(1,new Port());
        driver.Press(ActionKind.PayOut);
        var mine = grant with { Operator = 1 };
        driver.Bus.Emit(mine);
        driver.Bus.Emit(Drive(Direction.Out));
        Check(driver.Merge(1050) == pay, "owner's first directional press reaches the outgoing sample");
        driver.Press(ActionKind.PayOut,false);
        Check(driver.Merge(1051) == default && driver.Sent.Last() == stop with { Ref = 11 },
            "local release is neutral even before a reply");
        driver.Bus.Emit(mine);
        driver.Bus.Emit(Drive(Direction.Out,1500));
        Check(driver.Merge(1052) == default, "stale local token cannot restart");
        driver.Bus.Emit(grant with { Grant = 12 });
        driver.Bus.Emit(Drive(Direction.In,1500) with { Grant = 12 });
        driver.Bus.Emit(new MemberLeft(2,T2));
        Check(driver.Merge(1053) == default, "operator departure cuts the owner's sample immediately");
        driver.Bus.Emit(grant with { Grant = 13 });
        driver.Bus.Emit(Drive(Direction.In,1500) with { Grant = 13 });
        driver.Bus.Emit(new TruckLost(T1));
        Check(driver.Merge(1054) == default && driver.Merge(1054,pay) == pay,
            "a lost truck cannot retain Hill Crew motion");
    }
}
