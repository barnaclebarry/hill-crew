#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Lab;

// Private scene geometry and owner readback. The only Unity objects created here
// are the temporary lines owned by Hill Crew's renderer.
internal sealed class DuoRig : IHookPort, IWinchPort, IDisposable
{
    private readonly int rider;
    private readonly Truck local, towing;
    private readonly Vec origin;
    private readonly object renderer;
    private readonly DuoInput input = new();
    private HookSocket socket;
    private HookAnchor anchor;
    private uint cable;
    private bool disposed;

    internal DuoRig(int me, int driver, Vec origin)
    {
        if (me is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(me));
        if (driver is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(driver));
        static Truck Car(int id) => new((uint)(100 + id), (uint)(100 + id));
        local = Car(me);
        towing = Car(driver);
        rider = 3 - driver;
        this.origin = origin;
        Move(0);

        // HookRenderer is internal to the production assembly.
        var type = typeof(HookModule).Assembly.GetType("HillCrew.Hooks.HookRenderer", throwOnError: true)!;
        renderer = Activator.CreateInstance(type, nonPublic: true)!;
    }

    internal int Clips { get; private set; }
    internal int Detaches { get; private set; }
    internal bool Visible { get; private set; }
    internal bool Attached => cable != 0;
    internal float Length { get; private set; }
    internal bool Steering { get; private set; }
    internal Direction Motor { get; private set; }

    internal void Move(float metres)
    {
        socket = new(towing, 1, new(origin.X + 1.1f, origin.Y + .95f, origin.Z + metres + .4f), 22);
        Vec point = new(origin.X + 1.7f, origin.Y + 1.05f, origin.Z + metres + 3.3f);
        anchor = rider == 2 ? new(TargetKind.Tree, point) : new(TargetKind.Portable, point, 202);
    }

    public IReadOnlyList<HookSocket> Sockets(int player) =>
        !disposed && !Attached && player == rider ? new[] { socket } : Array.Empty<HookSocket>();

    public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket source) =>
        !disposed && !Attached && player == rider && source == socket ? new[] { anchor } : Array.Empty<HookAnchor>();

    private void Render(string method, params object[] args)
    {
        if (!Live.Invoke(renderer, method, out _, args))
            throw new MissingMethodException(renderer.GetType().FullName, method);
    }

    public void Show(HookLine line)
    {
        if (disposed || line.Hand.Player != rider || line.Socket != socket)
            throw new InvalidOperationException("Unexpected carried hook");
        Render("Show", line);
        Visible = true;
    }

    public void Hide(int player)
    {
        if (disposed || player != rider) return;
        Render("Hide", player);
        Visible = false;
    }

    public bool TryRead(Truck truck, out WinchReadback value)
    {
        value = default;
        if (disposed || truck != local) return false;
        value = new(local, cable, Attached, Length, Attached ? .25f : 0, false, false);
        return true;
    }

    public bool TryClip(Truck truck, Target target)
    {
        if (disposed || local != towing || truck != local || Attached || target != anchor.At(socket.Index))
            return false;
        cable = (uint)++Clips;
        Length = 3;
        return true;
    }

    public bool TryDetach(Truck truck, uint id)
    {
        if (disposed || truck != local || !Attached || id != cable) return false;
        Detaches++;
        cable = 0;
        Length = 0;
        Motor = Direction.Neutral;
        return true;
    }

    // The coordinator supplies one fresh sample per 50 ms simulation tick.
    // Never move the simulated spool directly from a grant or a requested direction.
    internal void Sample(GameSession session, object owner, long now)
    {
        if (disposed) throw new ObjectDisposedException(nameof(DuoRig));
        (Steering, Motor) = input.Filter(session, owner, now);
        if (Motor == Direction.Neutral) return;
        if (!Attached) throw new InvalidOperationException("Motor active without a local cable");
        Length = Math.Clamp(Length + (Motor == Direction.In ? -.1f : .1f), .1f, socket.MaxRange);
    }

    public void Dispose()
    {
        if (disposed) return;
        Render("Clear");
        Visible = false;
        disposed = true;
    }
}
