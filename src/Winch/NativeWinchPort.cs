#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Winch;

/// <summary>Late-bound projection of the stock winch. Resolve the component again for each operation.
/// A truck generation is never a license to reuse a Transform captured on an earlier frame.</summary>
public sealed class NativeWinchPort : IWinchPort
{
    private const long IssueTimeoutMs = 2_000;
    private readonly Func<Truck, object?> resolve;
    private readonly Func<object, uint?>? portableIdentity;
    private readonly record struct Endpoints(int? Mount, Vec LocalSocket, Vec Anchor, bool? Fixed);
    private readonly record struct Selection(int? Mount, Vec? LocalSocket, Target Target, long Deadline);
    private readonly record struct Cable(uint Id, Endpoints Ends, bool Matched, uint Portable, long ReleasingUntil = 0);
    private readonly Dictionary<Truck, Cable> active = new();
    private readonly Dictionary<Truck, Selection> pending = new();
    private ICrew? crew;
    private uint serial;
    private long Now => crew?.Current.NowMs ?? Environment.TickCount64;

    public NativeWinchPort(Func<Truck, object?> resolve, Func<object, uint?>? portableIdentity = null)
    {
        this.resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        this.portableIdentity = portableIdentity;
    }

    internal static IWinchPort? Discover(ICrew crew)
    {
        var type = Live.TypeOf("Il2Cpp.VehicleWinchSystem");
        if (type == null) return null;
        return new NativeWinchPort(truck => Live.VehicleWinch(crew.FindTruck(truck)), Live.StockAnchorId)
            { crew = crew };
    }

    internal void Clear()
    {
        active.Clear();
        pending.Clear();
    }

