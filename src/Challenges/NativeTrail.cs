using System;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Challenges;

// Subscribe to stock notifications. No call here invokes OnReached, starts
// or finishes a mission, consumes its duration or accesses profile data.
internal sealed class NativeTrail : IDisposable
{
    private readonly ICrew crew;
    private readonly Func<Truck?> driver;
    private readonly int thread=Environment.CurrentManagedThreadId;
    private readonly Type mission=Live.TypeOf("Il2Cpp.MissionPointOfInterest");
    private readonly Type trail=Live.TypeOf("Il2Cpp.ChallengeTrail");
    private readonly List<(string Name,object Handler)> handlers=new();
    private object current,pending;
    private Truck truck;
    private uint id,attempt;
    private int index,count;
    private long start,next,pendingAt,missingSince=-1;
    private bool retry;
    public bool Watching => handlers.Count==4;

    internal NativeTrail(ICrew crew,Func<Truck?> driver)
    {
        this.crew=crew;
        this.driver=driver;
        if(mission==null || trail==null || !mission.IsAssignableFrom(trail)) return;
        try
        {
            Add("MissionStarted",nameof(Started),true);
            Add("MissionCheckpointReached",nameof(Checkpoint),false);
            Add("MissionCompleted",nameof(Completed),true);
            Add("MissionAbandoned",nameof(Abandoned),false);
        }
        catch(Exception) { Dispose(); }
    }

    private void Add(string name,string handler,bool flag)
    {
        var add=mission.GetMethod("add_"+name,BindingFlags.Public|BindingFlags.Static);
        var remove=mission.GetMethod("remove_"+name,BindingFlags.Public|BindingFlags.Static);
        if(add==null || remove==null) throw new MissingMemberException(name);
        var parameter=add.GetParameters()[0].ParameterType;
        var managed=flag ? typeof(Action<,>).MakeGenericType(mission,typeof(bool)) :
            typeof(Action<>).MakeGenericType(mission);
        var callback=typeof(NativeTrail).GetMethod(handler,BindingFlags.NonPublic|BindingFlags.Instance)
            .CreateDelegate(managed,this);
        object converted=parameter.IsInstanceOfType(callback) ? callback : Live.Call(parameter,"op_Implicit",callback);
        if(converted==null || !Live.Invoke(mission,"add_"+name,out _,converted)) throw new MissingMemberException(name);
        handlers.Add((name,converted));
    }

    private bool Owns(Truck home)
    {
        var vehicle=crew.FindTruck(home);
        var player=Live.Get(vehicle,"CachedFusionPlayer") ?? Live.Get(vehicle,"vehicleInput");
        var owner=Live.Get(player,"Object");
        var runner=Live.Get(owner,"Runner");
        return Live.Alive(vehicle) && Live.Alive(owner) && Live.Get(owner,"IsValid") is true &&
            Live.Get(owner,"HasInputAuthority") is true && Live.Alive(runner) &&
            Live.Get(runner,"IsRunning") is true && Live.Get(runner,"IsResimulation") is false &&
            GameWorld.Id(Live.Get(owner,"InputAuthority"))==crew.Current.Me &&
            Live.Get(Live.Get(owner,"Id"),"Raw") is uint key && key==home.NetworkId;
    }

    private void Started(object value,bool first) => Observe(value,TrailStep.Start);
    private void Checkpoint(object value) => Observe(value,TrailStep.Waypoint);
    private void Completed(object value,bool first) => Observe(value,TrailStep.Finish);
    private void Abandoned(object value) => Observe(value,TrailStep.Abandon);

