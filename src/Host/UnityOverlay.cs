using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Host;

internal sealed partial class UnityOverlay : IDisposable
{
    private readonly WinchRings rings = new();
    public void Dispose() => rings.Dispose();
    private readonly Type gui = Live.TypeOf("UnityEngine.GUI");
    private readonly Type screen = Live.TypeOf("UnityEngine.Screen");
    private readonly Type rect = Live.TypeOf("UnityEngine.Rect");
    private readonly Type color = Live.TypeOf("UnityEngine.Color");
    private readonly Type style = Live.TypeOf("UnityEngine.GUIStyle");
    private readonly Type events = Live.TypeOf("UnityEngine.Event");
    private object text, title, center, highlight, shadow;
    private object cross, ready, outline;
    private readonly object[] reticle = new object[5];
    private float centerX, centerY, centerYForRings;
    private int priorFont;

    public bool Available => gui != null && rect != null;
    private object Area(float x, float y, float width, float height) =>
        Activator.CreateInstance(rect, x, y, width, height);

    private object LabelStyle(int font, float red, float green, float blue)
    {
        var basic = Live.Get(Live.Get(gui, "skin"), "label");
        if (basic == null || style == null || color == null || style.GetConstructor(new[] { style }) == null) return null;
        var label = Activator.CreateInstance(style, basic);
        Live.Set(label, "fontSize", font);
        Live.Set(label, "richText", false);
        Live.Set(label, "wordWrap", false);
        var normal = Live.Get(label, "normal");
        Live.Set(normal, "textColor", Activator.CreateInstance(color, red, green, blue, 1f));
        return label;
    }

    private object Centered(int font, float r, float g, float b)
    {
        var label = LabelStyle(font,r,g,b);
        var anchors = Live.TypeOf("UnityEngine.TextAnchor");
        if (label != null && anchors != null) Live.Set(label,"alignment",Enum.Parse(anchors,"MiddleCenter"));
        return label;
    }

    private void Write(object box, string value, object chosen)
    {
        if (chosen != null && Live.Invoke(gui,"Label",out _,box,value,chosen)) return;
        if (!Live.Invoke(gui,"Label",out _,box,value)) throw new MissingMethodException("Unity GUI.Label is unavailable.");
    }

    private void Tile(float x, float y, float width, string value, bool selected)
    {
        float height = priorFont * (value.Contains('\n') ? 3.75f : 2.5f);
        var box = Area(x - width/2,y - height/2,width,height);
        Live.Invoke(gui,"Box",out _,box,"");
        // A second pass darkens only the selected translucent tile over bright sky.
        if (selected) Live.Invoke(gui,"Box",out _,box,"");
        Write(box,value,selected ? highlight : center);
    }

    private void Crosshair(float x, float y, bool active)
    {
        if (x != centerX || y != centerY)
        {
            centerX = x;
            centerY = y;
            float r = priorFont + 2;
            object At(float dx, float dy) => Area(x-r+dx, y-r+dy, 2*r, 2*r);
            reticle[0] = At(-1,0);
            reticle[1] = At(1,0);
            reticle[2] = At(0,-1);
            reticle[3] = At(0,1);
            reticle[4] = At(0,0);
        }
        if (outline != null)
            for (int i=0; i<4; ++i) Write(reticle[i], "+", outline);
        Write(reticle[4], "+", active ? ready : cross);
    }

    private bool Marker(float x, float y, RingStyle state, float opacity)
    {
        bool active = state == RingStyle.Aimed;
        // The stock 34-unit icon measured 22.1 pixels at a 702px field height.
        float s = Math.Clamp(centerYForRings*2*34f/1080f,16,56) * (active ? 1.26f : 1);
        if (rings.Draw(Area(x-s/2,y-s/2,s,s),state,opacity)) return true;
        string mark = active ? "[+]" : "o";
        Write(Area(x-s/2+1,y-s/2+1,s,s),mark,shadow);
        Write(Area(x-s/2,y-s/2,s,s),mark,active ? highlight : center);
        return false;
    }

