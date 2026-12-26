using System;
using System.Collections.Generic;
using System.Linq;

namespace HillCrew.Host;

internal sealed class UnityOverlay
{
    private readonly Type gui = Live.TypeOf("UnityEngine.GUI");
    private readonly Type screen = Live.TypeOf("UnityEngine.Screen");
    private readonly Type rect = Live.TypeOf("UnityEngine.Rect");
    private readonly Type color = Live.TypeOf("UnityEngine.Color");
    private readonly Type style = Live.TypeOf("UnityEngine.GUIStyle");
    private readonly Type events = Live.TypeOf("UnityEngine.Event");
    private object text, title;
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

    public void Draw(IReadOnlyList<string> lines)
    {
        if (!Available || lines.Count == 0) return;
        var evt = Live.Get(Live.Get(events, "current"), "type");
        // Unity declares Repaint and repaint with the same value. Enum.ToString can choose either.
        if (evt != null && !string.Equals(evt.ToString(), "Repaint", StringComparison.OrdinalIgnoreCase)) return;
        int w = Live.Get(screen, "width") as int? ?? 1280;
        int h = Live.Get(screen, "height") as int? ?? 720;
        int font = Math.Clamp(h / 64, 13, 24);
        float row = font * 1.5f, margin = font * 1.5f;
        float width = Math.Min(w - 2 * margin, Math.Clamp(lines.Max(x => x.Length) * font * .58f + 2 * margin, 340f, 1050f));
        float height = (lines.Count + 1) * row;
        float top = Math.Max(margin, h * .82f - height);
        if (width < 100 || top + height > h) return;
        if (priorFont != font)
        {
            priorFont = font;
            text = LabelStyle(font, .96f, .96f, .92f);
            title = LabelStyle(font, 1f, .78f, .37f);
        }
        Live.Invoke(gui, "Box", out _, Area(margin, top, width, height), "");
        for (int i = 0; i < lines.Count; ++i)
        {
            var box = Area(margin * 1.6f, top + (.43f + i) * row, width - 1.2f * margin, row + 2);
            var chosen = i == 0 ? title : text;
            if (chosen != null && Live.Invoke(gui, "Label", out _, box, lines[i], chosen)) continue;
            if (!Live.Invoke(gui, "Label", out _, box, lines[i]))
                throw new MissingMethodException("Unity GUI.Label is unavailable.");
        }
    }
}
