#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Lab;

// The interactive course has one socket on each moving truck and fixed targets.
// The production mod chooses a hook, routes approvals and filters the driver's
// IL2CPP input. Only that filtered sample can turn this local simulated spool.
internal sealed class PlayRig : IHookPort, IWinchPort, IDisposable
{
    private const float Range = 22f, Rate = 2f;
    private readonly int me;
    private readonly Vec origin;
    private readonly DuoInput input = new();
    private readonly object renderer;
    private readonly HookSocket[] sockets = new HookSocket[2];
    private readonly IReadOnlyList<HookSocket> points;
    private readonly int[] heldBy = new int[2];
    private bool remoteAttached, disposed;
    private uint serial;
    private long? last;
    private Truck Local => sockets[me - 1].Truck;

    internal IReadOnlyList<HookAnchor> Targets { get; }
    internal int Anchor { get; private set; } // One-based, zero when free.
    internal float Length { get; private set; }
    internal bool Steering { get; private set; }
    internal Direction Motor { get; private set; }

    internal PlayRig(int me, Vec origin)
    {
        if (me is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(me));
        this.me = me;
        this.origin = origin;
        points = Array.AsReadOnly(sockets);
        Move(1, 0, 0, 0);
        Move(2, 3.1f, 0, 0);
        Targets = Array.AsReadOnly(new HookAnchor[]
        {
            new(TargetKind.Tree,     World(1.7f, 1.05f, 3.3f)),
            new(TargetKind.Portable, World(6.5f, .65f, 4.8f), 202),
            new(TargetKind.Tree,     World(-6f, 1.05f, -3.5f)),
            new(TargetKind.Portable, World(-4f, .65f, 7.5f), 204)
        });
        var type = typeof(HookModule).Assembly.GetType("HillCrew.Hooks.HookRenderer", throwOnError: true)!;
        renderer = Activator.CreateInstance(type, nonPublic: true)!;
    }

    private Vec World(float x, float y, float z) => new(origin.X + x, origin.Y + y, origin.Z + z);
    private static int Slot(int player) => player is 1 or 2 ? player - 1 :
        throw new ArgumentOutOfRangeException(nameof(player));
    internal Vec Socket(int player) => sockets[Slot(player)].World;
    internal int HeldBy(int player) => heldBy[Slot(player)];

    internal void Move(int player, float x, float z, float yaw)
    {
        if (disposed) throw new ObjectDisposedException(nameof(PlayRig));
        if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(yaw))
            throw new ArgumentException("Non-finite cab pose");
        float angle = yaw * (MathF.PI / 180);
        float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
        // The open space between the starting cabs puts P1's socket within reach of P2.
        var at = World(x + 1.1f * cos + .4f * sin, .95f, z + .4f * cos - 1.1f * sin);
        uint id = (uint)(100 + player);
        sockets[Slot(player)] = new(new Truck(id, id), 1, at, Range);
        Refresh(player);
    }

    private void Refresh(int player)
    {
        int i = Slot(player);
        bool attached = player == me ? Anchor != 0 : remoteAttached;
        // A carrier must still see the same socket until HookModule retires the line.
        sockets[i] = sockets[i] with { CanTake = !attached && heldBy[i] == 0 };
    }

    internal void Observe(WinchReadback value)
    {
        if (disposed || value.Truck != sockets[2 - me].Truck || value.Attached != (value.Cable != 0)) return;
        remoteAttached = value.Attached;
        Refresh(3 - me);
    }

    public IReadOnlyList<HookSocket> Sockets(int player) =>
        !disposed && player is 1 or 2 ? points : Array.Empty<HookSocket>();

    public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket source) =>
        !disposed && player is 1 or 2 && Array.IndexOf(sockets, source) >= 0 ? Targets : Array.Empty<HookAnchor>();

    private void Render(string method, params object[] args)
    {
        if (!Live.Invoke(renderer, method, out _, args))
            throw new MissingMethodException(renderer.GetType().FullName, method);
    }

    public void Show(HookLine line)
    {
        int i = Array.IndexOf(sockets, line.Socket);
        if (disposed || i < 0 || line.Hand.Player is not (1 or 2))
            throw new InvalidOperationException("Unexpected interactive hook");
        Render("Show", line);
        heldBy[i] = line.Hand.Player;
        Refresh(i + 1);
    }

    public void Hide(int player)
    {
        if (disposed || player is not (1 or 2)) return;
        Render("Hide", player);
        for (int i = 0; i < heldBy.Length; i++)
        {
            if (heldBy[i] != player) continue;
            heldBy[i] = 0;
            Refresh(i + 1);
        }
    }

    private float Distance(Vec end)
    {
        var start = Socket(me);
        float x = start.X - end.X, y = start.Y - end.Y, z = start.Z - end.Z;
        return MathF.Sqrt(x * x + y * y + z * z);
    }

    public bool TryRead(Truck truck, out WinchReadback value)
    {
        value = default;
        if (disposed || truck != Local) return false;
        // A visual estimate of line extension. No stock cable or vehicle forces.
        float tension = Anchor == 0 ? 0 : Math.Clamp(Distance(Targets[Anchor - 1].World) - Length, 0, 1);
        value = new(Local, Anchor == 0 ? 0 : serial, Anchor != 0, Length, tension, false, false);
        return true;
    }

    public bool TryClip(Truck truck, Target target)
    {
        if (disposed || truck != Local || Anchor != 0 || serial == uint.MaxValue) return false;
        for (int i = 0; i < Targets.Count; ++i)
        {
            if (Targets[i].At(1) != target) continue;
            float metres = Distance(target.World);
            if (!(metres <= Range)) return false;
            Anchor = i + 1;
            ++serial;
            Length = Math.Clamp(metres, .1f, Range);
            Refresh(me);
            return true;
        }
        return false;
    }

    public bool TryDetach(Truck truck, uint cable)
    {
        if (disposed || truck != Local || Anchor == 0 || cable != serial) return false;
        Anchor = 0;
        Length = 0;
        Motor = Direction.Neutral;
        Refresh(me);
        return true;
    }

    internal void Sample(GameSession session, object owner, long now)
    {
        if (disposed) throw new ObjectDisposedException(nameof(PlayRig));
        (Steering, Motor) = input.Filter(session, owner, now);
        long elapsed = Math.Clamp(now - (last ?? now), 0, 100);
        last = now;
        if (Motor == Direction.Neutral) return;
        if (Anchor == 0) throw new InvalidOperationException("Motor active without a local cable");
        float step = Rate * elapsed / 1000f;
        Length = Math.Clamp(Length + (Motor == Direction.In ? -step : step), .1f, Range);
    }

    public void Dispose()
    {
        if (disposed) return;
        Render("Clear");
        Array.Clear(heldBy);
        Anchor = 0;
        Length = 0;
        Motor = Direction.Neutral;
        disposed = true;
    }
}
