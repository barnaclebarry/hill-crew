using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Host;

internal sealed class UnityOverlay
{
    private readonly Type gui = Live.TypeOf("UnityEngine.GUI");
    private readonly Type screen = Live.TypeOf("UnityEngine.Screen");
    private readonly Type rect = Live.TypeOf("UnityEngine.Rect");
    private readonly Type color = Live.TypeOf("UnityEngine.Color");
    private readonly Type style = Live.TypeOf("UnityEngine.GUIStyle");
    private readonly Type events = Live.TypeOf("UnityEngine.Event");
    private object text, title, center, highlight, shadow;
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
        float height = priorFont * 2.5f;
        var box = Area(x - width/2,y - height/2,width,height);
        Live.Invoke(gui,"Box",out _,box,"");
        Write(box,value,selected ? highlight : center);
    }

    private void Marker(float x, float y, string mark, bool active)
    {
        float s = priorFont * 2;
        Write(Area(x-s/2+1,y-s/2+1,s,s),mark,shadow);
        Write(Area(x-s/2,y-s/2,s,s),mark,active ? highlight : center);
    }

    private void Equipment(GameSession session, float width, float height)
    {
        var picker = session.Picker;
        float x = width/2, y = height/2;
        if (picker.Page == PickerPage.Radial)
        {
            float length = Math.Min(width * .29f,priorFont * 9f);
            float rise = Math.Min(height * .16f,priorFont * 5.5f);
            void Sector(float left, float top, WheelItem item, string name)
            {
                bool active = picker.Sector == item;
                Tile(left,top,length,active ? "> " + name + " <" : name,active);
            }
            Sector(x,y-rise,WheelItem.Winch,"WINCH");
            Sector(x+length,y,WheelItem.Tools,"TOOLS");
            Sector(x,y+rise,WheelItem.Release,"RELEASE");
            Sector(x-length,y,WheelItem.Back,"BACK");
            Tile(x,y,length*.7f,session.Control(LocalButton.Menu),false);
            return;
        }
        if (!session.ShowCrosshair) return;
        if (!picker.Open)
        {
            Marker(x,y,"+",session.Offered.HasValue);
            return;
        }
        var camera = Live.Get(Live.TypeOf("UnityEngine.Camera"),"main");
        int shown = 0;
        string direction = "";
        void Mark(int i)
        {
            Vec at = picker.Page==PickerPage.Sockets ? picker.Sockets[i].World : picker.Points[i].Target.World;
            if (!Live.TryPosition(Live.Call(camera,"WorldToScreenPoint",Live.Vector(at)),out var pos)) return;
            bool current = i==picker.Index;
            if (pos.Z<=0 || pos.X<10 || pos.Y<10 || pos.X>width-10 || pos.Y>height-10)
            {
                if (current) direction = pos.Z<=0 ? "   /   behind" : pos.X<10 ? "   /   left" :
                    pos.X>width-10 ? "   /   right" : pos.Y<10 ? "   /   below" : "   /   above";
                return;
            }
            Marker(pos.X,height-pos.Y,current ? "[+]" : "o",current);
            shown++;
        }
        for (int i=0;i<Math.Min(picker.Count,64) && shown<20;++i) if (i!=picker.Index) Mark(i);
        if (picker.Index>=0 && picker.Index<picker.Count) Mark(picker.Index);
        string identity = picker.Socket is { } socket ? $"{session.TruckLabel(socket.Truck)}   /   Hook {socket.Index}" :
            picker.Point is { } point ? point.Target.Kind==TargetKind.Tree ? "Tree" : "Ground anchor" :
            picker.Page==PickerPage.Points ? "No reachable anchor" : "No free winch";
        string count = picker.Index<0 ? "" : session.PickerDistanceM is float metres ?
            $"   {metres:0.0} m   {picker.Index+1}/{picker.Count}" : $"     {picker.Index+1} / {picker.Count}";
        Tile(x,Math.Max(2*priorFont,height*.14f),Math.Min(width*.88f,priorFont*26f),identity+count+direction,true);
        Marker(x,y,"+",false);
    }

    public void Draw(IReadOnlyList<string> lines, GameSession session = null)
    {
        if (!Available || lines.Count == 0 && session?.ShowCrosshair != true) return;
        var evt = Live.Get(Live.Get(events, "current"), "type");
        // Unity declares Repaint and repaint with the same value. Enum.ToString can choose either.
        if (evt != null && !string.Equals(evt.ToString(), "Repaint", StringComparison.OrdinalIgnoreCase)) return;
        int w = Live.Get(screen, "width") as int? ?? 1280;
        int h = Live.Get(screen, "height") as int? ?? 720;
        int font = Math.Clamp(h / 64, 13, 24);
        float row = font * 1.5f, margin = font * 1.5f;
        float width = Math.Min(w - 2 * margin, Math.Clamp((lines.Count==0 ? 0 : lines.Max(x => x.Length)) * font * .58f + 2 * margin, 340f, 1050f));
        float height = (lines.Count + 1) * row;
        float top = Math.Max(margin, h * .82f - height);
        if (width < 100 || top + height > h) return;
        if (priorFont != font)
        {
            priorFont = font;
            text = LabelStyle(font, .96f, .96f, .92f);
            title = LabelStyle(font, 1f, .78f, .37f);
            center = Centered(font, .96f, .96f, .92f);
            highlight = Centered(font+1, 1f, .8f, .34f);
            shadow = Centered(font+1, .02f, .02f, .02f);
        }
        if (session!=null) Equipment(session,w,h);
        if (lines.Count == 0) return;
        Live.Invoke(gui, "Box", out _, Area(margin, top, width, height), "");
        for (int i = 0; i < lines.Count; ++i)
        {
            var box = Area(margin * 1.6f, top + (.43f + i) * row, width - 1.2f * margin, row + 2);
            Write(box,lines[i],i == 0 ? title : text);
        }
    }
}
