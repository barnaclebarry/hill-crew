using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Host;

// This layer only presents offers. It may never authorize a press. Use() still
// rescans on E and the truck owner resolves the live endpoint again on commit.
public sealed partial class GameSession
{
    private readonly List<Intent> ringScan = new(16);
    private readonly List<RingCue> worldRings = new(16);
    private long refreshRings;
    private readonly List<Intent> ringPriority = new(64);
    private readonly List<Intent> nearPriority = new(16);
    private bool showingDestinations;
    internal IReadOnlyList<RingCue> VisibleRings => worldRings;

    // Only the development fixture requests this small ring sample. It
    // records the actual successful texture path separately from text fallback.
    internal readonly record struct Paint(Intent Point, RingStyle Style, bool Textured, Vec Screen);
    internal List<Paint> Painted { get; } = new(25);
    internal void BeginRingPaint() => Painted.Clear();
    internal void NoteRing(Intent point, RingStyle style, bool textured, Vec screen)
    {
        if (Scripted) Painted.Add(new Paint(point,style,textured,screen));
    }

    private void ClearRings(bool keepPaint = false)
    {
        worldRings.Clear();
        if (!keepPaint) Painted.Clear();
        ringScan.Clear();
        ringPriority.Clear();
        nearPriority.Clear();
        refreshRings=0;
    }

    internal static float RingOpacity(float distance, bool carrying, bool withinReach)
    {
        if (!float.IsFinite(distance) || distance<0) return 0;
        if (withinReach) return 1;
        // A destination can guide the walker all the way out to cable range.
        // Empty hands only show pickup locations close to a parked truck.
        return carrying ? .85f : .90f * Math.Clamp((6.25f-distance)/1.85f,0,1);
    }

    private bool RingClear(Vec eye, Intent intent)
    {
        var truck=intent.Kind == ActionKind.TakeHook ? intent.Truck : intent.Target.Destination;
        return InteractionTarget.MarkerClear(eye, intent.Target.World,
            truck.Generation!=0 ? host.Bus.FindTruck(truck) : null, intent.Target.Kind==TargetKind.Tree);
    }

    private void UpdateRings()
    {
        if (!ShowCrosshair || Picker.Open || hooks.Awaiting || !feet.HasValue)
        {
            ClearRings(keepPaint:Picker.Open && ShowCrosshair);
            return;
        }
        if (last < refreshRings && showingDestinations==hooks.Carrying) return;
        refreshRings=last+90;
        showingDestinations=hooks.Carrying;
        worldRings.Clear();
        ringScan.Clear();
        var origin=feet.Value;
        var eye=InteractionEye(origin);
        if (InteractionTarget.Look(out var camera,out _)) eye=camera;
        hooks.CollectMarkers(ringScan);
        // An anchor-dense forest must not use every ray before the truck.
        // First budget for reachable offers, then incoming vehicle sockets.
        // Reuse the buffers, leaving both the native and picker order intact.
        PrioritizeRings(ringScan, offers, nearPriority, ringPriority);
        // Bound physics queries separately from the number of native anchors.
        // A newly aimed usable endpoint is always drawn last by the overlay.
        int tested=0;
        foreach(var intent in ringPriority)
        {
            if (intent.Kind!=(showingDestinations ? ActionKind.Clip : ActionKind.TakeHook)) continue;
            bool within=false;
            foreach(var offer in offers)
                if (InteractionTarget.Same(intent,offer)) { within=true; break; }
            float opacity=RingOpacity(InteractionTarget.Distance(origin,intent.Target.World),showingDestinations,within);
            if (tested>=48) break;
            if (opacity<.05f) continue;
            tested++;
            if (!RingClear(eye,intent)) continue;
            worldRings.Add(new RingCue(intent,within,opacity));
        }
    }

    internal static void PrioritizeRings(List<Intent> candidates, IReadOnlyList<Intent> reachable,
        List<Intent> deferred, List<Intent> result)
    {
        result.Clear();
        deferred.Clear();
        foreach (var item in candidates)
        {
            bool close=false;
            for(int i=0;i<reachable.Count;i++)
                if(InteractionTarget.Same(item,reachable[i])) { close=true; break; }
            if (close) result.Add(item);
            else deferred.Add(item);
        }
        foreach (var item in deferred)
            if (item.Target.Kind==TargetKind.Vehicle) result.Add(item);
        foreach (var item in deferred)
            if (item.Target.Kind!=TargetKind.Vehicle) result.Add(item);
    }

    internal readonly record struct RingCue(Intent Intent, bool WithinReach, float Opacity);
}
