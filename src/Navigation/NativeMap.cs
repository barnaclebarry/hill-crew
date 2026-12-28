using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Host;

internal readonly record struct MapPoint(float X,float Y);
internal readonly record struct MapBounds(float X,float Y,float Width,float Height)
{
    public static bool Read(object rectangle,out MapBounds bounds)
    {
        bounds=default;
        if(Live.Get(rectangle,"x") is not float x || Live.Get(rectangle,"y") is not float y ||
            Live.Get(rectangle,"width") is not float width || Live.Get(rectangle,"height") is not float height ||
            !float.IsFinite(x+y+width+height) || width<=0 || height<=0) return false;
        bounds=new(x,y,width,height);
        return true;
    }
    public MapPoint Unit(MapPoint p) => new((p.X-X)/Width,(p.Y-Y)/Height);
    public MapBounds Crop(MapBounds window) => new(X+window.X*Width,Y+window.Y*Height,
        Width*window.Width,Height*window.Height);
    public static MapBounds Around(MapPoint p,int zoom)
    {
        float size=1f/Math.Clamp(zoom,1,8);
        return new(Math.Clamp(p.X-size/2,0,1-size),Math.Clamp(p.Y-size/2,0,1-size),size,size);
    }
}
internal readonly record struct MapMark(MapPoint At,string Label,bool UnderFog);

// Use the initialized world map, or its active fog service before the first
// visit. Never initialize, focus or move the game's map controller.
internal sealed class NativeMap
{
    public readonly object View, Terrain, Fog;
    private readonly object manager;
    private readonly GridMap grid;
    private readonly MapBounds layout, terrainUv, fogUv;
    private readonly List<MapMark> symbols=new();
    public IReadOnlyList<MapMark> Symbols=>symbols;
    public MapPoint Position { get; private set; }
    public MapPoint Heading { get; private set; }
    public MapBounds Window { get; private set; }
    public MapBounds TerrainUV=>terrainUv.Crop(Window);
    public MapBounds FogUV=>fogUv.Crop(Window);
    internal int Painted { get; private set; }
    internal long PaintedAt { get; private set; }

    internal void RecordPaint(long now)
    {
        Painted++;
        PaintedAt=now;
    }

    private NativeMap(object manager,object view,object map,object fog,
        MapBounds layout,MapBounds mapUv,MapBounds fogUv,GridMap grid=null)
    {
        this.manager=manager;
        this.grid=grid;
        View=view;
        Terrain=map;
        Fog=fog;
        this.layout=layout;
        terrainUv=mapUv;
        this.fogUv=fogUv;
    }

    private static object Manager => Live.Get(Live.TypeOf("Il2Cpp.MapManager"),"Instance");
    private static object FogTexture(object map) => Live.Get(Live.Get(map,"FogOfWarManager"),"FogOfWarTexture");
    private static bool Valid(object view) => Live.Alive(view) && Live.Get(view,"IsInitialized") is true &&
        Live.Get(view,"IsSpawningMap") is false;
    private static bool Image(object image,object texture,out MapBounds rect,out MapBounds uv)
    {
        rect=uv=default;
        return Live.Alive(image) && Live.Same(Live.Get(image,"texture"),texture) &&
            MapBounds.Read(Live.Get(Live.Get(image,"rectTransform"),"rect"),out rect) &&
            MapBounds.Read(Live.Get(image,"uvRect"),out uv) && uv.X>=0 && uv.Y>=0 &&
            uv.X+uv.Width<=1 && uv.Y+uv.Height<=1;
    }

    // The native mask may deliberately overhang the map. Project all four
    // image corners into mask space. A rotated, clipped or mirrored overlay
    // cannot be represented by one rectangular UV crop.
    private static bool FogCoordinates(object image,MapBounds box,object fog,MapBounds overlay,
        MapBounds mask,out MapBounds crop)
    {
        crop=default;
        var from=Live.Get(image,"rectTransform");
        var to=Live.Get(fog,"rectTransform");
        bool At(float x,float y,out MapPoint p)
        {
            p=default;
            var world=Live.Call(from,"TransformPoint",Live.Vector(new Vec(x,y,0)));
            if(world==null || !Live.TryPosition(Live.Call(to,"InverseTransformPoint",world),out var local) ||
                MathF.Abs(local.Z)>.005f) return false;
            p=overlay.Unit(new MapPoint(local.X,local.Y));
            return p.X is >=0 and <=1 && p.Y is >=0 and <=1;
        }
        if(!At(box.X,box.Y,out var a) || !At(box.X+box.Width,box.Y,out var b) ||
            !At(box.X,box.Y+box.Height,out var c) || !At(box.X+box.Width,box.Y+box.Height,out var d) ||
            MathF.Abs(a.X-c.X)>1e-6f || MathF.Abs(a.Y-b.Y)>1e-6f ||
            MathF.Abs(b.X-d.X)>1e-6f || MathF.Abs(c.Y-d.Y)>1e-6f || d.X<=a.X || d.Y<=a.Y) return false;
        crop=mask.Crop(new MapBounds(a.X,a.Y,d.X-a.X,d.Y-a.Y));
        return true;
    }

    public static NativeMap Find()=>Find(out _);