    // A glove can be close to a point outside the camera frustum. Use the
    // exact same projection for the E prompt and the visible circle.
    internal static bool CanAim(Vec world)
    {
        var camera=Live.Get(Live.TypeOf("UnityEngine.Camera"),"main");
        var screen=Live.TypeOf("UnityEngine.Screen");
        return Project(camera,world,Live.Get(screen,"width") as int? ?? 1280,
            Live.Get(screen,"height") as int? ?? 720,out _);
    }

    private static bool Project(object camera,Vec world,float width,float height,out Vec point) =>
        Live.TryPosition(Live.Call(camera,"WorldToScreenPoint",Live.Vector(world)),out point) &&
        InView(point,width,height);

    private static bool InView(Vec p,float width,float height)
    {
        float edge = Math.Clamp(height*34f/1080f,16,56)*.65f;
        return float.IsFinite(p.Z) && p.Z > 0 && p.X>=edge && p.Y>=edge &&
            p.X<=width-edge && p.Y<=height-edge;
    }

    private bool Door(GameSession session,float width,float height)
    {
        var tag=session.DoorLabel;
        var spot=session.EmergencySpot;
        if(!tag.HasValue && !spot.HasValue) return false;
        var camera=Live.Get(Live.TypeOf("UnityEngine.Camera"),"main");
        var location=spot??tag.Value.Point;
        string text=tag?.Text??"SAFE EXIT";
        if(!Project(camera,location,width,height,out var point))
        {
            if(!spot.HasValue || !float.IsFinite(point.X) || !float.IsFinite(point.Y)) return false;
            float edge=Math.Clamp(height*34f/1080f,16,56)*.65f;
            text+=point.Z<=0 ? " / behind" : point.X<edge ? " / left" :
                point.X>width-edge ? " / right" : point.Y<edge ? " / below" : " / above";
        }
        else if(spot.HasValue)
        {
            float r=priorFont+2;
            Write(Area(Math.Clamp(point.X-r,0,width-2*r),Math.Clamp(height-point.Y-r,0,height-2*r),2*r,2*r),"+",ready);
        }
        float size=(text.Length*.62f+2)*priorFont;
        if(size>width || 9*priorFont>height) return false;
        // Follow the projected handle horizontally and keep the label on
        // its side of the reticle in the gap between the two HUD panels.
        float x=Math.Clamp(point.X,size/2,width-size/2);
        float y=height/2+(point.Y>=height/2 ? -3 : 3)*priorFont;
        if(spot.HasValue && Math.Abs(y-height+point.Y)<3*priorFont) y=height-y;
        Tile(x,y,size,text,false);
        return true;
    }

