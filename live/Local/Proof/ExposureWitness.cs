using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// Marker-only evidence from the observer's own textures and camera. No call
// to an emitter, weather setter, material setter or profile operation.
internal static class ExposureWitness
{
    internal static bool Enabled;
    private sealed class Entry
    {
        internal int accepted,steps;
        internal Wear last;
        internal StepHeard step;
    }
    private static readonly Dictionary<int,Entry> history=new();
    private static ICrew session;
    private static SpraySeen latest;
    private static int sprays;
    private static object ground;
    private static long next;

    private static Entry Actor(int player)
    {
        if (!history.TryGetValue(player,out var value)) history.Add(player,value=new());
        return value;
    }

    private static void Clear()
    {
        history.Clear();
        SprayWitness.Clear();
        latest=default;
        next=sprays=0;
        ground=null;
    }

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        Clear();
        session=Enabled ? bus : null;
        if (!Enabled) return;
        records.Add(bus.On<Reset>(_=>Clear()));
        records.Add(bus.On<MemberLeft>(s=>history.Remove(s.Player)));
        records.Add(bus.On<WearState>(s=>
        {
            if (s.Snapshot) return;
            var a=Actor(s.Player);
            a.accepted++;
            a.last=s.Value;
        }));
        records.Add(bus.On<StepHeard>(s=>
        {
            var a=Actor(s.Player);
            if (s.Sequence==0 || s.Sequence==a.step.Sequence) return;
            a.step=s;
            a.steps++;
        }));
        records.Add(bus.On<SpraySeen>(s=>{ latest=s; sprays++; }));
        SprayWitness.Watch(bus,records);
    }

    private static object Boot(ISurfaceProbe probe,Vec point) =>
        probe!=null && probe.TrySurface(point,out var sample) ?
            new { material=sample.Kind.ToString(),depth=sample.Depth } : null;

    // Measure the centres used for the four wear regions. The lower boot
    // or palm is sufficient because the material is shared by both sides.
    // The scorer compares these with each client's own water surface query.
    private static object Heights(HumanRig rig,object model)
    {
        if (rig.Water==WaterMotion.Dry || Live.Get(model,"Bones") is not object[] bones ||
            bones.Length!=55 || bones[2] is not Transform chest || chest==null ||
            bones[4] is not Transform head || head==null ||
            Live.Get(rig,"LeftPalm") is not RigContact left || Live.Get(rig,"RightPalm") is not RigContact right)
            return null;
        float boots=MathF.Min(rig.LeftBoot.World.Y,rig.RightBoot.World.Y)+.075f;
        float hands=MathF.Min(left.World.Y,right.World.Y);
        float coat=chest.position.y, skin=head.position.y;
        return float.IsFinite(boots+hands+coat+skin) ?
            new { Boots=boots, Hands=hands, Coat=coat, Skin=skin } : null;
    }

    internal static object Read(ICrew bus,int player,HumanRig rig,Wear layers,object model,object[] skins,int drawn)
    {
        if (!Enabled || !ReferenceEquals(session,bus) || rig.Seated) return null;
        var c=Camera.main;
        if (c==null || Live.Get(model,"Material") is not Material material || material==null) return null;
        var a=Actor(player);
        int bound=0,visible=0;
        for (int i=0;i<skins.Length;i++)
        {
            if ((drawn&(1<<i))==0 || skins[i] is not SkinnedMeshRenderer skin || skin==null ||
                skin.sharedMaterial!=material) continue;
            bound|=1<<i;
            if ((c.cullingMask&(1<<skin.gameObject.layer))!=0 && skin.isVisible) visible|=1<<i;
        }
        var at=c.WorldToViewportPoint(RoofTrial.V(rig.Pelvis.World));
        bool framed=at.z>c.nearClipPlane && at.z<c.farClipPlane && at.x is >=0 and <=1 && at.y is >=0 and <=1;
        bool local=player==bus.Current.Me;
        if (local && bus.Current.NowMs>=next)
        {
            next=bus.Current.NowMs+150;
            var probe=(bus as IServiceProvider)?.GetService(typeof(ISurfaceProbe)) as ISurfaceProbe;
            var scene=Live.Get(Live.TypeOf("Il2Cpp.SceneReferences"),"Instance");
            var detector=Live.Get(scene,"WeatherDetector");
            bool detectorBound=Live.Alive(detector) && Live.Get(detector,"IsRaining") is bool &&
                Live.Get(detector,"IsSnowing") is bool && Live.Get(detector,"IsSandy") is bool &&
                Live.Get(detector,"IsDusty") is bool;
            ground=new {detectorBound,left=Boot(probe,rig.LeftBoot.World),right=Boot(probe,rig.RightBoot.World)};
        }
        return new
        {
            bound,visible,framed,rainSight=framed && WeatherPair.InSight(c,model),a.accepted,confirmed=a.accepted>0 && a.last==layers,
            driftMm=SkinBindingTrial.Read(rig,model,skins)?.DriftMm,
            heights=Heights(rig,model),
            a.steps,step=a.step.Sequence,kind=a.step.Value.Kind.ToString(),
            ground=local ? ground : null, sprays,sequence=latest.Sequence,driver=latest.Player,
            truck=latest.Value.Truck.NetworkId,generation=latest.Value.Truck.Generation,
            wheel=latest.Value.Wheel,spray=latest.Value.Kind.ToString(),
            plumes=SprayWitness.Read(rig,model)
        };
    }
}
