using System;
using System.Collections;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace HillCrew.Local;

// Private pre-positioning for Spray only. Both drivers remain in their own
// parked trucks until the arc and the actual loose strip are established.
internal sealed class SprayLane : IDisposable
{
    private readonly string dir;
    private readonly SprayStage stage=new();
    private VehicleBase driver,other;
    private Vector3 origin,forward,side,guest;
    private Bounds hostBox,guestBox;
    private int probes,loose;
    private int patch=-1;
    private string grid;
    private float gap,minGap=float.MaxValue,turn,across,ahead,peak;
    private string rear;
    private string survey;
    private bool safe,lost;
    private int rearIndex=-1;
    private long observed,released;
    private Keyboard keys;
    internal static SprayLane Current { get; private set; }
    internal bool Busy => keys!=null;
    private const int Samples=180;

    private SprayLane(string dir) { this.dir=dir; }
    internal static void Configure(string dir,bool host)
    {
        Current?.Dispose();
        Current=host ? new(dir) : null;
    }

    internal static bool Body(VehicleBase car,out Bounds box)
    {
        box=default;
        var info=car.GetComponent<VehicleCustomizationController>()?.CurrentCarInfo;
        if (info==null) return false;
        box=info.CarColliderBounds;
        var e=box.extents;
        return e.x is >=.55f and <=1.06f && e.y is >.30f and <1.35f && e.z is >=1.3f and <=2.10f &&
            MathF.Abs(box.center.x)<.12f && MathF.Abs(box.center.z)<.27f;
    }

    // Separation of both full, tilted stock collider boxes along either
    // parked truck axis. A positive value bounds the true separation below.
    private float Clearance()
    {
        var a=driver.cachedRigidbody.transform;
        var b=other.cachedRigidbody.transform;
        var delta=a.TransformPoint(hostBox.center)-b.TransformPoint(guestBox.center);
        static float Radius(Transform t,Vector3 e,Vector3 axis) =>
            MathF.Abs(Vector3.Dot(t.TransformVector(Vector3.right*e.x),axis))+
            MathF.Abs(Vector3.Dot(t.TransformVector(Vector3.up*e.y),axis))+
            MathF.Abs(Vector3.Dot(t.TransformVector(Vector3.forward*e.z),axis));
        float Gap(Vector3 axis) => MathF.Abs(Vector3.Dot(delta,axis))-
            Radius(a,hostBox.extents,axis)-Radius(b,guestBox.extents,axis);
        return MathF.Max(Gap(b.right),Gap(b.forward));
    }

    private void Survey(ISurfaceProbe surface)
    {
        survey="surface-service";
        if (surface==null) return;
        survey="driver-bounds";
        if (!Body(driver,out hostBox)) return;
        survey="peer-bounds";
        if (!Body(other,out guestBox)) return;
        int water=LayerMask.NameToLayer("Water"),mask=~(1<<2);
        const QueryTriggerInteraction skip=QueryTriggerInteraction.Ignore;
        // Fan from both edges of the bumper, widening along the right turn.
        for (int j=0;j<10;j++)
        {
            Vector3 prior=default;
            for (int i=0;i<18;i++)
            {
                float z=2.5f+.50f*i;
                float x=-1.32f+j*(2.64f+.44f*z)/9;
                var at=origin+forward*z+side*x;
                survey="ground";
                if (!Physics.Raycast(at+Vector3.up*2,Vector3.down,out var hit,4,mask,skip) ||
                    hit.collider==null || hit.rigidbody!=null || hit.collider.gameObject.layer==water ||
                    hit.normal.y<.89f) return;
                if (i>0)
                {
                    var step=hit.point-prior;
                    survey="height";
                    if (MathF.Abs(step.y)>.24f) return;
                    survey="obstruction";
                    foreach (float h in new[]{.26f,.65f,1.25f,1.9f})
                        if (Physics.Raycast(prior+Vector3.up*h,step.normalized,step.magnitude,mask,skip)) return;
                }
                prior=hit.point;
                probes++;
            }
        }
        // Row-major, left to right in the stationary truck's horizontal
        // frame. Center the grid on the independently surveyed crossing.
        // All positions stay inside the preceding obstruction fan.
        survey="surface";
        var cells=new char[SprayStage.Rows*SprayStage.Columns];
        for (int i=0;i<cells.Length;i++)
        {
            var at=origin+forward*(2.5f+(i/SprayStage.Columns)*.30f)+side*(1.25f+(i%SprayStage.Columns)*.25f);
            cells[i]='?';
            if (Physics.Raycast(at+Vector3.up*2,Vector3.down,out var hit,4,mask,skip) &&
                hit.collider!=null && hit.rigidbody==null && hit.normal.y>=.89f &&
                hit.collider.gameObject.layer!=water && surface.TrySurface(RoofTrial.World(hit.point),out var s) &&
                s.Support==default && s.Depth==0)
            {
                cells[i]=s.Kind switch
                {
                    GroundKind.Dirt=>'D',GroundKind.Gravel=>'G',GroundKind.Mud=>'M',
                    GroundKind.Sand=>'S',GroundKind.Snow=>'N',
                    GroundKind.Grass or GroundKind.Rock=>'-',_=>'?'
                };
                if (cells[i] is not ('-' or '?')) loose++;
            }
        }
        grid=new string(cells);
        patch=SprayStage.Patch(grid);
        if (patch>=0) survey="clear";
    }