    private void Equipment(GameSession session, float width, float height, float rise)
    {
        var picker = session.Picker;
        float x = width/2, y = height/2;
        session.BeginRingPaint();
        if (picker.Page == PickerPage.Radial)
        {
            if(session.StockWheelVisible) return;
            float length = Math.Min(width * .305f,priorFont * 10f);
            void Sector(float left, float top, WheelItem item, string name)
            {
                bool active = picker.Sector == item;
                bool available=session.WheelAvailable(item);
                Tile(left,top,length,!available ? "- " + name : active ? "> " + name + " <" : name,active && available);
            }
            for(int i=0;i<8;i++)
            {
                var item=picker.Order[i];
                int dx=i is 1 or 2 or 3 ? 1 : i is 5 or 6 or 7 ? -1 : 0;
                int dy=i is 7 or 0 or 1 ? -1 : i is 3 or 4 or 5 ? 1 : 0;
                Sector(x+dx*(length+1),y+dy*rise,item,item==WheelItem.Compendium ? "JOURNAL" : item.ToString().ToUpperInvariant());
            }
            if(picker.Sector is WheelItem.Back or WheelItem.Release)
                Sector(x,y,picker.Sector,picker.Sector.ToString().ToUpperInvariant());
            else Tile(x,y,length*.7f,session.Control(LocalButton.Menu),false);
            return;
        }
        if (!session.ShowCrosshair) return;
        var camera = Live.Get(Live.TypeOf("UnityEngine.Camera"),"main");
        centerYForRings = height*.5f;
        if (!picker.Open)
        {
            int countDrawn=0;
            bool Render(Intent candidate, RingStyle style, float opacity)
            {
                if (!Project(camera,candidate.Target.World,width,height,out var point)) return false;
                bool drawn=Marker(point.X,height-point.Y,style,opacity);
                session.NoteRing(candidate,style,drawn,point);
                return true;
            }
            var aimed=session.Offered;
            var visible=session.VisibleRings;
            for(int i=0;i<visible.Count && countDrawn<24;++i)
            {
                var cue=visible[i];
                if (aimed.HasValue && InteractionTarget.Same(aimed.Value,cue.Intent)) continue;
                if (Render(cue.Intent,cue.WithinReach ? RingStyle.Ready : RingStyle.Guide,cue.Opacity))
                    ++countDrawn;
            }
            if (aimed is { Kind: ActionKind.TakeHook or ActionKind.Clip } selected)
                Render(selected,RingStyle.Aimed,1);
            Crosshair(x,y,session.Offered.HasValue);
            return;
        }
        int shown = 0;
        string direction = "";
        void Mark(int i)
        {
            Vec at = picker.Page==PickerPage.Sockets ? picker.Sockets[i].World : picker.Points[i].Target.World;
            if (!Live.TryPosition(Live.Call(camera,"WorldToScreenPoint",Live.Vector(at)),out var pos)) return;
            bool current = i==picker.Index;
            if (!InView(pos,width,height))
            {
                if (current) direction = pos.Z<=0 ? "   /   behind" : pos.X<10 ? "   /   left" :
                    pos.X>width-10 ? "   /   right" : pos.Y<10 ? "   /   below" : "   /   above";
                return;
            }
            var style=current ? RingStyle.Aimed : RingStyle.Ready;
            bool drawn=Marker(pos.X,height-pos.Y,style,1);
            var identity=picker.Page==PickerPage.Sockets
                ? new Intent(ActionKind.TakeHook,picker.Sockets[i].Truck,Target:picker.Sockets[i].Pickup)
                : picker.Points[i];
            session.NoteRing(identity,style,drawn,pos);
            shown++;
        }
        for (int i=0;i<Math.Min(picker.Count,64) && shown<20;++i) if (i!=picker.Index) Mark(i);
        if (picker.Index>=0 && picker.Index<picker.Count) Mark(picker.Index);
        string identity = picker.Socket is { } socket ? $"{session.TruckLabel(socket.Truck)}   /   Hook {socket.Index}" :
            picker.Point is { } point ? session.DestinationName(point.Target) :
            picker.Page==PickerPage.Points ? "No reachable anchor" : "No free winch";
        string count = picker.Index<0 ? "" : session.PickerDistanceM is float metres ?
            $"   {metres:0.0} m   {picker.Index+1}/{picker.Count}" : $"     {picker.Index+1} / {picker.Count}";
        string target = identity + count + direction;
        float needed = target.Length * (priorFont + 1) * .62f + 2 * priorFont;
        float available = width - 2 * priorFont;
        if (needed > available && count.Length > 0)
            target = identity + "\n" + (count + direction).TrimStart();
        Tile(x,Math.Max(2*priorFont,height*.14f),Math.Min(available,Math.Max(needed,priorFont*26f)),target,true);
        Crosshair(x,y,false);
    }

