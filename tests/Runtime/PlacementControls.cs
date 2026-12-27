using System.Linq;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;

internal static partial class Program
{
    // The native placement validator and inventory are covered by PlacementKeyTests.
    // Here the preview can close from outside Hill Crew, as on a stock cancel.
    private sealed class PreviewPort : IPortablePort
    {
        public PortableScreen Screen = PortableScreen.Gameplay;
        public bool OpenTools(Truck home) { Screen = PortableScreen.Tools; return true; }
        public PortableView Observe(Truck home) => new(Screen);
        public bool ReadStock(Truck home, uint itemId, out PortableStock stock)
        { stock = default; return false; }
    }

    private static void PlacementControls()
    {
        var keys = new UnityKeys();
        var port = new PreviewPort();
        using var session = new GameSession(new CrewSettings(), new GameWorld(), keys.Active, keys.Pressed,
            _ => { }, bus => bus.Register<IPortablePort>(port)) { InputMap = () => keys.ModeName };
        long clock = 0;
        int Tick()
        {
            session.Tick(clock += 20);
            object sample = NetworkInputData.Standard;
            return session.Filter(Local, sample, clock) ? ((NetworkInputData)sample).Buttons.Mask : -1;
        }
        for (int i = 0; i < 9; ++i) Tick();
        session.MotorBound = true;
        K.eKey.isPressed = true;
        Tick();
        K.eKey.isPressed = false;
        Local.vehicleBase.winch.WinchIsAttached = true;
        for (int i = 0; i < 12; ++i) Tick();
        foreach (var (name, lever, mask) in new[] { ("R", K.rKey, 10), ("T", K.tKey, 34) })
        {
            K.qKey.isPressed = true;
            Tick();
            K.dKey.isPressed = true;
            Tick();
            K.dKey.isPressed = K.qKey.isPressed = false;
            Tick(); Tick();
            Assert(session.Paused && port.Screen == PortableScreen.Tools, $"Q+D opens Tools before testing {name}");
            port.Screen = PortableScreen.Anchor;
            Tick(); Tick();
            Assert(session.Lines().Any(s => s.Contains("E place anchor")), "anchor preview offers Use");
            Application.isFocused = false;
            K.eKey.isPressed = true;
            Tick();
            Application.isFocused = true;
            Tick();
            K.eKey.isPressed = false;
            Tick();
            lever.isPressed = true;
            Assert(Tick() == 2 && session.Paused, $"{name} cannot operate a cable inside the preview");
            bool confirm = name == "T";
            K.eKey.isPressed = confirm;
            Tick();
            port.Screen = PortableScreen.Gameplay;
            Tick();
            Assert(Tick() == 2 && !session.Paused && Tick() == 2,
                $"{name} held across preview closure stays neutral until released");
            Assert(session.Lines().Any(s => s.Contains("stock confirm control")) == confirm,
                "only a fresh E after refocus reaches placement fallback");
            K.eKey.isPressed = lever.isPressed = false;
            Tick();
            lever.isPressed = true;
            Assert(Tick() == mask, $"fresh {name} operates the attached cable");
            lever.isPressed = false;
            Assert(Tick() == 2, $"release {name} restores neutral input");
        }
        Local.vehicleBase.winch.WinchIsAttached = false;
    }
}
