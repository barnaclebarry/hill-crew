using System;
using System.IO;
using System.Linq;
using HillCrew.Host;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;

namespace HillCrew.Local;

// Development-only accident fixture. The launcher can ask for one fixed
// disturbance on the host's own parked starter. Nothing enters the mod or
// accepts coordinates, angles, force values, arbitrary bodies or a repeat.
// A proof starts AFTER settling and uses the original stock tow procedure.
internal static class RollSetup
{
    private static bool spent;
    private static bool Matches(string folder,string name,string value)
    {
        var file=new FileInfo(Path.Combine(folder,name));
        return file.Exists && file.Length<=160 && File.ReadAllText(file.FullName)==value;
    }
    private static bool Recent(string path)
    {
        var age=(DateTime.UtcNow-File.GetLastWriteTimeUtc(path)).TotalSeconds;
        return age is >=0 and <=4;
    }
    internal static void Tick(string folder,bool allowed)
    {
        if (spent || !allowed) return;
        string request=Path.Combine(folder,"Host.roll");
        if (!File.Exists(request)) return;
        spent=true;
        string run=Path.GetFileName(folder);
        var game=OverlandNetworkRunner.Instance;
        var runner=game?.NetworkRunner;
        if (!Guid.TryParseExact(run,"N",out _) || !FieldSaves.Selected ||
            !Matches(folder,"roll-target",run+"|Host") || !Matches(folder,"mode.txt","Controls") ||
            (!Matches(folder,"tow.txt","Hand") && !Matches(folder,"tow.txt","Walker")) ||
            !Recent(request) || !Matches(folder,"watch","active") || !Recent(Path.Combine(folder,"watch")) ||
            !File.Exists(Path.Combine(folder,"live")) || File.Exists(Path.Combine(folder,"stop")) ||
            runner==null || !runner.IsRunning || runner.IsSinglePlayer || runner.IsResimulation ||
            !runner.IsServer || runner.GameMode!=GameMode.Host ||
            game.GameSetupContext?.AreaInfo?.name!="R1A1_Valley" || StockExercise.Top<StateGame>()==null) return;
        var pair=UnityEngine.Object.FindObjectsOfType<FusionPlayer>().Where(p=>
            p!=null && p.isActiveAndEnabled && p.vehicleBase!=null && p.Object!=null &&
            p.Object.IsValid && p.Object.Runner==runner && p.Object.InputAuthority.IsRealPlayer).ToArray();
        if (pair.Length!=2 || pair.Count(p=>p.Object.HasInputAuthority)!=1 ||
            pair[0].Object.InputAuthority==pair[1].Object.InputAuthority) return;
        Rigidbody target=null, other=null;
        foreach (var p in pair)
        {
            if (!p.Object.HasStateAuthority || !runner.IsPlayerValid(p.Object.InputAuthority) ||
                Math.Abs(p.lastConfirmedInput.Throttle)>.01f ||
                Live.VehicleWinch(p.vehicleBase) is not VehicleWinchSystem w ||
                w.WinchIsAttached || w.HasOtherWinchesAttached || w.WinchPointsDisabled) return;
            var body=w.carRigidbody;
            if (body==null || !body.gameObject.activeInHierarchy || body.isKinematic ||
                body.transform.up.y<.97f || body.linearVelocity.magnitude>.12f || body.angularVelocity.magnitude>.12f) return;
            if (p.Object.HasInputAuthority)
            {
                if (!Matches(folder,"Host.roll",run+"|"+p.Object.Id.Raw+"|"+Environment.ProcessId)) return;
                target=body;
            }
            else other=body;
        }
        if (target==null || other==null || target==other) return;
        var between=other.position-target.position;
        float side=Vector3.Dot(target.transform.right,between);
        if (between.magnitude is <4.6f or >5.6f || Math.Abs(side)<4.5f) return;
        using (new FileStream(Path.Combine(folder,"roll-applied"),FileMode.CreateNew,FileAccess.Write,FileShare.None)) { }
        // Gravity, the tires, chassis and terrain decide whether it rolls at all.
        target.AddForce(Vector3.up*3.25f,ForceMode.VelocityChange);
        target.AddTorque(target.transform.forward*(side>0 ? 5.65f : -5.65f),ForceMode.VelocityChange);
    }
}