    public void Draw(IReadOnlyList<string> lines, GameSession session = null)
    {
        if (!Available || lines.Count == 0 && session?.ShowCrosshair != true && session?.EmergencySpot==null &&
            session?.MapOpen!=true && session?.Picker.Open!=true) return;
        var evt = Live.Get(Live.Get(events, "current"), "type");
        // Unity declares Repaint and repaint with the same value. Enum.ToString can choose either.
        if (evt != null && !string.Equals(evt.ToString(), "Repaint", StringComparison.OrdinalIgnoreCase)) return;
        int w = Live.Get(screen, "width") as int? ?? 1280;
        int h = Live.Get(screen, "height") as int? ?? 720;
        if (w < 100 || h < 100) return;
        int font = Math.Clamp(h / 64, Math.Clamp((h + 12) / 24, 9, 13), 24);
        if (priorFont != font)
        {
            priorFont = font;
            text = LabelStyle(font, .96f, .96f, .92f);
            title = LabelStyle(font, 1f, .78f, .37f);
            center = Centered(font, .96f, .96f, .92f);
            highlight = Centered(font+1, 1f, .92f, .56f);
            shadow = Centered(font+1, .02f, .02f, .02f);
            cross = Centered(font+4, 1f, 1f, 1f);
            ready = Centered(font+4, 1f, .92f, .56f);
            outline = Centered(font+4, .02f, .02f, .02f);
        }
        float rise = session?.Picker.Page == PickerPage.Radial ? Math.Min(h * .16f, font * 5.5f) : 0;
        if (session?.MapOpen==true && !session.Picker.Open) DrawMap(session,w,h);
        if (session!=null) Equipment(session,w,h,rise);
        bool tag = session!=null && Door(session,w,h);
        if (lines.Count == 0) return;

        // Keep a clear band for the reticle or wheel, even in a short paired window.
        float row = font * 1.5f, edge = Math.Min(row, h * .015f), clear = tag ? font*4.5f : rise + row;
        int capacity = (int)((h / 2f - clear - 2 * edge) / row);
        if (capacity <= 0) return;
        int count = Math.Min(lines.Count, 2 * capacity);
        int above = count > capacity ? count / 2 : 0;
        void Panel(int start, int rows, float top)
        {
            int longest = 0;
            for (int i = start; i < start + rows; ++i) longest = Math.Max(longest, lines[i].Length);
            float width = Math.Min(w - 2 * edge, Math.Max(340f, longest * font * .58f + 2 * edge));
            Live.Invoke(gui, "Box", out _, Area(edge, top, width, rows * row + edge), "");
            for (int i = 0; i < rows; ++i)
            {
                var box = Area(2 * edge, top + edge / 2 - 1 + i * row, width - 2 * edge, row + 2);
                string line = lines[start+i];
                if (line.Length * font * .58f > w - 4 * edge)
                    line = string.Join(" ", line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                Write(box, line, start+i == 0 ? title : text);
            }
        }
        // On the smallest panes keep the heading and the F9 reference when both panels are full.
        if (count < lines.Count && session?.Detailed == true)
            lines = lines.Take(1).Concat(lines.TakeLast(count - 1)).ToArray();
        // Reserve the stock compass and tilt gauges. Use the same middle gap
        // with or without a door label so aiming at a handle does not shift the panel.
        if (session?.Picker.Open != true)
        {
            float gap = Math.Max(h * .10f, font * 4.5f);
            int lower = (int)((h * .30f - gap - edge) / row);
            int upper = (int)((h * .38f - gap - edge) / row);
            if (lower >= 0 && count <= lower + upper)
            {
                int top = count <= lower ? 0 : count <= upper ? count : count - lower;
                if (top > 0) Panel(0, top, h * .12f);
                if (top < count) Panel(top, count - top, h * .80f - (count - top) * row - edge);
                return;
            }
        }
        if (above > 0) Panel(0, above, edge);
        float bottomHeight = (count - above) * row + edge;
        float preferred = Math.Max(h * .62f, h * .82f - bottomHeight);
        Panel(above, count - above, Math.Clamp(preferred, h / 2f + clear, h - edge - bottomHeight));
    }
}
