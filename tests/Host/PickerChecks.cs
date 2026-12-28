using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private sealed class MenuPort : IHookPort
    {
        public readonly List<HookSocket> Mounts = new();
        public readonly List<HookAnchor> Points = new();
        public IReadOnlyList<HookSocket> Sockets(int player) => Mounts;
        public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => Points;
        public void Show(HookLine line) { }
        public void Hide(int player) { }
    }

    private static void PickerChecks()
    {
        var truck=new Truck(101,1);
        var home=new Truck(102,1);
        var port=new MenuPort();
        port.Mounts.Add(new HookSocket(truck,1,new Vec(1,1,0),10));
        port.Mounts.Add(new HookSocket(truck,2,new Vec(2,1,0),10));
        var left=new HookAnchor(TargetKind.Tree,new Vec(-3,1,4));
        var right=new HookAnchor(TargetKind.Tree,new Vec(3,1,4));
        var post=new HookAnchor(TargetKind.Portable,new Vec(0,1,5),62);
        var eye=new Vec(0,1,0);
        var west=new Vec(-.6f,0,.8f);
        var east=new Vec(.6f,0,.8f);
        var sent=new List<Intent>();
        using var bus=new CrewBus(new Frame(1,2,false,0,.025f));
        bus.Register<IHookPort>(port);
        using var hooks=new HookModule();
        hooks.Bind(bus);
        bus.On<Intent>(sent.Add);
        bus.Track(truck,port);
        bus.Emit(new TruckView(truck,1,default,.1f));
        bus.Emit(new CrewState(2,Mode.Walking,home,home,-1,default));
        var menu=new PickerMenu();
        bool Refresh(Vec direction=default)
        {
            bus.Advance(bus.Current with { NowMs=bus.Current.NowMs+180 });
            bus.Emit(new Hand(2,eye));
            return menu.Refresh(hooks,bus.Current.NowMs,eye,direction,direction!=default);
        }
        void Open(HookAnchor first)
        {
            port.Points.Clear();
            port.Points.Add(first);
            port.Points.Add(right);
            menu.BeginSockets(hooks);
            Check(Refresh() && menu.Socket?.Index==1,"nearest free socket starts highlighted");
            menu.Cycle(1);
            Check(menu.Socket?.Index==2 && menu.ConfirmSocket(hooks) && Refresh(west),"Tab selects the second socket");
        }
        void PinPost()
        {
            Open(post);
            if(menu.Point?.Target==post.At(2)) menu.Cycle(1);
            menu.Cycle(1);
        }

        menu.BeginSockets(hooks);
        Check(Refresh() && menu.ConfirmSocket(hooks) && !Refresh() && !menu.Open &&
            !hooks.SelectedSocket.HasValue,"an empty target page cannot trap the walking controls");
        menu.Close(hooks);
        Check(!menu.ConfirmPoint(hooks) && sent.Count==0,"duplicate close and stale confirm stay cancelled");
        var standing=new HookAnchor(TargetKind.Tree,new Vec(0,1.55f,1));
        var low=new HookAnchor(TargetKind.Tree,new Vec(0,1.06f,1));
        port.Points.Add(standing);
        port.Points.Add(low);
        menu.BeginSockets(hooks);
        var ahead=new Vec(0,0,1);
        eye=new Vec(0,1.55f,0);
        Check(Refresh() && menu.ConfirmSocket(hooks) && Refresh(ahead) &&
            menu.Point?.Target.World==standing.World,"standing Q aim selects the raised point");
        eye=new Vec(0,1.06f,0);
        Check(Refresh(ahead) && menu.Point?.Target.World==low.World,"lower Q aim selects the lower point");
        menu.Close(hooks);
        eye=new Vec(0,1,0);
        menu.BeginSockets(hooks);
        Check(Refresh(),"open the moving truck's socket list");
        menu.Cycle(1);
        for(int i=1;i<=3;i++)
        {
            port.Mounts[1]=port.Mounts[1] with { World=new Vec(2+i*.1f,1,0) };
            Check(Refresh() && menu.Socket==port.Mounts[1],"a moving socket keeps its physical index and live position");
        }
        var pickup=new Intent(ActionKind.TakeHook,truck,Target:port.Mounts[1].Pickup);
        Check(InteractionTarget.Same(pickup,pickup with { Target=pickup.Target with { World=new Vec(2.4f,1,0) } }),
            "E can still pick up the same slowly moving socket");
        menu.Cycle(-1);
        var removed=port.Mounts[0];
        port.Mounts.RemoveAt(0);
        Check(!Refresh() && !menu.Open && !menu.ConfirmSocket(hooks) && !hooks.SelectedSocket.HasValue,
            "loss of the first socket cannot shift the selection to the second");
        port.Mounts.Insert(0,removed);
        Open(left);
        Check(menu.Point?.Target==left.At(2) && Refresh(east) && menu.Point?.Target==right.At(2),
            "free aim changes between two clear points");
        menu.Cycle(-1);
        port.Points.Reverse();
        Check(Refresh(east) && menu.Point?.Target==left.At(2),"cycling pins the point despite a resort and changed aim");
        port.Points[1]=left with { World=new Vec(-2.88f,1,4) };
        Check(!Refresh(east) && !menu.Open && !hooks.SelectedSocket.HasValue &&
            !menu.ConfirmPoint(hooks) && sent.Count==0,"a tree 12 cm away cannot inherit a refreshed choice or E press");
        Open(left);
        menu.Cycle(1);
        menu.Cycle(1);
        port.Points.Remove(left);
        Check(!Refresh() && !menu.ConfirmPoint(hooks) && sent.Count==0,"losing a selected point cannot shift to its neighbour");

        PinPost();
        port.Points[0]=post with { World=new Vec(.0015f,1,5) };
        Check(Refresh() && menu.Point?.Target==post.At(2),"small registered hook jitter preserves the original choice");
        port.Points[0]=post with { World=new Vec(.003f,1,5) };
        Check(!Refresh() && !menu.ConfirmPoint(hooks) && sent.Count==0,
            "several small refreshes cannot accumulate into a different position");
        PinPost();
        port.Points[0]=post with { ObjectId=63 };
        Check(!Refresh() && !menu.ConfirmPoint(hooks) && sent.Count==0,"a replacement portable has a different identity");
        PinPost();
        port.Points[0]=post with { World=new Vec(.0008f,1,5) };
        Check(Refresh() && menu.ConfirmPoint(hooks) && sent.Count==1 && sent[0].Target==post.At(2),
            "a valid registered point confirms with the original position through sub-millimetre motion");
        bus.Emit(new Decision(new Request(1,2,1,sent[0]),false,"busy"));
        sent.Clear();
        Open(left);
        menu.Cycle(1);
        Check(Refresh(west) && menu.ConfirmPoint(hooks) && sent.Count==1 && sent[0].Target==right.At(2),
            "unchanged cycled point still confirms exactly once");

        foreach(uint kind in new uint[]{0,1})
        {
            var clip=new Intent(ActionKind.Clip,truck,Target:left.At(2),Ref:kind);
            var replacement=clip with { Target=clip.Target with { World=new Vec(-2.9999f,1,4) } };
            Check(!InteractionTarget.Same(clip,replacement),"E requires the exact displayed tree for both clip paths");
        }
    }
}
