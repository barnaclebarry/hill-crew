using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.V1;

namespace HillCrew.Host;

public enum PickerPage { Closed, Radial, Sockets, Points }
public enum WheelItem { Winch, Tools, Release, Back, Neutral, Ignition, Map, Music, Camera, Photo, Compendium }

// On foot the game's radial remains bound to the parked home car. The local
// menu keeps the chosen truck identity through every native endpoint query.
public sealed class PickerMenu
{
    public PickerPage Page { get; private set; }
    public WheelItem Sector { get; private set; }=WheelItem.Neutral;
    public int Index { get; private set; }
    public int Count => Page==PickerPage.Sockets ? sockets.Count : points.Count;
    public bool Open => Page!=PickerPage.Closed;
    public HookSocket? Socket => Page==PickerPage.Sockets && Index>=0 && Index<sockets.Count ? sockets[Index] : null;
    public Intent? Point => Page==PickerPage.Points && Index>=0 && Index<points.Count ? points[Index] : null;
    public IReadOnlyList<HookSocket> Sockets => sockets;
    public IReadOnlyList<Intent> Points => points;
    private readonly List<HookSocket> sockets=new();
    private readonly List<Intent> points=new();
    private readonly List<HookSocket> freshSockets=new();
    private readonly List<Intent> freshPoints=new();
    private bool chosen, keyboard;
    private float pointerX,pointerY;
    private long refresh;
    // Directions run clockwise from up. Replace the fallback with the
    // installed layout only when all eight distinct sectors were observed.
    private static readonly WheelItem[] fallback = { WheelItem.Winch, WheelItem.Camera, WheelItem.Tools,
        WheelItem.Music, WheelItem.Map, WheelItem.Ignition, WheelItem.Photo, WheelItem.Compendium };
    public IReadOnlyList<WheelItem> Order { get; private set; } = fallback;

    internal static int Octant(float x,float y)
    {
        if(!float.IsFinite(x) || !float.IsFinite(y) || x*x+y*y<1e-6f) return -1;
        return (int)MathF.Round(MathF.Atan2(x,y)*(4/MathF.PI)) & 7;
    }

    internal WheelItem Direction(float x,float y)
    {
        int sector=Octant(x,y);
        return sector<0 || x*x+y*y<36 ? WheelItem.Neutral : Order[sector];
    }

    public void Begin() => Begin(null);
    internal void Begin(IReadOnlyList<WheelItem> order)
    {
        Page=PickerPage.Radial;
        Order=order??fallback;
        Sector=WheelItem.Neutral;
        keyboard=false;
        pointerX=pointerY=0;
        ClearChoices();
    }

    public void Aim(float dx,float dy,WheelItem? key)
    {
        if(Page!=PickerPage.Radial) return;
        if(key.HasValue || !float.IsFinite(dx) || !float.IsFinite(dy))
        {
            pointerX=pointerY=0;
            keyboard=key.HasValue;
            Sector=key??WheelItem.Neutral;
            return;
        }
        pointerX=Math.Clamp(pointerX+dx,-96,96);
        pointerY=Math.Clamp(pointerY+dy,-96,96);
        var direction=Direction(pointerX,pointerY);
        if(keyboard && direction==WheelItem.Neutral) return;
        keyboard=false;
        Sector=direction;
    }

    private void ClearChoices()
    {
        sockets.Clear();
        points.Clear();
        Index=-1;
        chosen=false;
        refresh=0;
    }
    public void Close(HookModule hooks)
    {
        if(Open) hooks?.CancelSelection();
        Page=PickerPage.Closed;
        Sector=WheelItem.Neutral;
        ClearChoices();
    }

    public void BeginSockets(HookModule hooks)
    {
        ClearChoices();
        Page=PickerPage.Sockets;
        hooks.CancelSelection();
    }

    public void Cycle(int step)
    {
        if(Count==0 || step==0) return;
        Index=Index<0 ? 0 : (Index+Count+Math.Sign(step))%Count;
        chosen=true;
    }

    public bool ConfirmSocket(HookModule hooks)
    {
        if(Socket is not HookSocket socket || !hooks.SelectSocket(socket)) return false;
        ClearChoices();
        Page=PickerPage.Points;
        return true;
    }

    public bool ConfirmPoint(HookModule hooks)
    {
        bool sent=Point is Intent choice && hooks.SelectTarget(choice);
        Close(hooks);
        return sent;
    }

    private Vec Position(int i) => Page==PickerPage.Sockets ? sockets[i].World : points[i].Target.World;

    // Retain a keyboard/scroll selection by identity, never by its array index.
    public bool Refresh(HookModule hooks, long now, Vec from, Vec direction, bool aim)
    {
        if(Page is not (PickerPage.Sockets or PickerPage.Points)) return true;
        if(now>=refresh)
        {
            refresh=now+160;
            var oldSocket=Socket;
            var oldPoint=Point;
            int next=-1;
            if(Page==PickerPage.Sockets)
            {
                freshSockets.Clear();
                hooks.CollectSockets(freshSockets);
                sockets.Clear(); sockets.AddRange(freshSockets);
                sockets.Sort((a,b)=>a.Truck.NetworkId!=b.Truck.NetworkId ?
                    a.Truck.NetworkId.CompareTo(b.Truck.NetworkId) : a.Index.CompareTo(b.Index));
                if(oldSocket is HookSocket slot)
                    next=sockets.FindIndex(s=>s.Truck==slot.Truck && s.Index==slot.Index &&
                        InteractionTarget.Distance(s.World,slot.World)<=HookPoints.MatchTolerance);
            }
            else
            {
                freshPoints.Clear();
                hooks.CollectTargets(freshPoints);
                if(!hooks.SelectedSocket.HasValue) { Close(hooks); return false; }
                points.Clear(); points.AddRange(freshPoints);
                points.Sort((a,b)=>a.Target.Kind!=b.Target.Kind ? a.Target.Kind.CompareTo(b.Target.Kind) :
                    a.Target.World.X!=b.Target.World.X ? a.Target.World.X.CompareTo(b.Target.World.X) :
                    a.Target.World.Z.CompareTo(b.Target.World.Z));
                if(oldPoint is Intent point)
                {
                    next=points.FindIndex(x=>InteractionTarget.Same(x,point));
                    // Compare each refresh with the pinned position so tolerated
                    // portable jitter cannot accumulate into a different choice.
                    // A moving mount retains its body-local identity while its world marker follows it.
                    if(chosen && next>=0 && point.Target.Kind!=TargetKind.Vehicle) points[next]=point;
                }
            }
            if(Count==0 || (oldSocket.HasValue || oldPoint.HasValue) && next<0)
            { Close(hooks); return false; }
            Index=next;
        }
        if(chosen) return true;
        float top=float.NegativeInfinity;
        for(int i=0;i<Count;++i)
        {
            var p=Position(i);
            float d=InteractionTarget.Distance(from,p);
            float score=aim ? InteractionTarget.Dot(from,direction,p)-.015f*d : -d;
            if(score>top) {Index=i; top=score;}
        }
        return true;
    }
}
