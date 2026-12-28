using System;
using HillCrew.Challenges;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private static void ChallengeTests()
    {
        using var bus=new CrewBus(new Frame(1,2,false,10,0));
        using var panel=new ChallengeModule(bus);
        var target=new Truck(101,2);
        var home=new Truck(102,3);
        var lateHome=new Truck(103,4);
        var driver=new CrewState(1,Mode.Driving,target,target,0,default);
        var rider=new CrewState(2,Mode.Riding,home,target,1,default);
        var boarded=new CrewState(3,Mode.Riding,lateHome,target,3,default);
        var other=new CrewState(4,Mode.Riding,new Truck(104,4),target,2,default);
        var walking=rider with {Mode=Mode.Walking,Current=home,Seat=-1};
        var first=new TrailSignal(target,47,8,TrailStep.Start,1,6,0);
        void Register()
        {
            foreach(var actor in new[]{driver,rider,other})
            {
                bus.Emit(new TruckView(actor.Home,actor.Player,default,0));
                bus.Emit(actor);
            }
        }
        void See(uint seq,TrailSignal value,bool snapshot=false,int who=1) =>
            bus.Emit(new TrailState(who,seq,value,snapshot));
        See(1,first);
        Register();
        Check(panel.Visible==null,"a vehicle needs a known live driver before any trail observation");
        foreach(var invalid in new[]{first with {Trail=0},first with {Attempt=0},first with {Count=0},
            first with {Truck=new Truck(target.NetworkId,target.Generation+1)},first with {Index=7},
            first with {Index=-1},first with {Step=(TrailStep)255},first with {ElapsedMs=-1},
            first with {Step=TrailStep.Finish}})
        {
            See(1,invalid);
            Check(panel.Visible==null,"malformed or unknown trail does not create a passenger attempt");
        }
        See(0,first);
        See(1,first,false,2);
        Check(panel.Visible==null,"a rider cannot send the driver's trail");
        See(1,first);
        Check(panel.Visible?.Value==first && panel.Participating(target,1) && panel.Participating(target,2) &&
            panel.Participating(target,4) && panel.Caption.Contains("started"),
            "start snapshots the driver and every occupied seat on this truck");
        bus.Emit(boarded);
        See(2,first);
        Check(!panel.Participating(target,3) && panel.Visible?.Sequence==1,
            "duplicate start cannot enroll a late passenger");
        var waypoint=first with {Step=TrailStep.Waypoint,Index=4,ElapsedMs=65000};
        See(3,waypoint);
        Check(panel.Caption.Contains("Waypoint 4 of 6") && panel.Caption.Contains("1:05 elapsed"),
            "the rider sees the driver's waypoint and elapsed observation time");
        See(2,waypoint with {Index=5});
        See(4,waypoint with {Index=3});
        See(4,waypoint with {ElapsedMs=30});
        See(4,waypoint with {Count=12});
        See(4,waypoint with {Trail=88});
        Check(panel.Visible?.Value==waypoint && panel.Visible?.Sequence==3,"late frames cannot regress or change a trail");
        bus.Emit(walking);
        Check(panel.Caption=="" && !panel.Participating(target,2),"leaving immediately withdraws this rider");
        bus.Emit(rider);
        Check(panel.Caption.StartsWith("Watching") && !panel.Participating(target,2),
            "rejoining the same trip shows progress only");
        See(4,waypoint with {Step=TrailStep.Abandon});
        See(5,waypoint with {Step=TrailStep.Finish});
        Check(panel.Caption.Contains("abandoned") && panel.ObservedFinishes==0,"an abandoned run cannot finish later");
        var retry=first with {Step=TrailStep.Restart,Attempt=9};
        See(6,retry);
        Check(panel.Participating(target,2) && panel.Participating(target,3) && panel.Caption.Contains("restarted"),
            "a fresh stock retry builds a fresh roster");
        bus.Emit(new MemberLeft(3,lateHome));
        Check(!panel.Participating(target,3) && panel.Participating(target,2),"disconnect removes only its own rider");
        See(7,waypoint with {Step=TrailStep.Finish});
        Check(panel.ObservedFinishes==0,"a delayed finish from the original attempt is inert");
        var end=retry with {Step=TrailStep.Finish,Index=6,ElapsedMs=92200};
        See(8,end,true);
        Check(panel.ObservedFinishes==0,"a replayed outcome is not a new finish");
        See(8,end); See(8,end); See(9,end);
        Check(panel.ObservedFinishes==1 && panel.Caption.Contains("finished"),"one observed finish despite duplicate notifications");
        Check(panel.Caption.Contains("Driver finished") && panel.Caption.Contains("Ride unverified") &&
            panel.PassengerFinishes==0 && panel.LastPassengerFinish==null && !panel.Caption.Contains("Waypoint"),
            "the driver's finish without a checkpoint and regular updates cannot count a ride");
        bus.Emit(walking); bus.Emit(rider);
        Check(panel.Caption=="","reboarding cannot repeat the finish announcement");
        See(10,first with {Attempt=10},true);
        Check(panel.Visible?.Snapshot==true && panel.Caption.StartsWith("Watching") && !panel.Participating(target,2),
            "snapshot progress does not retroactively add passengers");
        Check(!panel.Caption.Contains("started") && panel.Caption.Contains("driver"),
            "a boarding snapshot does not replay the driver's start notification");
        bus.Advance(new Frame(1,2,false,4000,.1f));
        Check(panel.Caption=="","stale progress disappears without inventing a finish or failure");
        See(11,first with {Attempt=10,Step=TrailStep.Progress,ElapsedMs=4200});
        Check(panel.Caption.StartsWith("Watching"),"fresh progress restores the observed trip");
        bus.Emit(driver with {Mode=Mode.Walking,Seat=-1});
        bus.Emit(driver);
        See(12,first with {Attempt=10,Step=TrailStep.Finish,ElapsedMs=4500});
        Check(panel.Caption=="" && panel.ObservedFinishes==1,"leaving the driver's seat retires the attempt");
        See(13,first with {Attempt=11});
        bus.Emit(new TruckLost(target));
        Check(panel.Caption=="" && !panel.Participating(target,2),"lost vehicle retires all visible state");
        bus.Restart(new Frame(2,2,false,4010,.01f),"new trip");
        Register();
        See(1,first);
        Check(panel.ObservedFinishes==0 && panel.Caption.Contains("started"),"new sessions may reuse the first sequence and trail");
        bus.Emit(walking);
        bus.Emit(rider);
        Check(panel.Caption.StartsWith("Watching") && !panel.Caption.Contains("started"),
            "boarding again during the opening waypoint does not replay start");
        See(2,first with {Step=TrailStep.Progress,ElapsedMs=1000});
        See(3,first with {Step=TrailStep.Finish,Index=6,ElapsedMs=82000});
        Check(panel.Caption.StartsWith("Watching") && panel.Caption.Contains("Driver finished") &&
            !panel.Caption.Contains("Rode from start"),"spectators see only the driver's finish");
        var upcoming=first with {Attempt=9};
        See(4,upcoming with {Step=TrailStep.Progress,ElapsedMs=4000});
        See(5,upcoming);
        Check(panel.Visible?.Sequence==4 && panel.Caption.StartsWith("Watching") && !panel.Participating(target,2),
            "progress preceding a delayed start can only establish spectator status");
        See(6,upcoming with {Step=TrailStep.Abandon,ElapsedMs=5900});
        See(7,upcoming with {Step=TrailStep.Finish,Index=6,ElapsedMs=8000});
        Check(panel.Caption.Contains("Driver abandoned") && panel.ObservedFinishes==1,
            "late joiners see abandonment without a later phantom finish");
        panel.Dispose();
        See(2,waypoint);
        Check(panel.Visible==null,"retired UI no longer observes incoming notifications");
        foreach(int seat in new[]{1,2,3}) PassengerTests(seat);
    }

    private static void PassengerTests(int seat)
    {
        using var bus=new CrewBus(new Frame(1,2,seat==2,0,0));
        using var panel=new ChallengeModule(bus);
        var truck=new Truck(12,4);
        var home=new Truck(14,3);
        var driver=new CrewState(1,Mode.Driving,truck,truck,0,default);
        var rider=new CrewState(2,Mode.Riding,home,truck,seat,default);
        uint sequence=0,attempt=0;
        void Register()
        {
            bus.Emit(new TruckView(truck,1,default,0));
            bus.Emit(new TruckView(home,2,default,0));
            bus.Emit(driver);
            bus.Emit(rider);
        }
        void Step(TrailStep step,int index,int ms,bool snapshot=false) =>
            bus.Emit(new TrailState(1,++sequence,new(truck,5,attempt,step,index,3,ms),snapshot));
        void Finish()
        {
            Step(TrailStep.Waypoint,3,2000);
            Step(TrailStep.Finish,3,3000);
            Step(TrailStep.Finish,3,3000);
        }
        void Advance(int ms)=>bus.Advance(bus.Current with {NowMs=bus.Current.NowMs+ms});

        Register();
        Check(panel.SessionCaption.Length==0,"no session history on entry");
        foreach(string reject in new[]{"snapshot","leaves","changes seat","driver exits","duplicate seat","home lost",
            "driver replaced","truck replaced","new passenger body","missing progress","stale","clock gap","abandoned",
            "progress replay","late finish","delayed start","invalid seat"})
        {
            Register();
            ++attempt;
            if(reject=="invalid seat") bus.Emit(rider with {Seat=4});
            Step(TrailStep.Start,1,reject=="delayed start" ? 1 : 0,reject=="snapshot");
            switch(reject)
            {
                case "leaves": bus.Emit(rider with {Mode=Mode.Walking,Seat=-1}); bus.Emit(rider); break;
                case "changes seat": bus.Emit(rider with {Seat=seat%3+1}); bus.Emit(rider); break;
                case "driver exits": bus.Emit(driver with {Mode=Mode.Walking,Seat=-1}); bus.Emit(driver); break;
                case "duplicate seat": bus.Emit(rider with {Player=3,Home=new Truck(15,1)}); break;
                case "home lost": bus.Emit(new TruckLost(home)); Register(); break;
                case "driver replaced": bus.Emit(new TruckView(truck,4,default,0)); break;
                case "truck replaced": bus.Emit(new TruckView(truck with {Generation=5},1,default,0)); break;
                case "new passenger body": bus.Emit(new TruckView(home with {Generation=4},2,default,0)); break;
                case "missing progress": Step(TrailStep.Finish,3,2000); break;
                case "stale": Advance(3501); break;
                case "clock gap": Step(TrailStep.Waypoint,2,3501); Step(TrailStep.Finish,3,3700); break;
                case "abandoned": Step(TrailStep.Abandon,1,400); break;
                case "progress replay": Step(TrailStep.Progress,1,1000,true); break;
                case "late finish": Step(TrailStep.Waypoint,2,1000); Advance(3501); break;
            }
            Finish();
            Check(panel.PassengerFinishes==0 && panel.LastPassengerFinish==null && panel.SessionCaption=="",
                $"no passenger count after {reject} in seat {seat}");
            if(reject=="duplicate seat") bus.Emit(new MemberLeft(3,new Truck(15,1)));
        }

        Register();
        ++attempt;
        Step(TrailStep.Restart,1,0);
        uint first=sequence;
        Advance(1000);
        Step(TrailStep.Progress,1,1000);
        Advance(1000);
        Step(TrailStep.Waypoint,2,1900);
        Finish();
        Check(panel.PassengerFinishes==1 && panel.CurrentPassengerFinish is {Player:2} finish &&
            finish.Seat==seat && finish.Home==home && finish.StartSequence==first &&
            finish.CheckpointSequence==sequence-2 && finish.Result.Sequence==sequence-1 &&
            finish.Result.Value.Attempt==attempt && finish.Result.Value.Truck==truck &&
            panel.Caption.Contains("Session +1") && panel.Caption.Contains("Game rewards separate"),
            "one reported finish in each actual passenger slot, even with repeated finishes");
        Advance(5000);
        Check(panel.Caption.Contains("Session +1"),"terminal panel lasts five seconds");
        Advance(1);
        Check(panel.Caption=="" && panel.CurrentPassengerFinish==null && panel.LastPassengerFinish!=null &&
            panel.SessionCaption.Contains("Passenger finishes this session   /   1") &&
            panel.SessionCaption.Contains("Game rewards separate"),"history remains separate from active progress");
        bus.Emit(new TruckLost(truck));
        Register();
        // Reuse every identity, including the terminal sequence, to catch
        // stale notices comparing equal to the historical finish.
        sequence=first+1;
        Step(TrailStep.Start,1,0);
        Finish();
        Check(panel.PassengerFinishes==1 && !panel.Caption.Contains("Session +1") &&
            panel.CurrentPassengerFinish==null,"replayed attempt after rebinding");
        ++attempt;
        Step(TrailStep.Start,1,0);
        Finish();
        Check(panel.PassengerFinishes==2,"two real attempts on the same trail count separately");
        truck=truck with {Generation=5};
        driver=driver with {Home=truck,Current=truck};
        rider=rider with {Current=truck};
        Register();
        attempt=1;
        Step(TrailStep.Start,1,0);
        Finish();
        Check(panel.PassengerFinishes==3 && panel.LastPassengerFinish?.Result.Value.Truck==truck,
            "a newly observed truck generation can start from attempt one");
        bus.Restart(new Frame(2,2,false,0,0),"new profile");
        Check(panel.PassengerFinishes==0 && panel.SessionCaption=="" && panel.LastPassengerFinish==null,
            "session-only count clears on reset");
    }
}
