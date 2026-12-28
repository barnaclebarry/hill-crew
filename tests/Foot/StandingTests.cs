using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    // The pocket and its flap are the rigid thigh panels in BootsAndGloves.
    // Project the two-weight leather into each panel's enclosing box. Checking
    // wrist centres alone misses the thumb disappearing into a pocket.
    private static bool OutsidePockets(HumanRig rig,Pattern gloves)
    {
        var pose=rig.Joints;
        for(int side=-1;side<=1;side+=2)
        {
            int leg=(int)Side(side,Joint.ThighL,Joint.ThighR);
            Link thigh=pose[leg];
            Link pocket=new(thigh.Point(new Vector3(.185f*side,.714f,0)-Bind[leg]),thigh.Q*Turn(-3,side*90,2));
            Link flap=new(thigh.Point(new Vector3(.196f*side,.755f,0)-Bind[leg]),thigh.Q*Turn(0,side*90,-2));
            foreach(var v in gloves.Data)
            {
                if(v.P.X*side<0) continue;
                int a=(int)v.W.A,b=(int)v.W.B;
                var p=Vector3.Lerp(pose[a].Point(v.P-Bind[a]),pose[b].Point(v.P-Bind[b]),v.W.Blend);
                bool Inside(Link panel,float x,float y,float z)
                {
                    var q=Vector3.Abs(panel.Local(p))*2;
                    return q.X<x && q.Y<y && q.Z<z;
                }
                if(Inside(pocket,.137f,.141f,.032f) || Inside(flap,.142f,.041f,.021f)) return false;
            }
        }
        return true;
    }

    private static void StandingTests()
    {
        var gloves=new TrailMesh(new HumanRig(1).Jacket).Skins[(int)Garment.Gloves];
        foreach(int fps in new[]{30,60,120})
        {
            var rig=new HumanRig(1);
            var equipped=new HumanRig(1);
            var still=new Pose(1,default,0,0,false);
            float dt=1f/fps;
            // A fully raised controller retains the pre-device use point.
            // Idling must present the very same contact on the actual glove.
            equipped.SetEquipment(1,new(new(.15f,1.34f,.44f),Quaternion.Identity),
                new(.16f,1.35f,.42f),new(.17f,1.34f,.46f));
            rig.Walk(still,dt);
            equipped.Walk(still,dt);
            var l=rig.LeftBoot;
            var r=rig.RightBoot;
            bool planted=true,contact=true,right=false,left=false,relaxed=true,clear=true;
            for(int i=0;i<14*fps;i++)
            {
                var last=rig.Pelvis.World;
                rig.Walk(still,dt);
                equipped.Walk(still,dt);
                planted &= rig.LeftBoot==l && rig.RightBoot==r && Near(rig.Pelvis.World.Y,.925f);
                contact &= rig.Hand==rig.CarryDisplay.World &&
                    Vector3.Distance(V(rig.Hand),V(equipped.Hand))<.0001f;
                var hip=rig.Pelvis.World.X;
                var shoulders=rig.Joints[(int)Joint.ShoulderR].P-rig.Joints[(int)Joint.ShoulderL].P;
                // Weight shifts inside the support polygon. The shoulders
                // counter-rotate and settle over each leg without a snap.
                right |= hip>.02f && shoulders.Y<0 && shoulders.Z>.02f;
                left |= hip<-.02f && shoulders.Y>0 && shoulders.Z<-.02f;
                planted &= hip>l.World.X && hip<r.World.X && MathF.Abs(hip-last.X)<.14f*dt;
                if(fps==60 && i%15==0) clear &= OutsidePockets(rig,gloves);
                if(i<fps) continue;
                for(int side=-1;side<=1;side+=2)
                {
                    var a=rig.Joints[(int)Side(side,Joint.ShoulderL,Joint.ShoulderR)].P;
                    var b=rig.Joints[(int)Side(side,Joint.ElbowL,Joint.ElbowR)].P;
                    var c=rig.Joints[(int)Side(side,Joint.WristL,Joint.WristR)].P;
                    relaxed &= Near(Vector3.Distance(a,b),.302f) && Near(Vector3.Distance(b,c),.288f) &&
                        Vector3.Dot(Vector3.Normalize(b-a),Vector3.Normalize(c-b))<MathF.Cos(20*Rad);
                }
            }
            Test(left && right && planted,$"balanced idle over both planted boots at {fps} Hz");
            Test(relaxed && clear,$"soft elbows and glove clearance at {fps} Hz");
            Test(contact,$"unchanged use point through both weight transfers at {fps} Hz");

            // A supported rider must have the original centred mass even
            // when getting onto a truck directly from an asymmetric pose.
            var support=new RideContact(T1,default,new(0,1,0));
            rig.SetDeck(support,new(0,1,0),default);
            equipped.SetEquipment(0,default,default,default);
            equipped.SetDeck(support,new(0,1,0),default);
            rig.Walk(still with {Support=support},dt);
            equipped.Walk(still with {Support=support},dt);
            Test(rig.OnDeck && rig.Pelvis.World.X==0 && rig.TryMassCenter(out var loaded,out _) &&
                equipped.TryMassCenter(out var expected,out _) && loaded==expected,"centred on the moving deck");
        }
    }
}
