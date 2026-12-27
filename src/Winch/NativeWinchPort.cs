#nullable enable
using System;
using System.Collections.Generic;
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
    private readonly record struct Endpoints(int? Mount, Vec LocalSocket, Vec Anchor, bool? Fixed, uint ObjectId, int? Body, int Player);
    private readonly record struct Selection(int? Mount, Vec LocalSocket, Target Target, long Deadline);
    private readonly record struct Cable(uint Id, Endpoints Ends, bool Matched, Target Tow = default, long ReleasingUntil = 0);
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

    // Recheck the exact body and registry object after the menu cache is gone.
    private static bool Registered(uint id, object obj)
    {
        var manager = Live.Get(Live.TypeOf("Il2Cpp.MapNetworkManager"), "Instance");
        if (!Live.Alive(manager)) return false;
        foreach (var pair in Live.Elements(Live.Get(manager, "PlayerRefToPortableWinchAnchorNetworkObject"), 64))
        {
            var item = Live.Get(pair, "Value");
            if (Live.Alive(item) && Live.Get(item, "IsValid") is true &&
                Live.Get(Live.Get(item, "Id"), "Raw") is uint current && current == id &&
                Live.Same(obj, item)) return true;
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

        // Fixed scenery stores a world point. Vehicles and portables store a point local
        // to the networked body. Keep the raw local point for cable identity.
        var fixedPoint = NativeHookPort.Flag(Live.Get(winch, "IsStaticAnchor"));
        var movable = fixedPoint is false ? Live.Get(winch, "WinchedMovableObjectRigidbody") : null;
        var obj = Live.Get(movable, "Object");
        var body = Live.Get(movable, "Rigidbody");
        uint objectId = Live.Alive(obj) && Live.Get(obj, "IsValid") is true &&
            Live.Get(Live.Get(obj, "Id"), "Raw") is uint id ? id : 0;
        int? bodyId = Live.Alive(body) ? Mount(body) : null;
        var state = Live.Get(winch, "WinchState")?.ToString();
        bool portable = objectId != 0 && bodyId.HasValue && Live.Get(body, "isKinematic") is true &&
            state == "AttachedToMovableObject" && Registered(objectId, obj);
        int player = state == "AttachedToOtherPlayer" && bodyId.HasValue &&
            Live.Get(Live.Get(winch, "WinchedCarPlayerRef"), "RawEncoded") is int p ? p : 0;
        var ends = new Endpoints(Mount(winch), socket, anchor, fixedPoint, objectId, bodyId, player);
        bool SameTow(Target t) => player > 0 && VehicleTarget.Matches(resolve, t, body, objectId, player);
        if (!active.TryGetValue(truck, out var previous) || previous.Ends != ends ||
            previous.Matched && ends.Fixed is false && !portable && !SameTow(previous.Tow))
        {
            if (serial == uint.MaxValue) return false;
            // Unrelated stock attachments are busy cables, never confirmation
            // of this action. Compare towing sockets in each body's own frame.
            Vec? world = fixedPoint is true ? anchor : portable
                ? Endpoint(Live.Call(winch.GetType(), "ToWorld", body, Live.Vector(anchor))) : null;
            bool matched = pending.Remove(truck, out selection) &&
                ends.Mount.HasValue && ends.Mount == selection.Mount &&
                (selection.Target.Kind == TargetKind.Vehicle
                    ? SameTow(selection.Target) &&
                      HookPoints.Distance(socket, selection.LocalSocket) <= HookPoints.VehicleTolerance &&
                      HookPoints.Distance(anchor, selection.Target.DestinationLocal) <= HookPoints.VehicleTolerance
                    : world is Vec point && objectId == selection.Target.ObjectId &&
                      HookPoints.Distance(socket, selection.LocalSocket) <= HookPoints.MatchTolerance &&
                      HookPoints.Distance(point, selection.Target.World) <= HookPoints.MatchTolerance);
            previous = new(++serial, ends, matched, matched && player > 0 ? selection.Target : default);
            active[truck] = previous;
        }
        value = new(truck, previous.Id, true, length, tension, stall, slip);
        return true;
    }

    private static bool Issue(object winch, string method, params object[] args) =>
        Live.Invoke(winch, method, out var result, args) && result is not false;

    internal bool TryClip(Request request)
    {
        var i = request.Intent;
        bool manual = i.Ref == HookModule.ManualSelection;
        if (crew == null) return Clip(i.Truck, i.Target, null, manual);
        if ((crew as IServiceProvider)?.GetService(typeof(HookModule)) is not HookModule hooks) return false;
        if (manual)
            return hooks.CanSelectPoint(request) && Clip(i.Truck, i.Target, null, manual: true);
        return hooks.TryClipHand(request, out var hand) && Clip(i.Truck, i.Target, hand);
    }

    public bool TryClip(Truck truck, Target target) => Clip(truck, target, null);

    private bool Clip(Truck truck, Target target, Hand? hand, bool manual = false)
    {
        if (target.Socket < 1 || !HookPoints.Identified(truck, target) || !HookPoints.Valid(target.World)) return false;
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
        HookAnchor? vehicle = null;
        var locations = target.Kind == TargetKind.Vehicle ? new List<Vec>() : null;
        foreach (var point in NativeHookPort.Candidates(winch, origin))
        {
            if (target.Kind == TargetKind.Vehicle)
            {
                locations!.Add(point.World);
                var collider = Live.Get(point.Native, "Collider");
                if (!Live.Alive(collider) || NativeHookPort.Flag(Live.Get(point.Native, "IsRigidbody")) is not true) continue;
                var far = VehicleTarget.Inspect(collider, point.World, truck, resolve, destination: target.Destination);
                if (far is not HookAnchor tow || !HookPoints.SameVehicle(tow.At(target.Socket), target)) continue;
                vehicle = tow;
            }
            else if (HookPoints.Distance(point.World, target.World) > HookPoints.MatchTolerance) continue;
            if (selected != null) return false;
            selected = point;
        }
        if (selected is not NativeHookPort.Point match ||
            NativeHookPort.InspectCandidate(winch, match, origin, hand, vehicle, portableIdentity) is not HookAnchor anchor ||
            anchor.Kind != target.Kind || anchor.ObjectId != target.ObjectId ||
            !anchor.InNativeRange || !anchor.Clear) return false;
        if (locations != null)
        {
            int near = 0;
            foreach (var location in locations)
                if (HookPoints.Distance(location, anchor.World) <= HookPoints.MatchTolerance) ++near;
            if (near != 1) return false;
        }
        // The wire preserves each float. The wider ambiguity and compressed
        // readback tolerances must never let a nearby replacement take a Q clip.
        if (manual && !HookModule.SamePoint(anchor.At(target.Socket), target)) return false;
        var mount = new HookSocket(truck, target.Socket, from, Live.FreeWinchRange(winch));
        if (!float.IsFinite(mount.MaxRange) || mount.MaxRange <= 0 || HookPoints.Distance(from, match.World) > mount.MaxRange ||
            hand is Hand walker && HookPoints.Validate(walker, mount, anchor) != HookProblem.None) return false;

        // WinchAttachPointInCar is relative to the car rigidbody, not necessarily
        // relative to the socket's parent. Never substitute a world-space position.
        var body = Live.Get(winch, "carRigidbody");
        var localPoint = Live.Alive(body) ? Live.Call(winch.GetType(), "ToLocal", body, origin) : null;
        if (Endpoint(localPoint) is not Vec local) return false;
        // The candidate collider is a child at the hook. Stock readback
        // references the separate registered root at ground level.
        // In the stock game the selection screen handles the two Select*
        // notifications. An on-foot helper has no such screen. Submit the
        // same native anchor and body-local socket as its confirmation does.
        if (!Issue(winch, "AttachToAnchorPoint", match.Native, localPoint!)) return false;
        pending[truck] = new(Mount(winch), local, anchor.At(target.Socket), Now + IssueTimeoutMs);
        return true;
    }

    public bool TryDetach(Truck truck, uint cable)
    {
        // Reserve this exact cable for one outgoing ReleaseWinch edge. A
        // direct DetachOwnWinch on a guest only changed its predicted copy.
        if (cable == 0 || !active.TryGetValue(truck, out var old) || old.Id != cable ||
            !Sample(truck, out _, out var current) || current.Cable != cable ||
            old.ReleasingUntil > Now) return false;
        active[truck] = old with { ReleasingUntil = Now + IssueTimeoutMs };
        return true;
    }
}
