using System;
using HillCrew.Host;

namespace HillCrew.Tests;

internal static partial class Program
{
    private struct FrameData
    {
        public float Throttle;
        public float Steering;
        public float Brake;
        public int Buttons;
        public static FrameData Fresh => new() { Throttle = .9f, Steering = -.4f, Brake = .1f, Buttons = 32 };
    }
    private sealed class DataReturn { public FrameData GetFrameInput() => FrameData.Fresh; }
    private sealed class DataOut { public void GetFrameInput(out FrameData value) => value = FrameData.Fresh; }
    private sealed class Conditional
    {
        public bool GetFrameInput(ref FrameData value) { value = FrameData.Fresh; return true; }
    }
    private sealed class Stored
    {
        public int FrameInputTick { get; set; }
        public FrameData CurrentFrameInput { get; set; }
        public void GetFrameInput() => CurrentFrameInput = FrameData.Fresh;
    }
    private sealed class Ambiguous
    {
        public FrameData GetFrameInput() => FrameData.Fresh;
        public FrameData GetFrameInput(bool local) => FrameData.Fresh;
    }
    private sealed class Unrelated { public void GetFrameInput(FrameData data) {} }

    static partial void RuntimeChecks()
    {
        InputCapture Capture<T>() => InputCapture.Resolve(typeof(T), typeof(FrameData));
        Check(Capture<DataReturn>()?.Path == InputCapture.Shape.Return &&
            Capture<DataOut>()?.Path == InputCapture.Shape.Output &&
            Capture<Conditional>()?.Path == InputCapture.Shape.ConditionalOutput, "recognize typed frame sample, output and conditional output");
        Check(Capture<Ambiguous>() == null && Capture<Unrelated>() == null &&
            InputCapture.Resolve(typeof(Stored), typeof(string)) == null, "reject ambiguous or unverified game signatures");
        var player = new Stored();
        var capture = Capture<Stored>();
        int calls = 0;
        bool Filter(object who, object sample)
        {
            if (who != player) throw new Exception("Wrong sample owner");
            calls++;
            InputCapture.SuppressAxes(sample);
            return true;
        }
        player.GetFrameInput();
        capture.ApplyStored(player, Filter);
        capture.ApplyStored(player, Filter);
        Check(calls == 1 && player.CurrentFrameInput is { Steering: 0, Throttle: 0, Brake: .1f, Buttons: 32 },
            "stored input copies back only once per sample and preserves unrelated controls");
        player.FrameInputTick++;
        player.GetFrameInput();
        capture.ApplyStored(player, (_, _) => false);
        Check(player.CurrentFrameInput.Throttle == .9f, "a rejected sample does not write back");
        capture.ApplyStored(player, Filter);
        capture.Reset();
        capture.ApplyStored(player, Filter);
        Check(calls == 3, "fresh sample and new session do not alias");
        AdditionalHostChecks();
    }

    static partial void AdditionalHostChecks();
}
