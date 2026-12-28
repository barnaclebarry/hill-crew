using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;

namespace HillCrew.Local;

// Private paired observation. Do not open/focus a screen, move a pin, set
// input, or refresh a menu here. Sample the actual Unity menu and world map.
internal static class NavigationTrial
{
    private static readonly ConditionalWeakTable<CrewBus, Wheel> observations = new();

    internal static bool Observed(GameSession session, WheelItem item) =>
        session?.Host?.Bus is CrewBus bus && observations.TryGetValue(bus,out var wheel) &&
        wheel.opened==wheel.closed+1 && !wheel.fault && wheel.frames>0 &&
        wheel.selected==item.ToString() && (item==WheelItem.Neutral ? wheel.neutral :
            wheel.painted==wheel.selected && wheel.native==wheel.frames);

    internal static (string,ContextUIRadialMenuItem)[] Items(RadialMenu menu)=>Wheel.Catalog(menu);

    private sealed class Wheel
    {
        private bool prior;
        private RadialMenu borrowed;
        public int opened { get; private set; }
        public int closed { get; private set; }
        public int frames { get; private set; }
        public int native { get; private set; }
        public string painted { get; private set; }
        public bool restored { get; private set; }
        public bool neutral { get; private set; }
        public bool fault { get; private set; }
        public string mode { get; private set; }
        public string selected { get; private set; }
        public string[] order { get; private set; }
        public string[] enabled { get; private set; }
        public object diagnostic { get; private set; }
        private int lastMap;
        internal object lookup;

        internal void ReadMap(GameSession session,CrewState state)
        {
            if(Live.Get(session,"MapRequests") is not int request || request==lastMap) return;
            lastMap=request;
            if (session.MapOpen || Live.Get(session,"MapStage") as string=="closed") return;
            try
            {
                var manager=MapManager.Instance;
                var texture=manager?.MapTexture;
                var fog=manager?.FogOfWarManager?.FogOfWarTexture;
                var views=new List<object>();
                var type=typeof(MapView);
                var native=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type)??type;
                foreach(var raw in Live.Elements(Live.Call(typeof(Resources),"FindObjectsOfTypeAll",native),16))
                {
                    if(Live.Project(raw,type) is not MapView view || view==null) continue;
                    var image=view.mapRawImage;
                    var mask=view.fogOfWarRawImage;
                    static float[] RectOf(Rect box)=>float.IsFinite(box.x+box.y+box.width+box.height) ?
                        new[]{ box.x,box.y,box.width,box.height } : null;
                    object Projection()
                    {
                        if(!view.IsInitialized || view.IsSpawningMap || image==null || mask==null ||
                            Live.Get(session.Host.Bus.FindTruck(state.Current),"transform") is not Transform truck || truck==null)
                            return null;
                        var p=truck.position;
                        var center=view.WorldToUIPosition(p);
                        if(!float.IsFinite(center.x+center.y)) return null;
                        var back=view.UIToWorldPosition(center,false);
                        if(!float.IsFinite(back.x+back.z)) return null;
                        return new { x=center.x,y=center.y,errorX=back.x-p.x,errorZ=back.z-p.z };
                    }
                    views.Add(new {
                        ready=view.IsInitialized,spawn=view.IsSpawningMap,
                        image=image!=null,mask=mask!=null,
                        terrain=image!=null && texture!=null && Live.Same(image.texture,texture),
                        fog=mask!=null && fog!=null && Live.Same(mask.texture,fog),
                        box=Detail(()=>RectOf(image.rectTransform.rect)),overlay=Detail(()=>RectOf(mask.rectTransform.rect)),
                        uv=Detail(()=>RectOf(image.uvRect)),fogUv=Detail(()=>RectOf(mask.uvRect)),
                        projection=Detail(Projection)
                    });
                }
                object Grid()
                {
                    if(manager==null || texture==null || fog==null) return null;
                    var service=manager.FogOfWarManager;
                    var width=manager.MapWidth;
                    var scaled=service.ScaleToGridSize(width);
                    float span=GridSpan(service,width,Vector3.zero);
                    return new { width,scaled,span,terrain=new[]{texture.width,texture.height},
                        fog=new[]{fog.width,fog.height}, modal=StateMapScreen.IsOpen };
                }
                lookup=new { service=manager!=null,terrain=texture!=null,fog=fog!=null,views,grid=Detail(Grid) };
            }
            catch(Exception ex) { lookup=new {error=ex.GetBaseException().GetType().Name}; }
        }

