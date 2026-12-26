using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static void WalkingOwner()
    {
        var events = new List<object>();
        var auth = new CrewAuthority(5,(_,value)=>events.Add(value));
        var owner = new TruckView(A,1,default,0);
        auth.Observe(owner);
        auth.Observe(new TruckView(B,2,default,0));
        auth.Observe(new TruckView(new Truck(103,1),3,default,0));
        auth.Observe(new ExitCheck(A,0,true,default));
        Check(auth.Submit(1,new(5,1,1,new(ActionKind.Exit,A)),1),"owner walks from their own parked vehicle");
        Check(!auth.Submit(2,new(5,2,1,new(ActionKind.Board,A,0)),2),"passenger cannot claim the empty driver seat");
        auth.Observe(owner with {SpeedMps=1});
        Check(!auth.Submit(2,new(5,2,2,new(ActionKind.Board,A,1)),3),"moving truck rejects passenger");
        auth.Observe(owner);
        Check(auth.Submit(2,new(5,2,3,new(ActionKind.Board,A,1)),4) &&
            events.OfType<CrewState>().Last() is { Player:2, Mode:Mode.Riding, Seat:1 },
            "friend boards while the owner is walking");
        Check(!auth.Submit(3,new(5,3,1,new(ActionKind.Board,A,1)),5),"walking owner still has only one passenger seat");
        Check(auth.Submit(1,new(5,1,2,new(ActionKind.Board,A,0)),6) &&
            events.OfType<CrewState>().Last() is { Player:1, Mode:Mode.Driving, Seat:0 },
            "original owner returns to the driver seat");
        Check(!auth.Observe(2,Cable) && auth.Observe(1,Cable),"the passenger never becomes the vehicle authority");
    }

    static void SharedStroke()
    {
        var events = new List<object>();
        var auth = new CrewAuthority(5,(_,value)=>events.Add(value));
        var third = new Truck(103,1);
        auth.Observe(new TruckView(A,1,default,0));
        auth.Observe(new TruckView(B,2,default,0));
        auth.Observe(new TruckView(third,3,default,0));
        auth.Observe(1,Cable);
        auth.Observe(new ExitCheck(third,0,true,default));
        Check(auth.Submit(3,new(5,3,1,new(ActionKind.Exit,third)),1),"third walker present");
        Check(auth.Submit(2,new(5,2,1,new(ActionKind.Board,A,1)),2),"passenger present");
        var pull = new Intent(ActionKind.ReelIn,A,Cable:7);
        Check(auth.Submit(2,new(5,2,2,pull),5),"operating from the passenger seat");
        var active = events.OfType<Control>().Last();
        var stop = pull with {Kind=ActionKind.Stop, Ref=active.Grant};
        Check(!auth.Submit(1,new(5,1,1,pull),6) &&
              !auth.Submit(1,new(5,1,2,stop with {Ref=0}),7) &&
              events.OfType<Control>().Last() == active && events.OfType<DriveWinch>().Last().Direction == Direction.In,
            "owner's competing press and quick release cannot stop the unseen passenger stroke");
        Check(!auth.Submit(3,new(5,3,2,pull),10),"other person cannot replace a live stroke");
        Check(!auth.Submit(3,new(5,3,3,pull with {Ref=active.Grant}),11),"other person cannot refresh it");
        Check(!auth.Submit(2,new(5,2,3,pull with {Ref=active.Grant,Kind=ActionKind.PayOut}),12),
            "reversal needs a fresh stroke");
        Check(!auth.Submit(3,new(5,3,4,stop with { Ref=0 }),13) &&
              !auth.Submit(3,new(5,3,5,stop with { Cable=8 }),14) &&
              !auth.Submit(3,new(5,3,6,stop with { Kind=ActionKind.Revoke }),15) &&
              events.OfType<DriveWinch>().Count()==1,
            "blind, wrong-cable or internal cutoff commands cannot change the stroke");
        Check(auth.Submit(3,new(5,3,7,stop),16) && events.OfType<DriveWinch>().Last().Direction==Direction.Neutral,
            "nearby crew can stop the exact stroke");
        Check(auth.Submit(2,new(5,2,4,pull),17) && !auth.Submit(3,new(5,3,8,stop),18),
            "stale stop cannot cut a fresh stroke");
        Check(auth.Submit(2,new(5,2,5,stop with {Ref=0}),19) && events.OfType<Control>().Last().Grant==0,
            "quick release before token arrives");
        Check(auth.Submit(3,new(5,3,9,pull),20),"the next operator starts directly");
        auth.Leave(1);
        Check(events.OfType<DriveWinch>().Last().Direction==Direction.Neutral &&
              events.OfType<Control>().Last().Grant==0,"driver departure stops the active stroke");

        foreach (var kind in new[] {ActionKind.Approve, ActionKind.Deny, ActionKind.RequestControl, ActionKind.Plant})
        {
            var old = new Request(5,2,1,new Intent(kind,A));
            var packet = new Wire.Packet(5,1,1,old);
            Check(!Wire.TryDecode(Wire.Encode(packet),out _) &&
                  !Wire.TryDecode(Wire.Encode(packet with {Value=new Decision(old,true,"")}),out _),
                "retired action cannot be requested or replayed");
        }
    }
}
