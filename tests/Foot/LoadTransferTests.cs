using System;
using HillCrew.V1;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private static void LoadTransferTests()
    {
        const float g=9.81f,kg=80;
        var point=new Vec(1,1,0);
        var rider=new RiderBearing(2,T1,point,new Vec(1,.05f,2),new Vec(1.25f,.96f,0),kg,0,null,point);
        Test(rider.Resolve(g,out var centered) && Near(centered.Newtons,784.8f) &&
            centered.Fraction==1 && centered.Center==centered.EffectivePoint && centered.Contact==point,
            "a fully supported rig transfers one weight at the weighted skeleton center");
        foreach (int side in new[]{-1,1})
        foreach (float share in new[]{.125f,.25f,.5f,.75f,1f})
        {
            var foot=new Vec(side*1.5f,0,0);
            var rail=new Vec(side,1,0);
            var mass=new Vec(side*(1.5f-.5f*share),.94f,0);
            var braced=rider with {Contact=rail,AppliedAt=rail,Ground=foot,Center=mass};
            Test(braced.Resolve(g,out var partial) && Near(partial.Newtons,g*kg*share) &&
                Near(partial.Fraction,share) && partial.EffectivePoint==rail && partial.Center==mass,
                "the grounded leg bears the remaining fraction");
            float demand=(foot.X-mass.X)*kg*g;
            float supplied=(foot.X-partial.EffectivePoint.X)*partial.Newtons;
            Test(Near(supplied,demand),"the truck and ground reactions close the moment balance on either side");
        }
        var outer=rider with { Ground=new Vec(1.5f,0,0),Center=new Vec(1.60f,1,0) };
        Test(!outer.Resolve(g,out _),"a lean away from the rail cannot lift the truck");
        Test((outer with {Center=new Vec(.93f,1,0)}).Resolve(g,out var clamped) && clamped.Fraction==1,
            "a lean beyond the rail cannot multiply weight");
        Test((rider with {Existing=20}).Resolve(g,out var residual) && Near(residual.Newtons,60*g),
            "existing dynamic mass is accounted once");
        foreach (var invalid in new[]{rider with {Existing=80},rider with {Existing=-2},rider with {Kilograms=0},
            rider with {Kilograms=float.NaN},rider with {Ground=point},rider with {Truck=default},
            rider with {Contact=new Vec(4,0,0)},rider with {Center=new Vec(float.NaN,0,0)},
            rider with {Velocity=new Vec(150,0,0)},rider with {AppliedAt=new Vec(0,1,8)}})
            Test(!invalid.Resolve(g,out _),"reject duplicate mass and impossible rider observations");
        foreach (float gravity in new[]{0,-1,float.PositiveInfinity,float.NaN})
            Test(!rider.Resolve(gravity,out _),"no inferred gravity");
        foreach (int me in new[]{1,2})
        {
            ContactProbes(me);
            PeerWeight(me);
        }
    }

    private static void ContactProbes(int me)
    {
        var bus=new Bus();
        var deck=new GripDeck { Road=0,Present=false };
        using var walker=StartGrip(deck,bus,me);
        Test(!walker.TryRiderContact(me,out _,out _,out _,out _),"the prompt alone contributes no contact");
        bus.Emit(new GripHold(true));
        bus.Tick();
        Test(walker.TryRiderContact(me,out var key,out var world,out _,out var normal) &&
            key==T1 && world==deck.Sample.World && normal==deck.Sample.Normal,"a grounded brace uses the actual grip");
        Test(walker.Bearing(me,out var brace) && brace.Ground is Vec plant && Near(plant.Y,0) &&
            brace.AppliedAt==world,"a ground brace samples planted boots and panel independently");
        deck.Road=-1;
        Test(!walker.Bearing(me,out _),"a vanished floor is not a planted foot");
        deck.Road=0;
        deck.Present=true;
        deck.Velocity=new Vec(.50f,0,0);
        bus.Tick();
        Test(walker.TryRiderContact(me,out key,out world,out var speed,out normal) &&
            key==T1 && world==deck.Origin && speed==deck.Velocity && normal.Y==1,
            "a deck with a handhold uses one motion point at the supporting foot");
        Test(walker.Bearing(me,out var carried) && carried.Ground==null && carried.Resolve(9.81f,out var w) &&
            w.Fraction==1 && Near(w.Newtons,784.8f),"two feet and a grip use one actual skeleton");
        deck.Origin=new Vec(.03f,0,0);
        walker.FixedSupport();
        Test(walker.Bearing(me,out var next) && Near(next.Center.X,carried.Center.X+.03f) &&
            next.Contact==deck.Origin,"fixed sampling transfers the latest motion from the displayed pose");
        walker.FixedSupport();
        Test(walker.Bearing(me,out var again) && again.Center==next.Center,
            "repeat fixed sampling does not accumulate platform motion");
        bus.Emit(new GripHold(false));
        Test(walker.TryRiderContact(me,out _,out _,out _,out _),"releasing the hands does not remove supported feet");
        Test(walker.Bearing(me,out var standing) && standing.Ground==null,
            "the truck continues to bear supported feet on hand release");
        bus.Emit(new TruckLost(T1));
        Test(!walker.Bearing(me,out _),"no residual force after replacement");
        Test(!walker.TryRiderContact(me,out _,out _,out _,out _),"loss drops the motion point immediately");
    }

    private static void PeerWeight(int me)
    {
        var deck=new GripDeck {Road=0,Present=false,Panel=new Vec(0,2.60f,.34f)};
        var bus=new Bus();
        bus.SetPlayer(me,me==1);
        using var walker=new WalkerModule(deck);
        walker.Bind(bus);
        int remote=3-me;
        var home=me==1 ? T2 : T1;
        bus.Emit(View);
        bus.Emit(new CrewState(remote,Mode.Walking,home,home,-1,default));
        var pose=new Pose(remote,deck.Sample.Hang,0,0,false) {Grip=deck.Point,Hanging=true};
        bus.Emit(new RemotePose(pose));
        Test(!walker.Bearing(remote,out _),"no gravity before a measured rig exists");
        bus.Tick();
        Test(walker.Bearing(remote,out var hanger) && hanger.Resolve(9.81f,out var projected) &&
            projected.Fraction==1 && projected.EffectivePoint==projected.Center,
            "a hanging peer transfers full weight including its overhang");
        deck.Origin=new Vec(.45f,0,.08f);
        Test(walker.Bearing(remote,out var fresh) && fresh.Contact==deck.Sample.World &&
            Near(fresh.Center.X,hanger.Center.X+.45f),"peer moments follow the moving grip between packets");
        deck.Exists=false;
        Test(!walker.Bearing(remote,out _),"an invalid grip contributes nothing");
        deck.Exists=true;
        bus.Tick(400);
        Test(walker.Bearing(remote,out _),"stationary heartbeat interval remains supported");
        bus.Tick(231);
        Test(!walker.Bearing(remote,out _),"stale movement cannot weigh down the owner until visual timeout");
        bus.Emit(new RemotePose(pose with {Position=deck.Sample.Hang}));
        bus.Tick();
        Test(walker.Bearing(remote,out _),"a new measured contact resumes weight");
        bus.Emit(new MemberLeft(remote,home));
        Test(!walker.Bearing(remote,out _),"departure immediately clears weight");
    }
}