    private static Vec? Endpoint(object? value)
    {
        if (value == null) return null;
        if (Live.TryPosition(value, out var p)) return p;
        // Fusion's Vector3Compressed has implicit conversions to both Vector2 and Vector3.
        if (Live.Get(value, "X") is float x && Live.Get(value, "Y") is float y && Live.Get(value, "Z") is float z)
            return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) ? new Vec(x,y,z) : null;
        object vector = Live.Get(value, "Value") ?? Live.Call(value.GetType(), "op_Implicit", value);
        return Live.TryPosition(vector, out p) ? p : null;
    }

    private static int? Mount(object winch) => Live.Call(winch, "GetInstanceID") as int?;

    // A static stock attachment carries a world point, not a network object ID.
    // Recheck the previously selected portable in the registry even if the menu list was cleared.
    private static bool Registered(uint id)
    {
        var manager = Live.Get(Live.TypeOf("Il2Cpp.MapNetworkManager"), "Instance");
        if (!Live.Alive(manager)) return false;
        foreach (var pair in Live.Elements(Live.Get(manager, "PlayerRefToPortableWinchAnchorNetworkObject"), 64))
        {
            var item = Live.Get(pair, "Value");
            if (Live.Alive(item) && Live.Get(item, "IsValid") is true &&
                Live.Get(Live.Get(item, "Id"), "Raw") is uint current && current == id) return true;
        }
        return false;
    }

    internal bool MatchesClip(Truck truck, uint cable) =>
        active.TryGetValue(truck, out var current) && current.Id == cable && current.Matched;

    public bool TryRead(Truck truck, out WinchReadback value) => Sample(truck, out _, out value);

    private bool Sample(Truck truck, out object winch, out WinchReadback value)
    {
        bool valid = false;
        try
        {
            winch = resolve(truck)!;
            return valid = Read(truck, winch, out value);
        }
        finally
        {
            // Includes revalidation in clip/detach and input callbacks between frame reads.
            if (!valid) { active.Remove(truck); pending.Remove(truck); }
        }
    }

    private bool Read(Truck truck, object winch, out WinchReadback value)
    {
        value = default;
        if (truck.Generation == 0 || !Live.Alive(winch) ||
            NativeHookPort.Flag(Live.Get(winch, "WinchIsAttached") ?? Live.Call(winch, "WinchIsAttached")) is not bool attached)
            return false;
        if (pending.TryGetValue(truck, out var selection) && selection.Deadline <= Now) pending.Remove(truck);
        if (!attached)
        {
            active.Remove(truck);
            value = new(truck, 0, false, 0, 0, false, false);
            return true;
        }

        if (Live.Get(winch, "RopeLength") is not float length || !float.IsFinite(length) || length < 0 ||
            Live.Get(winch, "NormalizedTension") is not float tension || !float.IsFinite(tension) ||
            NativeHookPort.Flag(Live.Get(winch, "IsStalled")) is not bool stall ||
            NativeHookPort.Flag(Live.Get(winch, "IsSlipping")) is not bool slip ||
            Endpoint(Live.Get(winch, "WinchAttachPointInCar")) is not Vec socket ||
            Endpoint(Live.Get(winch, "WinchAnchorPoint")) is not Vec anchor) return false;

        // Compare the game's stored endpoints exactly across samples. Moving the truck
        // changes neither a car-local socket nor a fixed world endpoint.
        var ends = new Endpoints(Mount(winch), socket, anchor, NativeHookPort.Flag(Live.Get(winch, "IsStaticAnchor")));
        if (!active.TryGetValue(truck, out var previous) || previous.Ends != ends ||
            previous.Portable != 0 && !Registered(previous.Portable))
        {
            if (serial == uint.MaxValue) return false;
            // A different stock attachment is still a busy cable. It cannot confirm
            // this request, nor can a later reattachment take credit for it.
            bool matched = pending.Remove(truck, out selection) && ends.Fixed is true &&
                ends.Mount.HasValue && ends.Mount == selection.Mount && selection.LocalSocket is Vec local &&
                HookPoints.Distance(socket, local) <= HookPoints.MatchTolerance &&
                HookPoints.Distance(anchor, selection.Target.World) <= HookPoints.MatchTolerance &&
                (selection.Target.ObjectId == 0 || Registered(selection.Target.ObjectId));
            previous = new(++serial, ends, matched, matched ? selection.Target.ObjectId : 0);
            active[truck] = previous;
        }
        value = new(truck, previous.Id, true, length, tension, stall, slip);
        return true;
    }

    private static bool SupportsSelection(object winch, object anchor, object transform)
    {
        foreach (var method in winch.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (method.Name != "SelectWorldWinchPoint" || method.ContainsGenericParameters) continue;
            var p = method.GetParameters();
            if (p.Length == 2 && p[0].ParameterType.IsInstanceOfType(anchor) &&
                p[1].ParameterType.IsInstanceOfType(transform)) return true;
        }
        return false;
    }

    private static bool Issue(object winch, string method, params object[] args) =>
        Live.Invoke(winch, method, out var result, args) && result is not false;

    internal bool TryClip(Request request)
    {
        if (crew == null) return TryClip(request.Intent.Truck, request.Intent.Target);
        if ((crew as IServiceProvider)?.GetService(typeof(HookModule)) is not HookModule hooks ||
            !hooks.TryClipHand(request, out var hand)) return false;
        return Clip(request.Intent.Truck, request.Intent.Target, hand);
    }

    public bool TryClip(Truck truck, Target target) => Clip(truck, target, null);

    private bool Clip(Truck truck, Target target, Hand? hand)
    {
        if (target.Socket < 1 || target.Kind is not (TargetKind.Tree or TargetKind.Portable) ||
            (target.Kind == TargetKind.Portable) != (target.ObjectId != 0) ||
            !HookPoints.Valid(target.World)) return false;
        if (!Sample(truck, out var winch, out var initial) || initial.Attached ||
            pending.ContainsKey(truck) || !NativeHookPort.SelectionIdle(winch)) return false;

        object sockets = Live.Get(winch, "CarWinchPoints");
        if (target.Socket > NativeHookPort.Size(sockets, 128)) return false;
        object? socket = NativeHookPort.Item(sockets, target.Socket - 1);
        if (socket == null || !Live.Alive(socket)) return false;
        object origin = Live.Get(socket, "position");
        if (!Live.TryPosition(origin, out var from)) return false;

        // Only the driver's refreshed native candidates are eligible for selection.
        object aim = Live.CameraForward(from, target.World);
        if (aim == null || !Live.Invoke(winch, "UpdatePotentialAnchorPoints", out var refresh, socket, false, aim)
            || refresh is false or int and < 0) return false;
        NativeHookPort.Point? selected = null;
        foreach (var point in NativeHookPort.Candidates(winch, origin, aim))
        {
            if (HookPoints.Distance(point.World, target.World) > HookPoints.MatchTolerance) continue;
            if (selected != null) return false;
            selected = point;
        }
        if (selected is not NativeHookPort.Point match ||
            NativeHookPort.Inspect(winch, match, origin, hand, portableIdentity) is not HookAnchor anchor ||
            anchor.Kind != target.Kind || anchor.ObjectId != target.ObjectId ||
            !anchor.InNativeRange || !anchor.Clear) return false;
        var mount = new HookSocket(truck, target.Socket, from, Live.FreeWinchRange(winch));
        if (!float.IsFinite(mount.MaxRange) || mount.MaxRange <= 0 || HookPoints.Distance(from, match.World) > mount.MaxRange ||
            hand is Hand walker && HookPoints.Validate(walker, mount, anchor) != HookProblem.None ||
            !SupportsSelection(winch, match.Native, socket)) return false;

        // WinchAttachPointInCar is relative to the car rigidbody, not necessarily
        // relative to the socket's parent. Never substitute a world-space position.
        var body = Live.Get(winch, "carRigidbody");
        var local = Live.Alive(body) ? Endpoint(Live.Call(winch.GetType(), "ToLocal", body, origin)) : null;
        if (hand.HasValue && local == null) return false;
        if (!Issue(winch, "SelectCarWinchPoint", socket) ||
            !Issue(winch, "SelectWorldWinchPoint", match.Native, socket)) return false;
        pending[truck] = new(Mount(winch), local, anchor.At(target.Socket), Now + IssueTimeoutMs);
        return true;
    }

    public bool TryDetach(Truck truck, uint cable)
    {
        if (cable == 0 || !active.TryGetValue(truck, out var old) || old.Id != cable ||
            !Sample(truck, out var winch, out var current) || current.Cable != cable ||
            old.ReleasingUntil > Now || !Issue(winch, "DetachOwnWinch")) return false;
        active[truck] = old with { ReleasingUntil = Now + IssueTimeoutMs };
        return true;
    }
}
