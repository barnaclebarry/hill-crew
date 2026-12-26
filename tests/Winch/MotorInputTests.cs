using System.Linq;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests.Winch;

internal static partial class Program
{
    private static void MotorInputTests()
    {
        ReleaseInputTests();
        var press = new Intent(ActionKind.ReelIn,T1,Cable:7);
        var stop = press with { Kind = ActionKind.Stop };
        using var busy = new Peer(1,new Port());
        busy.Bus.Emit(grant);
        busy.Bus.Emit(Drive(Direction.In));
        busy.Tap(ActionKind.PayOut);
        Check(busy.Sent.Count == 0 && busy.Merge(1010) == pull,
            "a rejected direction cannot send an unscoped stop for someone else's stroke");
        busy.Bus.Emit(new Control(T1,7,0,0));
        busy.Press(ActionKind.PayOut);
        busy.Bus.Emit(grant with { Grant = 12 });
        busy.Bus.Emit(Drive(Direction.In,1450) with { Grant = 12 });
        busy.Press(ActionKind.PayOut,false);
        Check(busy.Sent.Count == 1 && busy.Merge(1011) == pull,
            "a different operator won a simultaneous press, stale key-up stays local");

        using var lostFirst = new Peer(1,new Port());
        lostFirst.Bus.Emit(grant);
        lostFirst.Tick(1400);
        lostFirst.Bus.Emit(Drive(Direction.In,1800));
        Check(lostFirst.Merge(1401) == default && lostFirst.Sent.Single().Ref == 11,
            "a delayed first pulse cannot start an operation after its initial 400 ms");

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

    private static void ReleaseInputTests()
    {
        const int lights = 0x201;
        const int releaseBit = 1 << (int)NetworkInputData.VehicleButtons.ReleaseWinch;
        const int pullBit = 1 << (int)NetworkInputData.VehicleButtons.AttachAndPullWinch;
        static NetworkInputData Sample(Peer driver, long now, int word = lights)
        {
            object sample = new NetworkInputData { Steering = -.7f, Throttle = .9f, Buttons = new Bits { Word = word } };
            driver.D.MergeNative(T1,sample,now);
            return (NetworkInputData)sample;
        }
        static Decision Detach(Peer driver, int sender) => new(new Request(1,sender,1,
            new Intent(ActionKind.Detach,T1,Cable:driver.Seen.Single().Cable)),true,"ok");

        foreach (int owner in new[] { 1, 2 })
        {
            var native = new SystemProjection { WinchIsAttached = true };
            using var driver = new Peer(owner,new NativeWinchPort(t => t == T1 ? native : null),owner);
            var command = Detach(driver,3-owner);
            driver.Bus.Emit(command);
            driver.Bus.Emit(command);
            Check(driver.D.HasPendingPeerRelease(T1) && !driver.D.HasPendingPeerRelease(T2) &&
                native.Detached == 0 && driver.Seen.Single().Attached, "reserve only the live driver's cable");
            var first = Sample(driver,1399);
            Check(first.Buttons.Word == (lights | releaseBit) && first.Steering == -.7f && first.Throttle == .9f,
                "release once on the fresh owner sample with unrelated bits and axes intact");
            driver.Bus.Emit(command);
            Check(!driver.D.HasPendingPeerRelease(T1) && Sample(driver,1399).Buttons.Word == lights &&
                Sample(driver,1400).Buttons.Word == lights && driver.Seen.Single().Attached && native.Detached == 0,
                "same tick, replay and subsequent samples cannot retrigger or predict detach");
            native.WinchIsAttached = false;
            driver.Tick(1410);
            Check(driver.Seen.Last() == free && driver.Reports.Any(m => m.Contains("Detach readback")),
                "only native readback confirms the cable left");
        }

        void Cancel(string reason, System.Action<Peer,SystemProjection> interrupt, long now = 1050)
        {
            var system = new SystemProjection { WinchIsAttached = true };
            using var owner = new Peer(1,new NativeWinchPort(_ => system));
            owner.Bus.Emit(Detach(owner,2));
            interrupt(owner,system);
            Check(Sample(owner,now).Buttons.Word == lights && !owner.D.HasPendingPeerRelease(T1) &&
                Sample(owner,now + 1).Buttons.Word == lights && system.Detached == 0, reason);
        }
        Cancel("exact 400 ms release deadline", (_,_) => { },1400);
        Cancel("discard an input stamped before the request", (_,_) => { },999);
        Cancel("frame expiry removes the passive relay even without a sample", (d,_) =>
        {
            d.Tick(1400);
            Check(!d.D.HasPendingPeerRelease(T1), "the pending request expired before the next input");
        },1401);
        Cancel("a queued edge cannot outlive focus", (d,_) => { d.D.Suspend(); d.D.Resume(); });
        Cancel("requesting peer departed", (d,_) => d.Bus.Emit(new MemberLeft(2,T2)));
        Cancel("removed vehicle", (d,_) => d.Bus.Emit(new TruckLost(T1)));
        Cancel("a missing owner readback invalidates the edge", (d,s) =>
        {
            s.NormalizedTension = float.NaN;
            d.Tick(1030);
            s.NormalizedTension = .1f;
        });
        Cancel("a seat change cancels an unsent edge", (d,_) =>
            d.Bus.Emit(new CrewState(1,Mode.Walking,T1,default,-1,default)));
        Cancel("a replaced endpoint cannot inherit the release", (_,s) => s.WinchAnchorPoint = new(0,1,9));
        Cancel("failed input projection cannot replay", (d,_) => d.D.MergeNative(T1,new object(),1040));
        Cancel("a real pull overrides queued release", (d,_) =>
            Check(Sample(d,1040,lights | pullBit).Buttons.Word == (lights | pullBit), "stock pull unchanged"));
        Cancel("coalesce an existing stock release", (d,_) =>
            Check(Sample(d,1040,lights | releaseBit).Buttons.Word == (lights | releaseBit), "stock release unchanged"));
        var local = new SystemProjection { WinchIsAttached = true };
        using var self = new Peer(1,new NativeWinchPort(_ => local));
        self.Bus.Emit(Detach(self,2) with { Accepted = false });
        Check(!self.D.HasPendingPeerRelease(T1) && Sample(self,1005).Buttons.Word == lights,
            "a rejected request cannot queue a detach");
        self.Bus.Emit(Detach(self,1));
        Check(!self.D.HasPendingPeerRelease(T1) && Sample(self,1010).Buttons.Word == (lights | releaseBit),
            "a local detach does not enable passive peer input");
    }
}