        // A Unity reference can be missing behind a non-null IL2CPP wrapper.
        // A missing optional detail cannot hide the other diagnostics. The
        // physical observation below still requires every scored property.
        private static object Detail(Func<object> read)
        {
            try { return read(); }
            catch (Exception) { return null; }
        }

        private static object Inspect(GameSession session)
        {
            var installed=Live.Get(session,"installed");
            if (Live.Get(installed,"menu") is not RadialMenu menu || menu==null)
                return new { bound=false };
            var active=menu.radialMenuItemsTransforms;
            var group=Detail(()=>menu.canvasGroupToActivate) as CanvasGroup;
            var fade=Detail(()=>menu.canvasGroupToFade) as CanvasGroup;
            var blocked=Live.Get(session,"unavailable") as Dictionary<WheelItem,string>;
            var items=new List<object>();
            foreach (var (key,item) in Catalog(menu))
            {
                bool listed=false;
                for (int i=0;active!=null && i<Math.Min(16,active.Count);i++)
                    if (Live.Same(active[i],item)) { listed=true; break; }
                items.Add(new
                {
                    key,listed,self=Detail(()=>item.gameObject.activeSelf),enabled=Detail(()=>item.selector.interactable),
                    icon=Detail(()=>item.icon.enabled),visible=Detail(()=>item.icon.gameObject.activeInHierarchy),
                    reason=blocked?.GetValueOrDefault(Enum.Parse<WheelItem>(key))
                });
            }
            return new
            {
                bound=true,surface=Live.Get(installed,"Surface")!=null,issue=Live.Get(installed,"SurfaceIssue"),open=menu.isOpen,
                running=menu.isActiveAndEnabled,registered=menu.firstTimeRegistered,
                restricted=menu.tutorialRestrictsMenuToWinch,listed=active?.Count,
                canvas=group!=null,alpha=Detail(()=>group.alpha),shown=Detail(()=>group.gameObject.activeInHierarchy),
                self=Detail(()=>group.gameObject.activeSelf),interactive=Detail(()=>group.interactable),
                blocks=Detail(()=>group.blocksRaycasts),
                foreground=Detail(()=>new { fade.isActiveAndEnabled,fade.alpha,fade.interactable,fade.blocksRaycasts }),items
            };
        }

        internal static (string,ContextUIRadialMenuItem)[] Catalog(RadialMenu menu) => new[]
        {
            ("Winch",menu.winchMenuItem), ("Tools",menu.toolsMenuItem),
            ("Photo",menu.photoModeMenuItem), ("Compendium",menu.compendiumItem),
            ("Map",menu.openMapMenuItem), ("Camera",menu.cameraModeMenuItem),
            ("Ignition",menu.ignitionMenuItem), ("Music",menu.musicMenuItem)
        };

        public Wheel(CrewBus bus, GameSession session)
        {
            bus.On<RenderView>(_ =>
            {
                if (!ReferenceEquals(bus,session.Host?.Bus)) return;
                try { Observe(session); }
                catch (Exception) { fault = true; }
            });
        }

        // The backing and glyphs have separate CanvasGroups. Both must be
        // legible but inert while borrowed, even for a two-frame selection.
        private static bool Group(CanvasGroup panel,bool showing) =>
            panel!=null && panel.isActiveAndEnabled && panel.gameObject.activeInHierarchy &&
            panel.interactable!=showing && panel.blocksRaycasts!=showing &&
            (showing ? panel.alpha is >=.98f and <=1f : panel.alpha is >=0f and <.02f);

