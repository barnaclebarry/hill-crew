using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Local;
using HillCrew.V1;
using UnityEngine;

namespace Il2Cpp
{
    internal sealed class CarIgnition
    {
        public bool IsEngineStarted { get; set; }
        public bool IsEngineStarting { get; set; }
    }
}

// Capture only the rectangles and strings sent by the production overlay.
namespace UnityEngine
{
    internal static class Screen { public static int width, height; }
    internal enum TextAnchor { MiddleCenter }
    internal readonly record struct Color(float r, float g, float b, float a);
    internal sealed class GUIStyle
    {
        public GUIStyle(GUIStyle _) { }
        public GUIStyle normal => this;
        public Color textColor { get; set; }
        public int fontSize { get; set; }
        public TextAnchor alignment { get; set; }
    }
    internal readonly record struct Rect(float x, float y, float width, float height)
    {
        public bool Inside => x >= 0 && y >= 0 && x + width <= Screen.width && y + height <= Screen.height;
        public bool Overlaps(Rect other) => x < other.x + other.width && other.x < x + width &&
            y < other.y + other.height && other.y < y + height;
    }
    internal static partial class GUI
    {
        public static readonly List<Rect> Boxes = new();
        public static readonly object skin = new { label = new GUIStyle(null) };
        public static readonly List<(Rect Box,string Text,GUIStyle Style)> Labels = new();
        public static void Box(Rect rect, string _) => Boxes.Add(rect);
        public static void Label(Rect rect, string text, GUIStyle style) => Labels.Add((rect,text,style));
    }
    internal sealed class Camera
    {
        public static readonly Camera main = new();
        public object transform;
        public bool Door, Below;
        public object WorldToScreenPoint(object _) => new { x = Screen.width*.4f, y = Screen.height*(Below ? .4f : .5f), z = Door ? 1f : -1f };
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
            var truck = new Truck(1,1);
            session.Host.Bus.Emit(new TruckView(truck,1,default,0));
            session.Host.Bus.Emit(new CrewState(1,Mode.Walking,truck,truck,-1,default));

            void Draw(IReadOnlyList<string> lines)
            {
                GUI.Boxes.Clear();
                GUI.Labels.Clear();
                Live.Call(overlay, "Draw", lines, session);
                if (!GUI.Boxes.All(b => b.Inside) || !GUI.Labels.All(l => l.Box.Inside))
                    throw new Exception($"HUD outside {Screen.width}x{Screen.height}");
                if (picker.Page == PickerPage.Radial) return;
                var marks = GUI.Labels.Where(l => l.Text == "+").ToArray();
                var cross = marks.Last().Box;
                if (marks.Length != 5 || marks.Take(4).Any(l => l.Style.textColor.r > .1f) ||
                    marks.Last().Style.textColor.g < .9f || marks.Any(l => l.Style.fontSize * 1.2f + 4 > l.Box.height) ||
                    cross.x * 2 + cross.width != Screen.width || cross.y * 2 + cross.height != Screen.height)
                    throw new Exception("Missing centered light glyph with dark outline");
                if (GUI.Boxes.Any(b => b.Overlaps(cross))) throw new Exception("HUD covered the reticle");
            }