    private void Observe(object value,TrailStep step)
    {
        if(!Watching || Environment.CurrentManagedThreadId!=thread) return;
        try
        {
            var source=Live.Project(value,trail);
            // A same-frame failure or completion can arrive before the
            // pending object is ever confirmed by ActiveTrail.
            if(step is TrailStep.Abandon or TrailStep.Finish && pending!=null && Live.Same(pending,source))
                pending=null;
            if(!Live.Alive(source) || Live.Get(source,"IsInitialized") is not true ||
                Live.Get(source,"DataId") is not uint key || key==0 ||
                driver() is not Truck home || !Owns(home)) return;
            if(step==TrailStep.Start)
            {
                var active=Live.Get(trail,"ActiveTrail");
                // Some dispatches can lead the active-trail assignment. Only
                // the same object on the next frame may confirm that event.
                if(active==null && (current==null || missingSince>=0))
                {
                    pending=source;
                    pendingAt=crew.Current.NowMs;
                    return;
                }
                if(!Live.Same(source,active) || Live.Get(Live.Get(source,"waypoints"),"Count") is not int length ||
                    length is <1 or >4096 || Live.Same(source,current) && missingSince<0) return;
                pending=null;
                missingSince=-1;
                // firstTimeStarting belongs to progression, not to this
                // attempt. Each new native start gets its own session number.
                if(retry && id==key && truck==home) step=TrailStep.Restart;
                if(++attempt==0) ++attempt;
                retry=false;
                current=source;
                truck=home;
                id=key;
                count=length;
                index=0;
                start=crew.Current.NowMs;
            }
            else
            {
                var active=Live.Get(trail,"ActiveTrail");
                if(id!=key || truck!=home || !Live.Same(current,source) ||
                    active!=null && !Live.Same(active,source) ||
                    active==null && step==TrailStep.Waypoint ||
                    missingSince>=0 && crew.Current.NowMs-missingSince>3000) return;
            }
            if(step is TrailStep.Finish or TrailStep.Abandon)
            {
                current=null;
                retry=step==TrailStep.Abandon;
            }
            Publish(step);
        }
        catch(Exception) { Cancel(); }
    }

    private void Publish(TrailStep step)
    {
        int previous=index;
        if(current!=null && Live.Get(current,"currentActiveWaypointIx") is int raw && raw>=0 && raw<count)
        {
            object[] args={0};
            var point=Live.Call(current,"GetCurrentWaypoint",args);
            if(Live.Alive(point) && args[0] is int actual && raw==actual &&
                Live.Same(point,Live.Call(Live.Get(current,"waypoints"),"get_Item",actual))) index=Math.Max(index,actual+1);
        }
        if(step==TrailStep.Waypoint && previous==index) return;
        if(step==TrailStep.Progress && index>previous) step=TrailStep.Waypoint;
        long now=crew.Current.NowMs;
        next=now+1000;
        // Elapsed observation time only. The stock event carries no time limit.
        crew.Emit(new TrailSignal(truck,id,attempt,step,index,count,(int)Math.Clamp(now-start,0L,86400000L)));
    }

    internal void Tick(Frame frame)
    {
        try
        {
            if(pending!=null)
            {
                var candidate=pending;
                pending=null;
                if(frame.NowMs-pendingAt is >=0 and <=250 && Live.Same(candidate,Live.Get(trail,"ActiveTrail")))
                    Observe(candidate,TrailStep.Start);
            }
            if(current==null) return;
            var active=Live.Get(trail,"ActiveTrail");
            if(!Live.Alive(current) || active!=null && !Live.Same(current,active)) { Cancel(); return; }
            // CompleteObjectiveDelayed may notify after ActiveTrail clears.
            // Retain only that object's identity briefly, never emit progress.
            if(active==null)
            {
                if(missingSince<0) missingSince=frame.NowMs;
                if(frame.NowMs-missingSince>3000) Cancel();
                return;
            }
            missingSince=-1;
            if(frame.NowMs<next) return;
            if(driver()!=truck ||
                !Owns(truck) || Live.Get(current,"DataId") is not uint key || key!=id) { Cancel(); return; }
            Publish(TrailStep.Progress);
        }
        catch(Exception) { Cancel(); }
    }

    internal void Cancel()
    {
        current=pending=null;
        missingSince=-1;
        retry=false;
    }

    public void Dispose()
    {
        Cancel();
        foreach(var (name,handler) in handlers)
            try { Live.Invoke(mission,"remove_"+name,out _,handler); }
            catch(Exception) { /* the scene already unloaded */ }
        handlers.Clear();
    }
}
