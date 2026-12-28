using System;

namespace HillCrew.Local;

// Full route only. Positions guide driving. A leg is released by the
// driver's matching game event and proximity to its own measured gate.
internal sealed class TrailLegs
{
    internal enum Command { Drive, Hold, Advance, Stop }
    internal readonly int Count;
    internal int Leg { get; private set; }
    internal int Confirmed { get; private set; }
    internal int Index { get; private set; }
    internal bool Finished { get; private set; }
    internal int FirstIndex { get; private set; }
    internal bool Reached { get; private set; }
    internal bool Started { get; private set; }
    internal float? FirstMarker { get; private set; }
    internal string Issue { get; private set; }="";
    private readonly float contact;
    private uint attempt;
    private int activatedTick,activatedLeg,crossed;
    private int elapsed;
    private bool authorized;
    private long atGate=-1,departed;

    private readonly bool shortRun;

    internal TrailLegs(int count,float radius,long now,bool shortRun=false)
    {
        if(count<(shortRun ? 2 : 3) || count>(shortRun ? 4096 : 48) || radius is not (>=1 and <=8))
            throw new ArgumentOutOfRangeException();
        this.shortRun=shortRun;
        Count=count;
        // Trigger radius plus at most 3 m to the vehicle's nose. Body
        // travel to the gate centre is checked separately on the approach.
        contact=radius+3;
        departed=now;
    }

    // Independent stock callbacks. Activation of the starting marker can
    // lead the mission event or arrive just after it. Neither represents
    // reaching the next marker, even if the active index has advanced.
    internal void Witness(string action,float gate,float next)
    {
        if(Issue.Length!=0 || Finished || !float.IsFinite(gate) || !float.IsFinite(next) ||
            gate<0 || next<0) return;
        if(Leg==0 && gate<=contact)
        {
            if(action=="reached") Reached=true;
            if(action=="start") Started=true;
        }
        if(Leg==1 && action=="checkpoint" && Reached && Started && gate>contact && next<=contact)
            FirstMarker??=next;
    }

    // ChallengeTrail can rotate its own trigger without firing the generic
    // mission checkpoint event. Require the synchronous ActivateWaypoint /
    // OnReached pair while the body is inside this leg and clear of the last
    // one. Neither this observation nor a radius crossing advances the car.
    internal bool Trigger(string action,int tick,int index0,float gap,float previous)
    {
        if(Issue.Length!=0 || Finished || !Started || !Reached || Leg<1 || Leg>=Count-1 ||
            Leg!=crossed+1 || index0!=Leg+1 || tick<=0 || Index!=index0 || authorized ||
            !float.IsFinite(gap) || gap<0 || gap>contact || !float.IsFinite(previous) || previous<=contact)
            return false;
        if(action=="activate")
        {
            activatedTick=tick;
            activatedLeg=Leg;
            return false;
        }
        if(action!="reached" || tick!=activatedTick || Leg!=activatedLeg) return false;
        crossed=Leg;
        if(Leg==1) FirstMarker??=gap;
        return true;
    }

    internal float Radius=>contact-3;

    internal void Observe(string step,uint number,int count,int index,int ms,float here,float previous)
    {
        if(Issue.Length!=0) return;
        if(Finished) {Issue="AfterFinish";return;}
        if(number==0 || count!=Count || index<Index || index>Count || ms<elapsed ||
            !float.IsFinite(here) || here<0 || !float.IsFinite(previous) || previous<0)
        { Issue="TrailIdentity";return; }
        elapsed=ms;
        if(step=="Start")
        {
            if(attempt!=0 || Leg!=0 || ms!=0 || index>2 || here>contact)
            { Issue="UnexpectedStart";return; }
            attempt=number;
            authorized=true;
        }
        else if(attempt==0 || number!=attempt) { Issue="ChangedAttempt";return; }
        else if(step=="Waypoint")
        {
            if(index<=Index || index>Leg+2) { Issue="SkippedWaypoint";return; }
            if(Leg==0 && here<=contact || Leg==1 && previous<=contact && index<=2)
            {
                // The first activation may trail the start by one heartbeat.
                // It does not authorize the following leg.
            }
            else if(here>contact || index<Leg+1 || authorized)
            { Issue="DistantWaypoint";return; }
            else if(Leg<Count-1 || shortRun)
            {
                if(Leg==1) FirstIndex=index;
                authorized=true;
                Confirmed++;
            }
        }
        else if(step=="Finish")
        {
            if(shortRun || Leg!=Count-1 || Confirmed!=Count-2 || here>contact || ms<=0 ||
                index!=Index || index<Count-1)
            { Issue="UnexpectedFinish";return; }
            Finished=true;
        }
        else { Issue=step=="Abandon" ? "Abandoned" : "TrailChanged";return; }
        Index=index;
    }

    internal Command Next(long now,float gap,float speed)
    {
        if(Issue.Length!=0) return Command.Stop;
        if(!float.IsFinite(gap) || gap<0 || speed is not (>=0 and <=14) || now<departed)
            Issue="InvalidMotion";
        else if(now-departed>(Leg==0 ? 200000 : 90000)) Issue="LegTimeout";
        else if(Finished || shortRun && Confirmed>0) return Command.Stop;
        else if(atGate<0 && gap>=(Leg==0 ? 2.25f : 1.75f)) return Command.Drive;
        else
        {
            if(atGate<0) atGate=now;
            if(gap>contact) Issue="MissedGate";
            else if(now-atGate>4500) Issue=Leg==0 ? "MissingStart" : Leg==Count-1 ? "MissingFinish" : "MissingCheckpoint";
            else if(!authorized || speed>=1.1f) return Command.Hold;
            else if(Leg==Count-1) Issue="MissingFinish";
            else
            {
                Leg++;
                authorized=false;
                departed=now;
                atGate=-1;
                return Command.Advance;
            }
        }
        return Command.Stop;
    }
}
