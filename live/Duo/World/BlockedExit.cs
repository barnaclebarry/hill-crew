using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Lab;

// Optional private two-process lab route. Both peers independently solve
// against their actual Unity colliders. Only one peer ever holds plain E.
internal sealed partial class DuoTrip
{
    private static bool Near(Vec a,Vec b,float tolerance)
    {
        float x=a.X-b.X,y=a.Y-b.Y,z=a.Z-b.Z;
        return x*x+y*y+z*z<=tolerance*tolerance;
    }

    private IEnumerable<int> BlockedExit()
    {
        Phase=$"d{driver}-curbs";
        var bus=session.Host.Bus;
        var walker=session.Host.Module<WalkerModule>();
        var seats=session.Host.Module<SeatModule>();
        var port=Live.Get(walker,"port") as UnityFootPort;
        if (port==null || Live.Get(walker,"trucks") is not Dictionary<Truck,TruckView> roster ||
            !roster.TryGetValue(Car,out var view) || view.Driver!=driver ||
            !port.TryLayout(view,out var layout) || !Near(layout.Chassis,world.Origin with {Y=world.Origin.Y+.5f},.01f))
            throw new InvalidOperationException("missing-fixture-layout");

        bool Open(int n,ExitSide expected)=>
            ExitSolver.Find(view,n,layout,port,out var side).Safe && side==expected;
        bool Blocked(int n)
        {
            var p=layout.Chassis with {X=layout.Chassis.X+(n==0?-1:1)*layout.DoorDistance,
                Z=layout.Chassis.Z+layout.DoorForward};
            return port.TryFloor(p,out var ground) && ExitSolver.Walkable(ground) &&
                MathF.Abs(ground.Height-world.Origin.Y)<.02f &&
                !port.CanStand(p with {Y=ground.Height},ExitSolver.Radius,ExitSolver.Height);
        }
        bool Keys(int who,bool down)=>!pressed("leftCtrlKey") && pressed("eKey")== (me==who && down);
        bool BodyAt(Vec goal)=>walker.Grounded && Live.Alive(Live.Get(port,"controller")) &&
            Live.TryPosition(Live.Get(Live.Get(port,"transform"),"position"),out var body) &&
            Near(body,goal,.10f);
        bool Seated(int player,int n,Vec goal)=>me!=player ||
            Live.Get(session,"self") is CrewState state && state.Player==player && state.Seat==n &&
            state.Mode==(n==0?Mode.Driving:Mode.Riding) && state.Current==Car && seats.CanExit==false &&
            session.EmergencySpot is Vec spot && Near(spot,goal,.02f) &&
            session.UsePrompt.StartsWith("Hold E ",StringComparison.Ordinal);

        var requests=new List<Intent>();
        var answers=new List<Decision>();
        var assignments=new List<CrewState>();
        var poses=new Dictionary<int,Vec>();
        bool SeatAction(Intent i)=>i.Kind is ActionKind.Board or ActionKind.ReturnHome or ActionKind.Exit;
        using var send=bus.On<Intent>(i=>{if (SeatAction(i)) requests.Add(i);});
        using var accept=bus.On<Decision>(d=>{if (SeatAction(d.Request.Intent)) answers.Add(d);});
        using var change=bus.On<CrewState>(assignments.Add);
        using var local=bus.On<LocalPose>(p=>poses[p.Value.Player]=p.Value.Position);
        using var remote=bus.On<RemotePose>(p=>poses[p.Value.Player]=p.Value.Position);

        yield return 5;
        Check("doors-open",Riding && seats.CanExit==true && Open(0,ExitSide.Left) && Open(1,ExitSide.Right));
        world.Curb(true);
        yield return 6;
        Check("opposite-door",Riding && Blocked(1) && Open(1,ExitSide.Left) && seats.CanExit==true &&
            session.EmergencySpot==null);
        world.Curb(false);
        yield return 8;
        Check("curbs",Riding && Blocked(0) && Blocked(1) && !ExitSolver.Find(view,0,layout,port,out _).Safe &&
            !ExitSolver.Find(view,1,layout,port,out _).Safe && seats.CanExit==false);

        // The passenger leaves first. The driver is still responsible for
        // their own brake preflight, and the first walker stays on the floor.
        foreach(int n in new[]{1,0})
        {
            int who=n==1 ? rider : driver;
            int before=1-n;
            string label=$"s{n}";
            var preview=ExitSolver.Find(view,n,layout,port,out var side,true);
            var goal=preview.Ground;
            bool Waiting()=>answers.Count==before && assignments.Count==before &&
                requests.Count==(before==1 && me==rider ? 1 : 0) && Seated(who,n,goal);
            bool Held()=>Keys(who,true) && Waiting() && (me!=who || Live.Get(session,"exitHold")!=null);
            if (!preview.Safe || side!=(n==0 ? ExitSide.Left : ExitSide.Right) ||
                !port.CanStand(goal,ExitSolver.Radius,ExitSolver.Height) || !Waiting() || !Keys(who,false))
                throw new InvalidOperationException("missing-safe-preview");

            yield return Set(who,"eKey",true,8);
            Check(label+"-short",Held());
            yield return Set(who,"eKey",false,6);
            Check(label+"-cancel",Keys(who,false) && Waiting() && Live.Get(session,"exitHold")==null);
            int down=tick+1;
            yield return Set(who,"eKey",true);
            for (int i=0;i<19;i++)
            {
                if (!Held()) throw new InvalidOperationException("interrupted-hold");
                yield return 1;
            }
            Check(label+"-held",Held() && tick-down==19);
            yield return 1;
            if (!Keys(who,true) || me==who && (requests.Count!=1 || requests[0].Ref!=1))
                throw new InvalidOperationException("one-second-threshold");
            for(int i=0;i<8;i++)
            {
                yield return 1;
                if (!Keys(who,true)) throw new InvalidOperationException("premature-release");
            }
            yield return Set(who,"eKey",false,6);
            if (answers.Count!=before+1 || assignments.Count!=before+1)
                throw new InvalidOperationException("missing-or-repeated-exit");
            var answer=answers[before];
            var request=answer.Request;
            var intent=request.Intent;
            var feet=intent.Target.World;
            var assigned=assignments[before];
            bool drive=Driving && n==1;
            bool ok=Keys(who,false) && answer.Accepted && request.Sender==who && request.Sequence!=0 &&
                request.Epoch==bus.Current.Epoch && intent.Kind==ActionKind.Exit && intent.Truck==Car &&
                intent.Seat==n && intent.Ref==1 && Near(feet,goal,.02f) &&
                requests.Count==(drive?0:1) && (me!=who || requests[0]==intent && BodyAt(feet)) &&
                assigned.Player==who && assigned.Current==Car && assigned.Home==new Truck((uint)(100+who),(uint)(100+who)) &&
                assigned.Mode==Mode.Walking && assigned.Seat==-1 && Near(assigned.Position,feet,.001f) &&
                poses.TryGetValue(who,out var pose) && Near(pose,feet,.10f) &&
                walker.TryGetHuman(who,out var person) && !person.Seated &&
                world.Parked!=drive && rig.Steering==drive && session.EmergencySpot.HasValue==drive;
            Phase=$"d{driver}-{label}-landed";
            int Mm(float a,float b)=>(int)MathF.Round((a-b)*1000);
            report(Phase,ok,FormattableString.Invariant(
                $"tick={tick} player={who} seq={request.Sequence} x={Mm(feet.X,world.Origin.X)} y={Mm(feet.Y,world.Origin.Y)} z={Mm(feet.Z,world.Origin.Z)}"));
            if (!ok) throw new InvalidOperationException(Phase);
        }
    }
}