            static bool Fits((Rect Box,string Text,GUIStyle Style) label)
            {
                var rows = label.Text.Split('\n');
                float font = label.Style.fontSize;
                return GUI.Boxes.Count(b => b == label.Box) == 2 && label.Style.textColor.g >= .9f &&
                    rows.Length * font * 1.2f + 4 <= label.Box.height &&
                    rows.All(line => line.Length * font * .58f <= label.Box.width);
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

                Camera.main.Door=true;
                Live.Set(session,"displayed",new Intent(ActionKind.Board,truck,0));
                Draw(session.Lines());
                var caption=GUI.Labels.Single(l=>l.Text=="Driver P1 away");
                Check(Shown("E   drive") && GUI.Boxes.Where(b=>b!=caption.Box).All(b=>!b.Overlaps(caption.Box)),
                    size+" door occupancy and boarding prompt stay separate and leave the reticle clear");
                Camera.main.Door=false;
                Live.Set(session,"displayed",null);

                Live.Set(session, "Detailed", true);
                var help = session.Lines().Append("Simulated extra release row").ToArray();
                Draw(help);
                Check(help.TakeLast(Screen.height < 200 ? 7 : help.Length).All(Shown),
                    size + " F9 help and input diagnostics remain visible");
                Live.Set(session, "Detailed", false);

                picker.Begin();
                picker.Aim(0, 0, WheelItem.Release);
                Draw(session.Lines());
                var unique = GUI.Boxes.Distinct().ToArray();
                Check(Fits(GUI.Labels.Single(l => l.Text == "> RELEASE <")) && GUI.Boxes.Count == unique.Length + 1 &&
                    unique.Length >= 10 && unique.SelectMany((box,i) => unique.Skip(i+1)
                    .Select(other => box.Overlaps(other))).All(overlap => !overlap),
                    size + " Q has eight separate choices and a center clear of instructions");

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
            var second = new Truck(2,1);
            var bus = session.Host.Bus;
            bus.Emit(new TruckView(second,2,default,0));
            bus.Emit(new CrewState(2,Mode.Walking,second,second,-1,default));
            var boarding = new Intent(ActionKind.Board,second,1);
            Live.Set(session,"displayed",boarding);
            Camera.main.Door=true;
            foreach(var (w,h) in new[] {(768,432),(960,540),(1280,720),(1920,1080)})
            foreach(bool below in new[] {true,false})
            {
                Screen.width=w;
                Screen.height=h;
                Camera.main.Below=below;
                foreach(var extra in new[] {0,1,2})
                {
                    var rows=session.Lines().Concat(Enumerable.Repeat("Hold H   push vehicle",extra)).ToArray();
                    Draw(rows);
                    var caption=GUI.Labels.Single(l=>l.Text=="Passenger empty").Box;
                    Check(rows.All(Shown) && GUI.Boxes.Where(b=>b!=caption).All(b=>
                        b.y>=h*.11f && b.y+b.height<=h*.81f && !b.Overlaps(caption)),
                        $"{w}x{h} contextual prompts leave the compass, passenger label and tilt gauges clear");
                }
            }
            Camera.main.Door=false;
            Check(session.UsePrompt=="E   take P2 passenger seat" &&
                session.SeatStatus(second)=="Driver P2 away   /   Passenger empty",
                "the prompt does not promise a driver while the owner is on foot");
            Live.Set(session,"pendingSeat",boarding);
            Live.Set(session,"seatDeadline",2400L);
            var request = new Request(bus.Current.Epoch,1,4,boarding);
            bus.Emit(new Decision(request with { Epoch=0 },false,"old rejection"));
            bus.Emit(new Decision(request with { Sender=2 },false,"other player"));
            Check(session.SeatStatus(second).Contains("Passenger switching"),
                "an old or unrelated rejection cannot clear the current switch");
            bus.Emit(new Decision(request,false,"not available"));
            Check(session.SeatStatus(second).Contains("Passenger empty"),"rejection restores the confirmed caption");
            Live.Set(session,"pendingSeat",boarding);
            Live.Set(session,"last",2401L);
            Check(session.SeatStatus(second).Contains("Passenger empty"),"lost replies cannot leave a permanent switch");
            bus.Emit(new CrewState(3,Mode.Riding,new Truck(3,1),second,1,default));
            Check(session.Offered==null,"a competing actual occupant removes the stale E prompt");
            bus.Emit(new TruckLost(second));
            Check(session.SeatStatus(second)=="","losing the observed truck removes its HUD label");
            bus.Emit(new CrewState(1,Mode.Driving,truck,truck,0,default));
            bus.Emit(new ExitCheck(truck,0,false,default));
            session.PreviewEmergencyExit=()=>new Vec(2,0,0);
            session.TryEmergencyExit=()=>throw new Exception("drawing a preview attempted to exit");
            foreach(bool visible in new[]{true,false})
            {
                Camera.main.Door=visible;
                GUI.Boxes.Clear();
                GUI.Labels.Clear();
                Live.Call(overlay,"Draw",new[]{session.ExitPrompt},session);
                var label=GUI.Labels.Single(l=>l.Text.StartsWith("SAFE EXIT"));
                Check(Shown("Hold E for safe exit") && label.Text==(visible?"SAFE EXIT":"SAFE EXIT / behind") &&
                    GUI.Labels.Any(l=>l.Text=="+")==visible && GUI.Boxes.Where(b=>b!=label.Box).All(b=>!b.Overlaps(label.Box)),
                    visible ? "the safe exterior point is marked separately from its hold prompt" :
                        "an exit behind the car gives a direction without a false on-screen target");
            }
        }
    }
}
