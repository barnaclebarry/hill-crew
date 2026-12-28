using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityEngine
{
    public static partial class GUI
    {
        public static readonly List<(Rect Bounds,object Texture)> Layers=new();
        public static bool Group;
        public static Rect Clip;
        public static object FailLayer;
        public static void BeginGroup(Rect region)
        {
            if(Group) throw new InvalidOperationException();
            Group=true;
            Clip=region;
            Layers.Clear();
        }
        public static void DrawTexture(Rect destination,object texture)
        {
            if(!Group || ReferenceEquals(FailLayer,texture)) throw new InvalidOperationException();
            Layers.Add((destination,texture));
        }
        public static void EndGroup() => Group=false;
    }
}

namespace UnityEngine.InputSystem
{
    public sealed class Mouse
    {
        public static Mouse current;
        public Stick scroll=new();
    }
}
namespace Il2Cpp
{
    public static class StateMapScreen { public static bool IsOpen; }
    public sealed class ObjectiveData { public bool IsActive=true,Completed; }
    public sealed class MapManager
    {
        public float MapWidth;
        public static MapManager Instance;
        public object MapTexture=new();
        public object FogOfWarManager=new {FogOfWarTexture=new object()};
        public object[] MapTrackedTransforms=
        {
            new {VisibleOnMap=true,transform=new {position=new Vector3(9,0,12)}},
            new {VisibleOnMap=false,transform=new {position=new Vector3(1,0,2)}}
        };
    }
    public sealed class MapView
    {
        public bool IsInitialized=true,IsSpawningMap,BadInverse;
        public sealed class Panel
        {
            public Rect rect=new(-512,-512,1024,1024);
            public float Shift;
            public bool Rotated;
            public Vector3 TransformPoint(Vector3 point)=>new(point.x+Shift,point.y,point.z);
            public Vector3 InverseTransformPoint(Vector3 point)=>Rotated
                ? new(-point.y,point.x-Shift,point.z) : new(point.x-Shift,point.y,point.z);
        }
        public sealed class Image
        {
            public object texture;
            public Rect uvRect=new(.05f,.05f,.9f,.9f);
            public Panel rectTransform=new();
        }
        public Image mapRawImage=new() { texture=MapManager.Instance.MapTexture };
        public Image fogOfWarRawImage=new() { texture=Live.Get(MapManager.Instance.FogOfWarManager,"FogOfWarTexture") };
        public readonly ObjectiveData Current=new();
        public object POIMapIconsByPOI=>new {Values=new[]
        {
            new {gameObject=new {activeSelf=true},PointOfInterestData=Current,
                PointOfInterest=new {transform=new {position=new Vector3(11,0,12)}}}
        }};
        // Nontrivial projection so using raw X/Z would cause a failure.
        public Vector2 WorldToUIPosition(Vector3 v)=>new((v.z-3)*2,-(v.x-2)*2);
        public Vector3 UIToWorldPosition(Vector2 v,bool raycast)
        {
            if(raycast) throw new InvalidOperationException("Unexpected terrain ray");
            return new(2-v.y/2+(BadInverse?1:0),0,3+v.x/2);
        }
    }
}
internal static partial class Program
{
    private sealed class GridService
    {
        public object FogOfWarTexture=new {width=512,height=512};
        public float Span=512,Units=512,Skew;
        public bool WrongScale;
        public Vector2 WorldToGridPosition(Vector3 v)=>new((.5f+(v.z-3)*2/512)*Units+v.x*Skew,
            (.5f-(v.x-2)*2/512)*Units);
        public float ScaleToGridSize(float value)=>WrongScale ? 3*value : Span*value/256;
    }
    private sealed class MapSeat : ISeatPort
    {
        public int Pushes,Captures,Pops;
        public object CaptureCamera() { Captures++; return this; }
        public ParkingBrake ReadBrake(Truck home)=>ParkingBrake.AutoHandbrake;
        public Guid PushOrbitMap() { Pushes++; return Guid.NewGuid(); }
        public void Park(Truck home) { }
        public void FollowTruck(Truck occupied) { }
        public void FollowWalker(CameraTarget target) { }
        public void RestoreCamera(object saved) { }
        public void PopMap(Guid token)=>Pops++;
        public void RestoreBrake(Truck home,ParkingBrake original) { }
    }

