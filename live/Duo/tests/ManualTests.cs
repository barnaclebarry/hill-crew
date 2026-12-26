#nullable enable
using System;
using System.IO;
using System.Text.Json;
using HillCrew.Lab;
using HillCrew.Play;

internal static class ManualTests
{
    private static void Require(bool valid, string test)
    {
        if (!valid) throw new InvalidOperationException("Desktop pair " + test);
    }

    internal static void Inputs()
    {
        var run = Guid.NewGuid();
        var pad = new Pad(Button.Ctrl | Button.E | Button.W, 30);
        var bytes = pad.Encode(run, 2);
        var same = Pad.Read(bytes, run, 2);
        Require(pad == same && same.Pressed("leftCtrlKey") && same.Pressed("eKey") &&
            !same.Pressed("jKey") && !same.Pressed("invalid") && same.Axis(Button.W, Button.S) == 1, "controls");
        void Reject(byte[] data, Guid id, int player)
        {
            try { Pad.Read(data, id, player); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Bad keyboard input accepted");
        }
        Reject(bytes, Guid.NewGuid(), 2);
        Reject(bytes, run, 1);
        Reject(bytes[..^1], run, 2);
        Reject(new Pad(Button.Clear | Button.In, 0).Encode(run, 2), run, 2);
        Reject(new Pad(Button.W, float.NaN).Encode(run, 2), run, 2);
        Reject(new Pad((Button)(-1), 0).Encode(run, 2), run, 2);
        Require(!new CabUpdate(default, 6, 2, 1, false).Valid(4), "unknown target");
        Require(!new CabUpdate(default, 1, float.NaN, 1, false).Valid(4), "invalid cable");
        Require(!new CabUpdate(default, 0, 0, 1, false).Valid(4), "unattached motor");
    }

    internal static string Run(DuoLink link, int me, string run)
    {
        UnityEngine.Physics.GroundHeight = () => UnityEngine.BoxCollider.Top;
        using var session = new PlaySession(run, me, link);
        for (int n = 1; n <= 221; ++n)
        {
            Button owner = n switch
            {
                35 or 128 or 150 => Button.Ctrl | Button.Y,
                >= 45 and <= 53 => Button.W | Button.A,
                65 => Button.Reset,
                _ => 0
            };
            Button guest = n switch
            {
                14 or 76 => Button.Ctrl | Button.E, 24 => Button.Ctrl | Button.J,
                85 => Button.Ctrl | Button.G, >= 91 and < 116 => Button.W,
                119 => Button.Ctrl | Button.C, 140 => Button.Ctrl | Button.R,
                >= 160 and < 168 => Button.In, >= 178 and < 194 => Button.Out,
                196 => Button.Ctrl | Button.X, 210 => Button.Reset, _ => 0
            };
            var frame = session.Step(new Pad(me == 1 ? owner : guest, 0));
            if (n is not (12 or 21 or 32 or 42 or 53 or 63 or 73 or 83 or 90 or 117 or
                138 or 158 or 167 or 176 or 193 or 206 or 221)) continue;
            if (frame == null || frame.Tick != n || frame.View.Player != me) throw new Exception($"P{me} missing frame {n}");
            var a = frame.View.Trucks[0];
            var b = frame.View.People[1];
            Require(b.Parts.Length > 25 && frame.View.People[0].Parts.Length > 25 &&
                JsonSerializer.SerializeToUtf8Bytes(frame).Length < Pad.MaxFrame, "both live character models");
            Require(n switch
            {
                12 => b.Mode == 0 && frame.Run == run && frame.Round == 1,
                21 => b.Mode == 1,
                32 => me == 2 || frame.Prompt == "Board",
                42 => b.Mode == 2 && b.Truck == 1,
                53 => b.Mode == 2 && a.X < 0 && a.Z > 1 && a.Speed > 0 && b.Position.Z > .5f,
                63 => a.Speed == 0,
                73 => frame.Round == 2 && b.Mode == 0 && a.Z == 0,
                83 => b.Mode == 1 && (me == 1 || frame.Pickup == 1),
                90 => a.Carrier == 2,
                117 => me == 1 || frame.Clip,
                138 => a.Anchor == 1 && a.Length > 2,
                158 => frame.Operators[0] == 2,
                167 => frame.Motors[0] == 1 && a.Length < 2.8f,
                176 => frame.Motors[0] == 0,
                193 => frame.Motors[0] == 2 && a.Length > 3,
                206 => a.Anchor == 0,
                221 => frame.Round == 3 && b.Mode == 0,
                _ => false
            }, $"P{me} at tick {n}");
        }
        return "manual";
    }
}
