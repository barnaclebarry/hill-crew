#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using HillCrew.V1;
using HillCrew.Net;

namespace NetworkTests;

internal static partial class Program
{
    private static void RiderTests()
    {
        foreach(int capacity in new[]{0,1,2,3,4,5})
        {
            var traffic=new List<(int? dest,object value)>();
            var room=new CrewAuthority(4,(dest,value)=>traffic.Add((dest,value)))
                { CabinCapacity=t=>t==A?capacity:2 };
            Truck HomeOf(int n) => n==1 ? A : new Truck((uint)(100+n),1);
            for(int id=1;id<=4;id++) room.Observe(new TruckView(HomeOf(id),id,default,0));
            bool Board(int id,int seat,uint seq=1) =>
                room.Submit(id,new Request(4,id,seq,new Intent(ActionKind.Board,A,seat)),0);
            Check(Board(2,1)==(capacity is 2 or 4),"unavailable capacity cannot advertise a slot");
            Check(!Board(3,0) && !Board(3,1,2),"no taking the driver or duplicating another passenger");
            Check(Board(3,2,3)==(capacity==4) && Board(4,3)==(capacity==4),"rear requires measured capacity");
            if(capacity!=4) continue;
            var seated=traffic.Select(p=>p.value).OfType<CrewState>().Where(s=>s.Mode==Mode.Riding).ToArray();
            Check(seated.Length==3 && seated.Select(s=>s.Seat).SequenceEqual(new[]{1,2,3}),"four distinct occupants");
            traffic.Clear();
            Check(room.Activity(4,new RadioChoice(A,0,1,true,false),0) &&
                traffic.Count(t=>t.value is RadioState)==4,"rear passenger selects the cabin radio");
            traffic.Clear();
            var hold=new BrakeHold(A,2,1,true);
            Check(!room.Activity(1,hold,0) && !room.Activity(4,hold,0) &&
                !room.Activity(3,hold with {Truck=B},0) && !room.Activity(3,hold with {Sequence=0},0),
                "ignore stale trucks, seat mismatch and driver impulses");
            Check(room.Activity(3,hold,0) && !room.Activity(3,hold,0) &&
                traffic.Count==4 && traffic.All(m=>m.value is BrakeState {Player:3}) &&
                traffic.Select(m=>m.dest).Distinct().Count()==4,"relay only an accepted lever from the seated occupant");
            var other=hold with {Seat=3};
            Check(room.Activity(4,other,15),"the other rear passenger also pulls the lever");
            var state=traffic.Select(e=>e.value).OfType<BrakeState>().Last();
            Check(room.Activity(3,hold with {Sequence=2,Held=false},40) &&
                !room.Activity(3,hold,41),"older press cannot undo the release");
            room.Tick(364);
            Check(!traffic.Any(e=>e.value is BrakeState {Player:4,Value.Held:false}),"remaining hold stays active");
            room.Tick(365);
            Check(traffic.Count(e=>e.value is BrakeState {Player:4,Value.Held:false})==4 &&
                traffic.Select(e=>e.value).OfType<BrakeState>().Last().Value.Sequence>state.Value.Sequence,
                "missed key up expires with a fresh authoritative serial");
            Check(room.Activity(3,hold with {Sequence=3},370),"fresh lever after release");
            var feet=new Vec(0,1,0);
            room.Observe(new ExitCheck(A,2,true,feet));
            Check(room.Submit(3,new Request(4,3,4,new Intent(ActionKind.Exit,A,2)),380) &&
                traffic.Any(e=>e.dest==1 && e.value is BrakeState {Player:3,Value.Held:false}) &&
                !room.Activity(3,hold with {Sequence=4},385),"safe rear exit releases only its brake source");
            Check(room.Activity(4,other with {Sequence=2},400),"remaining occupant can renew after another exits");
            traffic.Clear();
            room.Leave(4,HomeOf(4));
            Check(traffic.Any(e=>e.dest==1 && e.value is BrakeState {Player:4,Value.Held:false}),
                "disconnect clears the lever before another rider takes that seat");
            room.Leave(1,A);
            Check(traffic.Any(e=>e.value is CrewState {Player:2,Mode:Mode.Driving}),"owner departure clears remaining seats");
        }
        var hand=new Vec(0,1.77f,0);
        var contact=new GripContact(B,GripPart.RoofRack,hand,new Vec(1,0,0));
        var pose=new Pose(1,new Vec(.34f,0,0),0,0,false){Grip=contact,Hanging=true};
        var support=new RideContact(B,default,new Vec(0,1,0));
        var bed=pose with {Grip=default,Hanging=false,Crouched=true,BedSeated=true,Support=support,Position=default};
        var lip=contact with{Part=GripPart.RoofEdge};
        var hang=pose with{Grip=lip};
        var invalidEdge=new[]{hang with{Hanging=false},hang with{Crouched=true},hang with{BedSeated=true},
            hang with{Support=support},hang with{Carrying=true},hang with{Water=WaterMotion.Wading,SurfaceY=.25f},
            hang with{Grip=lip with{Part=(GripPart)7}}};
        foreach(var bad in invalidEdge)
            Check(!Wire.TryDecode(Wire.Encode(new Wire.Packet(7,8,9,bad)),out _),"reject impossible roof contact on the wire");
        foreach(var item in new object[]{pose,bed,hang,new BrakeHold(A,2,22,true),new BrakeState(4,new BrakeHold(A,3,9,false))})
        {
            var packet=new Wire.Packet(7,8,9,item);
            var bytes=Wire.Encode(packet);
            Check(bytes.Length<=90 && Wire.TryDecode(bytes,out var back) && back==packet,"rider wire round trip");
            for(int n=0;n<bytes.Length;n++) Check(!Wire.TryDecode(bytes[..n],out _),"reject incomplete rider packet");
            Check(!Wire.TryDecode(bytes.Append((byte)0).ToArray(),out _),"reject trailing rider data");
        }
        var auth=new CrewAuthority(8,(_,_)=>{});
        auth.Observe(new TruckView(A,1,default,0));
        auth.Observe(new TruckView(B,2,default,0));
        auth.Observe(new ExitCheck(A,0,true,default));
        Check(auth.Submit(1,new Request(8,1,1,new Intent(ActionKind.Exit,A)),0),"get out before climbing");
        float x=0,v=0,bank=0;
        bool ResolveGrip(GripContact pin,out Vec point,out Vec normal,out Vec velocity)
        {
            point=pin.LocalPoint with {X=x};
            normal=pin==lip ? new Vec(MathF.Sqrt(1-bank*bank),bank,0) : pin.LocalNormal;
            velocity=new Vec(v,0,0);
            return pin==contact || pin==lip;
        }
        bool ResolveDeck(RideContact hit,out Vec point,out Vec normal,out Vec velocity)
        {
            point=new Vec(x,0,0); normal=hit.LocalNormal;velocity=new Vec(v,0,0);return hit==support;
        }
        Check(!auth.Walk(1,pose) && !auth.Walk(1,bed),"no geometry means no grip or bed");
        auth.ResolveGrip=ResolveGrip;
        auth.ResolveRide=ResolveDeck;
        auth.BedSurface=hit=>hit==support;
        v=10;
        Check(!auth.Walk(1,pose),"cannot catch a fast-moving rack from rest");
        v=0;
        foreach(var bad in new[]{pose with{Crouched=true},pose with{Carrying=true},pose with{Support=support},
             pose with{Grip=default},pose with{Hanging=false},pose with{Position=new Vec(1,0,0)},
             pose with{Grip=contact with{Part=GripPart.Door}},bed with {Crouched=false},bed with{Support=default},
             bed with{SpeedMps=2},bed with{Grip=contact}})
            Check(!auth.Walk(1,bad),"reject unsupported or conflicting exterior actions");
        Check(!auth.Walk(1,hang),"roof takeoff needs a live geometry check");
        int attempts=0;
        auth.CanBeginRoofGrip=pin=>{attempts++;return false;};
        Check(!auth.Walk(1,hang) && attempts==1,"blocked takeoff fails closed");
        auth.CanBeginRoofGrip=pin=>{attempts++;return pin==lip;};
        foreach(var bad in invalidEdge) Check(!auth.Walk(1,bad),"malformed roof hang refused by host");
        Check(auth.Walk(1,hang) && attempts==2,"take off at a measured clear lip");
        auth.CanBeginRoofGrip=_=>false;
        Check(auth.Walk(1,hang),"a retained grip does not try to take off again");
        var uphill=hang with {Position=new Vec(.60564f,.05992f,0)};
        Check(!auth.Walk(1,uphill),"flat lip does not accept the offset of a truck on a bank");
        bank=.176485f;
        Check(auth.Walk(1,uphill),"the owner independently resolves the uphill side at the measured angle");
        Check(!auth.Walk(1,hang) && !auth.Walk(1,uphill with {Position=new Vec(-.60564f,.05992f,0)}) &&
            !auth.Walk(1,uphill with {Position=new Vec(.60564f,.05992f,.3f)}) &&
            !auth.Walk(1,uphill with {Position=new Vec(.60564f,.32f,0)}),
            "cannot move through, along or above the tilted face, or keep the old offset");
        bank=.28637f;
        var loaded=hang with {Position=new Vec(.74f,.093f,0)};
        Check(auth.Walk(1,loaded),"accept independently reprojected hold after the second rider loads the bank");
        bank=.31f;
        Check(!auth.Walk(1,loaded),"a saturated reach cannot hide a severe roll");
        bank=0;
        Check(auth.Walk(1,pose),"acquire a measured hanging contact while stopped");
        Check(!auth.Walk(1,hang),"must reconfirm whenever the contact changes");
        Check(!auth.Submit(1,new Request(8,1,2,new Intent(ActionKind.TakeHook,B,Target:new Target(1,TargetKind.None,default))),0),
            "holding the rail and hook at once is impossible");
        for(int i=1;i<=20;i++)
        {
            x=i*2.6f; v=26;
            auth.Tick(i*100);
            auth.Observe(new TruckView(B,2,new Vec(x,0,0),v));
            Check(auth.Walk(1,pose with{Position=new Vec(x+.34f,0,0)}),"a handhold travels with the rack at road speed");
        }
        v=0;
        auth.Tick(2100);
        Check(auth.Walk(1,bed with{Position=new Vec(x,0,0)}),"lower into a measured cargo bed without occupying a seat");
        auth.BedSurface=_=>false;
        Check(!auth.Walk(1,bed with{Position=new Vec(x,0,0)}),"unavailable floor revokes the sit pose");
    }
}