        private void Observe(GameSession session)
        {
            var picker = session.Picker;
            if (picker.Page != PickerPage.Radial)
            {
                if (!prior) return;
                prior = false;
                closed++;
                if (borrowed != null && !borrowed.isOpen && !borrowed.isActiveAndEnabled)
                    restored=Group(borrowed.canvasGroupToActivate,false) && Group(borrowed.canvasGroupToFade,false);
                borrowed = null;
                return;
            }
            if (!prior)
            {
                prior = true;
                opened++;
                restored = fault = false;
                neutral = true;
                frames = native = 0;
                mode = Live.Get(session,"self") is CrewState actor ? actor.Mode.ToString() : "";
                var labels = new List<string>();
                var permitted = new List<string>();
                foreach (var item in picker.Order)
                {
                    labels.Add(item.ToString());
                    if (Live.Call(session,"WheelAvailable",item) is true) permitted.Add(item.ToString());
                }
                order = labels.ToArray();
                enabled = permitted.ToArray();
                try { diagnostic=Inspect(session); }
                catch(Exception e) { diagnostic=new { error=e.GetBaseException().GetType().Name,
                    issue=Live.Get(Live.Get(session,"installed"),"SurfaceIssue") }; }
            }
            frames++;
            selected = picker.Sector.ToString();
            painted = null;
            neutral &= picker.Sector == WheelItem.Neutral;
            if (Live.Get(Live.Get(session,"installed"),"menu") is not RadialMenu menu || menu == null ||
                menu.isOpen || menu.isActiveAndEnabled || !menu.firstTimeRegistered ||
                Live.Get(session,"self") is not CrewState state || state.Player != session.Host.Bus.Current.Me ||
                !Live.Same(menu.localPlayerCarWinchSystem,Live.VehicleWinch(session.Host.Bus.FindTruck(state.Home))) ||
                !Live.Same(menu.localPlayerVehicleInput,menu.localPlayerCarWinchSystem?.vehicleInput)) return;
            if (!Group(menu.canvasGroupToActivate,true) || !Group(menu.canvasGroupToFade,true)) return;
            var actual = new string[8];
            foreach (var (name,item) in Catalog(menu))
            {
                if (item == null || item.icon == null) return;
                var p = item.transform.localPosition;
                if (!float.IsFinite(p.x+p.y) || p.x*p.x+p.y*p.y < .001f) return;
                int index = ((int)Math.Round(Math.Atan2(p.x,p.y) * 4 / Math.PI) + 8) % 8;
                if (actual[index] != null || name != order[index]) return;
                if (Array.IndexOf(enabled,name) >= 0 && (!item.icon.enabled || !item.icon.gameObject.activeInHierarchy))
                    return;
                if (name == selected && Array.IndexOf(enabled,name) >= 0 &&
                    Live.Get(Live.Get(Live.Get(session,"installed"),"Surface"),"gold") is Color gold &&
                    item.icon.color == gold) painted = name;
                actual[index] = name;
            }
            borrowed = menu;
            native++;
        }
    }

    private static float Read(object value,string key) =>
        Live.Get(value,key) is float n && float.IsFinite(n) ? n : throw new MissingMemberException(key);

    private static float CropError(object actual,Rect uv,object window)
    {
        float error = MathF.Abs(Read(actual,"X") - uv.x - Read(window,"X")*uv.width);
        error += MathF.Abs(Read(actual,"Y") - uv.y - Read(window,"Y")*uv.height);
        error += MathF.Abs(Read(actual,"Width") - Read(window,"Width")*uv.width);
        return error + MathF.Abs(Read(actual,"Height") - Read(window,"Height")*uv.height);
    }

    // Check the portion actually on screen at each corner, not just the
    // dimensions of the two stock RawImages (their borders can differ).
    private static float FogError(object actual,MapView view,float x,float y,float size)
    {
        var image=view.mapRawImage.rectTransform;
        var mask=view.fogOfWarRawImage.rectTransform;
        var rect=image.rect;
        var backing=mask.rect;
        var uv=view.fogOfWarRawImage.uvRect;
        float check=0;
        for(int i=0;i<4;i++)
        {
            float u=i&1,v=i>>1;
            var local=new Vector3(rect.x+(x+size*u)*rect.width,rect.y+(y+size*v)*rect.height,0);
            var point=mask.InverseTransformPoint(image.TransformPoint(local));
            float a=(point.x-backing.x)/backing.width,b=(point.y-backing.y)/backing.height;
            if(!float.IsFinite(a+b) || a<0 || a>1 || b<0 || b>1) return 1;
            check+=MathF.Abs(uv.x+a*uv.width-Read(actual,"X")-u*Read(actual,"Width"));
            check+=MathF.Abs(uv.y+b*uv.height-Read(actual,"Y")-v*Read(actual,"Height"));
        }
        return check;
    }

    private static float GridSpan(FogOfWarManager grid,float width,Vector3 point)
    {
        float r=width/16;
        var a=grid.WorldToGridPosition(point-new Vector3(r,0,0));
        var b=grid.WorldToGridPosition(point+new Vector3(r,0,0));
        var c=grid.WorldToGridPosition(point-new Vector3(0,0,r));
        var d=grid.WorldToGridPosition(point+new Vector3(0,0,r));
        float x=(b-a).magnitude*8,z=(d-c).magnitude*8;
        return float.IsFinite(x+z) && MathF.Abs(x-z)<=.01f ? x : -1;
    }

    // Invert the displayed point against three other native samples. No
    // orientation, scale or origin comes from the inset's projection.
    private static Vector3 Unproject(FogOfWarManager grid,Vector2 center,Vector3 anchor)
    {
        var origin=anchor+new Vector3(-16,0,-16);
        var basePoint=grid.WorldToGridPosition(origin);
        var dx=grid.WorldToGridPosition(origin+new Vector3(32,0,0))-basePoint;
        var dz=grid.WorldToGridPosition(origin+new Vector3(0,0,32))-basePoint;
        var at=center-basePoint;
        float det=dx.x*dz.y-dx.y*dz.x;
        if(!float.IsFinite(det) || MathF.Abs(det)<1e-6f) throw new InvalidOperationException();
        return origin+new Vector3((at.x*dz.y-at.y*dz.x)*32/det,0,(at.y*dx.x-at.x*dx.y)*32/det);
    }

    private static object Inset(GameSession session,CrewState state)
    {
        var map = Live.Get(session,"Inset");
        if (map == null) return null;
        var view = Live.Get(map,"View") as MapView;
        var service = Live.Get(map,"grid");
        bool direct=service!=null;
        if (Live.Get(session.Host.Bus.FindTruck(state.Current),"transform") is not Transform vehicle || vehicle == null)
            return new {error="projection"};
        var manager = MapManager.Instance;
        if (manager == null || manager.MapTexture == null || manager.FogOfWarManager?.FogOfWarTexture == null)
            return new {error="textures"};
        var grid=manager.FogOfWarManager;
        var fog=grid.FogOfWarTexture;
        float units=0;
        if(direct)
        {
            if(view!=null || StateMapScreen.IsOpen || !Live.Same(grid,Live.Get(service,"grid")) ||
                fog.width<=0 || fog.width!=fog.height) return new {error="grid"};
            float scaled=grid.ScaleToGridSize(manager.MapWidth);
            float measured=GridSpan(grid,manager.MapWidth,vehicle.position);
            if(!float.IsFinite(scaled) || measured<=0 ||
                MathF.Min(MathF.Abs(measured-scaled),MathF.Abs(measured-fog.width))>.01f)
                return new {error="span",measured,scaled,width=fog.width};
            units=MathF.Round(measured);
        }
        else if(view==null || !view.IsInitialized || view.IsSpawningMap ||
            view.mapRawImage==null || view.fogOfWarRawImage==null) return new {error="projection"};
        var anchor = vehicle.position;
        var direction = vehicle.forward;
        if (state.Mode == Mode.Walking)
        {
            if (Live.Get(session,"feet") is not Vec feet || Live.Get(session,"view") is not LocalView look)
                return new {error="walker"};
            anchor = new Vector3(feet.X,feet.Y,feet.Z);
            direction = Quaternion.Euler(0,look.Yaw,0) * Vector3.forward;
        }
        var rect = direct ? new Rect(0,0,units,units) : view.mapRawImage.rectTransform.rect;
        var center = direct ? grid.WorldToGridPosition(anchor) : view.WorldToUIPosition(anchor);
        var ahead = direct ? grid.WorldToGridPosition(anchor + direction * 10) : view.WorldToUIPosition(anchor + direction * 10);
        var axis = new Vector2((ahead.x-center.x)/rect.width,(ahead.y-center.y)/rect.height).normalized;
        var heading = Live.Get(map,"Heading");
        var plotted = Live.Get(map,"Position");
        var window = Live.Get(map,"Window");
        float x = Read(window,"X"), y = Read(window,"Y"), size = Read(window,"Width");
        float px = Read(plotted,"X"), py = Read(plotted,"Y");
        float dx = (center.x-rect.x)/rect.width - px, dy = (center.y-rect.y)/rect.height - py;
        var back = direct ? Unproject(grid,new Vector2(px*units,py*units),anchor) : view.UIToWorldPosition(center,false);
        var full=new Rect(0,0,1,1);
        var terrainUv=Live.Get(map,"TerrainUV");
        var fogUv=Live.Get(map,"FogUV");
        float terrainCrop=CropError(terrainUv,direct ? full : view.mapRawImage.uvRect,window);
        float fogCrop=direct ? CropError(fogUv,full,window) : FogError(fogUv,view,x,y,size);
        return new
        {
            source=direct ? "native-grid" : "native-view",units,u=px,v=py,span=manager.MapWidth,
            truck=state.Current.NetworkId, generation=state.Current.Generation, x, y, size,
            texture=(direct || Live.Same(manager.MapTexture,view.mapRawImage.texture)) && Live.Same(manager.MapTexture,Live.Get(map,"Terrain")),
            fog=(direct || Live.Same(fog,view.fogOfWarRawImage.texture)) && Live.Same(fog,Live.Get(map,"Fog")),
            inFrame=size==Read(window,"Height") && px>=x && px<=x+size && py>=y && py<=y+size,
            errorUv=MathF.Sqrt(dx*dx+dy*dy), errorM=MathF.Sqrt((back.x-anchor.x)*(back.x-anchor.x)+(back.z-anchor.z)*(back.z-anchor.z)),
            aligned=axis.x*Read(heading,"X")+axis.y*Read(heading,"Y"),
            crop=terrainCrop+fogCrop,terrainCrop,fogCrop,height=Read(window,"Height"),
            terrainW=Read(terrainUv,"Width"),terrainH=Read(terrainUv,"Height"),
            fogW=Read(fogUv,"Width"),fogH=Read(fogUv,"Height"),
            paints=Live.Get(map,"Painted"), ageMs=session.Host.Bus.Current.NowMs-(long)Live.Get(map,"PaintedAt")
        };
    }

    internal static object Sample(FusionPlayer player,GameSession session)
    {
        try
        {
            var owner = player?.Object;
            if (session?.Host is not CrewHost crew || owner == null || !owner.IsValid || !owner.HasInputAuthority ||
                !Live.Same(owner.Runner,session.Runner) || owner.Runner.IsResimulation ||
                Live.Get(session,"self") is not CrewState state || state.Player != crew.Bus.Current.Me ||
                owner.InputAuthority.RawEncoded != state.Player || owner.Id.Raw != state.Home.NetworkId) return null;
            if (!observations.TryGetValue(crew.Bus,out var wheel))
                observations.Add(crew.Bus,wheel=new Wheel(crew.Bus,session));
            var maps = GameInput.GetActiveMaps();
            wheel.ReadMap(session,state);
            return new
            {
                wheel, stage=session.Picker.Page.ToString(), open=session.MapOpen, inset=Inset(session,state),
                zoom=MapZoomTrial.Sample(),
                requests=Live.Get(session,"MapRequests"),reason=Live.Get(session,"MapStage"),lookup=wheel.lookup,
                top=maps == null || maps.Length == 0 ? "" : FieldProof.Asset(maps[0].ToString()),
                orbit=GameInput.IsMapActive(GameInput.Map.UIWithCameraZoomAndOrbit),
                // The input owner can drive while lastConfirmedInput still
                // reads zero locally. Observe the current game action and the
                // input frame consumed by the truck independently.
                throttlePressed=state.Mode==Mode.Driving && GameInput.IsReady
                    ? GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed() : (bool?)null,
                frameThrottle=state.Mode==Mode.Driving ? player.CurrentFrameInput.Throttle : (float?)null,
                driving=GameInput.IsMapActive(GameInput.Map.Driving), modal=StateMapScreen.IsOpen
            };
        }
        catch (Exception ex) { return new {error=ex.GetBaseException().GetType().Name}; }
    }
}
