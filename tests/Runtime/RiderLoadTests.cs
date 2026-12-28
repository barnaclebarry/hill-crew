using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.VehicleActions;
using HillCrew.V1;
using UnityEngine;

internal static class RiderLoadTests
{
    private static readonly Truck Vehicle=new(900,3);
    private static readonly RideContact Foot=new(Vehicle,default,new Vec(0,1,0));
    private static readonly GripContact Rail=new(Vehicle,GripPart.RoofRack,new Vec(1,1,0),new Vec(1,0,0));
    private static readonly Vec Speed=new(.4f,-.1f,.8f);
    private static int count;
    private static void Check(bool ok,string message)
    {
        if (!ok) throw new Exception("Rider load: "+message);
        count++;
    }

    private sealed class Projection
    {
        public Projection CachedFusionPlayer => this;
        public Projection Object => this;
        public Projection Runner => this;
        public Projection Id => this;
        public Projection cachedRigidbody => this;
        public uint Raw=Vehicle.NetworkId;
        public bool HasStateAuthority=true,IsValid=true,IsRunning=true;
        public bool IsResimulation,isKinematic,Fail;
        public float mass=1400;
        public Vector3 position { get; set; }
        public readonly List<(Vector3 Force,Vector3 Point)> Forces=new();
        public void AddForceAtPosition(Vector3 force,Vector3 position)
        {
            Forces.Add((force,position));
            if (Fail) throw new InvalidOperationException("post-call failure");
        }
    }

    private sealed class Rig : IDisposable
    {
        internal readonly CrewBus Bus;
        internal readonly Projection Body=new();
        internal readonly List<RiderWeight> Weights=new();
        internal readonly List<RiderOff> Removed=new();
        internal readonly RiderLoadModule PhysicsStep;
        internal readonly Dictionary<int,RiderBearing> Samples=new();
        internal int Calls => Body.Forces.Count;
        internal Rig(int me)
        {
            Bus=new CrewBus(new Frame(1,me,me==1,0,.02f));
            Bus.Track(Vehicle,Body);
            PhysicsStep=new RiderLoadModule(Samples.TryGetValue);
            PhysicsStep.Bind(Bus);
            Bus.On<RiderWeight>(Weights.Add);
            Bus.On<RiderOff>(Removed.Add);
        }

        internal static Truck Home(int player) => new((uint)(100+player),1);
        internal void Enter(int player,float offset=0)
        {
            Bus.Emit(new CrewState(player,Mode.Walking,Home(player),Home(player),-1,default));
            Samples[player]=new RiderBearing(player,Vehicle,new Vec(offset,1,0),Speed,
                new Vec(offset,1.82f,0),80,0,null,new Vec(offset,1,0));
            Touch(player);
        }
        internal void Touch(int player,bool foot=true,bool grip=true)
        {
            var pose=new Pose(player,default,0,0,false)
                { Support=foot ? Foot:default, Grip=grip ? Rail:default };
            if (player==Bus.Current.Me) Bus.Emit(new LocalPose(pose));
            else Bus.Emit(new RemotePose(pose));
        }
        internal void At(int ms) => Bus.Advance(Bus.Current with { NowMs=ms });
        internal void Step(double time) => PhysicsStep.FixedLoad(time);
        public void Dispose()
        {
            PhysicsStep.Dispose();
            Bus.Dispose();
        }
    }

    internal static int Run()
    {
        count=0;
        foreach (int me in new[]{1,2})
        {
            Transfer(me);
            Release(me);
            Invalid(me);
            Declined(me);
            Balance(me);
        }
        Console.WriteLine($"PASS {count} owner-side rider load assertions");
        return count;
    }

