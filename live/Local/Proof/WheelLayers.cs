using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using HillCrew.Host;
using Il2Cpp;
using UnityEngine;
using UnityEngine.UI;

namespace HillCrew.Local;

// Private only. This describes the rendered menu being photographed. Do not
// enable a canvas, request a rebuild, read player text or copy any sprite.
internal sealed class WheelLayers
{
    private readonly Dictionary<int,object> nodes=new();

    private static object Try(Func<object> read)
    {
        try { return read(); }
        catch(Exception e) { return new { error=e.GetBaseException().GetType().Name }; }
    }

    private static float[] Scale(Vector3 v)=>new[]{v.x,v.y,v.z};
    private static float[] Tint(Color c)=>new[]{c.r,c.g,c.b,c.a};
    private static object Alpha(CanvasGroup g)=>g==null ? null : new {
        g.enabled,g.isActiveAndEnabled,g.alpha,g.ignoreParentGroups,g.interactable,g.blocksRaycasts
    };

    private static object Ink(Graphic g)
    {
        var cr=g.canvasRenderer;
        if(cr==null) return null;
        return new { g.enabled,g.isActiveAndEnabled,tint=Tint(g.color),renderer=Tint(cr.GetColor()),
            alpha=cr.GetAlpha(),inherited=cr.GetInheritedAlpha(),cr.cull,cr.cullTransparentMesh,
            cr.hasRectClipping,cr.materialCount,cr.absoluteDepth,cr.relativeDepth };
    }

    private static object Box(Graphic g)
    {
        var canvas=g.canvas;
        if(canvas==null) return null;
        var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var tr=g.rectTransform;
        var r=tr.rect;
        Vector2 At(float x,float y)=>RectTransformUtility.WorldToScreenPoint(camera,tr.TransformPoint(x,y,0));
        var a=At(r.xMin,r.yMin);
        var b=At(r.xMax,r.yMin);
        var c=At(r.xMax,r.yMax);
        var d=At(r.xMin,r.yMax);
        return new { x=new[]{a.x,b.x,c.x,d.x},y=new[]{a.y,b.y,c.y,d.y},
            width=r.width,height=r.height,scale=canvas.scaleFactor,canvas.enabled,
            mode=canvas.renderMode.ToString(),lens=camera!=null };
    }

    private int Chain(Transform t)
    {
        if(t==null) return 0;
        int head=t.GetInstanceID();
        for(int i=0;i<16 && t!=null && nodes.Count<120;i++)
        {
            int key=t.GetInstanceID();
            if(nodes.ContainsKey(key)) break;
            var parent=t.parent;
            var go=t.gameObject;
            var control=Live.Component(go,typeof(Graphic)) as Graphic;
            var renderer=Live.Component(go,typeof(CanvasRenderer)) as CanvasRenderer;
            nodes[key]=new { parent=parent==null ? 0 : parent.GetInstanceID(),
                go.activeSelf,go.activeInHierarchy,scale=Scale(t.localScale),lossy=Scale(t.lossyScale),
                local=Scale(t.localPosition),world=Scale(t.position),
                group=Try(()=>Alpha(Live.Component(go,typeof(CanvasGroup)) as CanvasGroup)),
                text=Try(()=>Live.Alive(Live.Component(go,Live.TypeOf("TMPro.TMP_Text")))),
                graphic=control!=null && renderer!=null ? Try(()=>Ink(control)) : null };
            t=parent;
        }
        return head;
    }

    // Some labels and the selection plate are siblings of the Image.
    // Observe only these bounded branches of the known menu items.
    private int[] Controls(Transform t)
    {
        int count=Math.Min(6,t.childCount);
        var children=new int[count];
        for(int i=0;i<count;i++) children[i]=Chain(t.GetChild(i));
        return children;
    }

    private object Sample(RadialMenu menu,string sector)
    {
        var items=new List<object>();
        foreach(var (key,item) in NavigationTrial.Items(menu))
        {
            var icon=item?.icon;
            if(icon==null) { items.Add(new {key,missing=true}); continue; }
            items.Add(new {key,root=Try(()=>Chain(item.transform)),node=Try(()=>Chain(icon.transform)),
                controls=Try(()=>Controls(item.transform)),
                selector=Try(()=>Chain((Live.Get(item,"selector") as Component)?.transform)),
                image=Try(()=>Ink(icon)),rect=Try(()=>Box(icon)),
                sprite=Try(()=>Live.Alive(Live.Get(icon,"sprite"))),
                alternate=Try(()=>Live.Alive(Live.Get(icon,"overrideSprite")))});
        }
        object Group(string field)
        {
            var g=Live.Get(menu,field) as CanvasGroup;
            return g==null ? null : new {node=Chain(g.transform),value=Alpha(g)};
        }
        return new {sector,frame=Time.frameCount,width=Screen.width,height=Screen.height,
            menu.isOpen,menu.isActiveAndEnabled,menu.firstTimeRegistered,
            activate=Try(()=>Group("canvasGroupToActivate")),fade=Try(()=>Group("canvasGroupToFade")),
            layout=Try(()=>Chain((Live.Get(menu,"radialLayout") as Component)?.transform)),
            wedge=Try(()=>Chain(menu.selectorHighlightImage?.transform)),items,nodes};
    }

    internal static void Save(RadialMenu menu,string sector,string pngPath)
    {
        try
        {
            var run=Path.GetDirectoryName(pngPath);
            string At(string name)=>Path.Combine(run,name);
            string source=Path.GetFileName(pngPath);
            bool stock=source=="Host.picker.Stock.png";
            if(!stock && source is not ("Host.picker.Settled.png" or "Host.picker.Selected.png" or
                "Guest.picker.Settled.png" or "Guest.picker.Selected.png")) return;
            var role=source.Split('.')[0];
            var watch=At("watch");
            if(menu==null || !File.Exists(At("live")) || File.Exists(At("stop")) || File.Exists(At(role+".stop")) ||
                !File.Exists(watch) || (DateTime.UtcNow-File.GetLastWriteTimeUtc(watch)).TotalSeconds is <0 or >60) return;
            string mode=File.ReadAllText(At("mode.txt")).Trim();
            if(stock ? mode is not ("Stock" or "StockTools") || sector!="Stock" : mode!="Controls") return;
            string dest=Path.ChangeExtension(pngPath,".json");
            if(File.Exists(dest)) return;
            object report=Try(()=>new WheelLayers().Sample(menu,sector));
            File.WriteAllText(dest,JsonSerializer.Serialize(report));
        }
        catch(Exception) { /* A missing observation cannot disturb the native menu. */ }
    }
}
