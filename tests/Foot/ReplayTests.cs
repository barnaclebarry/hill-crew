using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace UnityEngine
{
    // Null uses the synthetic frame clock unless a test explicitly supplies a scaled delta.
    public static class Time
    {
        public static object deltaTime;
    }
}

namespace HillCrew.Foot.Tests
{
    public static partial class Program
    {
        private static void AnimationTests()
        {
            var forward=new HumanRig(1);
            var reverse=new HumanRig(1);
            var strafe=new HumanRig(1);
            var pose=new Pose(1,default,0,5.4f,false);
            static Piece[] Soles(HumanRig rig) => rig.Pieces.ToArray().Where(p=>p.Rgb==0x282523).ToArray();
            float nearest=2, widest=0, stride=0;
            int flight=0;
            for (int frame=0;frame<90;frame++)
            {
                forward.Walk(pose,1f/60,new Vec(0,0,1),false);
                reverse.Walk(pose,1f/60,new Vec(0,0,-1),false);
                strafe.Walk(pose,1f/60,new Vec(1,0,0),false);
                var a=Soles(forward);
                var b=Soles(reverse);
                var c=Soles(strafe);
                stride=MathF.Max(stride,MathF.Abs(a[0].Center.Z-a[1].Center.Z));
                float separation=c[1].Center.X-c[0].Center.X;
                nearest=MathF.Min(nearest,separation);
                widest=MathF.Max(widest,separation);
                Test(Near(a[0].Center.Z-a[1].Center.Z,b[1].Center.Z-b[0].Center.Z) &&
                    Near(a[0].Center.Y,b[0].Center.Y),"reverse strides in body space");
                float low=c.Min(p=>p.Center.Y-p.Size.Y/2);
                if (!Near(low,0)) flight++;
                Test(Near(c[0].Center.Z,c[1].Center.Z) && low>=-.0001f && low<.19f,
                    "level sidestep with ground clearance");
            }
            Test(flight is >=34 and <=66,"bounded side sprint flight and return to stance");
            Test(stride>.52f && nearest>.15f && widest>.44f,"extended sprint and side stance without crossing");
            forward.Walk(pose with { Carrying=true },.1f,default,true);
            var glove=forward.Pieces[^1].Center;
            Test(forward.Airborne && Soles(forward).All(p=>p.Center.Y>.10f) &&
                forward.Hand==new Vec(glove.X,glove.Y,glove.Z),"tucked knees and held hook at the airborne glove");
            forward.Sit(new SeatPose(T1,1,default,default),.02f);
            Test(!forward.Airborne && !forward.Carrying && forward.Seated,"seat clears flight animation");
        }

        // Synthetic 10 Hz transport. The network owns packet order. Keep its
        // latest-value semantics and hold the last measured pose between packets.
        private static void ReplayTests()
        {
            foreach (int fps in new[]{30,60,120})
            foreach (int delayMs in new[]{0,90,240})
            foreach (bool carrying in new[]{false,true})
            {
                var scene=new Scene();
                var motor=new FootMotor();
                var bus=new Bus();
                using var viewer=new WalkerModule(scene);
                viewer.Bind(bus);
                motor.Start(1,default,0);
                bus.Emit(new CrewState(1,Mode.Walking,T1,T1,-1,default));
                if (carrying)
                    bus.Emit(new Decision(new Request(1,1,1,new Intent(ActionKind.TakeHook,T1)),true,""));
                var queue=new Queue<(int due,Pose pose)>();
                float highest=0;
                bool seenAir=false, matching=true;
                HumanRig rig=null;
                int sent=0;
                for (int frame=0;frame<=fps*2;frame++)
                {
                    int now=(int)Math.Round(frame*1000d/fps);
                    var axes=new WalkAxes(0,now<1100 ? -1 : 0,0,true,now>=300);
                    var pose=motor.Step(1f/fps,axes,carrying,scene,null,0);
                    if (frame%(fps/10)==0 && now is not (500 or 800 or 900))
                    {
                        // Alternate delays by 35 ms and lose one and two consecutive updates.
                        queue.Enqueue((now+delayMs+35*(sent++%2),pose));
                    }
                    while (queue.TryPeek(out var next) && next.due<=now)
                        bus.Emit(new RemotePose(queue.Dequeue().pose with { Carrying=!carrying }));
                    bus.Tick((int)(now-bus.Current.NowMs));
                    if (!viewer.TryGetHuman(1,out rig)) throw new Exception("peer vanished during delayed playback");
                    seenAir |= rig.Airborne;
                    highest=MathF.Max(highest,rig.Pieces[0].Center.Y-.925f);
                    var glove=rig.Pieces[^1].Center;
                    matching &= rig.Carrying==carrying && bus.Last<Hand>().World==new Vec(glove.X,glove.Y,glove.Z);
                }
                var root=rig.Pieces[0];
                string test=$"{fps} Hz +{delayMs} ms carry={carrying}";
                Test(seenAir && highest is >.64f and <.89f && !rig.Airborne,$"remote launch/landing {test}");
                Test(matching && !scene.Active && Near(root.Center.Z,motor.Pose.Position.Z) &&
                    Near(root.Center.Y,.925f),$"remote feet, ordered carry and hand agreement {test}");
            }
        }
    }
}
