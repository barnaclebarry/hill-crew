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
        var dyes=new WeatherDyes(prototype);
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
            var part=(Garment)Array.IndexOf(prototype.Skins,section);
            for(int i=0;i<section.Faces.Count;i+=3)
            {
                var a=section.Data[section.Faces[i]];
                var b=section.Data[section.Faces[i+1]];
                var c=section.Data[section.Faces[i+2]];
                surface &= a.Dye==b.Dye && a.Dye==c.Dye &&
                    dyes.Tile(part,a)==dyes.Tile(part,b) && dyes.Tile(part,a)==dyes.Tile(part,c) &&
                    Vector3.Cross(b.P-a.P,c.P-a.P).LengthSquared()>1e-20f;
            }
            Test(surface,"triangles have area and remain within one surface and dye tile");
            Test(section.Data.All(v=>
            {
                var uv=dyes.Uv(part,v);
                int x=(int)(uv.X*16), y=(int)(uv.Y*16);
                return x is >=0 and <16 && y is >=0 and <16 && y/2*8+x/2==dyes.Tile(part,v) &&
                    dyes.Color(dyes.Tile(part,v),(x&1)+2*(y&1),palette[0],default)==palette[v.Dye];
            }),"clean garment retains each original swatch and a stable texel");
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

    private static void DyeChecks()
    {
        using var view=new UnityHumanView();
        var actor=new HumanRig(16);
        var pattern=new WeatherDyes(new TrailMesh(actor.Jacket));
        actor.Walk(new Pose(16,default,0,0,false),.02f);
        view.Draw(actor);
        var root=Object3D.All.Single(o=>!o.Dead && o.Name=="HillCrew.Human.16");
        var parts=root.transform.Children.SelectMany(t=>t.Components.OfType<SkinRenderer>()).ToList();
        var atlas=parts[0].sharedMaterial.mainTexture;
        var clean=(UnityEngine.Color[,])atlas.Palette.Clone();
        Test(!atlas.Released && pattern.Count<=64,"one writable 16x16 palette per character");
        var dirt=new AreaWear(253,32,0,83);
        var snow=new AreaWear(0,0,230,16);
        var sand=new AreaWear(0,221,0,22);
        foreach(var next in new[]{new Wear(dirt,default,default,default),new Wear(default,sand,default,default),
            new Wear(default,default,snow,default),new Wear(default,default,default,dirt),default})
        {
            actor.Coating=next;
            view.Draw(actor);
            view.SetEyeView(actor.Player,true);
            view.Draw(actor);
            bool right=true;
            int changed=0;
            for(int tile=0;tile<pattern.Count;tile++)
            for(int corner=0;corner<4;corner++)
            {
                int x=tile%8*2+(corner&1), y=tile/8*2+(corner/2);
                var delta=atlas.Palette[x,y]!=clean[x,y];
                if(delta) changed++;
                right &= delta==(pattern.Layer(tile,next)!=default);
            }
            Test(right && (next==default?changed==0:changed>0) &&
                parts.All(p=>ReferenceEquals(atlas,p.sharedMaterial.mainTexture)),
                "only the selected region changes, eyes stay clear and washing can recover the exact clean palette");
        }

        // Both isolated passenger rigs must show the actor's accepted
        // coating, including when they were created after the stain.
        var gloves=new Wear(default,dirt,snow,default);
        actor.Coating=gloves;
        view.Draw(actor);
        foreach(bool right in new[]{false,true})
        {
            using var sleeve=new UnityHumanView.LampSleeve(actor.Jacket,right);
            var name=right?"HillCrew.PassengerBrake":"HillCrew.PassengerLamp";
            sleeve.Draw(actor,new Link(Vector3.Zero,Quaternion.Identity),gloves);
            var arm=Object3D.All.Single(o=>!o.Dead && o.Name==name);
            var panel=arm.transform.Children.SelectMany(t=>t.Components.OfType<SkinRenderer>()).First().sharedMaterial.mainTexture;
            Test(panel.Palette.Cast<UnityEngine.Color>().SequenceEqual(atlas.Palette.Cast<UnityEngine.Color>()),
                "passenger arm matches the outside coat and glove");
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

    private static void MassChecks()
    {
        var rig=new HumanRig(1);
        Test(!rig.TryMassCenter(out _,out _),"no mass before first pose");
        Test(BodyMass.Nodes.Length==15 && BodyMass.Nodes.Distinct().Count()==15 &&
            BodyMass.Kilograms.All(k=>k>0) && Near(BodyMass.Kilograms.Sum(),80),
            "one shared 80 kg model for support and release");
        var support=new RideContact(T1,default,new(0,1,0));
        float previous=0;
        foreach(float x in new[]{-1f,1f})
        {
            var rider=new HumanRig(1);
            var grip=new GripContact(T1,GripPart.RoofRack,default,new(x,0,0));
            var feet=new Vec(321+x*1.35f,22,546);
            rider.SetGrip(grip,feet with {X=321+x,Y=23.77f},new(x,0,0),default);
            rider.Walk(new Pose(1,feet,-90*x,0,false){Grip=grip,Hanging=true},.02f,default,true);
            bool ready=rider.TryMassCenter(out var c,out var kg);
            var first=Vector3.Zero;
            for(int i=0;i<BodyMass.Nodes.Length;i++)
                first+=(rider.Joints[(int)BodyMass.Nodes[i]].P-V(c))*BodyMass.Kilograms[i];
            Test(ready && Near(kg,80) && first.Length()<.005f && (c.X-321)*x>1,
                $"body centre balances all joint moments, residual {first.Length():F4} kg m");
            if(x>0) Test(Near(c.X-321,previous),"outboard moment mirrors across the vehicle");
            previous=321-c.X;
        }
        rig.SetDeck(support,new(0,1,0),default);
        rig.Walk(new Pose(1,default,180,0,false){BedSeated=true,Crouched=true,Support=support},.02f);
        Test(rig.TryMassCenter(out var seated,out _) && seated.Y is >.15f and <.55f,
            "bed rider carries weight below the upright hips");
        rig.Sit(new(T1,1,default,default),.02f);
        Test(!rig.TryMassCenter(out _,out var hidden) && hidden==0,"no extra cabin load");
    }

    private static void HoldChecks()
    {
        RoofEdgeChecks();
        BankedEdgeChecks();
        var hold=new GripContact(T1,GripPart.RoofRack,new(0,1.86f,.26f),new(0,0,-1));
        var pose=new Pose(1,default,0,0,false){Grip=hold,Hanging=true};
        var marker=new Vec(0,1.77f,.34f);
        var rig=new HumanRig(1);
        rig.SetGrip(hold,marker,new(0,0,-1),default);
        rig.Walk(pose,1/60f,default,true);
        float miss=Vector3.Distance((V(rig.LeftPalm.World)+V(rig.RightPalm.World))*.5f,V(marker));
        Test(miss<.001f,$"late observer sees both palms on moving rail, error {miss:F3}");
        rig.Walk(pose,1/60f,default,true);
        Test(rig.GripWeight==0,"one verified rail sample cannot carry over to a missing truck");
        foreach(var part in new[]{GripPart.Door,GripPart.Bumper,GripPart.Ladder,GripPart.RollBar,GripPart.RoofRack})
        {
            bool valid=true;
            float error=0;
            foreach(bool crouch in new[]{false,true})
            foreach(float height in crouch?new[]{.46f,.83f,1.2f}:new[]{.84f,1.3f,1.61f})
            foreach(float reach in new[]{.26f,.45f,.64f})
            foreach(float yaw in new[]{-37f,0,37f})
            {
                var test=new HumanRig(1);
                var point=new Vec(reach*MathF.Sin(yaw*Rad),height,reach*MathF.Cos(yaw*Rad));
                var slot=hold with {Part=part};
                test.SetGrip(slot,point,new(0,0,-1),default);
                test.Walk(pose with { Grip=slot,Hanging=false,Crouched=crouch },1/60f);
                foreach(int s in new[]{-1,1})
                {
                    var palm=s<0?test.LeftPalm:test.RightPalm;
                    float span=part==GripPart.Door?.07f:.17f;
                    error=MathF.Max(error,Vector3.Distance(V(point)+new Vector3(s*span,0,0),V(palm.World)));
                    var shoulder=test.Joints[(int)Side(s,Joint.ShoulderL,Joint.ShoulderR)];
                    var elbow=test.Joints[(int)Side(s,Joint.ElbowL,Joint.ElbowR)];
                    var wrist=test.Joints[(int)Side(s,Joint.WristL,Joint.WristR)];
                    valid &= Near(Vector3.Distance(shoulder.P,elbow.P),.302f) &&
                        Near(Vector3.Distance(elbow.P,wrist.P),.288f);
                }
            }
            Test(valid && error<.001f,$"{part} upright and crouched palms reach the rail without stretch, miss {error:F5}");
        }
        foreach(int fps in new[]{30,60,120})
        {
            var owner=new HumanRig(1);
            var peer=new HumanRig(1);
            float dt=1f/fps,worst=0;
            bool correct=true;
            owner.Walk(pose with {Grip=default,Hanging=false},dt);
            for(int i=0;i<fps*2;i++)
            {
                float t=i*dt,yaw=t*47;
                var q=Turn(yaw:yaw);
                var point=new Vector3(MathF.Min(6*t,7),1.77f,3+t);
                var normal=Vector3.Transform(-Vector3.UnitZ,q);
                var feet=point+normal*.34f-Vector3.UnitY*1.77f;
                var moving=pose with {Position=Game(feet),Yaw=yaw};
                foreach(var p in new[]{owner,peer})
                {
                    p.SetGrip(hold,Game(point),Game(normal),new(t<1.16f?6:0,0,1));
                    p.SetLamp(new(0,0,1),1,0,p==owner,2,0);
                    p.Walk(moving,dt,default,true);
                    if(t<.2f) continue;
                    var palms=(V(p.LeftPalm.World)+V(p.RightPalm.World))*.5f;
                    worst=MathF.Max(worst,Vector3.Distance(point,palms));
                    correct &= p.Hanging && !p.Seated && p.LampDock==1 &&
                        p.LeftBoot.World.Y>feet.Y+.1f && p.RightBoot.World.Y>feet.Y+.1f;
                }
            }
            Test(correct && worst<.001f,$"two moving observers, brake and turn {fps}Hz rail miss {worst:F5}");
            float last=owner.GripWeight;
            for(int i=0;i<fps/4;i++)
            {
                owner.Walk(new Pose(1,new(7,-i*dt,5),94,0,false),dt,default,true);
                correct &= owner.GripWeight<=last;
                last=owner.GripWeight;
            }
            Test(correct && !owner.Hanging && last==0,"animated release frees the hands and boots at "+fps);
        }
        rig.SetGrip(hold,marker,new(0,0,-1),default);
        rig.Walk(pose with {Grip=hold with {Truck=T2}},1/60f,default,true);
        Test(rig.GripWeight==0,"grip belongs to one exact truck");
        rig.SetGrip(hold,marker,new(float.NaN,0,0),default);
        rig.Walk(pose,1/60f,default,true);
        Test(rig.GripWeight==0,"invalid rail normal cannot create a dangling pose");
    }

    // The signed left-side survey found a 1.968 m bare edge, with the
    // truck banked ~10 degrees. Model a solid top 27 mm above each grip
    // center. A passing rail test alone permits fists inside that solid.
    private static void RoofEdgeChecks()
    {
        var mesh=new TrailMesh(new HumanRig(1).Jacket);
        var edge=new GripContact(T1,GripPart.RoofEdge,new(-.78f,1.88f,-1.41f),new(-1,0,0));
        var pose=new Pose(1,default,0,0,false){Grip=edge,Hanging=true};
        var point=new Vector3(0,1.77f,.34f);
        const float climb=1.968f-1.77f;
        foreach(int rate in new[]{30,60,120})
        foreach(float tilt in new[]{-10f,0f,10f})
        {
            float dt=1f/rate;
            var panel=new Link(point,Turn(tilt));
            var outward=Game(Vector3.Transform(-Vector3.UnitZ,panel.Q));
            var actor=new HumanRig(1);
            actor.Walk(new Pose(1,new(0,-climb,0),0,0,false),dt);
            float worst=0,minFloor=1,minEye=1;
            for(int i=0;i<=rate/4;i++)
            {
                actor.SetGrip(edge,Game(point),outward,default);
                actor.Walk(pose,dt,default,true);
                if (i==(int)MathF.Ceiling(.08f*rate)-1)
                    Test(Vector3.Distance(V(actor.LeftPalm.World),point-.17f*Vector3.UnitX)<.001f &&
                        Vector3.Distance(V(actor.RightPalm.World),point+.17f*Vector3.UnitX)<.001f,
                        $"remote hands catch by 80 ms without a pre-grip packet at {rate} Hz");
                foreach(var v in mesh.Skins[(int)Garment.Gloves].Data)
                {
                    Vector3 LinkAt(Joint j)=>actor.Joints[(int)j].Point(v.P-Bind[(int)j]);
                    var p=Vector3.Lerp(LinkAt(v.W.A),LinkAt(v.W.B),v.W.Blend);
                    var q=panel.Local(p);
                    // Validate the upper 12 cm of solid rim. Extending an
                    // outward-banked face down to boot height would slice
                    // through the standing capsule and preclude any offer.
                    worst=MathF.Max(worst,MathF.Min(q.Z,MathF.Min(.027f-q.Y,.093f+q.Y)));
                    minEye=MathF.Min(minEye,Vector3.Distance(p,new(0,1.55f,0)));
                }
            }
            foreach(var boot in new[]{actor.LeftBoot,actor.RightBoot})
            {
                var p=V(boot.World);
                minFloor=MathF.Min(minFloor,p.Y+climb-MathF.Abs(p.Z)*MathF.Tan(11*Rad));
            }
            Test(actor.Hanging && actor.GripWeight==1 && minFloor>climb && minEye>.10f,
                $"raised soles and clear lens at {rate}Hz, {tilt} degrees");
            // Allow soft glove compression up to half a 12 mm pad.
            Test(worst<.006f,$"outer leather over solid rim {rate}Hz {tilt} degrees: {worst*1000:F1} mm");
            foreach(int side in new[]{-1,1})
            {
                var hand=V((side<0?actor.LeftPalm:actor.RightPalm).World);
                bool wrapped=Vector3.Distance(hand,point+Vector3.UnitX*(side*.17f))<.001f;
                for(int finger=0;finger<5;finger++)
                {
                    var joint=actor.Joints[(int)Digit(side,finger)+2];
                    var end=panel.Local(joint.Point(0,-Lengths(finger).Z,0));
                    wrapped &= finger==0 ? end.Z<0 : end.Y is >.027f and <.045f && end.Z>.025f;
                }
                Test(wrapped,$"thumb outside, four pads above cap, planted palm {rate}Hz {tilt} degrees");
            }
            for(int i=1;i<=rate/4;i++)
                actor.Walk(new Pose(1,new(0,-MathF.Min(climb,4.905f*i*i*dt*dt),0),0,0,false),dt,default,true);
            Test(!actor.Hanging && actor.GripWeight==0,"both hands uncurl on release");
        }
    }

    // Test the render envelope independently of the motor. In play the
    // capsule still has to clear the whole path before we see any grip.
    private static void BankedEdgeChecks()
    {
        var mesh=new TrailMesh(new HumanRig(1).Jacket);
        var edge=new GripContact(T1,GripPart.RoofEdge,new(-.78f,1.88f,-1.41f),new(-1,0,0));
        foreach(float bank in new[]{.176f,.226f,.25f,.30f})
        foreach(float stand in bank>.29f ? new[]{.74f} :
            bank>.24f ? new[]{.69f,.70f,.71f,.72f,.73f,.74f} :
            bank>.2f ? new[]{.61f,.62f,.63f,.64f,.65f,.66f,.67f,.68f} :
            new[]{.34f,.40f,.46f,.51f,.58f,.61f})
        foreach(int hz in new[]{30,60,120})
        {
            float t=Math.Clamp((stand-.40f)/.21f,0,1);
            float height=1.77f-.06f*t*t*(3-2*t)-.55f*MathF.Max(0,stand-.68f), dt=1f/hz;
            var local=new HumanRig(1);
            var peer=new HumanRig(2);
            var pair=new[]{local,peer};
            var free=new Pose(1,default,0,0,false);
            local.Walk(free,dt);
            peer.Walk(free,dt);
            var target=new Vector3(0,height,stand);
            local.ReachForEdge(new(edge,Game(target),new(0,bank,-MathF.Sqrt(1-bank*bank)),default),.92f);
            local.Walk(free,dt,default,true);
            Test(!local.Hanging && local.GripWeight==0 && V(local.RightPalm.World).Z<stand-.01f,
                "preparation cannot latch to the rim");
            bool bake=stand>=.58f && (hz==60 || bank>.2f && stand==.61f || bank>.29f);
            float miss=0,closest=1,clearance=1,leather=0;
            bool lengths=true,framed=true,wrapped=true,feetFree=true;
            for(int i=0;i<hz*2;i++)
            {
                float age=dt*i, yaw=MathF.Max(0,age-.25f)*32;
                // Start at one of the surveyed tilts. Then swing,
                // accelerate and brake with both hands still carrying load.
                float tilt=age<.25f ? bank : bank*MathF.Cos((age-.25f)*5);
                var basePose=new Link(new Vector3(age*2,0,age),Turn(yaw:yaw));
                var panel=new Link(basePose.Point(target),Turn(MathF.Asin(tilt)/Rad,yaw));
                var normal=Game(Vector3.Transform(-Vector3.UnitZ,panel.Q));
                var speed=Game(Vector3.Transform(new Vector3(4*MathF.Sin(5*age),0,5*MathF.Sin(3*age)),basePose.Q));
                var eye=new Link(basePose.Point(0,1.55f,0),Turn(-MathF.Atan2(height-1.55f,stand)/Rad,yaw));
                foreach(var rig in pair)
                {
                    rig.SetGrip(edge,Game(panel.P),normal,speed);
                    rig.Walk(new Pose(rig.Player,Game(basePose.P),yaw,0,false){Grip=edge,Hanging=true},dt,default,true);
                    if(rig==peer && (i+1)*dt<.08f) continue;
                    for(int s=-1;s<=1;s+=2)
                    {
                        var palm=V((s<0?rig.LeftPalm:rig.RightPalm).World);
                        var wrist=rig.Joints[(int)Side(s,Joint.WristL,Joint.WristR)].P;
                        var elbow=rig.Joints[(int)Side(s,Joint.ElbowL,Joint.ElbowR)].P;
                        var shoulder=rig.Joints[(int)Side(s,Joint.ShoulderL,Joint.ShoulderR)].P;
                        lengths &= Near(Vector3.Distance(shoulder,elbow),.302f) && Near(Vector3.Distance(elbow,wrist),.288f);
                        miss=MathF.Max(miss,Vector3.Distance(palm,panel.Point(s*.17f,0,0)));
                        if(rig.GripWeight>.999f)
                        {
                            var sole=basePose.Local(V((s<0 ? rig.LeftBoot : rig.RightBoot).World));
                            feetFree &= sole.Y is >=.10f and <=.35f && -sole.Z is >=.10f and <=.48f;
                            for(int finger=0;finger<5;finger++)
                            {
                                var joint=rig.Joints[(int)Digit(s,finger)+2];
                                var end=panel.Local(joint.Point(0,-Lengths(finger).Z,0));
                                wrapped &= finger==0 ? end.Z<0 : end.Y is >.027f and <.045f && end.Z>.025f;
                            }
                        }
                        var seen=eye.Local(palm);
                        framed &= seen.Z>.1f && MathF.Abs(seen.X)<seen.Z*.67f && MathF.Abs(seen.Y)<seen.Z*.67f;
                    }
                    // Use the actual skinned clothing, including the raised
                    // backs of the collar and the knees during the tuck.
                    if(!bake || i*dt>.22f && i%(hz/5)!=0) continue;
                    if(bank>.2f) foreach(var v in mesh.Skins[(int)Garment.Gloves].Data)
                    {
                        Vector3 At(Joint j)=>rig.Joints[(int)j].Point(v.P-Bind[(int)j]);
                        var q=panel.Local(Vector3.Lerp(At(v.W.A),At(v.W.B),v.W.Blend));
                        leather=MathF.Max(leather,MathF.Min(q.Z,MathF.Min(.027f-q.Y,.093f+q.Y)));
                    }
                    foreach(var v in mesh.Skins[(int)Garment.Body].Data)
                    {
                        Vector3 At(Joint j)=>rig.Joints[(int)j].Point(v.P-Bind[(int)j]);
                        var w=Vector3.Lerp(At(v.W.A),At(v.W.B),v.W.Blend);
                        closest=MathF.Min(closest,Vector3.Distance(eye.P,w));
                        clearance=MathF.Min(clearance,-panel.Local(w).Z);
                    }
                }
            }
            Test(lengths && framed && miss<.001f,$"wide rim {stand} m at {hz} Hz, miss {miss*1000:F2} mm");
            Test(wrapped && feetFree,$"fingers {wrapped} and raised soles {feetFree} at {stand} m / {hz} Hz");
            if(bake)
                Test(closest is >.075f and <1 && clearance is >0 and <1 && leather<.006f,
                    $"lens {closest*1000:F1} mm, wall {clearance*1000:F1} mm, glove {leather*1000:F1} mm");
            for(int i=0;i<hz/4;i++) local.Walk(free,dt,default,true);
            Test(!local.Hanging && local.GripWeight==0,"wide edge releases to the free pose");
        }
    }

    private static void BedChecks()
    {
        var rider=new HumanRig(4);
        var patch=new RideContact(T1,new(0,1,-1),new(0,1,0));
        var settled=new Pose(4,default,180,0,false){Support=patch,Crouched=true,BedSeated=true};
        rider.SetDeck(patch,new(0,1,0),default);
        rider.Walk(settled,1/60f);
        Test(!rider.Seated && rider.Crouched && rider.Pelvis.World.Y is >.10f and <.14f &&
            rider.LeftBoot.World.Z is >-.69f and <-.55f && rider.RightBoot.World.Z is >-.69f and <-.55f,
            $"bed rider sits on measured floor, hip {rider.Pelvis.World.Y:F3}, boots {rider.LeftBoot.World.Z:F3}");
        Test(Near(rider.BedWeight,1) && MathF.Abs(rider.Joints[(int)Joint.EyeL].P.Y-.77f)<.02f,
            "late observer joins with bed posture at the camera eye");
        foreach(int fps in new[]{30,60,120})
        {
            var local=new HumanRig(4);
            var peer=new HumanRig(4);
            var silent=new BootContacts();
            float dt=1f/fps,highest=0,worst=0,drift=0;
            bool poses=true;
            var ground=new StepFloor { Supported=true };
            for(int i=0;i<fps*4;i++)
            {
                float t=i*dt;
                var angles=new Vec(11*MathF.Sin(5*t),84*t,9*MathF.Sin(3*t));
                var q=Turn(angles.X,angles.Y,angles.Z);
                var normal=Game(Vector3.Transform(Vector3.UnitY,q));
                var p=new Vector3(MathF.Min(3*t,7),2,4+t*t);
                bool sit=t is >=.3f and <.53f or >=1.05f and <2.7f;
                var pose=settled with { Position=Game(p),Yaw=angles.Y+180,
                    Crouched=t is >=.3f and <3.34f,BedSeated=sit };
                local.SetDeck(patch,normal,angles);
                local.SetLamp(new(0,0,1),1,0,true,10,0);
                local.Walk(pose,dt);
                poses &= !local.Seated && !local.Airborne;
                if(t is >=1.08f and <2.65f) poses &= !silent.Sample(local,pose,dt,ground,out _);
                if(t is >=1.55f and <2.66f)
                {
                    // Camera yaw can differ between views. Only the measured
                    // rear of this generation of the truck sets the pose.
                    peer.SetDeck(patch,normal,angles);
                    peer.Walk(pose with {Yaw=97},dt);
                    poses &= local.BedWeight==1 && peer.BedWeight==1 &&
                        Vector3.Distance(V(local.Pelvis.World),V(peer.Pelvis.World))<.001f;
                    Vector3 InTruck(RigContact c) => Vector3.Transform(V(c.World)-p,Quaternion.Conjugate(q));
                    var heel=InTruck(local.LeftBoot);
                    drift=MathF.Max(drift,MathF.Max(MathF.Abs(heel.Y),MathF.Abs(heel.Z+.6f)));
                    poses &= Vector3.Distance(heel,InTruck(peer.LeftBoot))<.001f &&
                        Vector3.Distance(InTruck(local.RightBoot),InTruck(peer.RightBoot))<.001f;
                }
                if(t>3.92f) poses &= local.BedWeight==0 && !local.Crouched;
            }
            Test(poses && drift<.001f,$"bed lean, brake, lamp, foot contact and peer at {fps}Hz: {drift:F5}");
            foreach(bool reverse in new[]{false,true})
            {
                var cycle=new HumanRig(2);
                float previous=0;
                for(int i=0;i<fps*2;i++)
                {
                    float t=i*dt;
                    bool sit=t>=.3f && t<(reverse?.50f:1.1f);
                    var pose=settled with {Player=2,BedSeated=sit,Crouched=t>=.3f};
                    cycle.SetDeck(patch,new(0,1,0),default);
                    cycle.Walk(pose,dt);
                    float next=cycle.Pelvis.World.Y;
                    if(i>0) worst=MathF.Max(worst,MathF.Abs(previous-next)*fps);
                    previous=next;
                    highest=MathF.Max(highest,next);
                }
            }
            // Smoothstep peaks at 1.5 times the mean speed. Leave the
            // conservative full standing hip-to-floor travel in the bound.
            Test(worst<=highest*1.5f/.4f,$"no bed transition snap at {fps}Hz, hip change {worst:F3} m/s");
        }
        rider.Walk(settled,1/60f);
        Test(rider.BedWeight==0 && !rider.OnDeck,"a missing support cannot hold the seated posture");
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
        using(var brake=new UnityHumanView.LampSleeve(low.Jacket,true))
        {
            var hand=new HumanRig(7);
            float gap=0;
            float firstHeight=0;
            for(int age=0;age<=320;age+=10)
            {
                var lever=hand.PassengerBrake(age);
                if(age==120) firstHeight=lever.P.Y;
                if(age>=120) gap=Math.Max(gap,Vector3.Distance(lever.P,V(hand.RightPalm.World)));
            }
            Test(gap<.001f && hand.RightPalm.World.Y>firstHeight+.06f,"glove closes before pulling the handbrake, gap "+gap);
            brake.Draw(hand,poseRoot);
            var root=Object3D.All.Single(o=>!o.Dead && o.Name=="HillCrew.PassengerBrake");
            var parts=root.transform.Children.SelectMany(t=>t.Components.OfType<SkinRenderer>()).ToList();
            Test(root.active && parts.Count==2 && parts.All(s=>s.shadowCastingMode==Shadows.Off &&
                s.sharedMesh.vertices.Length>100 && s.sharedMesh.vertices.All(v=>v.x>0)),
                "handbrake uses only the right sleeve without duplicating the left glove or a shadow");
        }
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
        DyeChecks();
        VisibilityChecks();
        StrideChecks();
        MountChecks();
        CrouchChecks();
        PanelChecks();
        DeckChecks();
        MassChecks();
        HoldChecks();
        BedChecks();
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
