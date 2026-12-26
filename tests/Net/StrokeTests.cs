#nullable enable
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    private static void StrokeTests()
    {
        using (var s = new Session())
        {
            var request = Pulling(s);
            var stroke = s.Host.Last<Control>();
            s.Guest.Emit(request);
            var outgoing = s.H.Inbox.Dequeue();
            Check(Wire.TryDecode(outgoing.Bytes, out var fromGuest), "decode fixture command");
            s.H.Inbox.Enqueue(outgoing with { Bytes = Wire.Encode(fromGuest with { Value = new Wire.Audit(stroke, true) }) });
            s.Host.At(10);
            Check(s.Host.Last<Control>() == stroke && s.Host.Last<DriveWinch>().Direction == Direction.In,
                "a peer cannot revoke host control using an audit reply");
            s.Host.At(260);
            var query = s.G.Inbox.Dequeue();
            Check(Wire.TryDecode(query.Bytes, out var fromHost) && fromHost.Value is Wire.Audit { Retired: false } a &&
                  a.Expected == stroke, "idle link verifies the exact active stroke");
            var old = stroke with { Grant = stroke.Grant + 123u };
            s.G.Inbox.Enqueue(query with { Bytes = Wire.Encode(fromHost with { Value = new Wire.Audit(old, true) }) });
            s.Guest.At(70260);
            Check(s.Guest.Last<Control>() == stroke, "a delayed reply for another stroke cannot revoke this one");
            s.Step(404);
            Check(s.Host.Last<DriveWinch>().Direction == Direction.In, "verification does not shorten a valid pull");
            s.Step(405);
            Check(s.Host.Last<DriveWinch>().Direction == Direction.Neutral && s.Guest.Last<Control>().Grant == 0,
                "successful checks never extend a motor past the deadline");
        }
        using (var s = new Session())
        {
            Pulling(s);
            s.Host.At(405);
            s.G.Inbox.Clear();
            Check(s.Guest.Last<Control>().Grant != 0, "fixture drops the original revocation");
            s.Step(410);
            s.Step(660);
            Check(s.Guest.Last<Control>().Grant == 0 && s.Guest.All<DriveWinch>().Length == 0,
                "operator learns the missed revoke without another button press");
        }
        using (var s = new Session())
        {
            for (int t = 1000; t <= 8000; t += 1000) s.Step(t);
            Check(s.Modules[1].HasHost && !s.Host.All<MemberLeft>().Any(), "idle healthy command link stays up");
            for (int t = 9000; t <= 13000; t += 1000)
            {
                s.Host.At(t);
                s.G.Inbox.Clear();
                s.Guest.At(t + 70000);
            }
            Check(!s.Modules[1].HasHost, "one-way loss retires the guest link despite unchanged roster");
            for (int t = 14000; t <= 18000; t += 250) s.Step(t);
            Check(s.Modules[1].HasHost && s.Guest.Last<CrewState>().Mode == Mode.Driving,
                "one-way recovery renegotiates a fresh link");
        }
        var bytes = Wire.Encode(new Wire.Packet(1, 2, 3, new Wire.Audit(new Control(A, 7, 9, 2), true)));
        bytes[0] = 3;
        Check(!Wire.TryDecode(bytes, out _), "old protocol cannot negotiate the new command channel");
        System.Console.WriteLine("Stroke reconciliation, command-only keepalive, one-way loss and rejoin PASS");
    }
}
