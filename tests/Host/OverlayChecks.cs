using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Local;
using HillCrew.V1;
using UnityEngine;

// Capture only the rectangles and strings sent by the production overlay.
namespace UnityEngine
{
    internal static class Screen { public static int width, height; }
    internal readonly record struct Rect(float x, float y, float width, float height)
    {
        public bool Inside => x >= 0 && y >= 0 && x + width <= Screen.width && y + height <= Screen.height;
        public bool Overlaps(Rect other) => x < other.x + other.width && other.x < x + width &&
            y < other.y + other.height && other.y < y + height;
    }
    internal static class GUI
    {
        public static readonly List<Rect> Boxes = new();
        public static readonly List<(Rect Box,string Text)> Labels = new();
        public static void Box(Rect rect, string _) => Boxes.Add(rect);
        public static void Label(Rect rect, string text) => Labels.Add((rect,text));
    }
    internal sealed class Camera
    {
        public static readonly Camera main = new();
        public object WorldToScreenPoint(object _) => new { x = 0f, y = 0f, z = -1f };
    }
}

namespace HillCrew.Tests
{
    internal static partial class Program
    {
        private static void OverlayChecks()
        {
            var overlay = Activator.CreateInstance(Live.TypeOf("HillCrew.Host.UnityOverlay"), true);
            using var session = new GameSession(new CrewSettings(), new GameWorld(), _ => true, _ => false, _ => {});
            Live.Set(session, "world", new World(null, 1, true, true));
            Live.Call(session, "Begin", 0L, 1);
            Live.Set(session, "paused", false);
            Live.Set(session, "self", new CrewState(1, Mode.Walking, new Truck(1,1), default, -1, default));
            var picker = session.Picker;
            var hooks = session.Host.Module<HookModule>();

            void Draw(IReadOnlyList<string> lines)
            {
                GUI.Boxes.Clear();
                GUI.Labels.Clear();
                Live.Call(overlay, "Draw", lines, session);
                if (!GUI.Boxes.All(b => b.Inside) || !GUI.Labels.All(l => l.Box.Inside))
                    throw new Exception($"HUD outside {Screen.width}x{Screen.height}");
                if (picker.Page == PickerPage.Radial) return;
                var cross = GUI.Labels.Last(l => l.Text == "+").Box;
                if (GUI.Boxes.Any(b => b.Overlaps(cross))) throw new Exception("HUD covered the reticle");
            }

            static bool Fits((Rect Box,string Text) label)
            {
                var rows = label.Text.Split('\n');
                float font = label.Box.height / (rows.Length == 1 ? 2.5f : 3.75f) + 1;
                return rows.All(line => line.Length * font * .58f <= label.Box.width);
            }
            static bool Shown(string line) => GUI.Labels.Any(l => l.Text == line ||
                l.Text == string.Join(" ", line.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

            foreach (var (desktop,frame) in new[] { (640,56), (1024,28), (1024,16), (1317,16), (1920,16), (3840,16) })
            {
                var pane = new PaneBounds(0, 0, desktop, 2160).Fit(true, frame, 39);
                Screen.width = pane.Width - frame;
                Screen.height = pane.Height - 39;
                string size = $"{Screen.width}x{Screen.height}";
                var normal = session.Lines();
                Draw(normal);
                Check(normal.Count >= 4 && normal.All(Shown) &&
                    GUI.Boxes.All(b => b.y > Screen.height * .58f || b.y + b.height < Screen.height * .42f),
                    size + " walking HUD keeps all prompts off the reticle");

                Live.Set(session, "Detailed", true);
                var help = session.Lines().Append("Simulated extra release row").ToArray();
                Draw(help);
                Check(help.TakeLast(Screen.height < 200 ? 7 : help.Length).All(Shown),
                    size + " F9 help and input diagnostics remain visible");
                Live.Set(session, "Detailed", false);

                picker.Begin();
                picker.Aim(0, 0, WheelItem.Release);
                Draw(session.Lines());
                Check(GUI.Boxes.Count >= 6 && GUI.Boxes.SelectMany((box,i) => GUI.Boxes.Skip(i+1)
                    .Select(other => box.Overlaps(other))).All(overlap => !overlap),
                    size + " Q menu has five separate tiles clear of instructions");

                picker.BeginSockets(hooks);
                ((List<HookSocket>)picker.Sockets).Add(new HookSocket(new Truck(uint.MaxValue, 1), 123, default, 30));
                picker.Cycle(1);
                Draw(session.Lines());
                var slot = GUI.Labels.Single(l => l.Text.Contains("Hook 123"));
                Check(slot.Text.Contains("4294967295") && slot.Text.Contains("behind") && Fits(slot),
                    size + " long truck identity, hook and direction have space");
                Live.Set(picker, "Page", PickerPage.Points);
                var ground = new Target(1, TargetKind.Portable, new Vec(0, 0, 25));
                ((List<Intent>)picker.Points).AddRange(Enumerable.Repeat(new Intent(ActionKind.Clip, default, Target: ground), 128));
                Live.Set(picker, "Index", 127);
                Draw(session.Lines());
                var tag = GUI.Labels.Single(l => l.Text.Contains("Ground anchor"));
                Check(tag.Text.Contains($"{25:0.0} m") && tag.Text.Contains("128/128") && tag.Text.Contains("behind") && Fits(tag),
                    size + " target distance, count and offscreen hint have space");
                picker.Close(hooks);
            }
        }
    }
}