    internal static NativeMap Find(out string stage)
    {
        stage="manager";
        var type=Live.TypeOf("Il2Cpp.MapView");
        var manager=Manager;
        if(type==null || !Live.Alive(manager)) return null;
        stage="textures";
        var map=Live.Get(manager,"MapTexture");
        var fog=FogTexture(manager);
        if(!Live.Alive(map) || !Live.Alive(fog)) return null;
        stage="views";
        var native=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type)??type;
        var list=Live.Call(Live.TypeOf("UnityEngine.Resources"),"FindObjectsOfTypeAll",native);
        NativeMap found=null;
        bool spawning=false;
        foreach(var entry in Live.Elements(list,32))
        {
            var view=Live.Project(entry,type);
            if(Live.Alive(view) && Live.Get(view,"IsSpawningMap") is true) spawning=true;
            if(!Valid(view)) continue;
            stage="images";
            var foreground=Live.Get(view,"fogOfWarRawImage");
            var background=Live.Get(view,"mapRawImage");
            if(!Image(background,map,out var box,out var uv) ||
                !Image(foreground,fog,out var overlay,out var mask)) continue;
            stage="rectangles";
            if(!FogCoordinates(background,box,foreground,overlay,mask,out var crop)) continue;
            if(found!=null) { stage="ambiguous"; return null; }
            found=new NativeMap(manager,view,map,fog,box,uv,crop);
        }
        if(found!=null || stage!="views" || spawning || Live.Get(Live.TypeOf("Il2Cpp.StateMapScreen"),"IsOpen") is not false)
            return found;
        stage="grid";
        if(GridMap.Find(manager,map,fog) is not GridMap nativeGrid) return null;
        var full=new MapBounds(0,0,1,1);
        return new NativeMap(manager,null,map,fog,full,full,full,nativeGrid);
    }

    private bool Project(Vec point,out MapPoint projected,bool verify=false)
    {
        if(grid!=null) return grid.Project(point,out projected);
        projected=default;
        var pixel=Live.Call(View,"WorldToUIPosition",Live.Vector(point));
        if(Live.Get(pixel,"x") is not float x || Live.Get(pixel,"y") is not float y ||
            !float.IsFinite(x+y)) return false;
        if(verify && (!Live.TryPosition(Live.Call(View,"UIToWorldPosition",pixel,false),out var back) ||
            !float.IsFinite(back.X+back.Z) || Math.Abs(back.X-point.X)>.15f || Math.Abs(back.Z-point.Z)>.15f))
            return false;
        projected=layout.Unit(new MapPoint(x,y));
        return true;
    }

    public bool Follow(Vec anchor,Vec facing,int zoom)
    {
        if(!(grid?.IsCurrent(manager)??Valid(View)) || !Live.Same(Manager,manager) || !Live.Same(Live.Get(manager,"MapTexture"),Terrain) ||
            !Live.Same(FogTexture(manager),Fog) || !Live.Alive(Terrain) || !Live.Alive(Fog) ||
            !Project(anchor,out var focal,true) || focal.X is <0 or >1 || focal.Y is <0 or >1 ||
            !Project(new Vec(anchor.X+facing.X*10,anchor.Y,anchor.Z+facing.Z*10),out var look)) return false;
        float dx=look.X-focal.X,dy=look.Y-focal.Y;
        float length=MathF.Sqrt(dx*dx+dy*dy);
        if(!float.IsFinite(length) || length<1e-6f) return false;
        Position=focal;
        Heading=new MapPoint(dx/length,dy/length);
        Window=MapBounds.Around(focal,zoom);
        return true;
    }

    public void Mark(Vec point,string label,bool underFog=false)
    {
        if(Project(point,out var at) && at.X is >=0 and <=1 && at.Y is >=0 and <=1)
            symbols.Add(new(at,label,underFog));
    }

    internal void ReadPins(object network,object runner)
    {
        if(Live.Alive(network) && Live.Same(Live.Get(network,"Runner"),runner) &&
            Live.Get(Live.Get(network,"Object"),"IsValid") is true)
        {
            var pins=Live.Get(network,"PlayerRefToPinpointPosition");
            foreach(var player in Live.Elements(Live.Get(runner,"ActivePlayers"),32))
            {
                object[] args={player,Live.Vector(default)};
                if(GameWorld.Id(player)>0 && Live.Call(pins,"TryGet",args) is true &&
                    Live.TryPosition(args[1],out var pin)) Mark(pin,"P"+GameWorld.Id(player)+" pin");
            }
        }
    }

    public void ReadSymbols(object runner)
    {
        symbols.Clear();
        foreach(var entity in Live.Elements(Live.Get(manager,"MapTrackedTransforms"),128))
        {
            if(!Live.Alive(entity) || Live.Get(entity,"VisibleOnMap") is not true ||
                !Live.TryPosition(Live.Get(Live.Get(entity,"transform"),"position"),out var p)) continue;
            Mark(p,"+",true);
        }
        ReadPins(Live.Get(Live.TypeOf("Il2Cpp.MapNetworkManager"),"Instance"),runner);
        var points=Live.Get(View,"POIMapIconsByPOI");
        var type=Live.TypeOf("Il2Cpp.ObjectiveData");
        foreach(var icon in Live.Elements(Live.Get(points,"Values"),512))
        {
            if(!Live.Alive(icon) || Live.Get(Live.Get(icon,"gameObject"),"activeSelf") is not true) continue;
            var data=Live.Project(Live.Get(icon,"PointOfInterestData"),type);
            if(Live.Get(data,"IsActive") is not true || Live.Get(data,"Completed") is not false) continue;
            var poi=Live.Get(icon,"PointOfInterest");
            if(!Live.TryPosition(Live.Get(Live.Get(poi,"transform"),"position"),out var at)) continue;
            bool above=Live.Call(Live.Get(icon,"transform"),"IsChildOf",Live.Get(View,"aboveFogOfWarTransform")) is true;
            Mark(at,"!",!above);
        }
    }
}
