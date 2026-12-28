using System;
using HillCrew.V1;

namespace HillCrew.Host;

internal sealed class GridMap
{
    private readonly object grid;
    private readonly int size;
    private GridMap(object source,int units) => (grid,size)=(source,units);

    // Only use the installed manager's own grid projection, never a guessed
    // world size or a second map screen. The mask must cover the entire map.
    public static GridMap Find(object manager,object map,object fog)
    {
        var source=Live.Get(manager,"FogOfWarManager");
        if(!Live.Alive(source) || Live.Get(manager,"MapWidth") is not float span || !float.IsFinite(span) || span<=0 ||
            Live.Get(map,"width") is not int side || side<=0 || Live.Get(map,"height") is not int h || h!=side ||
            Live.Get(fog,"width") is not int pixels || pixels<=0 || Live.Get(fog,"height") is not int height || pixels!=height ||
            Live.Call(source,"ScaleToGridSize",span) is not float count || !float.IsFinite(count) ||
            count<pixels-.01f || MathF.Abs(count-MathF.Round(count/pixels)*pixels)>.01f) return null;

        // The field manager can report 1024 units over a 512 pixel mask.
        // Establish the actual projection stride on both axes: the texture
        // resolution alone does not determine world coordinates.
        float r=span/8;
        if(!Read(source,new(-r,0,-r),out var a) || !Read(source,new(r,0,-r),out var b) ||
            !Read(source,new(-r,0,r),out var c)) return null;
        float x=(b.X-a.X)*4,y=(b.Y-a.Y)*4,z=(c.X-a.X)*4,w=(c.Y-a.Y)*4;
        float stride=MathF.Sqrt(x*x+y*y);
        if(!float.IsFinite(stride+z+w) || MathF.Abs(stride-MathF.Sqrt(z*z+w*w))>.01f ||
            MathF.Abs(x*z+y*w)>.01f*stride ||
            MathF.Min(MathF.Abs(stride-count),MathF.Abs(stride-pixels))>.01f) return null;
        return new GridMap(source,(int)MathF.Round(stride));
    }

    internal bool IsCurrent(object manager) => Live.Same(grid,Live.Get(manager,"FogOfWarManager")) &&
        Live.Get(Live.TypeOf("Il2Cpp.StateMapScreen"),"IsOpen") is false;
    private static bool Read(object service,Vec point,out MapPoint value)
    {
        value=default;
        var at=Live.Call(service,"WorldToGridPosition",Live.Vector(point));
        if(Live.Get(at,"x") is not float x || Live.Get(at,"y") is not float y || !float.IsFinite(x+y)) return false;
        value=new(x,y);
        return true;
    }
    internal bool Project(Vec point,out MapPoint uv)
    {
        uv=default;
        if(!Read(grid,point,out var p)) return false;
        uv=new(p.X/size,p.Y/size);
        return true;
    }
}
