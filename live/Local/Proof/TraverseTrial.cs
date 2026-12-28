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
            current.Player!=state.Player || current.Carrying && run?.Hook!=true) return false;
        truck=session.Host.Bus.FindTruck(state.Home) as VehicleBase;
        pose=current;
        yaw=eye.Item1;
        return truck!=null && truck.CachedFusionPlayer?.Object!=null &&
            truck.CachedFusionPlayer.Object.IsValid && truck.CachedFusionPlayer.Object.HasInputAuthority &&
            truck.CachedFusionPlayer.Object.Id.Raw==state.Home.NetworkId;
    }

    internal static void Tick(string path, bool allowed)
    {
        Comparison.Tick(path,allowed);
        if (run?.Stage=="Releasing") { run.Release(); return; }
        bool repeat=run?.Stage=="Done" && run.Site!=null && !run.Hook && File.Exists(path+".hook");
        if (run?.Finished==true && !repeat || run==null && !File.Exists(path)) return;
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
            if (repeat)
            {
                if ((DateTime.UtcNow-File.GetLastWriteTimeUtc(path+".hook")).TotalSeconds is < -1 or > 4 ||
                    !walker.Grounded || pose.SpeedMps>.1f || pose.Carrying) return;
                var prior=run.Site;
                run=new Route(run.Goal,pose,truck);
                run.BeginHook(session,walker,truck,ground,prior);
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
                bool climb=File.Exists(Path.Combine(dir,"traverse-climb"));
                var hint=new FileInfo(path+".park");
                if (hint.Exists)
                {
                    var at=truck.transform.position;
                    if (goal!=1000 || climb || hint.Length>64 ||
                        (DateTime.UtcNow-hint.LastWriteTimeUtc).TotalSeconds is < -1 or > 4 ||
                        !run.Guide.ParkFirst(new Vec(at.x,at.y,at.z),File.ReadAllText(hint.FullName),driver=="Guest"))
                    { run.Abort("Parking"); return; }
                }
                if (climb) run.BeginSurvey(goal,session,walker,truck);
            }
            run.Advance(pose,yaw,ground,walker,truck,File.Exists(path+(run.Hook ? ".ascend" : ".resume")));
        }
        catch (Exception e) { run?.Abort(e.GetBaseException().GetType().Name); }
    }

    internal static void Stop()
    {
        Comparison.Stop();
        run?.Abort("Shutdown");
        run=null;
    }

    internal static object Sample(FusionPlayer player,GameSession active)
    {
        if (run==null) return Comparison.Sample(player);
        var kb=Keyboard.current;
        if (kb==null || !kb.enabled || !kb.added ||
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
            turns=run.Turns, detours=run.Detours, uphillM=run.Uphill, maxSlope=run.MaxSlope,
            waits=run.Waits, lastBlock=run.LastBlock, lastWait=run.LastWait,
            bearing=run.Bearing, openM=run.Open, hookPass=run.Hook, carrying=pose.Carrying,
            plans=run.Guide.Plans, edges=run.Guide.Edges, probes=run.Guide.Samples, arrivals=run.Guide.Arrivals,
            retreats=run.Guide.Retreats,
            survey=run.Goal==1000 && run.Site==null ? run.Guide.RecentSurvey(Environment.TickCount64) : null,
            course=run.Site?.Read(), braced=run.Braced, elevation=run.ClimbMetres, obstruction=run.Obstruction
        };
    }

    // Survey only loaded, static scene surfaces. A high ray is a search aid.
    // Always confirm a start and finish with the same collision and water
    // queries the walking controller will use for the attempted crossing.
    private sealed class Course
    {
        private readonly Vec origin;
        private readonly float yaw;
        private readonly int radius;
        private int sweep=-125;
        private float best=float.NegativeInfinity;
        public Vec Approach,Start,Top,Axis,Wall;
        public Vec? Aisle;
        public float Angle,Rise,WallRise;
        public int Rays,Banks,Steps,Blocked;
        private int issues,offset,available;
        private readonly List<Vector3> trees=new();
        private float truckOffset,truckLength;
        private float[] truckGuide;
        private readonly List<(int Index,Vec Point,int Side,float Range)> sockets=new();
        private IEnumerator<int> hookSurvey;
        private int sourceSocket;
        private readonly List<object> alternatives=new();
        public bool Edge,Found,Ready;
        private static FieldSurvey.Point Point(Vec p) => new(p.X,p.Y,p.Z);
        public object Read() => new
        {
            ready=Ready, found=Found, rays=Rays, banks=Banks, ledges=Steps,
            kind=Edge ? "Ledge" : "Bank", slope=Angle, rise=Rise, start=Point(Start), top=Point(Top),
            axis=Point(Axis), blocked=Blocked, wall=Point(Wall), wallRise=WallRise, approach=Point(Approach),
            clipped=issues, turn=offset, available, truckOffset, truckLength, truckGuide, alternatives,
            sideSockets=sockets.Count, sourceSocket
        };

        public Course(int range,GameSession session,WalkerModule walker,VehicleBase own,bool byHook=false)
        {
            // Use the second truck as the survey origin for the comparison.
            if (Live.Get(walker,"trucks") is not Dictionary<Truck,TruckView> trucks)
                throw new InvalidOperationException("Missing vehicles");
            foreach (var vehicle in trucks)
            {
                if (session.Host.Bus.FindTruck(vehicle.Key) is not VehicleBase other || Live.Same(other,own)) continue;
                var at=other.transform.position;
                origin=new Vec(at.x,at.y,at.z);
                yaw=other.transform.eulerAngles.y;
                radius=Math.Min(range,160);
                if (byHook)
                {
                    // Use current game transforms after the comparison. A
                    // stopped truck may have rolled or pitched on the bank.
                    var winch=Live.VehicleWinch(other) as VehicleWinchSystem;
                    if (winch==null || winch.carRigidbody==null || winch.WinchIsAttached ||
                        winch.WinchPointsDisabled || winch.CarWinchPoints==null) return;
                    var points=winch.CarWinchPoints;
                    for (int i=0;i<points.Length && i<128;i++)
                    {
                        if (points[i]==null) continue;
                        var world=points[i].position;
                        var local=VehicleWinchSystem.ToLocal(winch.carRigidbody,world);
                        if (MathF.Abs(local.x)<.3f || MathF.Abs(local.x)<MathF.Abs(local.z)) continue;
                        sockets.Add((i+1,new Vec(world.x,world.y,world.z),Math.Sign(local.x),
                            MathF.Min(10,winch.MaxWinchRange)));
                    }
                    return;
                }
                var map=TerrainTreeManager.Instance;
                if (map!=null)
                {
                    var nearby=new Il2CppSystem.Collections.Generic.List<CustomTreeInstance>();
                    map.GetCloseTrees(ref nearby,at,radius,TerrainTreeManagerConfig.TreeProperties.Winchable);
                    for (int i=0;i<nearby.Count;i++) trees.Add(nearby[i].WorldPosition);
                }
                return;
            }
            throw new InvalidOperationException("Missing driver");
        }

        // The source is now parked at the failed truck approach. Find a
        // supported line beside it, beginning within reach of a side socket.
        // The first course is immutable evidence of the empty-handed attempt.
        public void BesideTruck(IFootGround ground,Course prior) =>
            hookSurvey=HookLines(ground,prior).GetEnumerator();

        private IEnumerable<int> HookLines(IFootGround ground,Course prior)
        {
            float facing=yaw*MathF.PI/180;
            float sx=MathF.Cos(facing),sz=-MathF.Sin(facing);
            bool Contact(float x,float z,out Vec feet,out float up)
            {
                Rays++;
                feet=default;
                up=0;
                if (!Physics.Raycast(new Vector3(x,origin.Y+9,z),Vector3.down,out var hit,18,
                    ~(1<<2),QueryTriggerInteraction.Ignore) || hit.rigidbody!=null) return false;
                feet=new Vec(x,hit.point.y,z);
                if (!ground.TryFloor(feet,out var f) || MathF.Abs(feet.Y-f.Height)>.13f ||
                    f.WaterDepth>ExitSolver.MaxWaterDepth || f.NormalY<.616f ||
                    !ground.CanStand(feet,ExitSolver.Radius,ExitSolver.Height)) return false;
                up=f.NormalY;
                return true;
            }
            // Try both sides on each pass before changing the stance.
            foreach (var (outside,ahead) in new[]{(.98f,0f),(.92f,-.40f),(.92f,.40f),(1.16f,0f),(.78f,0f)})
            {
                foreach (var socket in sockets)
                {
                    yield return 0;
                    float x=socket.Point.X+socket.Side*sx*outside-sz*ahead;
                    float z=socket.Point.Z+socket.Side*sz*outside+sx*ahead;
                    if (!Contact(x,z,out var pickup,out float level) || level<.75f) continue;
                    Vec aisle=default;
                    bool open=true;
                    for (int i=1;i<=8;i++)
                    {
                        if (!Contact(x+sz*.45f*i,z-sx*.45f*i,out aisle,out _)) { open=false; break; }
                    }
                    if (!open) continue;
                    available++;
                    foreach (float turn in new[]{0,-12,12,-23,23,-36,36,-52,52,-70,70})
                    {
                        yield return 0;
                        float a=MathF.Atan2(prior.Axis.X,prior.Axis.Z)+turn*MathF.PI/180;
                        var axis=new Vec(MathF.Sin(a),0,MathF.Cos(a));
                        var last=pickup;
                        float steep=0,angle=0;
                        for(float d=.14f;d<7.5f;d+=.14f)
                        {
                            if (!Contact(x+d*axis.X,z+d*axis.Z,out var at,out float up) ||
                                MathF.Abs(at.Y-last.Y)>.27f) break;
                            // Screen against source range. The actual glove
                            // distance is independently checked at every sample.
                            float dx=at.X-socket.Point.X,dz=at.Z-socket.Point.Z,dy=at.Y-socket.Point.Y;
                            if (dx*dx+dy*dy+dz*dz>socket.Range*socket.Range) break;
                            if (up<.742f && at.Y>last.Y)
                            {
                                steep+=.14f;
                                angle=MathF.Max(angle,MathF.Acos(up)*180/MathF.PI);
                            }
                            last=at;
                            float rise=at.Y-pickup.Y;
                            if (up<.75f || steep<.28f || rise<.45f) continue;
                            Banks++;
                            float score=steep+rise-d*.22f-MathF.Abs(turn)*.02f;
                            if (score>best)
                            {
                                best=score;
                                sourceSocket=socket.Index;
                                offset=(int)turn;
                                Aisle=aisle;
                                Start=Approach=pickup;
                                Top=at;
                                Axis=axis;
                                Angle=angle;
                                Rise=rise;
                                Found=true;
                            }
                            break;
                        }
                    }
                }
                if (Found) yield break;
            }
        }

        // A truck on the first straight line met an obstacle 22 m before
        // the bank. Check its full approach, including winchable trunks and
        // undergrowth hidden by the high survey ray. This can reject an
        // approach or select a detour, never prove the truck actually stalled.
        private float TruckPath(Vec axis,float length)
        {
            float y=origin.Y;
            for (float d=3.7f;d<length-1.5f;d+=.52f)
            {
                float x=origin.X+axis.X*d,z=origin.Z+axis.Z*d;
                foreach (var tree in trees)
                {
                    float dx=x-tree.x,dz=z-tree.z;
                    if (dx*dx+dz*dz<1.38f*1.38f && MathF.Abs(tree.y-y)<4) return d;
                }
                Rays++;
                if (!Physics.Raycast(new Vector3(x,y+2,z),Vector3.down,out var hit,4,~(1<<2),
                    QueryTriggerInteraction.Ignore) || hit.rigidbody!=null || MathF.Abs(hit.point.y-y)>.6f) return d;
                y=hit.point.y;
                if (Physics.CheckSphere(new Vector3(x,y+1.26f,z),.89f,~(1<<2),QueryTriggerInteraction.Ignore))
                    return d;
            }
            return 0;
        }

        // A single offset cannot pass trees on alternating sides. Search
        // across the approach one metre at a time. Score clearance and how
        // sharply the driver must turn. Finish on the measured bank axis.
        private float[] TruckDetour(Vec axis,float length,out float stop,out float offset)
        {
            const float spacing=.56f;
            const int middle=22,width=middle*2+1;
            int n=(int)MathF.Ceiling(length),last=n-2;
            stop=offset=0;
            if (n<10) return null;
            var bestCost=new float[n,width];
            var lateral=new int[n,width];
            var elevation=new float[n,width];
            for (int i=0;i<n;i++)
                for (int j=0;j<width;j++) bestCost[i,j]=float.PositiveInfinity;
            bestCost[3,middle]=0;
            elevation[3,middle]=origin.Y;
            for (int i=4;i<=last;i++)
            {
                var grade=new float[width];
                float ahead=i*length/n;
                for (int j=0;j<width;j++)
                {
                    float shift=(j-middle)*spacing;
                    if (Math.Abs(j-middle)>Math.Min(i-3,last-i)+2) continue;
                    float x=origin.X+axis.X*ahead+axis.Z*shift,z=origin.Z+axis.Z*ahead-axis.X*shift;
                    bool trunk=false;
                    foreach (var tree in trees)
                    {
                        float dx=x-tree.x,dz=z-tree.z;
                        if (dx*dx+dz*dz<1.34f*1.34f) { trunk=true; break; }
                    }
                    if (trunk) continue;
                    Rays++;
                    if (!Physics.Raycast(new Vector3(x,origin.Y+13,z),Vector3.down,out var hit,26,~(1<<2),
                        QueryTriggerInteraction.Ignore) || hit.rigidbody!=null || hit.normal.y<.65f ||
                        Physics.CheckSphere(hit.point+Vector3.up*1.24f,.94f,~(1<<2),QueryTriggerInteraction.Ignore))
                        continue;
                    grade[j]=hit.normal.y;
                    elevation[i,j]=hit.point.y;
                }
                bool reached=false;
                for (int j=1;j<width-1;j++)
                {
                    if (grade[j]==0 || Math.Abs(j-middle)>last-i) continue;
                    float penalty=(grade[j-1]==0 || grade[j+1]==0 ? 2.5f : 0)+
                        (1-grade[j])*5+Math.Abs(j-middle)*.038f;
                    for (int direction=-1;direction<=1;direction++)
                    {
                        int k=j-direction;
                        if (!float.IsFinite(bestCost[i-1,k])) continue;
                        float rise=MathF.Abs(elevation[i,j]-elevation[i-1,k]);
                        if (rise>(i==4 ? 1.75f : .92f)) continue;
                        float cost=bestCost[i-1,k]+penalty+rise+Math.Abs(direction)*.15f+
                            Math.Abs(direction-lateral[i-1,k])*1.65f;
                        if (cost>=bestCost[i,j]) continue;
                        reached=true;
                        bestCost[i,j]=cost;
                        lateral[i,j]=direction;
                    }
                }
                if (!reached) { stop=ahead; return null; }
            }
            var guide=new float[n+1];
            int column=middle;
            for (int i=last;i>=4;i--)
            {
                guide[i]=(column-middle)*spacing;
                if (MathF.Abs(guide[i])>MathF.Abs(offset)) offset=guide[i];
                column-=lateral[i,column];
            }
            return guide;
        }

        public void Scan(IFootGround ground)
        {
            // Limit work per game update. Walkable points beyond terrain that
            // already stops the truck would be a false comparison.
            long began=Environment.TickCount64;
            if (hookSurvey!=null)
            {
                do
                {
                    if (hookSurvey.MoveNext()) continue;
                    hookSurvey.Dispose();
                    hookSurvey=null;
                    Ready=true;
                    return;
                }
                while (Environment.TickCount64-began<4);
                return;
            }
            do
            {
                Slice(ground,sweep++);
                if (sweep>125) { Ready=true; break; }
            }
            while (Environment.TickCount64-began<4);
        }

        private void Slice(IFootGround ground,int degree)
        {
            float angle=(yaw+degree)*MathF.PI/180;
            var axis=new Vec(MathF.Sin(angle),0,MathF.Cos(angle));
            bool Probe(float d,out Vec v,out float up)
            {
                Rays++;
                var start=new Vector3(origin.X+d*axis.X,origin.Y+52,origin.Z+d*axis.Z);
                v=default;
                up=0;
                if (!Physics.Raycast(start,Vector3.down,out var hit,112,~(1<<2),QueryTriggerInteraction.Ignore) ||
                    hit.rigidbody!=null || hit.collider==null) return false;
                v=new Vec(hit.point.x,hit.point.y,hit.point.z);
                up=hit.normal.y;
                return true;
            }
            bool Clear(Vec p) =>
                ground.TryFloor(p,out var floor) && ExitSolver.Walkable(floor) && MathF.Abs(floor.Height-p.Y)<.12f &&
                ground.CanStand(p,ExitSolver.Radius,ExitSolver.Height);

            const float step=.28f;
            if (!Probe(4,out var before,out _)) return;
            for(float d=4+step;d<=radius;d+=step)
            {
                if (!Probe(d,out var p,out float normal)) return;
                float delta=p.Y-before.Y;
                if (delta<-.75f) return;
                bool bank=normal is >=.616f and <.742f && delta>.13f;
                bool edge=delta is >.35f and <=1.1f && normal>.75f;
                bool wall=delta>Ledge.MaxRise || (delta>.24f && normal<.615f);
                before=p;
                if (!(bank || edge || wall)) continue;
                if (!Probe(d-.58f,out var start,out var baseUp) || baseUp<.744f) continue;
                if (wall)
                {
                    if (p.Y-start.Y>Ledge.MaxRise && p.Y-start.Y<8 && Clear(start) &&
                        !Ledge.TryLanding(ground,start,axis,false,out _))
                    {
                        Blocked++;
                        if (WallRise==0 || p.Y-start.Y<WallRise)
                        { Wall=start; WallRise=p.Y-start.Y; }
                    }
                    return;
                }
                if (d<7 || Math.Abs(degree)>Math.Min(110,d*5.5f)) continue;
                Vec top=default;
                if (edge)
                {
                    if (!Ledge.TryLanding(ground,start,axis,false,out top)) continue;
                    Steps++;
                }
                else
                {
                    float high=p.Y;
                    for (float ahead=.16f;ahead<=4;ahead+=.16f)
                    {
                        if (!Probe(d+ahead,out var end,out var endUp) || endUp<.616f ||
                            end.Y-high>.27f || end.Y<high-.22f) break;
                        high=end.Y;
                        if (endUp>.76f && end.Y-start.Y>.45f)
                        {
                            top=end;
                            break;
                        }
                    }
                    if (top==default || !Clear(top)) continue;
                    Banks++;
                }
                if (!Clear(start)) continue;
                // The first field attempt met a seam before the selected
                // 46-degree bank. Inspect the approach and every intermediate
                // footprint, not only the bottom and the crest. Take a run-up
                // on the same bearing as the truck and prefer straight lines.
                float toe=d-.58f;
                float entry=edge ? toe : Math.Max(3,toe-2.6f);
                float exitTo=edge ? toe : (top.X-origin.X)*axis.X+(top.Z-origin.Z)*axis.Z;
                if (!Probe(entry,out var approach,out _) || !Clear(approach)) continue;
                int clipped=0,tooSteep=0;
                float steep=0,h=approach.Y;
                Vec foot=start,last=approach;
                for (float r=entry;r<exitTo;r+=.125f)
                {
                    if (!Probe(r,out var sample,out float up) || up<.6156f ||
                        MathF.Abs(sample.Y-h)>.30f || !ground.TryFloor(sample,out var contact) ||
                        MathF.Abs(contact.Height-sample.Y)>.12f || contact.WaterDepth>ExitSolver.MaxWaterDepth)
                        tooSteep++;
                    else if (!ground.CanStand(sample,ExitSolver.Radius,ExitSolver.Height)) clipped++;
                    else if (up<.742f)
                    {
                        // The longer bank has a second steep section after a
                        // short shelf. Measure from the first contact shared
                        // by truck and walker, including the lower face.
                        if (!edge && steep==0 && r<toe && sample.Y>h && Clear(last)) foot=last;
                        steep+=.125f;
                    }
                    h=sample.Y;
                    last=sample;
                }
                if (tooSteep!=0 || (!edge && steep<.125f)) continue;
                start=foot;
                float length=(start.X-origin.X)*axis.X+(start.Z-origin.Z)*axis.Z;
                float first=TruckPath(axis,length),detour=0,stop=0;
                float[] guide=first!=0 && clipped==0 ? TruckDetour(axis,length,out stop,out detour) : null;
                if (alternatives.Count<32)
                    alternatives.Add(new { degree, metres=d, tooSteep, clipped, steep, edge, first, detour, stop });
                if (first!=0 && guide==null) continue;
                if (clipped==0) available++;
                float rise=top.Y-start.Y;
                float slope=edge ? 90 : MathF.Acos(normal)*180/MathF.PI;
                float score=(edge ? 3 : 0)+MathF.Min(2,rise)*3+(slope-42)*.06f-
                    MathF.Abs(degree)*.12f-d*.028f-24*clipped+MathF.Min(4,steep)*1.25f-MathF.Abs(detour)*.24f;
                if (score>best)
                {
                    best=score;
                    Found=true;
                    Approach=approach;
                    issues=clipped;
                    offset=degree;
                    truckOffset=detour;
                    truckGuide=guide;
                    truckLength=length;
                    Start=start;
                    Top=top;
                    Axis=axis;
                    Angle=slope;
                    Rise=rise;
                    Edge=edge;
                }
                return;
            }
        }
    }

    // The second car is driven through the same Unity keyboard only after the
    // walker has finished, returned to the parked truck and released all keys.
    private static class Comparison
    {
        private static UnityKey[] keys;
        private static object keyboard;
        private static int held,request;
        private static long consumed;
        private static long started;
        private static bool finished,stopping;
        private static uint observedTruck;

        internal static object Sample(FusionPlayer player)
        {
            if (keys==null || stopping || finished || player?.Object==null || !player.Object.IsValid ||
                !player.Object.HasInputAuthority || player.Object.Id.Raw!=observedTruck ||
                player.vehicleBase==null || player.vehicleBase.wheelState==null) return null;
            var car=player.vehicleBase;
            var patches=new List<object>();
            foreach (var wheel in car.wheelState)
            {
                if (wheel.wheelCol==null || !wheel.grounded || !wheel.enabled) continue;
                var local=car.GetWheelLocalPosition(wheel.wheelCol);
                var surface=wheel.wheelContact;
                patches.Add(new { local=FieldSurvey.At(local), point=FieldSurvey.At(surface.point),
                    normal=FieldSurvey.At(surface.normal) });
            }
            return new { stage="Truck", truck=observedTruck, frame=Time.frameCount, patches };
        }

        public static void Tick(string path,bool allowed)
        {
            if (finished) return;
            if (stopping) { Stop(); return; }
            string file=path+".drive";
            if (keys==null && !File.Exists(file)) return;
            try
            {
                string dir=Path.GetDirectoryName(file);
                var now=DateTime.UtcNow;
                var session=Live.Get(Melon<CrewMod>.Instance,"session") as GameSession;
                if (!allowed || !File.Exists(file) || !File.Exists(Path.Combine(dir,"live")) ||
                    File.Exists(Path.Combine(dir,"stop")) || !File.Exists(Path.Combine(dir,"traverse-climb")) ||
                    (now-File.GetLastWriteTimeUtc(file)).TotalSeconds is < -1 or > 1 ||
                    (now-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is < -1 or > 3 ||
                    session?.Host?.Complete!=true || session.Solo || session.Paused ||
                    Live.Get(session,"self") is not CrewState state || state.Mode!=Mode.Driving ||
                    state.Player!=session.Host.Bus.Current.Me || state.Current!=state.Home ||
                    session.Host.Bus.FindTruck(state.Home) is not VehicleBase car ||
                    car.CachedFusionPlayer?.Object==null || !car.CachedFusionPlayer.Object.HasInputAuthority)
                { Stop(); return; }
                if (keys==null)
                {
                    string driver=File.ReadAllText(Path.Combine(dir,"traverse")).Trim();
                    if (driver is not ("Host" or "Guest") || Path.GetFileName(path)!=driver+".traverse" ||
                        File.ReadAllText(Path.Combine(dir,"mode.txt")).Trim()!="Controls") return;
                    started=Environment.TickCount64;
                    observedTruck=state.Home.NetworkId;
                    keyboard=UnityKey.Keyboard;
                    keys=new[]{new UnityKey(keyboard,"wKey"),new UnityKey(keyboard,"aKey"),new UnityKey(keyboard,"dKey")};
                }
                if (!Live.Same(keyboard,UnityKey.Keyboard) || Environment.TickCount64-started>58000) { Stop(); return; }
                // Every request is one byte. Appending while the Unity device
                // polls avoids a Windows replace race with open file handles.
                // Validate every new request, including skipped frames.
                using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                long length=stream.Length;
                if (length>2048 || length<consumed) { Stop(); return; }
                stream.Position=consumed;
                while (consumed<length)
                {
                    int command=stream.ReadByte();
                    if (consumed++==0 && command!='0') { Stop(); return; }
                    if (command=='X') { Stop(); return; }
                    request=command switch
                    {
                        'L'=>3,'R'=>5,'W'=>1,'0'=>0,'A'=>2,'D'=>4,_=>-1
                    };
                    if (request<0) { Stop(); return; }
                }
                int target=request;
                for (int i=0;i<keys.Length;i++)
                    if (keys[i].Down!=((held&(1<<i))!=0)) { Stop(); return; }
                for (int i=0;i<keys.Length;i++)
                    if ((held&~target&(1<<i))!=0) { keys[i].Release(); held^=1<<i; return; }
                for (int i=0;i<keys.Length;i++)
                    if ((target&~held&(1<<i))!=0) { keys[i].Press(); held^=1<<i; return; }
            }
            catch (Exception) { Stop(); }
        }

        public static void Stop()
        {
            if (keys==null) return;
            stopping=true;
            for (int i=0;i<keys.Length;i++)
            {
                if ((held&(1<<i))==0) continue;
                try { keys[i].Release(); } catch (Exception) {}
                held^=1<<i;
                return;
            }
            finished=true;
        }
    }

    private sealed class Route
    {
        public readonly int Goal;
        public string Stage="Out", Issue="", LastBlock="", LastWait="";
        public bool Finished => Stage is "Blocked" or "Done";
        public int Rejected, Turns, Waits, Detours;
        public float Uphill, MaxSlope;
        private readonly object keyboard;
        private readonly UnityKey[] keys;
        private readonly int owner;
        private readonly uint truckId;
        private readonly Vec home;
        public readonly TraversePath Guide=new();
        private readonly List<Vec> trail=new();
        private readonly long[] avoid=new long[8];
        private readonly long began=Environment.TickCount64;
        private Vec last, check;
        private long next, rest, checkedAt, progressAt, jumped;
        private int heading=-1, held, wanted, stuck;
        private float best;
        private float flank,flankYaw,flankRange;
        private long flankStart;
        private Vec flankFrom;
        public float Bearing,Open;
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

        public Course Site;
        public bool Hook;
        public float ClimbMetres;
        public bool Braced;
        public object Obstruction;
        private long phaseAt,sideUntil;
        private int side;

        private void Inspect(Vec p,IFootGround ground,float heading)
        {
            var readings=new List<object>();
            foreach (float d in new[]{-.30f,-.15f,0,.015f,.03f,.06f,.09f,.12f,.15f,.30f,.45f,.60f})
            {
                var at=new Vec(p.X+MathF.Sin(heading)*d,p.Y+.56f,p.Z+MathF.Cos(heading)*d);
                if (!ground.TryFloor(at,out var floor)) { readings.Add(new {d,missing=true}); continue; }
                var feet=at with { Y=floor.Height };
                readings.Add(new { d, rise=floor.Height-p.Y, up=floor.NormalY, water=floor.WaterDepth,
                    clear=ground.CanStand(feet,ExitSolver.Radius,ExitSolver.Height),
                    above=ground.CanStand(feet with { Y=feet.Y+.12f },ExitSolver.Radius,ExitSolver.Height) });
            }
            Obstruction=new {stage=Stage,heading,at=FieldSurvey.At(new Vector3(p.X,p.Y,p.Z)),readings};
        }
        public void BeginSurvey(int radius,GameSession session,WalkerModule walker,VehicleBase truck)
        {
            Site=new Course(radius,session,walker,truck);
            Stage="Survey";
        }

        public void BeginHook(GameSession session,WalkerModule walker,VehicleBase truck,IFootGround ground,Course prior)
        {
            Hook=true;
            Site=new Course(Goal,session,walker,truck,true);
            Site.BesideTruck(ground,prior);
            Stage="Survey";
        }

        private bool Climb(Vec p,float yaw,IFootGround ground,WalkerModule walker,bool aimed,long now)
        {
            if (Stage=="Survey")
            {
                Site.Scan(ground);
                if (!Site.Ready) return true;
                if (!Site.Found) { Abort(Hook ? "NoDryLineBesideTruck" : "NoSupportedClimb"); return true; }
                Stage="Approach";
                phaseAt=next=now;
                checkedAt=now;
                check=p;
            }
            if (Stage is "Approach" or "Climb" && now-checkedAt>650)
            {
                if (Distance(check,p)<.25f)
                {
                    if (heading>=0) avoid[heading]=now+1900;
                    side=side==Left ? Right : Left;
                    sideUntil=now+260;
                    Inspect(p,ground,MathF.Atan2(Site.Axis.X,Site.Axis.Z));
                }
                checkedAt=now;
                check=p;
            }
            if (Stage=="Approach")
            {
                Remember(p);
                Vec target=Site.Aisle ?? Site.Approach;
                float remaining=Distance(target,p);
                if (Site.Aisle!=null && remaining<.6f) { Site.Aisle=null; next=0; return true; }
                if (now-phaseAt>15000+Site.Rise*1500+trail.Count*950 || now-began>105000)
                { Abort("ApproachBlocked"); return true; }
                if (remaining<.17f)
                {
                    if (Apply(0) && walker.Grounded) { Stage="Align"; phaseAt=now; }
                    return true;
                }
                if (now>=next)
                {
                    float merit=float.NegativeInfinity;
                    int chosen=-1;
                    float aim=MathF.Atan2(target.X-p.X,target.Z-p.Z);
                    for(int i=0;i<8;i++)
                    {
                        float angle=(yaw+45*i)*MathF.PI/180;
                        float score=MathF.Cos(angle-aim)-(avoid[i]>now ? 1.4f : 0);
                        if (score<=merit) continue;
                        if (remaining>1.05f)
                        {
                            float free=Probe(ground,p,MathF.Sin(angle),MathF.Cos(angle),out _);
                            if (free<.4f) continue;
                            score-=.8f*(1-free/probes[^1]);
                        }
                        if (score>merit) { chosen=i; merit=score; }
                    }
                    if (chosen!=heading) Turns++;
                    heading=chosen;
                    wanted=chosen<0 ? 0 : directions[chosen] | (remaining>4 ? Sprint : 0);
                    next=now+(remaining<1 ? 40 : 110);
                }
                Apply(wanted);
                return true;
            }
            if (Stage=="Align")
            {
                if (!aimed) { if (now-phaseAt>(Hook ? 38000 : 15000)) Abort("NoAim"); return true; }
                Stage="Climb";
                phaseAt=now;
                checkedAt=now;
                check=p;
                sideUntil=0;
            }
            float along=(p.X-Site.Start.X)*Site.Axis.X+(p.Z-Site.Start.Z)*Site.Axis.Z;
            if (Stage=="Climb")
            {
                if (now-phaseAt>9500 || along>Distance(Site.Start,Site.Top)+1.5f)
                { Abort("NoCrest"); return true; }
                bool lift=walker.Traversal.Phase==TraversalPhase.Mantle;
                Braced|=lift || walker.Traversal.Phase==TraversalPhase.Scramble;
                if (Braced && walker.Grounded && p.Y-Site.Start.Y>=Site.Rise-.17f &&
                    along>=Distance(Site.Start,Site.Top)-.14f)
                {
                    if (Apply(0)) { Stage="Crest"; phaseAt=now; ClimbMetres=p.Y-Site.Start.Y; }
                    return true;
                }
                if (Site.Edge && !Braced && held==Forward && walker.Grounded)
                {
                    float a=yaw*MathF.PI/180;
                    if (Ledge.TryLanding(ground,p,new Vec(MathF.Sin(a),0,MathF.Cos(a)),false,out _))
                        jumped=now;
                }
                Apply(Forward | (now-jumped<110 ? Jump : 0) | (now<sideUntil ? side : 0));
                return true;
            }
            if (Stage=="Crest")
            {
                if (now-phaseAt<1450) return true;
                if (Hook) { Stage="Done"; return true; }
                Stage="Descend";
                phaseAt=now;
            }
            if (Stage=="Descend")
            {
                if (now-phaseAt>11500) { Abort("Descent"); return true; }
                if (along>-.25f-Distance(Site.Start,Site.Approach) || !walker.Grounded || p.Y>Site.Approach.Y+.25f)
                { Apply(Back); return true; }
                if (!Apply(0)) return true;
                Stage="Home";
                best=0;
                checkedAt=progressAt=now;
                heading=-1;
                check=p;
                next=0;
            }
            return false;
        }

        // On the long cabin route the first wide rock face caused repeated
        // short sidesteps and no net progress. Back out on one diagonal,
        // traverse the face on the same side, then regain the outward line.
        // Keep the distance clock running. A blocked path is still a failure.
        private float Outward(Vec p,float yaw,float range,long now,IFootGround ground)
        {
            if (Goal>=250 && Guide.Active) return Guide.Aim;
            float radial=range<6 ? yaw*MathF.PI/180 : MathF.Atan2(p.X-home.X,p.Z-home.Z);
            float course=radial;
            if (flank!=0)
            {
                float lateral=flank*((p.X-flankFrom.X)*MathF.Cos(flankYaw)-(p.Z-flankFrom.Z)*MathF.Sin(flankYaw));
                float retreat=(flankFrom.X-p.X)*MathF.Sin(flankYaw)+(flankFrom.Z-p.Z)*MathF.Cos(flankYaw);
                if (lateral>35 || range>flankRange+7 || now-flankStart>15500) flank=0;
                else
                {
                    float angle=retreat<6 && now-flankStart<2300 ? 162 : lateral<23 ? 90 : 46;
                    return flankYaw+flank*angle*MathF.PI/180;
                }
            }
            if (now-progressAt<1450) return course;
            float x=MathF.Cos(course),z=-MathF.Sin(course);
            float right=Probe(ground,p,x,z,out _),left=Probe(ground,p,-x,-z,out _);
            flank=right==left ? (Detours%2==0 ? 1 : -1) : right>left ? 1 : -1;
            flankStart=now;
            flankYaw=course;
            flankRange=range;
            flankFrom=p;
            Detours++;
            return flankYaw+flank*162*MathF.PI/180;
        }

        private void Remember(Vec p)
        {
            if (Distance(trail[^1],p)<1.4f) return;
            // Erase a backtrack through previously occupied ground. Avoid
            // sending the return leg back into the rejected dead end.
            for (int i=trail.Count-2;i>=Math.Max(0,trail.Count-12);i--)
            {
                if (Distance(trail[i],p)>.95f || MathF.Abs(trail[i].Y-p.Y)>.25f) continue;
                trail.RemoveRange(i+1,trail.Count-i-1);
                return;
            }
            trail.Add(p);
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
            if (Hook && (Stage is "Climb" or "Crest" || Stage=="Align" && resume) && !pose.Carrying)
            { Abort("LostHook"); return; }
            if (Site!=null && Climb(p,yaw,ground,walker,resume,now)) return;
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
            if (Stage=="Out")
            {
                Remember(p);
                if (Goal>=250 && (range>=6 || Guide.Active))
                {
                    int before=Guide.Arrivals;
                    Guide.Tick(ground,home,p,yaw,Goal,now,trail);
                    if (Guide.Arrivals>before) progressAt=now;
                    Bearing=Guide.Bearing;
                    Open=Guide.Open;
                    Detours=Guide.Detours;
                }
            }
            if (Stage=="Home")
                while (trail.Count>1 && Distance(trail[^1],p)<1.10f)
                {
                    trail.RemoveAt(trail.Count-1);
                    progressAt=now;
                }
            float progress=Stage=="Out" ? range : Goal+1-range;
            if (progress>best+.4f) { best=progress; progressAt=now; }
            // A kilometre of separation can take close to 2 km on foot
            // each way around the valley. Keep the local stall guard.
            long deadline=Goal==1000 ? 840000 : 720000;
            if (now-progressAt>(Stage=="Out" && flank!=0 ? 35000 : 19000) || now-began>deadline)
            { Abort("NoProgress:"+LastBlock+":"+LastWait); return; }
            if (Stage=="Out" && Guide.Active && !Guide.Ready)
            {
                checkedAt=now;
                check=p;
                Apply(0);
                return;
            }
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
                    Outward(p,yaw,range,now,ground);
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
                    float reach=Stage=="Home" ? MathF.Min(probes[^1],Distance(trail[^1],p)) : probes[^1];
                    merit-=2.65f*MathF.Max(0,1-free/reach);
                    if (Stage=="Out" && flank!=0 && now-flankStart>2300)
                    {
                        var ahead=p with { X=p.X+MathF.Sin(angle)*free,Z=p.Z+MathF.Cos(angle)*free };
                        for(int j=trail.Count-3;j>=Math.Max(0,trail.Count-12);j--)
                            if (Distance(ahead,trail[j])<1.3f) { merit-=2; break; }
                    }
                    if (merit<=score) continue;
                    score=merit;
                    choice=i;
                    jump=edge;
                }
                if (choice!=heading) Turns++;
                heading=choice;
                wanted=choice<0 ? 0 : directions[choice];
                if (choice>=0 && !jump && stuck==0 && (Stage=="Out" || Distance(trail[0],p)>3)) wanted|=Sprint;
                // The kilometre is a reversible walk. A short floor rise
                // alone cannot prove a clear landing or a safe return.
                if (Goal!=1000 && jump && now-jumped>1400) jumped=now;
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