    // Bind the right rear corner by wheelState slot while parked. A
    // missing wheel, a changed slot or an unknown load is never a dip.
    private bool Contact(VehicleBase car,out string label,out int loaded)
    {
        int i=-1,enabled=0,grounded=0;
        bool rearLight=false;
        label=null;
        loaded=-1;
        var body=car.cachedRigidbody;
        foreach (var w in Live.Elements(Live.Get(car,"wheelState"),8))
        {
            i++;
            if (Live.Get(w,"enabled") is not true) continue;
            enabled++;
            if (Live.Get(w,"grounded") is not bool touching) return false;
            float load=0;
            if (touching)
            {
                if (Live.Get(Live.Get(w,"suspensionState"),"wheelLoad") is not float force || !float.IsFinite(force)) return false;
                load=force;
            }
            if (load<=0) { rearLight|=i==rearIndex; continue; }
            if (!Live.TryPosition(Live.Get(Live.Get(w,"wheelContact"),"point"),out var at)) return false;
            var local=body.transform.InverseTransformPoint(RoofTrial.V(at));
            if (local.x is >.42f and <1.3f && local.z is >-2.3f and <-.65f)
            {
                if (rearIndex>=0 && rearIndex!=i) return false;
                rearIndex=i;
                label=Live.Get(Live.Get(Live.Get(w,"groundMaterial"),"Config"),"Label")?.ToString();
            }
            grounded++;
        }
        if (enabled!=4 || (grounded<4 && !rearLight)) return false;
        loaded=grounded;
        return loaded==4 && label!=null;
    }

    private static bool Pair(GameSession game,out VehicleBase self,out VehicleBase peer)
    {
        self=peer=null;
        var host=game.Host;
        if (!game.Scripted || game.Solo || host?.Complete!=true || !host.Bus.Current.IsHost ||
            host.Module<WalkerModule>() is not WalkerModule walker ||
            Live.Get(walker,"actors") is not IDictionary actors || actors.Count!=2) return false;
        foreach (DictionaryEntry pair in actors)
        {
            if (Live.Get(pair.Value,"State") is not CrewState state || state.Mode!=Mode.Driving ||
                state.Seat!=0 || state.Current!=state.Home || state.Current.Generation==0 ||
                host.Bus.FindTruck(state.Home) is not VehicleBase car || car==null || car.cachedRigidbody==null) return false;
            var obj=car.CachedFusionPlayer?.Object;
            if (obj==null || !obj.IsValid || !Live.Same(obj.Runner,game.Runner) ||
                obj.InputAuthority.RawEncoded!=state.Player || obj.Id.Raw!=state.Home.NetworkId) return false;
            if (host.Bus.Current.Me==state.Player && obj.HasInputAuthority && obj.HasStateAuthority) self=car;
            else if (!obj.HasInputAuthority) peer=car;
        }
        return self!=null && peer!=null && !self.cachedRigidbody.isKinematic;
    }

    internal object Read(GameSession game)
    {
        safe=false;
        if (!Pair(game,out var self,out var peer)) { lost|=stage.Started; return null; }
        var body=self.cachedRigidbody;
        var p=peer.cachedRigidbody;
        var heading=Vector3.ProjectOnPlane(body.rotation*Vector3.forward,Vector3.up).normalized;
        if (driver==null && !stage.Started)
        {
            forward=heading;
            side=Vector3.Cross(Vector3.up,forward);
            origin=body.position;
            guest=p.position;
            var delta=guest-origin;
            if (!stage.PairReady(Environment.TickCount64,Vector3.Dot(delta,side),delta.y,Vector3.Dot(delta,forward),
                Vector3.Dot(p.rotation*Vector3.forward,forward),body.linearVelocity.magnitude,p.linearVelocity.magnitude) ||
                !Contact(self,out rear,out _)) return null;
            driver=self; other=peer;
            Survey((game.Host.Bus as IServiceProvider)?.GetService(typeof(ISurfaceProbe)) as ISurfaceProbe);
        }
        if (driver==null || !Live.Same(driver,self) || !Live.Same(other,peer)) { lost|=stage.Started; return null; }
        var input=self.CachedFusionPlayer.CurrentFrameInput;
        turn=Vector3.Dot(heading,side);
        across=Vector3.Dot(body.position-origin,side);
        ahead=Vector3.Dot(body.position-origin,forward);
        gap=Clearance();
        minGap=MathF.Min(minGap,gap);
        bool ground=Contact(self,out rear,out int loaded);
        float speed=body.linearVelocity.magnitude;
        if (stage.Started) peak=MathF.Max(peak,speed);
        bool gas=GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed();
        bool envelope=!lost && GameInput.IsReady && probes==Samples && gap>.42f && Vector3.Distance(guest,p.position)<.15f &&
            p.linearVelocity.magnitude<.12f && Vector3.Dot(heading,forward)>.90f &&
            ahead is >-.1f and <8.6f && across is >-.12f and <4.1f && turn is >=-.035f and <=.43f && speed<3.6f;
        observed=Environment.TickCount64;
        safe=stage.Observe(observed,envelope,loaded,ground,Busy,gas,input.Steering,input.Brake,input.Throttle,speed);
        return new {safe,rear,survey,probes,loose,grid,patch,gap,minGap,turn,across,ahead,peak,
            powered=stage.Powered,steered=stage.Steered,loaded,minimum=stage.MinLoaded,
            coasting=stage.CoastFrames,coastMs=stage.CoastMs,settledMs=stage.SettledMs,
            gas,throttle=input.Throttle,steering=input.Steering,brake=input.Brake,
            stage.Started,stage.Released,stage.Cut,neutral=stage.Released && !Busy && stage.SettledMs>=500};
    }

