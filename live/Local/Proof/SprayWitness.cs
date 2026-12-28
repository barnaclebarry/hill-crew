using System;
using System.Collections.Generic;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// Only watched under -Exposure. More than one wheel can emit in a single
// update. Preserve every actual native read, authority echo and body result
// until the next sample. None of these callbacks feeds the weather system.
internal static class SprayWitness
{
    private static readonly List<object> pending=new(24);
    private static int lost;
    private sealed class Target
    {
        public int area { get; init; }
        internal Vec center { get; init; }
        public FieldSurvey.Point point => RoofTrial.P(center);
        public string sight { get; set; }
        public bool covered { get; init; }
        public AreaWear before { get; init; }
        public AreaWear after { get; init; }
        public float? rigGap { get; set; }
    }
    private static readonly List<Target> check=new(8);

    internal static void Clear()
    {
        pending.Clear();
        check.Clear();
        lost=0;
    }

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        records.Add(bus.On<WheelSpray>(s=>Observe(bus,bus.Current.Me,s,0)));
        records.Add(bus.On<SpraySeen>(s=>Observe(bus,s.Player,s.Value,s.Sequence)));
    }

    // Recast at receipt, with the same layers but independent typed physics.
    // A later pose or the driver's view cannot establish line of sight here.
    private static string Sight(ICrew bus,WheelSpray s,Vec point)
    {
        var start=RoofTrial.V(s.Origin);
        var delta=RoofTrial.V(point)-start;
        if (!(delta.magnitude>.03f)) return "Near";
        int water=LayerMask.NameToLayer("Water");
        int mask=~((1<<2)|(water<0 ? 0 : 1<<water));
        if (!Physics.Raycast(start,delta.normalized,out var hit,delta.magnitude-.015f,
                mask,QueryTriggerInteraction.Ignore)) return "Clear";
        if (hit.rigidbody==null) return "Static";
        return Live.Same(hit.rigidbody,Live.Get(bus.FindTruck(s.Truck),"cachedRigidbody")) ?
            "Emitter" : "Other";
    }

    private static void Observe(ICrew bus,int driver,WheelSpray s,uint sequence)
    {
        if (pending.Count>=24) { ++lost; return; }
        try
        {
            var at=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var fx=(bus as IServiceProvider)?.GetService(typeof(FieldWeather));
            object source=null, target=null;
            if (sequence==0)
            {
                if (Live.Get(Live.Get(fx,"port"),"LastEmissions") is not Array wheels ||
                    s.Wheel<0 || s.Wheel>=wheels.Length) {++lost; return;}
                var e=wheels.GetValue(s.Wheel);
                if (Live.Get(e,"Value") is not WheelSpray native || native!=s) { ++lost; return; }
                source=new { type=Live.Get(e,"Source")?.ToString(),contact=RoofTrial.P((Vec)Live.Get(e,"Contact")),
                    age=Live.Get(e,"Age"),seed=Live.Get(e,"Seed"),rim=Live.Get(e,"RimSpeed") };
            }
            else
            {
                if (Live.Get(fx,"LastReceipt") is not SpraySeen receipt ||
                    receipt!=new SpraySeen(driver,s,sequence)) { ++lost; return; }
                var c=Live.Get(fx,"LastContact");
                if (c!=null)
                {
                    var hit=new Target {area=(int)Live.Get(c,"Area"),center=(Vec)Live.Get(c,"Point"),
                        covered=(bool)Live.Get(c,"Covered"),before=(AreaWear)Live.Get(c,"Before"),
                        after=(AreaWear)Live.Get(c,"After")};
                    if (hit.area>=0)
                    {
                        if (SprayTrial.Selected) hit.sight=Sight(bus,s,hit.center);
                        check.Add(hit);
                    }
                    target=hit;
                }
            }
            pending.Add(new {at,driver,sequence,truck=s.Truck.NetworkId,generation=s.Truck.Generation,
                wheel=s.Wheel,kind=s.Kind.ToString(),origin=RoofTrial.P(s.Origin),velocity=RoofTrial.P(s.Velocity),
                strength=s.Strength,source,target});
        }
        catch (Exception) { ++lost; }
    }

    // Independent joint samples at render time. A moving or falling walker
    // may have advanced since the hit. Only a close match earns visual credit.
    internal static object Read(HumanRig rig,object model)
    {
        if (pending.Count==0 && lost==0) return null;
        foreach (var hit in check)
        {
            var p=RoofTrial.V(hit.center);
            if (hit.area==0)
            {
                p-=Vector3.up*.075f;
                hit.rigGap=Math.Min(Vector3.Distance(p,RoofTrial.V(rig.LeftBoot.World)),
                    Vector3.Distance(p,RoofTrial.V(rig.RightBoot.World)));
            }
            else if (hit.area==1 && Live.Get(rig,"LeftPalm") is RigContact left && Live.Get(rig,"RightPalm") is RigContact right)
                hit.rigGap=Math.Min(Vector3.Distance(p,RoofTrial.V(left.World)),Vector3.Distance(p,RoofTrial.V(right.World)));
            else if (hit.area is 2 or 3 && Live.Get(model,"Bones") is object[] bones && bones.Length==55 &&
                bones[hit.area==2 ? 2 : 4] is Transform joint && joint!=null)
                hit.rigGap=Vector3.Distance(p,joint.position);
        }
        var batch=new {events=pending.ToArray(),lost};
        Clear();
        return batch;
    }
}