    private sealed class MapRig
    {
        public Vector3 position=new(2,1,3),forward=new(0,0,1);
    }
    private sealed class MarkerPins
    {
        public bool TryGet(PlayerRef player,out Vector3 position)
        {
            position=new(4,0,8);
            return player.RawEncoded==2;
        }
    }
    private static void NavigationTests()
    {
        var manager=MapManager.Instance=new();
        var view=new MapView();
        Resources.Maps=new object[]{view};
        var keys=new HashSet<string>();
        var seat=new MapSeat();
        using var session=new GameSession(new CrewSettings(),new GameWorld(),_=>true,keys.Contains,_=>{},
            bus=>bus.Register<ISeatPort>(seat));
        Live.Set(session,"world",new World(Runner,1,true,true));
        Live.Call(session,"Begin",0L,1);
        var bus=session.Host.Bus;
        var home=new Truck(10,1);
        var other=new Truck(11,1);
        var actor=new CrewState(1,Mode.Riding,home,other,1,default);
        var car=new MapRig();
        var mouse=Mouse.current=new Mouse();
        long ms=0;
        void Input(params string[] held)
        {
            keys.Clear(); keys.UnionWith(held);
            Live.Set(session,"last",ms+=20);
            Live.Call(session,"BeforeFrame",true);
            Live.Call(session,"AfterFrame",true);
        }
        try
        {
            bus.Emit(new TruckView(home,1,default,0));
            bus.Emit(new TruckView(other,2,default,0));
            bus.Emit(actor);
            bus.Track(other,new {transform=car});
            bus.Track(home,new {transform=new MapRig{position=new(950,0,0)}});
            Live.Call(session,"Resume");
            var candidate=NativeMap.Find();
            Assert(candidate?.Follow(new(2,1,3),new(0,0,1),4)==true,"registered map can round trip the occupied center");
            var maskPanel=view.fogOfWarRawImage.rectTransform;
            maskPanel.rect=new(-513.33325f,-513.33325f,1026.6665f,1026.6665f);
            var bordered=NativeMap.Find();
            Assert(bordered?.Follow(new(2,1,3),new(0,0,1),4)==true &&
                MathF.Abs(bordered.FogUV.Width-.9f*.25f*1024/1026.6665f)<1e-6f &&
                MathF.Abs(bordered.FogUV.X+bordered.FogUV.Width/2-.5f)<1e-6f,
                "sample only the centered mask region corresponding to the 2048 vs 2053.333 native image ratio");
            maskPanel.Shift=1;
            var shifted=NativeMap.Find();
            Assert(shifted?.Follow(new(2,1,3),new(0,0,1),4)==true &&
                MathF.Abs(bordered.FogUV.X-shifted.FogUV.X-.9f/1026.6665f)<1e-6f,
                "overhang uses the actual relative transforms, including asymmetric margins");
            maskPanel.Shift=2;
            Assert(NativeMap.Find()==null,"a partial mask cannot expose a strip of terrain");
            maskPanel.Shift=0;
            maskPanel.Rotated=true;
            Assert(NativeMap.Find()==null,"a rotated mask cannot be represented by aligned UVs");
            maskPanel.Rotated=false;
            maskPanel.rect=new(-512,-512,1024,1024);
            candidate.ReadSymbols(Runner);
            Input(); Input("mKey"); Input("mKey");
            var map=session.Inset;
            Assert(session.MapOpen && !session.Paused && map.Position==new MapPoint(.5f,.5f) &&
                map.Heading==new MapPoint(1,0),"passenger inset follows the occupied truck in projected coordinates");
            Assert(map.Symbols.Count(s=>s.Label=="+")==1 && map.Symbols.Any(s=>s.Label=="!" && s.UnderFog),
                "tracked visibility and native objective fog layer survive projection");
            map.ReadPins(new {Runner,Object=new {IsValid=true},PlayerRefToPinpointPosition=new MarkerPins()},Runner);
            Assert(map.Symbols.Single(s=>s.Label.EndsWith(" pin")).Label=="P2 pin",
                "read only the installed player pin dictionary for this runner");
            car.position=new(258,2,259); car.forward=new(1,0,0);
            mouse.scroll.Value=new(0,120); Input(); Input();
            Assert(map.Heading==new MapPoint(0,-1) && map.Window==new MapBounds(.875f,0,.125f,.125f) &&
                map.FogUV==map.TerrainUV && map.FogUV.X+map.FogUV.Width<=1,
                "a bend and repeated zoom stop at the true image edge with matching fog UVs");
            mouse.scroll.Value=new(0,-120);
            for(int i=0;i<5;i++) Input();
            Assert(map.Window==new MapBounds(0,0,1,1),"zoom out never wraps the map or samples past the edge");
            mouse.scroll.Value=default;
            view.Current.Completed=true;
            map.ReadSymbols(Runner);
            Assert(map.Symbols.All(s=>s.Label!="!"),"completed objective no longer appears");
            Input("mKey"); Input();
            Assert(!session.MapOpen,"a fresh M press closes the inset");
            Input("qKey"); Input("qKey","downArrowKey"); Input();
            Assert(session.MapOpen && !session.Picker.Open && !session.Paused,"passenger Q hands off to the same read-only map");
            Live.Call(session,"Pause",false); Input("mKey");
            Live.Call(session,"Resume"); Input("mKey");
            Assert(!session.MapOpen,"a held map key across focus loss cannot reopen the inset");
            Input(); Input("mKey");
            bus.Emit(actor with {Mode=Mode.Driving,Current=home,Seat=0});
            Input(); Input("mKey");
            Assert(!session.MapOpen && seat.Pushes==1 && seat.Captures==1 && seat.Pops==1,
                "inset never acquires a second input map or camera and seat exit restores both");
            bus.Emit(actor with {Mode=Mode.Walking,Current=home,Seat=-1});
            bus.Emit(new LocalPose(new Pose(1,new Vec(2,0,3),0,0,false)));
            bus.Emit(new LocalView(0,true,false));
            Input(); Input("mKey");
            Assert(session.Inset?.Position==new MapPoint(.5f,.5f),"on foot the map centers on the human");
            view.BadInverse=true; Input();
            Assert(!session.MapOpen && session.MapStage=="projection","reject inconsistent native inverse coordinates");
            view.BadInverse=false; view.IsSpawningMap=true; Input("mKey");
            Assert(!session.MapOpen && session.MapStage=="views","never open the spawning map");
            Input(); view.IsSpawningMap=false; view.fogOfWarRawImage.texture=new object(); Input("mKey");
            Assert(!session.MapOpen && session.MapStage=="images","do not expose unverified fog or a different scene texture");
            var isolated=new GridService();
            var rawMask=isolated.FogOfWarTexture;
            manager.MapTexture=new {width=1024,height=1024};
            manager.MapWidth=256;
            manager.FogOfWarManager=isolated;
            Assert(NativeMap.Find()==null,"no grid fallback for inconsistent initialized images");
            view.IsInitialized=false;
            Input(); Input("mKey"); Input();
            var directly=session.Inset;
            Assert(directly!=null && directly.View==null && directly.Follow(new(2,1,3),new(0,0,1),4) &&
                directly.Position==new MapPoint(.5f,.5f) && directly.Heading==new MapPoint(1,0) &&
                directly.Window==new MapBounds(.375f,.375f,.25f,.25f) && directly.Window==directly.FogUV &&
                directly.TerrainUV==directly.Window && ReferenceEquals(directly.Fog,rawMask),
                "without a modal view use only the current native fog grid and textures");
            using(var overlay=new UnityOverlay())
            {
                Assert(directly.Follow(new(34,1,67),new(0,0,1),4),"asymmetric crop fixture");
                int firstLabel=GUI.Text.Count;
                overlay.Draw(Array.Empty<string>(),session);
                var panel=GUI.Clip;
                var cues=GUI.Text.Skip(firstLabel).ToList();
                Assert(cues.Count(s=>s=="N")==5 && cues.Count(s=>s=="→")==5 &&
                    cues.LastIndexOf("→")>cues.LastIndexOf("N"),"outlined north and truck heading over the visible fog");
                Assert(directly.Painted==1 && !GUI.Group && GUI.Layers.Count==2 &&
                    ReferenceEquals(GUI.Layers[0].Texture,directly.Terrain) &&
                    ReferenceEquals(GUI.Layers[1].Texture,rawMask),"both borrowed layers painted in order in a closed group");
                foreach(var (bounds,_) in GUI.Layers)
                {
                    Assert(MathF.Abs(-bounds.x/bounds.width-.625f)<1e-5f &&
                        MathF.Abs(1-(panel.height-bounds.y)/bounds.height-.25f)<1e-5f &&
                        bounds.width==panel.width*4 && bounds.height==panel.height*4,
                        "scaled, clipped texture samples exactly the lower-left origin UV region");
                }
                GUI.FailLayer=rawMask;
                overlay.Draw(Array.Empty<string>(),session);
                GUI.FailLayer=null;
                Assert(!GUI.Group && !session.MapOpen && directly.Painted==1 && session.MapStage=="repaint",
                    "mask failure closes clipping and cannot count a successful paint");
            }
            StateMapScreen.IsOpen=true;
            Assert(!directly.Follow(new(2,1,3),new(0,0,1),4) && NativeMap.Find()==null,
                "a modal map supersedes the read-only grid");
            StateMapScreen.IsOpen=false;
            view.IsSpawningMap=true;
            Assert(NativeMap.Find()==null,"a spawning view is never borrowed for a field map");
            view.IsSpawningMap=false;
            isolated.WrongScale=true;
            Assert(NativeMap.Find()==null,"a grid not covering the complete native map fails closed");
            isolated.WrongScale=false;
            isolated.Span=1024;
            foreach(int units in new[]{512,1024})
            {
                isolated.Units=units;
                var measured=NativeMap.Find();
                Assert(measured?.Follow(new(34,1,35),new(1,0,0),4)==true &&
                    measured.Position==new MapPoint(.625f,.375f) && measured.Heading==new MapPoint(0,-1) &&
                    measured.FogUV==measured.TerrainUV,"a 512px mask uses the measured world span of "+units+" units");
            }
            isolated.Skew=.5f;
            Assert(NativeMap.Find()==null,"a sheared fog grid cannot be aligned to the terrain");
            isolated.Skew=0;
            isolated.Units=768;
            Assert(NativeMap.Find()==null,"unknown strides cannot select a zoom or grid from texture size");
            isolated.FogOfWarTexture=null;
            Assert(!directly.Follow(new(2,1,3),new(0,0,1),4) && NativeMap.Find()==null,
                "a missing fog texture immediately retires the projection");
        }
        finally
        {
            StateMapScreen.IsOpen=false;
            MapManager.Instance=null;
            GUI.FailLayer=null;
            GUI.Layers.Clear();
            Resources.Maps=Array.Empty<object>();
            Mouse.current=null;
        }
    }
}