    private static void Transfer(int me)
    {
        using var r=new Rig(me);
        r.Step(0);
        Check(r.Calls==0,"empty vehicle remains stock");
        r.Enter(1,.84f);
        r.Enter(1,.84f);
        r.Touch(1);
        r.Step(.02);
        r.Step(.02);
        r.Step(.01);
        r.Step(double.NaN);
        Check(r.Calls==1 && r.Weights.Count==1 && r.Removed.Count==0,"duplicate state and repeat steps apply once");
        Check(r.PhysicsStep.TryWeight(1,out var single) && single==r.Weights[0] &&
            r.PhysicsStep.LastStep==.02,"inspect the latest unique load by actor and fixed time");
        var first=r.Body.Forces[0];
        Check(MathF.Abs(first.Force.y+784.8f)<.001f && first.Force.x==0 && first.Force.z==0 &&
            first.Point==new Vector3(.84f,1.82f,0) && r.Body.mass==1400,"measured overturning arm at one g");
        r.Enter(2,-.72f);
        r.Step(.04);
        Check(r.Calls==3 && r.Weights[1].Player!=r.Weights[2].Player,
            "a second player contributes once in the same step");
        r.Bus.Emit(new GripReleased(1,Rail,Speed));
        r.Step(.06);
        Check(r.Calls==5 && r.Removed.Count==0,"dropping the grip leaves weight on supported feet");
        r.Bus.Emit(new SupportReleased(1,Foot,Speed,true));
        r.Bus.Emit(new SupportReleased(1,Foot,Speed,true));
        r.Step(.08);
        Check(r.Calls==6 && r.Removed.Count==1 && r.Removed[0].Velocity==Speed &&
            r.Removed[0].Player==1 && r.Weights[^1].Player==2,"only the released rider leaves");
        Check(!r.PhysicsStep.TryWeight(1,out _) && r.PhysicsStep.TryWeight(2,out _),
            "observable loads follow the current support roster");
        r.Touch(2,false,true);
        var rail=Rail.LocalPoint;
        r.Samples[2]=r.Samples[2] with { Ground=new Vec(1.50f,0,0),Contact=rail,AppliedAt=rail,
            Center=new Vec(1.375f,1,0),Existing=20 };
        r.Step(.10);
        var grip=r.Body.Forces[^1];
        Check(r.Calls==7 && r.Weights[^1].Fraction==.25f && MathF.Abs(grip.Force.y+147.15f)<.001f &&
            grip.Point==new Vector3(1,1,0),"partial reaction at the grip excludes existing gravity");
        r.Bus.Emit(new GripReleased(2,Rail,Speed));
        r.Step(.12);
        Check(r.Calls==7 && r.Removed.Count==2,"the last grip released stops gravity");
    }

    private static void Release(int me)
    {
        using var r=new Rig(me);
        int id=3-me;
        r.Enter(id);
        r.Step(1);
        var fall=new FallStart(id,7,Vehicle,FallCause.Brake,default,0,default,Speed,default);
        r.Bus.Emit(fall);
        r.Bus.Emit(fall);
        r.Touch(id);
        r.Step(2);
        Check(r.Calls==1 && r.Removed.Count==1,"fall and stale supported pose do not repeat the release");
        r.Bus.Emit(new FallRecovery(id,6,1,default,0,false));
        r.Touch(id);
        r.Step(3);
        Check(r.Calls==1,"unrelated recovery cannot restore a load");
        r.Bus.Emit(new FallRecovery(id,7,2,default,0,false));
        r.Step(4);
        Check(r.Calls==1,"recovery itself is not a new contact");
        r.Touch(id);
        r.Step(5);
        r.Bus.Emit(new MemberLeft(id,new Truck(Rig.Home(id).NetworkId,99)));
        r.At(400);
        r.Step(6);
        r.At(651);
        r.Step(7);
        Check(r.Calls==3 && r.Removed.Count==2,"keep the ordinary heartbeat and expire a missing rider");
        r.Touch(id);
        r.Step(8);
        r.Bus.Emit(new MemberLeft(id,Rig.Home(id)));
        r.Touch(id);
        r.Step(9);
        Check(r.Calls==4 && r.Removed.Count==3,"disconnect stops the rider despite an old pose");
        r.Enter(id);
        r.Step(10);
        r.Bus.Emit(new CrewState(id,Mode.Riding,Rig.Home(id),Vehicle,1,default));
        r.Touch(id);
        r.Step(11);
        Check(r.Calls==5 && r.Removed.Count==4,"a cabin seat never carries exterior weight");
        r.Enter(id);
        r.Step(12);
        r.Bus.Forget(Vehicle);
        r.Bus.Track(Vehicle with { Generation=4 },r.Body);
        r.Touch(id);
        r.Step(13);
        Check(r.Calls==6 && r.Removed.Count==5,"truck generation retired");
        r.Bus.Track(Vehicle,r.Body);
        r.Step(14);
        r.Bus.Emit(new Reset(2,"leave"));
        r.Step(15);
        Check(r.Calls==7 && r.Removed.Count==6,"reset clears all loads");
    }

