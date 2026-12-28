using System;
using System.Linq;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;
using Object3D=UnityEngine.GameObject;
using SkinRenderer=UnityEngine.SkinnedMeshRenderer;
using Shadows=UnityEngine.Rendering.ShadowCastingMode;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private static void MeshChecks()
    {
        var prototype=new TrailMesh(new HumanRig(0).Jacket);
        var palette=prototype.Palette.ToArray();
        int vertices=0,triangles=0,blended=0;
        var bound=new bool[Count];
        foreach(var section in prototype.Skins)
        {
            vertices+=section.Data.Count;
            triangles+=section.Faces.Count/3;
            bool finite=true,consistent=true;
            foreach(var vertex in section.Data)
            {
                var w=vertex.W;
                finite &= float.IsFinite(vertex.P.LengthSquared()) && vertex.P.LengthSquared()<4 &&
                    MathF.Abs(vertex.Normal.LengthSquared()-1)<.0002f;
                consistent &= w.Blend>=0 && w.Blend<=.5f && (uint)vertex.Dye<palette.Length;
                bound[(int)w.A]=true;
                if(w.Blend>0) { blended++; bound[(int)w.B]=true; }
            }
            Test(finite && consistent,"normalized finite bind data, sorted two-bone influences and palette indices");
            bool surface=section.Faces.Count%3==0;
            for(int i=0;i<section.Faces.Count;i+=3)
            {
                var a=section.Data[section.Faces[i]];
                var b=section.Data[section.Faces[i+1]];
                var c=section.Data[section.Faces[i+2]];
                surface &= a.Dye==b.Dye && a.Dye==c.Dye &&
                    Vector3.Cross(b.P-a.P,c.P-a.P).LengthSquared()>1e-20f;
            }
            Test(surface,"triangles have area and constant atlas UVs");
        }
        Test(vertices is >8000 and <22000 && triangles is >12000 and <30000 && blended>1600 &&
            Count<64 && palette.Length<=256,$"character budget {vertices} vertices, {triangles} faces, {blended} blends");
        Test(Array.IndexOf(bound,false)==(int)Joint.Grip,"deforming joints and one marker socket");
        var head=prototype.Skins[(int)Garment.Head].Data;
        var body=prototype.Skins[(int)Garment.Body].Data;
        Test(head.All(v=>v.W.A is >=Joint.Neck and <=Joint.Jaw) &&
            body.All(v=>v.W.A is <Joint.Neck or >Joint.Jaw) &&
            body.Any(v=>v.W.A==Joint.Chest) && body.Any(v=>v.W.A==Joint.Pelvis) &&
            body.Any(v=>v.W.A==Joint.AnkleL) && body.Any(v=>v.W.A==Joint.AnkleR),
            "only the face, hat, neck and neck warmer leave the first-person colour pass");
        for(int player=0;player<6;player++)
        {
            var jacket=new HumanRig(player).Jacket;
            var actual=new TrailMesh(jacket);
            bool equivalent=actual.Palette.Count==palette.Length;
            for(int i=0;i<palette.Length;i++) equivalent &= actual.Palette[i]==TrailMesh.Color(palette,i,jacket);
            for(int s=0;s<4;s++)
            {
                var a=prototype.Skins[s].Data;
                var b=actual.Skins[s].Data;
                equivalent &= a.Count==b.Count;
                for(int j=0;j<a.Count;j++) equivalent &= a[j]==b[j];
            }
            Test(equivalent,$"shared mesh and individual palette for jacket {player}");
        }
    }

    private static void VisibilityChecks()
    {
        static Object3D Avatar(int id)=>Object3D.All.Single(o=>!o.Dead && o.Name=="HillCrew.Human."+id);
        static bool Layers(Object3D root,bool seated,bool eye)
        {
            var parts=root.transform.Children;
            return root.active && !root.Dead && parts.Count==4 && parts.Count(p=>p.Name=="Head")==1 &&
                parts.All(o=>o.active && o.GetComponent(typeof(SkinRenderer)) is SkinRenderer skin &&
                    skin.enabled!=seated && skin.shadowCastingMode==
                        (eye && o.Name=="Head"?Shadows.ShadowsOnly:Shadows.On));
        }
        using var walker=new WalkerModule();
        var bus=new Bus();
        walker.Bind(bus);
        bus.Emit(View);
        bus.Emit(new TruckView(T2,2,new Vec(0,.55f,5),0));
        var driver=new CrewState(1,Mode.Driving,T1,T1,0,default);
        var seats=new[]{driver,Riding};
        foreach(var seat in seats)
        {
            bus.Emit(seat);
            bus.Emit(new SeatPose(T1,seat.Seat,View.Position,default));
        }
        bus.Tick();
        foreach(var seat in seats)
        {
            int id=seat.Player;
            void Refuse(ActionKind kind)=>bus.Emit(new Decision(
                new Request(1,id,1,new Intent(kind,T1,seat.Seat)),false,"blocked"));
            var car=Avatar(id);
            Refuse(ActionKind.Exit);
            bus.Tick();
            Test(Layers(car,true,false) && walker.TryGetHuman(id,out var human) && human.Seated,
                $"refused exit retains logical seat {id} without body or shadows");
            bus.Emit(seat with {Mode=Mode.Walking,Seat=-1,Position=new Vec(id*2,0,0)});
            bus.Tick();
            var body=Avatar(id);
            walker.SetView(0,true,false);
            bool local=id==bus.Current.Me;
            Test(car.Dead && Layers(body,false,local),$"committed exit restores one body {id}");
            walker.Suspend();
            Refuse(ActionKind.Board);
            for(int i=0;i<4;i++) bus.Tick();
            walker.Resume();
            Test(Layers(body,false,local) && Avatar(id)==body,
                $"suspension and refused boarding leave the existing walker {id} intact");
            walker.SetView(0,false,false);
            Test(Layers(body,false,false),$"follow restores the head for {id}");
            bus.Emit(seat);
            bus.Tick();
            Test(body.Dead && Layers(Avatar(id),true,false),$"committed board hides {id} and all shadow casters");
        }
    }

    private static void StrideChecks()
    {
        foreach(int fps in new[]{30,60,120})
        foreach(float speed in new[]{2.15f,5.4f})
        foreach(var direction in new[]{Vector3.UnitZ,-Vector3.UnitZ,Vector3.UnitX,-Vector3.UnitX,
            Vector3.Normalize(Vector3.UnitX+Vector3.UnitZ)})
        {
            var rig=new HumanRig(1);
            float dt=1f/fps,slip=0,low=0,closest=10;
            var last=Vector3.Zero;
            int contacts=0;
            for(int k=0;k<4*fps;k++)
            {
                var pose=new Pose(1,Game(direction*(k*dt*speed)),0,speed,false);
                rig.Walk(pose,dt,Game(direction),false);
                var sole=V(rig.LeftBoot.World);
                if(k>fps)
                {
                    low=MathF.Min(low,sole.Y);
                    closest=MathF.Min(closest,Vector3.Distance(sole,V(rig.RightBoot.World)));
                    if(MathF.Abs(sole.Y)<.00001f && MathF.Abs(last.Y)<.00001f)
                    {
                        contacts++;
                        slip=MathF.Max(slip,Vector3.Distance(sole,last));
                    }
                }
                last=sole;
            }
            Test(contacts>=fps/5 && slip<.001f && low>-.003f && closest>.129f,
                $"planted boot {direction} {speed}m/s {fps}hz, {contacts} contacts, {slip*1000:F2}mm drift, {closest:F3}m width");
        }
        var measured=new HumanRig(1);
        var walk=new Pose(1,default,0,2.15f,true);
        for(int i=0;i<32;i++) measured.Walk(walk,1/60f);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<800;i++) measured.Walk(walk,1/60f);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Test(bytes==0,$"steady pose solver allocated {bytes} bytes over 800 evaluations");
    }

    private static void MountChecks()
    {
        static float E(float a)
        {
            a=Math.Clamp(a,0,1);
            return a*a*(3-2*a);
        }
        foreach(int fps in new[]{30,60,120})
        foreach(bool loaded in new[]{false,true})
        {
            var rig=new HumanRig(1);
            float height=loaded?.72f:.96f;
            const float lip=.46f;
            var start=new Pose(1,default,0,0,loaded);
            for(int i=0;i<fps;i++) rig.Walk(start,1f/fps);
            int n=(int)(fps*(loaded?.94f:.82f));
            float hand=1,boot=1,worst=0;
            bool stable=true;
            for(int i=0;i<=n;i++)
            {
                float t=(float)i/n;
                var feet=new Vec(0,(height+.065f)*E(t/.47f)-.065f*E((t-.92f)/.08f),.78f*E((t-.47f)/.45f));
                rig.SetFooting(0,0,1,t,height,0,new Vec(0,height,lip));
                rig.Walk(start with {Position=feet},1f/fps);
                var joints=rig.Joints;
                var palm=joints[(int)Joint.WristL].Point(.036f,-.069f,0);
                var expected=new Vector3(-.174f,height+.012f,lip+.045f);
                hand=MathF.Min(hand,Vector3.Distance(palm,expected));
                if(t is >.42f and <.65f)
                {
                    var error=MathF.Abs(rig.RightBoot.World.Y-height);
                    boot=MathF.Min(boot,error);
                    worst=MathF.Max(worst,error);
                }
                stable &= !rig.Airborne && rig.Carrying==loaded &&
                    Vector3.Distance(joints[(int)Joint.ShoulderL].P,joints[(int)Joint.WristL].P)<.591f;
                foreach(var j in joints) stable &= float.IsFinite(j.P.LengthSquared()+j.Q.LengthSquared());
            }
            Test(stable && boot<.002f && worst<.002f && hand<.002f,
                $"mantle at {fps}Hz loaded={loaded}, planted boot {worst:F3}, left palm {hand:F3}");
        }
    }

    private static void SwimChecks()
    {
        foreach(int fps in new[]{30,60,120})
        foreach(bool moving in new[]{false,true})
        foreach(bool carrying in new[]{false,true})
        {
            float dt=1f/fps;
            var rig=new HumanRig(2);
            var floor=new StepFloor { Supported=false };
            var sound=new BootContacts();
            var pose=new Pose(2,new(4,2,6),0,moving?1.65f:0,carrying)
            {
                Water=WaterMotion.Swimming, SurfaceY=3.35f,
                SwimDirection=moving?new(0,0,1):default
            };
            int left=0,right=0,screen=0;
            float freeboard=1,high=-1,low=1,kick=0,retained=1;
            bool valid=true;
            for(int i=0;i<fps*6;i++)
            {
                float t=.073f+i*dt*(moving?.85f:.35f);
                pose=pose with {Stroke=t%1,Position=new(4,2,6+i*dt*pose.SpeedMps)};
                rig.SetLamp(new(0,0,1),1,0,true,0,null);
                rig.Walk(pose,dt);
                var fingers=V(rig.LeftPalm.World)-V(pose.Position);
                float water=fingers.Y-rig.Immersion;
                freeboard=MathF.Min(freeboard,MathF.Min(rig.Joints[(int)Joint.EyeL].P.Y,
                    rig.Joints[(int)Joint.EyeR].P.Y)-pose.SurfaceY);
                high=MathF.Max(high,water);
                low=MathF.Min(low,water);
                kick=MathF.Max(kick,MathF.Abs(rig.LeftBoot.World.Y-rig.RightBoot.World.Y));
                if(carrying && i>=fps/3) retained=MathF.Min(retained,rig.Hand.Y-pose.SurfaceY);
                if(fingers.Z>.10f && MathF.Abs(fingers.X)<.87f*fingers.Z &&
                    MathF.Abs(fingers.Y-1.55f)<.64f*fingers.Z) screen++;
                valid &= rig.LampDock==1 && rig.Water==WaterMotion.Swimming &&
                    !rig.Airborne && !rig.Crouched && !rig.Seated;
                if(!sound.Sample(rig,pose,dt,floor,out var stroke)) continue;
                if(stroke.Left) left++; else right++;
                var hand=(stroke.Left?rig.LeftPalm:rig.RightPalm).World;
                valid &= !stroke.Landing && stroke.Kind==GroundKind.ShallowWater &&
                    stroke.World==(hand with {Y=pose.SurfaceY}) &&
                    stroke.Strength==(moving?.68f:.34f) && MathF.Abs(hand.Y-pose.SurfaceY)<.055f;
            }
            int cycles=moving?5:2;
            Test(valid && floor.Probes==0 && left==cycles && right==(carrying?0:cycles),
                $"stroke phase follows real empty hands, {fps} Hz, moving {moving}, hook {carrying}, {left}/{right}");
            Test(freeboard>.10f && kick>.15f && low<-.12f && high>(moving?.08f:-.01f) &&
                screen>fps/3 && retained>.05f,
                $"eyes {freeboard:F3}, kick {kick:F3}, reach {low:F3}/{high:F3}, hand in frame {screen}, held {retained:F3}");
        }

        var coast=new HumanRig(2);
        var contacts=new BootContacts();
        var sand=new StepFloor {Material=GroundKind.Sand};
        var walk=new Pose(2,default,0,1.2f,false){Water=WaterMotion.Wading,SurfaceY=.46f};
        int splashes=0;
        for(int i=0;i<120;i++)
        {
            walk=walk with {Position=new(0,0,i*.02f)};
            coast.Walk(walk,1/60f);
            if(contacts.Sample(coast,walk,1/60f,sand,out var step) &&
                step.Kind==GroundKind.ShallowWater && step.World.Y==.46f) splashes++;
        }
        Test(splashes>=3,"wading strikes disturb the measured surface over a solid bottom");
        var deep=walk with {Water=WaterMotion.Swimming,SurfaceY=1.35f,Crouched=true};
        int entry=0;
        for(int i=0;i<24;i++)
        {
            coast.Walk(deep,1/60f);
            if(contacts.Sample(coast,deep,1/60f,null,out var hit) &&
                hit is {Kind:GroundKind.ShallowWater,Strength:1,Landing:false}) entry++;
        }
        Test(entry==1 && !coast.Crouched,"one entry effect even over open water, standing clearance restored");
        contacts.Clear();
        coast.Walk(deep,1/60f);
        Test(!contacts.Sample(coast,deep,1/60f,null,out _),"a late join starts in the water without replaying entry");
        coast.SetFooting(0,0,1,.35f,1.42f,0,new(0,1.42f,2.78f));
        coast.Walk(walk,1/60f);
        Test(coast.OnLedge && coast.Water==WaterMotion.Wading && !contacts.Sample(coast,walk,1/60f,sand,out _),
            "a measured bank takes over the hands and silences the stroke");
        coast.SetFooting(0,0,0);
        for(int i=0;i<30;i++) coast.Walk(walk with {Water=WaterMotion.Dry},1/60f);
        Test(coast.Immersion==0 && coast.LampDock==0 && !coast.OnLedge,"normal footing and grip return on shore");
    }

    private static void DeckChecks()
    {
        foreach(int fps in new[]{30,60,120})
        foreach(bool look in new[]{false,true})
        {
            var local=new HumanRig(0);
            var peer=new HumanRig(0);
            var point=new Vector3(.18f,1.8f,.56f);
            var contact=new RideContact(T1,Game(point),new(0,1,0));
            float dt=1f/fps,up=1,gap=0,slip=0;
            Vector3 a=default,b=default;
            bool both=true;
            Pose pose=default;
            for(int frame=0;frame<fps*3;frame++)
            {
                float t=frame*dt;
                var origin=new Vector3(3+6*t,.22f*MathF.Sin(5*t),4-t*t);
                var angles=new Vec(13*MathF.Sin(t*4),35*t,-7);
                var q=Turn(angles.X,angles.Y,angles.Z);
                var normal=Vector3.Transform(Vector3.UnitY,q);
                float facing=look?18*MathF.Cos(t*3):angles.Y;
                pose=new Pose(0,Game(origin+Vector3.Transform(point,q)),facing,0,false)
                    {Support=contact,Crouched=t is >.50f and <2.1f};
                foreach(var rig in new[]{local,peer})
                {
                    rig.SetDeck(contact,Game(normal),angles);
                    rig.SetFooting(.014f,-.012f,0);
                    rig.Walk(pose,dt);
                }
                both &= local.OnDeck && !local.Seated && local.LeftBoot==peer.LeftBoot &&
                    local.RightBoot==peer.RightBoot && local.Crouch==peer.Crouch;
                Vector3 Read(RigContact foot)
                {
                    up=MathF.Min(up,Vector3.Dot(Vector3.Transform(Vector3.UnitY,foot.Rotation),normal));
                    return Vector3.Transform(V(foot.World)-origin,Quaternion.Conjugate(q));
                }
                var left=Read(local.LeftBoot);
                var right=Read(local.RightBoot);
                gap=MathF.Max(gap,MathF.Min(MathF.Abs(left.Y-point.Y),MathF.Abs(right.Y-point.Y)));
                if(frame==0) { a=left; b=right; }
                slip=MathF.Max(slip,MathF.Max(Vector3.Distance(a,left),Vector3.Distance(b,right)));
            }
            Test(both && up>.999f && gap<.001f,
                $"standing and crouching on one moving support, independent look {look}, contact {gap:F4}");
            Test(look?slip>.04f:slip<.001f,
                $"planted in truck coordinates while facing forward, step on a turn ({look}, {slip:F4})");
            local.SetDeck(contact,new(0,1,0),default);
            local.Walk(pose with {Support=contact with {Truck=T2}},dt);
            Test(!local.OnDeck,"stale deck measurement cannot borrow a new truck generation");
            local.SetDeck(contact,new(0,1,0),default);
            local.Walk(pose,dt,default,true);
            Test(!local.OnDeck && local.Airborne,"jump releases the feet without moving the actor");
            local.SetDeck(contact,new(0,1,0),default);
            local.Walk(pose,dt);
            local.Walk(pose,dt);
            Test(!local.OnDeck,"missing support sample falls back to ordinary footing");
        }
    }

    private static void LampChecks()
    {
        foreach(int fps in new[]{30,60,120})
        foreach(bool eye in new[]{false,true})
        foreach(float pitch in new[]{-75,0,45,85})
        {
            float dt=1f/fps, pad=0, axis=1, reach=0;
            var normal=new HumanRig(0);
            var lit=new HumanRig(0);
            var direction=Vector3.Transform(Vector3.UnitZ,Turn(pitch,57));
            for(int i=0;i<fps;i++)
            {
                bool crouch=i>=fps/4 && i<fps*2/3;
                var pose=new Pose(0,new(5,7,11),57,1.25f,true){Crouched=crouch};
                float press=i%10*.1f;
                if(i==fps-1) press=1;
                lit.SetLamp(Game(direction),1,press,eye,pitch,null);
                normal.Walk(pose,dt);
                lit.Walk(pose,dt);
                var grip=new Link(V(lit.LampDisplay.World),lit.LampDisplay.Rotation);
                var click=HumanRig.Switch(press)+Vector3.UnitY*(.008f*(1-press));
                pad=MathF.Max(pad,Vector3.Distance(grip.Point(click),V(lit.LeftThumbPad.World)));
                axis=MathF.Min(axis,Vector3.Dot(Vector3.Transform(Vector3.UnitZ,grip.Q),direction));
                reach=MathF.Max(reach,Vector3.Distance(V(normal.Hand),V(lit.Hand)));
            }
            Test(pad<.001f && axis>.9999f && reach<.0001f,
                $"light pad, aim and unmodified cable reach at {fps} Hz, {pitch} degrees, eye {eye}");
            lit.SetLamp(default,0,0,false,0,null);
            var released=new Pose(0,default,0,0,false);
            lit.Walk(released,dt);
            normal.Walk(released,dt);
            Test(lit.LeftWrist==normal.LeftWrist && lit.LeftThumbPad==normal.LeftThumbPad,
                "stowing returns the free hand to the normal walk");
        }
        var low=new HumanRig(0);
        var contact=new Pose(0,default,0,0,false){Crouched=true};
        low.SetLamp(new(0,0,1),1,0,true,0,0);
        for(int i=0;i<24;i++)
        {
            low.SetPush(contact,new Shove(T1,new(0,.70f,.72f),new(0,0,1),true),1/60f);
            low.Walk(contact,1/60f);
        }
        Test(low.LampDock==1 && low.LampDisplay.World.Z<.70f &&
            MathF.Abs(low.LeftPalm.World.Z-.72f)+MathF.Abs(low.RightPalm.World.Z-.72f)<.001f,
            "torch goes to jacket so both hands can reach the truck");
        for(int i=0;i<24;i++) { low.SetPush(contact,null,1/60f); low.Walk(contact,1/60f); }
        Test(low.LampDock==0 && Vector3.Distance(V(low.LampDisplay.World),V(low.LeftPalm.World))<.001f,
            "light returns to the same glove after release");
        low.SetFooting(0,0,1,.5f,.58f,0,new(0,.58f,.53f));
        low.Walk(contact,1/60f);
        Test(low.LampDock>.98f,"a ledge also needs the left palm");
        var poseRoot=new Link(new(2,3,4),Turn(18,90));
        using(var sleeve=new UnityHumanView.LampSleeve(low.Jacket))
        {
            sleeve.Draw(low,poseRoot);
            var root=Object3D.All.Single(o=>!o.Dead && o.Name=="HillCrew.PassengerLamp");
            var parts=root.transform.Children.SelectMany(t=>t.Components.OfType<SkinRenderer>()).ToList();
            Test(root.active && parts.Count==2 && parts.All(s=>s.shadowCastingMode==Shadows.Off &&
                s.sharedMesh.vertices.Length>100 && s.sharedMesh.vertices.All(v=>v.x<0)) &&
                root.transform.Children.Any(t=>t.Name=="Gloves") &&
                root.transform.Children.Any(t=>t.Name=="Sleeves"),
                "the passenger has one isolated left sleeve and glove without an extra body or shadow");
            sleeve.Hide();
            Test(!root.active && !sleeve.Visible,"returning to vehicle orbit hides the cabin glove");
        }
        Test(Object3D.All.All(o=>o.Dead || o.Name!="HillCrew.PassengerLamp"),"passenger prop cleanup");
    }

    private static void PanelChecks()
    {
        var gloves=new TrailMesh(new HumanRig(0).Jacket).Skins[(int)Garment.Gloves];
        foreach(int fps in new[]{30,60,120})
        foreach(bool low in new[]{false,true})
        foreach(float d in new[]{.30f,.65f,.90f})
        foreach(float h in low?new[]{.45f,.70f,1.16f}:new[]{.55f,.95f,1.66f})
        {
            float dt=1f/fps;
            var pose=new Pose(0,new(4,2,-3),37,0,false){Crouched=low};
            var normal=new HumanRig(0);
            var rig=new HumanRig(0);
            var center=V(pose.Position)+new Vector3(d,h,0);
            var action=new Shove(T1,Game(center),new(1,0,0),true);
            float reach=0;
            void Frame(Shove? command)
            {
                rig.SetPush(pose,command,dt);
                rig.Walk(pose,dt);
                normal.Walk(pose,dt);
                reach=MathF.Max(reach,Vector3.Distance(V(rig.Hand),V(normal.Hand)));
            }
            for(int n=0;n<fps/4;n++) Frame(action);
            var left=V(rig.LeftBoot.World);
            var right=V(rig.RightBoot.World);
            Frame(action);
            Test(rig.PushWeight==1 &&
                Vector3.Distance(V(rig.LeftPalm.World),center+.178f*Vector3.UnitZ)<.001f &&
                Vector3.Distance(V(rig.RightPalm.World),center-.178f*Vector3.UnitZ)<.001f,
                $"both palms meet the panel at {d} m, height {h}, crouch {low}");
            Test(MathF.Abs(left.Y-2)+MathF.Abs(right.Y-2)<.001f && right.X>left.X &&
                Vector3.Distance(V(rig.LeftBoot.World),left)+Vector3.Distance(V(rig.RightBoot.World),right)<.001f,
                "staggered boots support the load without sliding");
            float frontLeft=-1,frontRight=-1;
            foreach(var v in gloves.Data)
            {
                int a=(int)v.W.A,b=(int)v.W.B;
                var p=Vector3.Lerp(rig.Joints[a].Point(v.P-Bind[a]),rig.Joints[b].Point(v.P-Bind[b]),v.W.Blend);
                if(p.Z>center.Z) frontLeft=MathF.Max(frontLeft,p.X-center.X);
                else frontRight=MathF.Max(frontRight,p.X-center.X);
            }
            Test(MathF.Abs(frontLeft)<.003f && MathF.Abs(frontRight)<.003f,
                "leather on each side touches the surface without punching through");
            if(d==.65f)
            {
                var next=center+.025f*Vector3.UnitX;
                Frame(action with { Contact=Game(next) });
                Test(Vector3.Distance(V(rig.RightPalm.World),next-.178f*Vector3.UnitZ)<.001f &&
                    Vector3.Distance(V(rig.LeftBoot.World),left)+Vector3.Distance(V(rig.RightBoot.World),right)<.001f,
                    "a small panel movement loads the legs without dragging the boots");
            }
            for(int n=0;n<fps/4;n++) Frame(null);
            Test(reach<.001f && rig.PushWeight==0 && rig.LeftBoot==normal.LeftBoot &&
                rig.RightBoot==normal.RightBoot && rig.LeftWrist==normal.LeftWrist,
                "visual effort leaves interaction reach and the released pose alone");
        }
    }

    private static void CrouchChecks()
    {
        var cap=new TrailMesh(new HumanRig(0).Jacket).Skins[(int)Garment.Head].Data;
        var low=new Pose(0,default,0,0,false){ Crouched=true };
        var high=low with { Crouched=false };
        foreach(int fps in new[]{30,60,120})
        {
            float dt=1f/fps;
            var actor=new HumanRig(0);
            actor.Walk(low,dt);
            // The movement module reports the last accepted pose again when
            // a roof prevents standing. No toggle/input changes the rig.
            bool settled=actor.Crouched && actor.Crouch==1;
            for(int i=0;i<fps;i++)
            {
                actor.Walk(low,dt);
                settled &= actor.Crouch==1 && MathF.Abs(actor.Joints[(int)Joint.EyeR].P.Y-1.06f)<.025f;
            }
            Test(settled,$"low late join and rejected stand at {fps} Hz");
            foreach(bool down in new[]{false,true})
            {
                bool smooth=true;
                var previous=actor.Crouch;
                for(int i=1;i<=MathF.Ceiling(.22f*fps);i++)
                {
                    actor.Walk(down?low:high,dt);
                    smooth &= (down?actor.Crouch>previous:actor.Crouch<previous) &&
                        MathF.Abs(actor.Crouch-previous)<=1.5f*dt/.22f &&
                        MathF.Abs(actor.LeftBoot.World.Y)+MathF.Abs(actor.RightBoot.World.Y)<.0001f;
                    previous=actor.Crouch;
                }
                Test(smooth && actor.Crouch==(down?1:0),$"planted .22 s stance change down={down} at {fps} Hz");
            }
            actor.Walk(low with { Position=new(50,0,-50) },dt);
            Test(MathF.Abs(actor.LeftBoot.World.X-50)<.2f && MathF.Abs(actor.RightBoot.World.Z+50)<.2f,
                "large network corrections discard old foot plants");
            actor.Sit(new SeatPose(T1,1,default,default),dt);
            Test(!actor.Crouched && actor.Crouch==0,"sitting releases foot plants and crouch");
            actor.Walk(low,dt);
            Test(actor.Crouch==1 && !actor.Seated,"exit starts at the approved height");
            actor.Walk(high,.1f);
            float interrupted=actor.Crouch;
            actor.Walk(low,.1f);
            float t=.1f/.22f;
            Test(MathF.Abs(actor.Crouch-interrupted-(1-interrupted)*t*t*(3-2*t))<.00001f,
                "an interrupted stance starts from its current camera height");

            foreach(var direction in new[]{Vector3.UnitZ,-Vector3.UnitZ,Vector3.UnitX,-Vector3.UnitX,
                Vector3.Normalize(Vector3.UnitX+Vector3.UnitZ),Vector3.Zero})
            {
                var rig=new HumanRig(0);
                Vector3 pos=default,l=default,r=default;
                float top=0,gap=1,drift=0,flight=0,leftLift=0,rightLift=0;
                for(int i=0;i<fps*2;i++)
                {
                    float speed=direction==Vector3.Zero || (i>fps && i<fps*1.25f)?0:1.25f;
                    pos+=direction*(speed*dt);
                    float yaw=direction==Vector3.Zero?i*dt*120:0;
                    rig.Walk(low with { Position=Game(pos),SpeedMps=speed,Yaw=yaw,Carrying=i>fps },
                        dt,Game(direction),false);
                    if(i%(fps/10)==0)
                    {
                        foreach(var v in cap)
                        {
                            int a=(int)v.W.A,b=(int)v.W.B;
                            var p=Vector3.Lerp(rig.Joints[a].Point(v.P-Bind[a]),rig.Joints[b].Point(v.P-Bind[b]),v.W.Blend);
                            top=MathF.Max(top,p.Y);
                        }
                    }
                    var nextL=V(rig.LeftBoot.World);
                    var nextR=V(rig.RightBoot.World);
                    if(i>0 && l.Y<.00001f && nextL.Y<.00001f) drift=MathF.Max(drift,Vector3.Distance(l,nextL));
                    if(i>0 && r.Y<.00001f && nextR.Y<.00001f) drift=MathF.Max(drift,Vector3.Distance(r,nextR));
                    l=nextL; r=nextR;
                    gap=MathF.Min(gap,Vector3.Distance(l,r));
                    flight=MathF.Max(flight,MathF.Abs(MathF.Min(l.Y,r.Y)));
                    leftLift=MathF.Max(leftLift,l.Y);
                    rightLift=MathF.Max(rightLift,r.Y);
                }
                Test(top is >1.2f and <1.27f && gap>.156f && drift<.001f &&
                    flight<.0001f && MathF.Min(leftLift,rightLift)>.02f,
                    $"low steps {direction} at {fps} Hz, crown {top:F4}, boot gap {gap:F3}, slide {drift:F5} m");
            }
            foreach(var direction in new[]{Vector3.UnitZ,Vector3.UnitX})
            {
                var rig=new HumanRig(0);
                Vector3 pos=default,l=default,r=default;
                float gap=1,slide=0;
                for(int i=0;i<fps*3;i++)
                {
                    bool down=i*dt is >=.34f and <=2.42f;
                    float speed=down?1.25f:2.15f;
                    pos+=direction*(speed*dt);
                    rig.Walk(low with { Position=Game(pos),Crouched=down,SpeedMps=speed },dt,Game(direction),false);
                    var nextL=V(rig.LeftBoot.World);
                    var nextR=V(rig.RightBoot.World);
                    if(i*dt>.25f)
                    {
                        if(l.Y+nextL.Y<.0001f) slide=MathF.Max(slide,Vector3.Distance(l,nextL));
                        if(r.Y+nextR.Y<.0001f) slide=MathF.Max(slide,Vector3.Distance(r,nextR));
                        gap=MathF.Min(gap,Vector3.Distance(nextL,nextR));
                    }
                    l=nextL; r=nextR;
                }
                Test(gap>.156f && slide<.002f && rig.Crouch==0,
                    $"moving stance transfer {direction} at {fps} Hz, boot gap {gap:F3}, slide {slide:F5} m");
            }
        }
    }

    private static void CharacterChecks()
    {
        MeshChecks();
        VisibilityChecks();
        StrideChecks();
        MountChecks();
        CrouchChecks();
        PanelChecks();
        DeckChecks();
        SwimChecks();
        LampChecks();
        FootstepChecks();
        static float Distance(Vec a,Vec b)=>Vector3.Distance(V(a),V(b));
        static bool Finite(Link link) =>
            FootMath.Valid(Game(link.P)) && MathF.Abs(link.Q.LengthSquared()-1)<.0002f;
        var level=new Pose(2,new Vec(43,7,-12),0,0,false);
        foreach(int fps in new[]{30,60,120})
        {
            float dt=1f/fps;
            var rig=new HumanRig(2);
            var normal=new HumanRig(2);
            var remote=new RigContact(new Vec(43.15f,8.338f,-11.56f),Turn(-10,-9,2));
            var frame=new Link(V(remote.World),remote.Rotation);
            bool finite=true, buttons=true, stable=true;
            float maxReach=0,minimum=.8f;
            for(int i=0;i<fps*2;i++)
            {
                float u=(float)i/fps;
                var a=Game(frame.Point(u<1?-.015f:.015f,.016f,i%3==1?-.017f:-.021f));
                var b=Game(frame.Point(.016f,.004f,i%4==2?.018f:.022f));
                rig.SetEquipment(1,remote,a,b);
                rig.Walk(level,dt);
                normal.Walk(level,dt);
                foreach(var part in rig.Joints) finite &= Finite(part);
                buttons &= Distance(a,rig.RightThumbPad.World)<.0002f &&
                    Distance(b,rig.RightIndexPad.World)<.0002f;
                stable &= Distance(normal.Hand,rig.Hand)<.0002f;
            }
            Test(finite && rig.Joints.Length==Count,$"all {Count} finite animated joints at {fps}");
            Test(buttons,$"thumb and index on moving IN, OUT and release faces at {fps}");
            Test(stable,$"presentation never changes hook reach at {fps}");
            rig.SetEquipment(0,default,default,default);
            normal.SetFooting(0,.18f,.8f);
            rig.SetFooting(0,.18f,.8f);
            var carry=level with { Carrying=true };
            var shown=new Vec(43.21f,8.333f,-11.53f);
            for(int i=0;i<fps;i++)
            {
                rig.SetCarryDisplay(shown);
                rig.Walk(carry,dt);
                normal.Walk(carry,dt);
                maxReach=MathF.Max(maxReach,Distance(rig.Hand,normal.Hand));
            }
            Test(maxReach<.0001f && Distance(rig.CarryDisplay.World,shown)<.002f,
                $"camera-corrected grip leaves the gameplay grip alone at {fps}");
            Test(MathF.Abs(rig.RightBoot.World.Y-7.18f)<.007f &&
                MathF.Abs(rig.LeftBoot.World.Y-7)<.007f,$"uneven footing at {fps}");
            var levelGrip=rig.Grip;
            var points=rig.Joints;
            var strap=points[(int)Joint.Grip];
            bool wrapped=true;
            for(int f=1;f<=4;f++)
            {
                int digit=(int)Digit(1,f);
                var palm=strap.Local(points[digit].P);
                var knuckle=strap.Local(points[digit+1].P);
                var far=strap.Local(points[digit+2].P);
                float radius=new Vector2(knuckle.X,knuckle.Y).Length();
                wrapped &= radius is >.018f and <.04f && Vector3.Distance(palm,far)>.044f &&
                    MathF.Abs(far.Z-palm.Z)<.001f;
            }
            Test(wrapped,$"all four fingers curl around the folded pull strap at {fps}");
            foreach(float pitch in new[]{-74f,68f})
            {
                rig.SetCarryDisplay(shown,pitch);
                rig.Walk(carry,dt);
                Test(Distance(levelGrip.World,rig.Hand)<.0005f &&
                    Quaternion.Dot(levelGrip.Rotation,rig.Grip.Rotation)>.9999f &&
                    Quaternion.Dot(levelGrip.Rotation,rig.CarryDisplay.Rotation)<.9f,
                    $"pitch {pitch} affects displayed hook only at {fps}");
            }
            rig.SetCarryDisplay(null);
            var oldEye=V(rig.CarryDisplay.World);
            rig.Walk(carry,dt);
            var returning=V(rig.CarryDisplay.World);
            Test(Vector3.Distance(returning,oldEye)>.0001f && Vector3.Distance(returning,V(rig.Hand))>.05f,
                $"changing to the follow camera eases the hook toward the world hand at {fps}");
            for(int i=0;i<fps/3;i++)
            {
                rig.Walk(carry,dt);
                normal.Walk(carry,dt);
            }
            Test(Distance(rig.Hand,rig.CarryDisplay.World)<.001f && Distance(rig.Hand,normal.Hand)<.001f,
                $"follow camera returns to the unmodified interaction hand at {fps}");
            rig.SetFooting(0,0,0);
            var motion=level with { SpeedMps=2.15f };
            Vector3 last=default;
            int samples=0;
            float worstSlip=0;
            for(int i=0;i<fps*3;i++)
            {
                rig.Walk(motion with { Position=new Vec(43,7,-12+2.15f*i*dt) },dt,new(0,0,1),false);
                var foot=V(rig.LeftBoot.World);
                if(i>fps && MathF.Abs(foot.Y-7)<.0002f && MathF.Abs(last.Y-7)<.0002f)
                {
                    samples++;
                    worstSlip=MathF.Max(worstSlip,Vector3.Distance(foot,last));
                }
                last=foot;
                minimum=MathF.Min(minimum,foot.Y-7);
            }
            Test(samples>fps/2 && worstSlip<.022f && minimum>-.006f,
                $"stance samples {samples} planted at {fps}, max drift {worstSlip:0.000} m");
            rig.Sit(new SeatPose(T1,0,new Vec(1,2,3),new Vec(12,120,8)),dt);
            Test(rig.Pelvis.World==new Vec(1,2,3) && !rig.Carrying &&
                Distance(rig.RightWrist.World,rig.LeftWrist.World)>.30f,$"wheel contacts at {fps}");
        }
    }
}
