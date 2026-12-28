#if HILLCREW_PANE_TEST
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Behavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior;

// The test assembly has no user32 imports or real Unity device calls.
namespace UnityEngine
{
    internal static class Application
    {
        internal static bool runInBackground, isFocused;
    }
}
namespace UnityEngine.InputSystem
{
    internal sealed class InputSettings
    {
        public enum BackgroundBehavior { ResetAndDisableNonBackgroundDevices, ResetAndDisableAllDevices, IgnoreFocus }
        public Behavior backgroundBehavior;
    }
    internal static class InputSystem { public static InputSettings settings; }
}

namespace HillCrew.Local
{
    internal sealed class PaneWindow
    {
        public static PaneWindow Last;
        public PaneWindow(bool host) { Host = host; Last = this; }
        public bool Host, Foreground, Allow, Error;
        public int Generation, Calls;
        public bool Attach() => Error ? throw new InvalidOperationException() : Generation > 0;
        public bool Arrange() { Calls++; return Allow; }
    }

    internal static class Program
    {
        private static int count;
        private static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            count++;
        }

        public static void Main()
        {
            foreach (var work in new[] {
                new PaneBounds(0, 0, 1920, 1040), new PaneBounds(48, 0, 1317, 768),
                new PaneBounds(-3840, -35, 3840, 2112), new PaneBounds(3, 44, 5120, 900),
                new PaneBounds(0, 0, 1024, 1340) })
            {
                foreach (var (fw, fh) in new[] { (0, 0), (16, 39), (28, 63) })
                {
                    var left = work.Fit(true, fw, fh);
                    var right = work.Fit(false, fw, fh);
                    Check(left.X >= work.X && right.X + right.Width <= work.X + work.Width, "side margins");
                    Check(left.X + left.Width < right.X, "separate windows");
                    Check(left.Height > fh && left.Width > fw && left.Height == right.Height && left.Width == right.Width,
                        "equal room");
                    Check(left.Y == right.Y && left.Y >= work.Y && left.Y + left.Height <= work.Y + work.Height,
                        "taskbar clear");
                    Check((left.Height - fh) * 16 == (left.Width - fw) * 9, "client aspect");
                }
            }
            var trip=Guid.NewGuid();
            foreach (var count in new[]{2,3,4})
            {
                string[] names={"Host","Guest","Third","Fourth"};
                string size=count==2 ? null : count.ToString();
                var server=new FieldRoster(trip,"Host",size,true);
                var participants=new HashSet<string>();
                var occupied=new List<PaneBounds>();
                for (int i=0; i<count; i++)
                {
                    var role=new FieldRoster(trip,names[i],size,true);
                    Check(role.Position==i && role.Host==(i==0) && role.LocalIndex==server.Capacity-i-1,
                        "one local slot per input owner");
                    var cell=new PaneBounds(10,12,1920,1040).Tile(count,i,i==0,16,39);
                    Check(cell.Width>16 && cell.Height>39,"visible slot");
                    var large=new PaneBounds(10,12,3840,2080);
                    var before=large.Tile(count,i,i==0,16,39);
                    var timed=large.Tile(count,i,i==0,16,39,true);
                    Check(count==4 ? timed.Width==784 && timed.Height==471 &&
                        timed.X>=before.X && timed.Y>=before.Y && timed.X+timed.Width<=before.X+before.Width &&
                        timed.Y+timed.Height<=before.Y+before.Height : timed==before,"timed four-window layout");
                    var small=new PaneBounds(0,0,1280,680);
                    Check(small.Tile(count,i,i==0,16,39)==small.Tile(count,i,i==0,16,39,true),"no enlargement");
                    foreach (var old in occupied)
                        Check(old.X+old.Width<=cell.X || cell.X+cell.Width<=old.X ||
                            old.Y+old.Height<=cell.Y || cell.Y+cell.Height<=old.Y,"no overlap");
                    occupied.Add(cell);
                    if (i==0) continue;
                    var key=Convert.ToHexString(role.Participant(i));
                    Check(key==Convert.ToHexString(server.Participant(i)) && participants.Add(key),
                        "matching distinct per-trip identities");
                }
            }
            foreach (var item in new[]{ ("Third",(string)null,true),("Fourth","3",true),
                ("Host","4",false),("Guest","5",true),("Unknown","3",true) })
            {
                bool denied=false;
                try { _=new FieldRoster(trip,item.Item1,item.Item2,item.Item3); }
                catch (System.IO.InvalidDataException) { denied=true; }
                catch (ArgumentOutOfRangeException) { denied=true; }
                Check(denied,"reject a missing slot or unarmed roster");
            }
            Check(default(PaneBounds).Fit(true, 0, 0) == default, "empty work area");
            var bounds = new PaneBounds(0, 0, 1920, 1040);
            Check(bounds.Fit(true, -1, 39) == default && bounds.Fit(false, 16, 1200) == default, "bad frame");

            var log = new List<string>();
            InputSystem.settings = new() { backgroundBehavior = Behavior.IgnoreFocus };
            using var panes = new FieldPanes(true, log.Add);
            var window = PaneWindow.Last;
            Application.isFocused = true;
            panes.Update(1);
            Check(window.Host && !panes.Focused && window.Calls == 0, "no window yet");
            Check(Application.runInBackground && InputSystem.settings.backgroundBehavior == Behavior.ResetAndDisableAllDevices,
                "keep running, release input");
            window.Generation++;
            window.Foreground = true;
            panes.Update(501);
            Check(panes.Focused && panes.IsForeground() && window.Calls == 0, "both focus checks match");
            window.Foreground = false;
            Check(!panes.IsForeground(), "focus veto does not wait until the next update");
            panes.Update(502);
            Check(!panes.Focused, "foreground loss immediate");
            window.Foreground = true;
            Application.isFocused = false;
            panes.Update(503);
            Check(!panes.Focused, "Unity focus loss immediate");
            panes.Update(2001);
            Check(window.Calls == 1, "layout waits for launch resolution");
            window.Allow = true;
            panes.Update(2501);
            panes.Update(5001);
            Check(window.Calls == 2, "retry then stop moving window");
            window.Generation++;
            panes.Update(6001);
            panes.Update(7501);
            Check(window.Calls == 3, "recreated window");
            panes.Dispose();
            panes.Update(9001);
            Check(!panes.Focused && !Application.runInBackground && InputSystem.settings.backgroundBehavior == Behavior.IgnoreFocus,
                "restored at disposal");

            InputSystem.settings = null;
            Application.runInBackground = true;
            using var second = new FieldPanes(false, log.Add);
            window = PaneWindow.Last;
            window.Error = true;
            log.Clear();
            second.Update(1);
            second.Update(501);
            Check(!window.Host && log.Count == 1 && !second.Focused, "guest window unavailable");
            InputSystem.settings = new();
            second.Update(1001);
            Check(InputSystem.settings.backgroundBehavior == Behavior.ResetAndDisableAllDevices, "late settings");
            InputSystem.settings.backgroundBehavior = Behavior.IgnoreFocus;
            second.Dispose();
            Check(Application.runInBackground && InputSystem.settings.backgroundBehavior == Behavior.IgnoreFocus,
                "preserve other changes");
            InputSystem.settings.backgroundBehavior = Behavior.ResetAndDisableAllDevices;
            using (var automated = new FieldPanes(true, log.Add, exercise: true))
            {
                Application.isFocused = false;
                automated.Update(1);
                Check(!automated.Focused && InputSystem.settings.backgroundBehavior == Behavior.IgnoreFocus,
                    "explicit route can send in-process inputs without pretending to own focus");
            }
            Check(InputSystem.settings.backgroundBehavior == Behavior.ResetAndDisableAllDevices,
                "restore exercise input policy");
            Console.WriteLine($"PASS {count} pane layout, focus, input policy and disposal checks.");
        }
    }
}
#endif