    private static void Declined(int me)
    {
        using var r=new Rig(me);
        r.Enter(me);
        r.Step(1);
        r.Bus.Emit(new FallStart(me,8,Vehicle,FallCause.Rollover,default,0,default,Speed,default));
        r.Bus.Emit(new FallDeclined(me,7,default));
        r.Bus.Emit(new FallDeclined(3-me,8,default));
        r.Touch(me);
        r.Step(2);
        Check(r.Calls==1 && r.Removed.Count==1,"a stale or unrelated rejection cannot restart weight");
        r.Bus.Emit(new FallDeclined(me,8,default));
        r.Step(3);
        Check(r.Calls==1,"declining the flight is not a physical rider pose");
        r.Touch(me);
        r.Step(4);
        Check(r.Calls==2 && r.Removed.Count==1,"new supported pose enables weight after a matching decline");
    }

    private static void Invalid(int me)
    {
        using var r=new Rig(me);
        r.Enter(1);
        var body=r.Body;
        int frame=0;
        void Reject(string label)
        {
            r.Step(++frame);
            Check(r.Calls==0 && r.Weights.Count==0,label);
        }
        body.IsValid=false;
        Reject("invalid object");
        body.IsValid=true;
        body.HasStateAuthority=false;
        Reject("input owner is not the physics owner");
        body.HasStateAuthority=true;
        body.IsRunning=false;
        Reject("stopped runner");
        body.IsRunning=true;
        body.IsResimulation=true;
        Reject("resimulation would double the load");
        body.IsResimulation=false;
        body.isKinematic=true;
        Reject("kinematic copy");
        body.isKinematic=false;
        body.Raw++;
        Reject("wrong id behind key");
        body.Raw--;
        body.mass=float.NaN;
        Reject("missing physical body mass");
        body.mass=1400;
        body.position=new Vector3(100,0,0);
        Reject("detached body");
        body.position=default;
        var g=Physics.gravity;
        try
        {
            Physics.gravity=default;
            Reject("no fall-back gravity");
            Physics.gravity=new Vector3(1,-9,0);
            Reject("unknown gravity direction");
            Physics.gravity=new Vector3(0,-3.7f,0);
            var original=r.Samples[1];
            r.Samples[1]=original with {Player=2};
            Reject("wrong rider");
            r.Samples[1]=original with {Truck=new Truck(Vehicle.NetworkId,4)};
            Reject("wrong generation");
            r.Samples[1]=original;
            r.Step(++frame);
            Check(r.Calls==1 && MathF.Abs(body.Forces[0].Force.y+296)<.001f,
                "uses the observed acceleration, not a calibrated impulse");
        }
        finally { Physics.gravity=g; }
        body.HasStateAuthority=false;
        r.Step(++frame);
        Check(r.Calls==1 && r.Removed.Count==1,"owner migration removes local receipt");
        body.HasStateAuthority=true;
        body.Fail=true;
        r.Step(++frame);
        r.Step(frame);
        r.Step(++frame);
        Check(r.Calls==2 && r.Weights.Count==1,"uncertain native step does not retry from cached pose");
    }

    private static void Balance(int me)
    {
        // Compare the actual forces handed to the owner on a common bank.
        // The sign comes from the measured COM arm, never from an anti-roll assist.
        float Moment(params float[] offsets)
        {
            using var r=new Rig(me);
            const float roll=.30f;
            for (int i=0;i<offsets.Length;i++)
            {
                r.Enter(i+1);
                var arm=offsets[i]*MathF.Cos(roll)-1.82f*MathF.Sin(roll);
                var foot=offsets[i]*MathF.Cos(roll)-MathF.Sin(roll);
                r.Samples[i+1]=r.Samples[i+1] with { Center=new Vec(arm,1.82f,0),
                    Contact=new Vec(foot,1,0),AppliedAt=new Vec(foot,1,0) };
            }
            r.Step(.02);
            float torque=0;
            foreach (var force in r.Body.Forces) torque+=force.Point.x*force.Force.y;
            Check(r.Calls==offsets.Length,"one resultant per physical rider");
            return torque;
        }
        float empty=Moment(),middle=Moment(0),up=Moment(.9f),down=Moment(-.9f);
        Check(up<empty && empty==0 && empty<middle && middle<down,"uphill and downhill moments oppose");
        Check(MathF.Abs(Moment(.9f,.9f)-2*up)<.001f && MathF.Abs(Moment(-.9f,.9f)-2*middle)<.001f,
            "two riders can reinforce or balance without a stabilizer");
    }
}
