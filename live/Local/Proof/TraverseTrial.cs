using System;
using System.Collections.Generic;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;
using Pose = HillCrew.V1.Pose;

namespace HillCrew.Local;

// One supervised field route, on the walking client's own Unity input device.
// The route can choose controls. Only the shipping motor can move the capsule.
internal static class TraverseTrial
{
    private static Route run;

    private static bool Bind(GameSession session, out WalkerModule walker, out IFootGround ground,
        out Pose pose, out float yaw, out CharacterController body, out VehicleBase truck)
    {
        walker=session?.Host?.Module<WalkerModule>();
        ground=Live.Get(walker,"port") as IFootGround;
        body=Live.Get(ground,"controller") as CharacterController;
        pose=default;
        yaw=0;
        truck=null;
        if (session?.Host?.Complete!=true || session.Paused || session.Solo ||
            Live.Get(session,"self") is not CrewState state || state.Mode!=Mode.Walking ||
            state.Player!=session.Host.Bus.Current.Me || ground==null || body==null || !body.enabled ||
            !body.gameObject.activeInHierarchy || Camera.main==null ||
            Live.Get(walker,"view") is not ValueTuple<float,bool,bool> eye || !eye.Item2 ||
            Live.Get(Live.Get(walker,"motor"),"Pose") is not Pose current ||
            current.Player!=state.Player || current.Carrying) return false;
        truck=session.Host.Bus.FindTruck(state.Home) as VehicleBase;
        pose=current;
        yaw=eye.Item1;
        return truck!=null && truck.CachedFusionPlayer?.Object!=null &&
            truck.CachedFusionPlayer.Object.IsValid && truck.CachedFusionPlayer.Object.HasInputAuthority &&
            truck.CachedFusionPlayer.Object.Id.Raw==state.Home.NetworkId;
    }

    internal static void Tick(string path, bool allowed)
    {
        if (run?.Stage=="Releasing") { run.Release(); return; }
        if (run?.Finished==true || run==null && !File.Exists(path)) return;
        try
        {
            string dir=Path.GetDirectoryName(path);
            var age=DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"));
            if (!allowed || age.TotalSeconds is < -1 or > 4 || !File.Exists(path) ||
                File.Exists(Path.Combine(dir,"stop")) || !File.Exists(Path.Combine(dir,"live")))
            {
                run?.Abort("Supervision");
                return;
            }
            var session=Live.Get(Melon<CrewMod>.Instance,"session") as GameSession;
            if (!Bind(session,out var walker,out var ground,out var pose,out float yaw,out var body,out var truck))
            {
                run?.Abort("LostWalkerOrCamera");
                return;
            }
            if (run==null)
            {
                string driver=File.ReadAllText(Path.Combine(dir,"traverse")).Trim();
                string other=driver=="Host" ? "Guest" : driver=="Guest" ? "Host" : "";
                if (other.Length==0 || Path.GetFileName(path)!=other+".traverse" ||
                    File.ReadAllText(Path.Combine(dir,"mode.txt")).Trim()!="Controls" ||
                    (DateTime.UtcNow-File.GetLastWriteTimeUtc(path)).TotalSeconds is < -1 or > 4 ||
                    !int.TryParse(File.ReadAllText(path),out int goal) || goal is not (50 or 65 or 250 or 1000) ||
                    !walker.Grounded || pose.SpeedMps>.1f) return;
                run=new Route(goal,pose,truck);
            }
            run.Advance(pose,yaw,ground,walker,truck,File.Exists(path+".resume"));
        }
        catch (Exception e) { run?.Abort(e.GetBaseException().GetType().Name); }
    }

    internal static void Stop()
    {
        run?.Abort("Shutdown");
        run=null;
    }

    internal static object Sample(FusionPlayer player,GameSession active)
    {
        var kb=Keyboard.current;
        if (run==null || kb==null || !kb.enabled || !kb.added ||
            !Bind(active,out var walker,out var ground,out var pose,out float yaw,out var body,out var truck) ||
            !Live.Same(player,truck.CachedFusionPlayer)) return null;
        var p=body.transform.position;
        var trace=walker.Traversal;
        bool floor=ground.TryFloor(pose.Position,out var f);
        return new
        {
            owner=pose.Player, truck=player.Object.Id.Raw, frame=Time.frameCount,
            x=p.x, y=p.y, z=p.z, yaw, speed=pose.SpeedMps, grounded=walker.Grounded,
            poseError=Vector3.Distance(p,new Vector3(pose.Position.X,pose.Position.Y,pose.Position.Z)),
            phase=trace.Phase.ToString(), reason=trace.Reason, slope=trace.SlopeDegrees,
            rise=trace.Rise, progress=trace.Progress, floor,
            gap=floor ? p.y-f.Height : 0, water=floor ? f.WaterDepth : 0,
            clear=ground.CanStand(pose.Position,ExitSolver.Radius,ExitSolver.Height),
            right=(kb.dKey.isPressed ? 1 : 0)-(kb.aKey.isPressed ? 1 : 0),
            ahead=(kb.wKey.isPressed ? 1 : 0)-(kb.sKey.isPressed ? 1 : 0),
            sprint=kb.leftShiftKey.isPressed, jump=kb.spaceKey.isPressed,
            goal=run.Goal, stage=run.Stage, issue=run.Issue, rejected=run.Rejected,
            turns=run.Turns, uphillM=run.Uphill, maxSlope=run.MaxSlope,
            waits=run.Waits, lastBlock=run.LastBlock, lastWait=run.LastWait
        };
    }

