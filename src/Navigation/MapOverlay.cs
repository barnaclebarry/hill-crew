using System;

namespace HillCrew.Host;

internal sealed partial class UnityOverlay
{
    private int mapFont;
    private object mapArrow,mapEdge;

    private void DrawMap(GameSession session,float width,float height)
    {
        var map=session.Inset;
        if(map==null) return;
        float size=Math.Min(width*.31f,height*.36f);
        float x=width-size-priorFont,y=(height-size)/2;
        var panel=Area(x,y,size,size);
        // Clip a scaled full texture to the inset. Unity GUI coordinates
        // start at the upper left, texture coordinates at the lower left.
        void Draw(object texture,MapBounds uv)
        {
            float w=size/uv.Width,h=size/uv.Height;
            if(!float.IsFinite(w+h) || w<=0 || h<=0 ||
                !Live.Invoke(gui,"DrawTexture",out _,Area(-uv.X*w,(uv.Y+uv.Height-1)*h,w,h),texture))
                throw new InvalidOperationException("Map layer unavailable.");
        }
        void Symbol(MapPoint uv,string label,object style)
        {
            var p=map.Window.Unit(uv);
            if(p.X is <0 or >1 || p.Y is <0 or >1) return;
            float w=Math.Min(size,priorFont*(label.Length*.70f+1)),h=priorFont*1.7f;
            float left=Math.Clamp(p.X*size-w/2,0,size-w);
            float top=Math.Clamp((1-p.Y)*size-h/2,0,Math.Max(0,size-h));
            Write(Area(left+1,top+1,w,h),label,shadow);
            Write(Area(left,top,w,h),label,style);
        }
        void Contrast(float cx,float cy,float side,string label,object ink,object edge)
        {
            side=Math.Min(side,size);
            float l=Math.Clamp(cx-side/2,0,size-side),t=Math.Clamp(cy-side/2,0,size-side);
            Write(Area(l-1,t,side,side),label,edge);
            Write(Area(l+1,t,side,side),label,edge);
            Write(Area(l,t-1,side,side),label,edge);
            Write(Area(l,t+1,side,side),label,edge);
            Write(Area(l,t,side,side),label,ink);
        }
        try
        {
            Live.Invoke(gui,"Box",out _,Area(x-3,y-3,size+6,size+6),"");
            if(!Live.Alive(map.Terrain) || !Live.Alive(map.Fog) ||
                gui.GetMethod("EndGroup",Type.EmptyTypes)==null ||
                !Live.Invoke(gui,"BeginGroup",out _,panel)) { session.HideMissingMap(); return; }
            try
            {
                Draw(map.Terrain,map.TerrainUV);
                foreach(var mark in map.Symbols) if(mark.UnderFog) Symbol(mark.At,mark.Label,center);
                Draw(map.Fog,map.FogUV);
                foreach(var mark in map.Symbols) if(!mark.UnderFog) Symbol(mark.At,mark.Label,highlight);
                // The native fog is near white. Keep both navigation cues
                // legible there and over the dark contour lines.
                if(mapFont!=priorFont)
                {
                    mapFont=priorFont;
                    mapArrow=Centered(mapFont*2,1f,.80f,.18f);
                    mapEdge=Centered(mapFont*2,.04f,.08f,.12f);
                }
                var at=map.Window.Unit(map.Position);
                float px=at.X*size,py=(1-at.Y)*size;
                bool nearNorth=py<mapFont*2.6f && Math.Abs(px-size/2)<mapFont*1.6f;
                Contrast(nearNorth ? size-mapFont : size/2,mapFont,2*mapFont,"N",outline,cross);
                string arrow="↑↗→↘↓↙←↖"[PickerMenu.Octant(map.Heading.X,map.Heading.Y)].ToString();
                Contrast(px,py,3*mapFont,arrow,mapArrow,mapEdge);
            }
            finally { Live.Call(gui,"EndGroup"); }
            map.RecordPaint(session.Host.Bus.Current.NowMs);
        }
        catch(Exception) { session.HideMissingMap(); }
    }
}

public sealed partial class GameSession
{
    internal void HideMissingMap()
    {
        MapStage="repaint";
        CloseMap();
        Inform("Map display unavailable.");
    }
}