    private bool Authorize(long now,bool press)
    {
        bool Has(string name)=>File.Exists(Path.Combine(dir,name));
        bool Is(string name,string value)=>File.ReadAllText(Path.Combine(dir,name))==value;
        var obj=driver?.CachedFusionPlayer?.Object;
        if (!safe || probes!=Samples || patch<0 || now-observed is <0 or >225 ||
            obj==null || !obj.IsValid || !obj.HasStateAuthority || !obj.HasInputAuthority ||
            !FieldSaves.Selected || !Has("live") || Has("stop") || !Has("spray-lane.json") ||
            Has("spray-before.json") || Has("Host.track") || Has("Guest.track") ||
            Has("impact") || Has("load") || Has("bank-load") || Has("bank-stop") ||
            !Is("mode.txt","Controls") || !Is("terrain","Roof") || !Is("spray","Host") ||
            !Is("exposure","observe") || (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is <0 or >6 ||
            StockExercise.Top<StateGame>()==null || !GameInput.IsMapActive(GameInput.Map.Driving)) return false;
        var input=driver.CachedFusionPlayer.CurrentFrameInput;
        var body=driver.cachedRigidbody;
        var p=other.cachedRigidbody;
        return !body.isKinematic && p.linearVelocity.magnitude<.12f && Vector3.Distance(p.position,guest)<.15f &&
            stage.Advance(now,press,true,input.Steering,input.Brake,input.Throttle,
                Vector3.Dot(body.rotation*Vector3.forward,side),Vector3.Dot(body.position-origin,side),
                Vector3.Dot(body.position-origin,forward),Vector3.Dot(body.linearVelocity,forward),
                body.linearVelocity.magnitude,Clearance());
    }

    // Atomic local state changes. Never drive from a file-provided key.
    private void Send(bool w,bool d)
    {
        var state=StateEvent.From(keys,out var ev,Allocator.Temp);
        try
        {
            if (!ev.valid || ev.deviceId!=keys.deviceId) throw new InvalidOperationException();
            InputControlExtensions.WriteValueIntoEvent<float>(keys.wKey,w?1:0,ev);
            InputControlExtensions.WriteValueIntoEvent<float>(keys.dKey,d?1:0,ev);
            InputSystem.QueueEvent(ev);
        }
        finally { state.Dispose(); }
    }

    internal bool Begin(long now)
    {
        var kb=Keyboard.current;
        if (Busy || kb==null || !kb.added || !kb.enabled || kb.anyKey.isPressed || rear!="Grass" ||
            !Authorize(now,true)) return false;
        keys=kb;
        Send(true,true);
        return true;
    }

    internal bool Tick(long now,bool allowed,Action<string> log)
    {
        if (!allowed || !keys.enabled || !keys.added || !Live.Same(keys,Keyboard.current) ||
            keys.aKey.isPressed || keys.sKey.isPressed || keys.spaceKey.isPressed)
            throw new InvalidOperationException();
        if (released!=0)
        {
            if (now-released<80) return false;
            if (keys.wKey.isPressed || keys.dKey.isPressed) throw new InvalidOperationException();
            keys=null;
            log("check spray-align released");
            return true;
        }
        bool right=stage.Right;
        if (!Authorize(now,false))
        {
            if (!stage.Released || stage.Cut) throw new InvalidOperationException();
            Send(false,false);
            released=now;
        }
        else if (right && !stage.Right) Send(true,false);
        return false;
    }

    public void Dispose()
    {
        try { if (keys!=null && keys.added) Send(false,false); }
        finally { keys=null; }
    }
}