    private sealed class Route
    {
        public readonly int Goal;
        public string Stage="Out", Issue="", LastBlock="", LastWait="";
        public bool Finished => Stage is "Blocked" or "Done";
        public int Rejected, Turns, Waits;
        public float Uphill, MaxSlope;
        private readonly object keyboard;
        private readonly UnityKey[] keys;
        private readonly int owner;
        private readonly uint truckId;
        private readonly Vec home;
        private readonly List<Vec> trail=new();
        private readonly long[] avoid=new long[8];
        private readonly long began=Environment.TickCount64;
        private Vec last, check;
        private long next, rest, checkedAt, progressAt, jumped;
        private int heading=-1, held, wanted, stuck;
        private float best;
        private bool waiting;
        private const int Forward=1, Right=2, Back=4, Left=8, Sprint=16, Jump=32;
        private static readonly int[] directions={Forward,Forward|Right,Right,Right|Back,Back,Back|Left,Left,Left|Forward};
        private static readonly float[] probes={.42f,.9f,1.4f,1.95f};

        public Route(int goal,Pose start,VehicleBase truck)
        {
            Goal=goal;
            owner=start.Player;
            truckId=truck.CachedFusionPlayer.Object.Id.Raw;
            var p=truck.transform.position;
            home=new Vec(p.x,p.y,p.z);
            last=check=start.Position;
            trail.Add(last);
            checkedAt=progressAt=began;
            keyboard=UnityKey.Keyboard;
            keys=new[]{new UnityKey(keyboard,"wKey"),new UnityKey(keyboard,"dKey"),
                new UnityKey(keyboard,"sKey"),new UnityKey(keyboard,"aKey"),
                new UnityKey(keyboard,"leftShiftKey"),new UnityKey(keyboard,"spaceKey")};
        }

        public void Abort(string reason)
        {
            if (Finished) return;
            Stage="Releasing";
            Issue=reason;
            Release();
        }

        // Keep processing releases after loss of permission or active focus.
        // Multiple releases in one frame could re-press a previous key.
        public void Release()
        {
            for (int i=0;i<keys.Length;i++)
            {
                if ((held&(1<<i))==0) continue;
                try { keys[i].Release(); } catch (Exception) { Issue="Release"; }
                held&=~(1<<i);
                return;
            }
            Stage="Blocked";
        }

        // Device delta events are queued, so serialize transitions. Releasing
        // old directions before pressing new ones also avoids opposing axes.
        private bool Apply(int mask)
        {
            if (!Live.Same(keyboard,UnityKey.Keyboard)) { Abort("Keyboard"); return false; }
            for (int i=0;i<keys.Length;i++)
            {
                int bit=1<<i;
                if (keys[i].Down!=((held&bit)!=0)) { Abort("Input"); return false; }
            }
            int change=(held&~mask)!=0 ? held&~mask : mask&~held;
            if (change==0) return true;
            int index=0;
            while ((change&(1<<index))==0) index++;
            if ((held&(1<<index))!=0) keys[index].Release(); else keys[index].Press();
            held^=1<<index;
            return false;
        }

        private static float Distance(Vec a,Vec b)
        {
            float x=a.X-b.X,z=a.Z-b.Z;
            return MathF.Sqrt(x*x+z*z);
        }

