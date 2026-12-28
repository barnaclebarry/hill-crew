#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    private static void ActivityChecks()
    {
        var forward=new Vec(0,0,1);
        var lamp=new LampAim(true,forward);
        var foot=new Footstep(GroundKind.Mud,new Vec(1,0,0),.6f,true,false);
        var push=new Shove(A,foot.World,forward,true);
        var repair=new ToolUse(B,A,75,foot.World,foot.World) {Attempt=3};
        var music=new RadioChoice(A,3,7,true,true);
        object[] messages={
            lamp,new LampState(2,lamp,true),foot,new StepHeard(1,foot,3),new DoorClosed(2,B,1,false,5),
            push,new ShoveApplied(2,5,push),repair,new ToolGrant(2,19,repair),
            new EngineReading(A,101,false,true),
            new IgnitionRequest(A),new IgnitionAccepted(2,25,A),music,new RadioState(1,13,music,false)
        };
        foreach(var message in messages)
        {
            var packet=new Wire.Packet(13,151,21,message);
            byte[] bytes=Wire.Encode(packet);
            Check(bytes.Length<96 && Wire.TryDecode(bytes,out var round) && round==packet,"compact activity round trip "+message.GetType());
            for(int n=0;n<bytes.Length;n++) Check(!Wire.TryDecode(bytes[..n],out _),"truncated "+message.GetType());
            Check(!Wire.TryDecode(bytes.Concat(new byte[]{0}).ToArray(),out _),"no trailing fields");
        }
        foreach(var swapped in new[]{false,true})
        {
            using var s=new Session();
            var driver=swapped ? s.Guest : s.Host;
            var user=swapped ? s.Host : s.Guest;
            var car=swapped ? B : A;
            var home=swapped ? A : B;
            int id=user.Current.Me;
            void Post<T>(T value,long at) { s.Step(at); user.Emit(value); s.Step(at); }
            var reading=new EngineReading(car,1,true,false);
            s.Host.Emit(reading);
            s.Step(0);
            Check(s.Guest.All<EngineReading>().Single()==reading,"guest reads the server's truck status");
            s.Guest.Emit(reading with {Serial=2,Started=false});
            s.Host.Emit(reading with {Truck=new Truck(77,77)});
            s.Host.Emit(reading with {Serial=0});
            s.Step(0);
            Check(s.Host.All<EngineReading>().Length==3 && s.Guest.All<EngineReading>().Length==2,
                "ignore status relays, unknown trucks and zero sequences");
            var station=music with {Truck=car};
            driver.Emit(station);
            s.Step(1);
            Check(driver.All<RadioState>().Length==1 && !user.All<RadioState>().Any(),"radio stays in the occupied cab");
            Post(lamp,2);
            Check(!driver.All<LampState>().Any(),"no driver light");
            Post(new Intent(ActionKind.Board,car,1),10);
            Check(user.All<RadioState>().Single() is {Snapshot:true,Value.Restart:false} && user.Last<RadioState>().Value.Track==7,
                "entering passenger gets current selection without restart");
            Check(driver.All<DoorClosed>().Single() is {Entering:true,Seat:1} && user.Last<DoorClosed>()==driver.Last<DoorClosed>(),
                "one door event after boarding");
            var song=station with {Track=8,Restart=false};
            Post(song,20);
            Post(song,22);
            Check(user.All<RadioState>().Length==2 && driver.Last<RadioState>().Value==song && user.Last<RadioState>()==driver.Last<RadioState>(),
                "passenger changes one song and ignores duplicate echo");
            Post(song with {Truck=home},24);
            Check(user.All<RadioState>().Length==2,"passenger cannot change another cabin");
            Post(lamp,30);
            Check(driver.Last<LampState>()==new LampState(id,lamp,false) && user.Last<LampState>()==driver.Last<LampState>(),"paired passenger lamp");
            Post(new Intent(ActionKind.Exit,car,1),40);
            Check(user.All<DoorClosed>().Length==1,"failed exit produces no extra door");
            s.Host.Emit(new ExitCheck(car,1,true,foot.World));
            Post(new Intent(ActionKind.Exit,car,1),50);
            Check(driver.All<DoorClosed>().Length==2 && !driver.Last<DoorClosed>().Entering,"confirmed exit sound once");
            Post(song with {Track=10},60);
            Check(user.All<RadioState>().Length==2,"walker has personal controls outside cabin");
            Post(foot,75);
            Post(foot,76);
            Post(foot with {World=new Vec(15,0,0)},150);
            Post(foot with {Kind=(GroundKind)200},160);
            Check(user.All<StepHeard>().Length==1 && driver.Last<StepHeard>().Value==foot &&
                driver.Last<StepHeard>()==user.Last<StepHeard>(),"one boot edge, reject unrealistic contact");
            var use=repair with {Inventory=home,Target=car};
            Post(use with {Inventory=car,Attempt=1},175);
            Post(use with {Contact=new Vec(11,0,0),Attempt=2},177);
            Post(use,180);
            Post(use,181);
            Check(!driver.All<ToolGrant>().Any() && user.All<ToolGrant>().Length==1 &&
                user.Last<ToolGrant>().Value==use,"one native repair prompt belongs only to the acting inventory owner");
            Post(new IgnitionRequest(car),190);
            Post(new IgnitionRequest(car),195);
            Check(driver.All<IgnitionAccepted>().Length==1 && driver.Last<IgnitionAccepted>().Player==id &&
                !user.All<IgnitionAccepted>().Any(),"only vehicle authority actuates a fresh ignition request");
            var shove=push with {Truck=car};
            Post(shove with {Direction=new Vec(0,4,0)},205);
            Post(shove with {Contact=new Vec(12,0,0)},210);
            Check(!driver.All<ShoveApplied>().Any(),"no impulse from distant or unbounded push");
            Post(shove,220);
            var first=driver.Last<ShoveApplied>();
            Post(shove,320);
            Check(driver.Last<ShoveApplied>()==first && first.Sequence>0,"hold renewal retains the contribution ID");
            s.Step(669);
            Post(use,669);
            Check(user.All<ToolGrant>().Length==1,"delayed retry of the original attempt cannot consume a second kit");
            Check(driver.Last<ShoveApplied>().Value.Active,"contribution still timely");
            s.Step(670);
            Check(!driver.Last<ShoveApplied>().Value.Active && driver.Last<ShoveApplied>().Sequence==first.Sequence,
                "missing heartbeat ends that contribution");
            Post(shove,710);
            Check(driver.Last<ShoveApplied>().Sequence!=first.Sequence,"new push has a different ID");
            Post(shove with {Active=false},715);
            Check(!driver.Last<ShoveApplied>().Value.Active,"release ends immediately");
            Post(lamp with {Direction=default},720);
            Check(driver.All<LampState>().Length==1,"invalid lamp direction ignored");
            s.Step(1530);
            Check(!driver.Last<LampState>().Value.On,"stale lamp recovers");
        }

        var sent=new List<(int? to,object value)>();
        var authority=new CrewAuthority(2,(to,message)=>sent.Add((to,message)));
        authority.Observe(new TruckView(A,1,default,0));
        authority.Observe(new TruckView(B,2,default,0));
        authority.Observe(new ExitCheck(A,0,true,default));
        authority.Observe(new ExitCheck(B,0,true,default));
        foreach(int who in new[]{1,2})
        {
            Check(authority.Submit(who,new Request(2,who,1,new Intent(ActionKind.Exit,who==1 ? A : B)),0),"two walkers");
            Check(authority.Activity(who,push,1),"parallel pushes on one vehicle");
        }
        Check(sent.Select(x=>x.value).OfType<ShoveApplied>().Select(x=>x.Player).Distinct().Count()==2,"independent pushers");
        Check(authority.Activity(1,lamp,2) && !authority.Activity(1,new StepHeard(2,foot,1),3),"cannot send another player's effect");
        sent.Clear();
        authority.Join(3);
        Check(sent.Where(x=>x.to==3).Select(x=>x.value).OfType<LampState>().Single() is {Snapshot:true,Player:1} &&
            !sent.Any(x=>x.value is DoorClosed or StepHeard or ShoveApplied),"silent late light snapshot and no stale actions");
        authority.Leave(2);
        Check(sent.Last(x=>x.value is ShoveApplied).value is ShoveApplied {Player:2,Value.Active:false},"leave removes only the departing contribution");
        authority.Leave(1);
        Check(sent.Last(x=>x.value is LampState).value is LampState {Player:1,Value.On:false},"disconnect clears visible light");
        Console.WriteLine("Cabin radio, flashlight, shared shove, native tool and physical sound events PASS");
    }
}
