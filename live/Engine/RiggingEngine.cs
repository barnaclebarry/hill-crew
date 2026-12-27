#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Lab;

/// <summary>Owns a private native hook port and two empty position fixtures.
/// No scene searches, physics queries, player actions or live bus subscriptions.</summary>
public sealed class RiggingEngine : IEngineCase
{
    private static readonly (string Id, string Detail)[] checks =
    {
        ("engine-rig-pickup", "Nearest socket selected and three 64px UI ring textures uploaded"),
        ("engine-rig-carry", "One carried cable, sag, world vertices and shared material verified"),
        ("engine-rig-retarget", "Moving hand and portable preview reused the same cable renderer"),
        ("engine-rig-blocked", "Obstruction removed target and kept orange hand line beside second rope"),
        ("engine-rig-hide", "First rope destroyed independently while second remained active"),
        ("engine-rig-cleanup", "All owned Unity objects, renderers and material destroyed after clear")
    };

    private readonly List<object> tracked = new();
    private readonly List<object> toys = new();
    private CrewBus? bus;
    private IHookPort port = null!;
    private object renderer = null!, hand = null!, material = null!;
    private object rope = null!, other = null!;
    private HookSocket socket;
    private int stage, nextFrame;
    private bool warned, cleared, disposed;

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException();
    }

    private static bool Exists(object value) =>
        Live.Call(Live.TypeOf("UnityEngine.Object"), "op_Implicit", value) is true;

    private static bool Destroyed(object value) =>
        Live.Call(Live.TypeOf("UnityEngine.Object"), "op_Implicit", value) is false;

    private static bool Near(object actual, float expected) =>
        actual is float v && MathF.Abs(v - expected) < .001f;

    private static bool At(object value, Vec p) => Live.TryPosition(value, out var v) &&
        MathF.Abs(v.X - p.X) < .001f && MathF.Abs(v.Y - p.Y) < .001f && MathF.Abs(v.Z - p.Z) < .001f;

    private object Toy(string label)
    {
        var go = Activator.CreateInstance(Live.TypeOf("UnityEngine.GameObject"), label)!;
        toys.Add(go);
        tracked.Add(go);
        Require(Exists(go));
        return Live.Get(go, "transform");
    }

    private static Vec Move(object transform, Vec position)
    {
        Require(Live.Set(transform, "position", Live.Vector(position)));
        object read = Live.Get(transform, "position");
        Require(At(read, position));
        return Live.Position(read);
    }

    private IDictionary Ropes => (IDictionary)Live.Get(renderer, "ropes");
    private object Stroke(int player, string field) => Live.Get(Ropes[player], field);

    // Inspect the production port's private strokes, then verify the actual Unity components.
    private object Inspect(object stroke, float width)
    {
        var go = Live.Get(stroke, "Owner");
        var line = Live.Get(stroke, "Renderer");
        Require(Exists(go) && Exists(line) && Live.Get(go, "activeInHierarchy") is true &&
            Live.Same(Live.Component(go, Live.TypeOf("UnityEngine.LineRenderer")), line) &&
            Live.Get(line, "enabled") is true && Live.Get(line, "useWorldSpace") is true &&
            Live.Get(line, "positionCount") is 13 && Near(Live.Get(line, "startWidth"), width) &&
            Near(Live.Get(line, "endWidth"), width) && Live.Same(Live.Get(line, "sharedMaterial"), material));
        tracked.Add(go);
        tracked.Add(line);
        return line;
    }

    private static void Color(object line, float red, float green, float blue)
    {
        foreach (string key in new[] { "startColor", "endColor" })
        {
            var c = Live.Get(line, key);
            Require(Live.Get(c, "r") is float r && MathF.Abs(r - red) < .01f &&
                Live.Get(c, "g") is float g && MathF.Abs(g - green) < .01f &&
                Live.Get(c, "b") is float b && MathF.Abs(b - blue) < .01f && Near(Live.Get(c, "a"), 1f));
        }
    }

    private static void Path(object line, HookLine preview)
    {
        Span<Vec> vertices = stackalloc Vec[13];
        preview.Sample(vertices);
        for (int i = 0; i < vertices.Length; ++i)
            Require(At(Live.Call(line, "GetPosition", i), vertices[i]));
        Require(vertices[6].Y < (preview.Socket.World.Y + preview.Hand.World.Y) * .5f - .05f);
    }

    private void Pickup()
    {
        bus = new CrewBus(new Frame(1,1,true,0,0), (_,_) => warned = true);
        var type = typeof(IHookPort).Assembly.GetType("HillCrew.Hooks.NativeHookPort", true)!;
        port = (IHookPort)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { bus, Array.Empty<TruckView>(), new Func<int,Hand?>(_ => null) }, null)!;
        renderer = Live.Get(port, "renderer");
        var start = Move(Toy("Rig lab socket"), new Vec(2,3,4));
        hand = Toy("Rig lab hand");
        var close = Move(hand, new Vec(2.2f,3,4));
        var a = new HookSocket(new Truck(1,1),1,start,15);
        var b = a with { Index = 2, World = new Vec(3,3,4) };
        Require(HookPoints.Pickup(new Hand(1, close), new[] { b,a }, out socket) == HookProblem.None && socket == a);
        Require(Live.Invoke(port, "Hint", out _, socket.World));
        // The game HUD paints circles. There is no disposable world-space
        // pickup rope. Exercise the actual Unity upload outside an OnGUI call.
        Require(Ropes.Count == 0);
        using var drawer = (IDisposable)Activator.CreateInstance(Live.TypeOf("HillCrew.Host.WinchRings"),true)!;
        var style = Live.TypeOf("HillCrew.Host.RingStyle");
        foreach (var state in new[] { "Guide","Ready","Aimed" })
        {
            var icon = Live.Call(drawer,"Create",Enum.Parse(style,state));
            Require(Exists(icon));
            tracked.Add(icon);
            try
            {
                Require(Live.Get(icon,"width") is 64 && Live.Get(icon,"height") is 64 &&
                    Live.Get(icon,"isReadable") is false);
            }
            finally { Live.Call(Live.TypeOf("UnityEngine.Object"),"Destroy",icon); }
        }
    }

    private void Draw(bool portable)
    {
        var end = Move(hand, portable ? new Vec(3,4,9) : new Vec(2,3,8));
        var target = new HookAnchor(portable ? TargetKind.Portable : TargetKind.Tree,
            new Vec(end.X + .4f, end.Y, end.Z), portable ? 17u : 0u);
        var preview = HookPoints.Preview(new Hand(1,end), socket, new[] { target });
        Require(preview.CanClip && preview.Target == target.At(socket.Index));
        port.Show(preview);
        Require(Ropes.Count == 1 && Stroke(1,"Marker") == null);
        if (!portable)
        {
            material = Live.Get(renderer, "material");
            Require(Exists(material) && Exists(Live.Get(material,"shader")));
            tracked.Add(material);
        }
        var line = Inspect(Stroke(1,"Line"), .022f);
        if (portable) Require(Live.Same(rope,line));
        rope = line;
        Color(line, .25f,1,.51f);
        Path(line, preview);
    }

    private void Obstruct()
    {
        var end = Move(hand, new Vec(3,3,7));
        var blocked = new HookAnchor(TargetKind.Tree,new Vec(3,3,7.5f),Clear:false);
        var preview = HookPoints.Preview(new Hand(1,end),socket,new[] { blocked });
        Require(!preview.CanClip && preview.Problem == HookProblem.Obstructed);
        port.Show(preview);
        Require(Stroke(1,"Marker") == null && Live.Same(rope,Inspect(Stroke(1,"Line"),.022f)));
        Color(rope,1,.4f,.14f);
        Path(rope,preview);
        var second = HookPoints.Preview(new Hand(2,new Vec(6,2,4)),socket,Array.Empty<HookAnchor>());
        port.Show(second);
        other = Inspect(Stroke(2,"Line"), .022f);
        Require(Ropes.Count == 2 && !Live.Same(rope,other));
        Path(other,second);
    }

    public bool Step(int frame, Action<string,bool,string> report)
    {
        if (stage == checks.Length) return true;
        if (frame < nextFrame && frame < 180) return false;
        try
        {
            Require(!disposed);
            switch (stage)
            {
                case 0: Pickup(); break;
                case 1:
                    Require(Live.Invoke(port, "Hint", out _, new object?[] { null }));
                    Draw(false);
                    break;
                case 2: Draw(true); break;
                case 3: Obstruct(); port.Hide(1); break;
                case 4:
                    Require(Destroyed(rope) && Ropes.Count == 1 &&
                        Exists(other) && Live.Same(other,Live.Get(Stroke(2,"Line"),"Renderer")));
                    Clear();
                    break;
                case 5:
                    Require(cleared && Ropes.Count == 0 && Live.Get(renderer,"material") == null &&
                        tracked.TrueForAll(Destroyed));
                    break;
            }
            Require(!warned);
        }
        catch
        {
            report(checks[stage++].Id, false, "Unity rig binding or production renderer assertion failed");
            while (stage < checks.Length)
                report(checks[stage++].Id,false,"Prerequisite rigging check failed");
            Dispose();
            return true;
        }
        var check = checks[stage++];
        report(check.Id,true,check.Detail);
        nextFrame = frame + 2;
        return stage == checks.Length;
    }

    private void Clear()
    {
        if (cleared) return;
        bool ok = port == null || Live.Invoke(port,"Clear",out _);
        foreach (object go in toys)
            if (Exists(go)) ok &= Live.Invoke(Live.TypeOf("UnityEngine.Object"), "Destroy", out _, go);
        Require(ok);
        cleared = true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Clear(); }
        finally { bus?.Dispose(); }
    }
}