        public void Advance(Pose pose,float yaw,IFootGround ground,WalkerModule walker,VehicleBase truck,bool resume)
        {
            long now=Environment.TickCount64;
            var p=pose.Position;
            var t=walker.Traversal;
            if (pose.Player!=owner || truck.CachedFusionPlayer.Object.Id.Raw!=truckId ||
                Distance(last,p)>1.3f || MathF.Abs(last.Y-p.Y)>1.4f) { Abort("Discontinuity"); return; }
            if (t.Phase==TraversalPhase.Waiting)
            {
                if (!waiting) Waits++;
                LastWait=t.Reason;
                waiting=true;
            }
            else waiting=false;
            if (t.Phase==TraversalPhase.Scramble && p.Y>last.Y)
            {
                Uphill+=p.Y-last.Y;
                MaxSlope=MathF.Max(MaxSlope,t.SlopeDegrees);
            }
            last=p;
            float range=Distance(home,p);
            if (Stage=="Out" && range>=Goal+.35f && walker.Grounded) { Stage="Rest"; rest=0; }
            if (Stage=="Home" && Distance(trail[0],p)<1.3f) { Stage="Settle"; rest=0; }
            if (Stage is "Rest" or "Settle")
            {
                if (!Apply(0) || !walker.Grounded || pose.SpeedMps>.1f) { rest=0; return; }
                if (rest==0) rest=now;
                if (now-rest>35000) { Abort("FarHold"); return; }
                if (now-rest<1150 || Stage=="Rest" && !resume) return;
                if (Stage=="Settle") { Stage="Done"; return; }
                Stage="Home";
                progressAt=checkedAt=now;
                check=p;
                heading=-1;
                stuck=0;
                best=0;
                next=0;
            }
            if (Stage=="Out" && Distance(trail[^1],p)>1.6f) trail.Add(p);
            if (Stage=="Home")
                while (trail.Count>1 && Distance(trail[^1],p)<1.45f) trail.RemoveAt(trail.Count-1);
            float progress=Stage=="Out" ? range : Goal+1-range;
            if (progress>best+.4f) { best=progress; progressAt=now; }
            if (now-progressAt>19000 || now-began>720000)
            { Abort("NoProgress:"+LastBlock+":"+LastWait); return; }
            if (now-checkedAt>850)
            {
                stuck=Distance(p,check)<.32f ? stuck+1 : 0;
                if (stuck>0 && heading>=0) avoid[heading]=now+2600;
                check=p;
                checkedAt=now;
            }
            if (now>=next && (walker.Grounded || waiting))
            {
                // Follow the cabin approach going out. Once clear, favour
                // radial progress. Come back through measured breadcrumbs.
                float aim=Stage=="Home" ? MathF.Atan2(trail[^1].X-p.X,trail[^1].Z-p.Z) :
                    range<6 ? yaw*MathF.PI/180 : MathF.Atan2(p.X-home.X,p.Z-home.Z);
                float score=float.NegativeInfinity;
                int choice=-1;
                bool jump=false;
                for (int i=0;i<8;i++)
                {
                    float angle=(yaw+45*i)*MathF.PI/180;
                    float merit=2*MathF.Cos(angle-aim)+(heading==i ? .13f : 0)-(avoid[i]>now ? 3 : 0);
                    if (merit<score) continue;
                    float free=Probe(ground,p,MathF.Sin(angle),MathF.Cos(angle),out bool edge);
                    if (free<.4f) continue;
                    merit-=1.65f*(1-free/probes[^1]);
                    if (merit<=score) continue;
                    score=merit;
                    choice=i;
                    jump=edge;
                }
                if (choice!=heading) Turns++;
                heading=choice;
                wanted=choice<0 ? 0 : directions[choice];
                if (choice>=0 && !jump && stuck==0 && (Stage=="Out" || Distance(trail[0],p)>3)) wanted|=Sprint;
                if (jump && now-jumped>1400) jumped=now;
                next=now+120;
            }
            Apply(wanted | (now-jumped<160 && (held&~Jump)==wanted ? Jump : 0));
        }

        private float Probe(IFootGround ground,Vec p,float dx,float dz,out bool edge)
        {
            edge=false;
            float y=p.Y,free=0;
            foreach (float d in probes)
            {
                var sample=new Vec(p.X+d*dx,y+.65f,p.Z+d*dz);
                if (!ground.TryFloor(sample,out var f)) { LastBlock="MissingFloor"; break; }
                if (f.WaterDepth>ExitSolver.MaxWaterDepth) { LastBlock="Water"; break; }
                if (f.NormalY<.616f) { LastBlock="Wall"; break; }
                float rise=f.Height-y;
                if (rise>1.08f || rise<-.8f) { LastBlock="Height"; break; }
                if (!ground.CanStand(sample with { Y=f.Height },ExitSolver.Radius,ExitSolver.Height))
                { LastBlock="Clearance"; break; }
                if (d<=.9f && rise>.38f && ExitSolver.Walkable(f)) edge=true;
                free=d;
                y=f.Height;
            }
            if (free<probes[^1]) Rejected++;
            return free;
        }
    }
}
