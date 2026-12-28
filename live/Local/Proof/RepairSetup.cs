using System;
using System.Collections.Generic;
using System.IO;
using HillCrew.Host;
using HillCrew.VehicleActions;
using Il2Cpp;
using Il2CppFusion;
using MelonLoader;
using UnityEngine;

namespace HillCrew.Local;

// Only constructed by supervised -Controls -Kit Repair -Repair. The marker
// authorizes a single fixed fraction on the *other* truck in this private
// Valley pair. No command accepts a damage value, target or method name.
internal sealed class RepairSetup
{
    private readonly string dir, run, role, actor;
    private bool sent, selected, used;
    private string expected;
    private float amount;
    private uint item, truck, other;
    private int owner, driver;
    private long seen;
    private static RepairSetup current;

    internal RepairSetup(string dir,string role,string actor)
    {
        this.dir=dir;
        this.role=role;
        this.actor=actor;
        run=Path.GetFileName(dir);
        if (!Guid.TryParseExact(run,"N",out _) || role is not ("Host" or "Guest") ||
            !Matches("repair",run+"|"+actor) || !Matches("kit",actor+"|Repair"))
            throw new InvalidDataException("Invalid private repair trial.");
        current=this;
    }

    private string FileFor(string name)=>Path.Combine(dir,name);
    private bool Matches(string name,string text)
    {
        string path=FileFor(name);
        return File.Exists(path) && new FileInfo(path).Length<=160 && File.ReadAllText(path)==text;
    }

    private bool Armed()
    {
        var stamp=DateTime.UtcNow-File.GetLastWriteTimeUtc(FileFor("watch"));
        return FieldSaves.Selected && stamp.TotalSeconds is >=0 and <=6 &&
            Matches("watch","active") && File.Exists(FileFor("live")) && !File.Exists(FileFor("stop")) &&
            Matches("repair",run+"|"+actor) && Matches("kit",actor+"|Repair") && Matches("mode.txt","Controls") &&
            Matches("kit-ready","one substitution") &&
            OverlandNetworkRunner.Instance?.GameSetupContext?.AreaInfo?.name=="R1A1_Valley";
    }

    private static CarDamageSystem Health(FusionPlayer p)=>
        Live.Component(p.vehicleBase,typeof(CarDamageSystem)) as CarDamageSystem ??
        Live.Component(p.Object,typeof(CarDamageSystem)) as CarDamageSystem;

    private static bool Still(FusionPlayer p)
    {
        var body=p.rigidbody ?? p.vehicleBase?.cachedRigidbody;
        return body!=null && body.gameObject.activeInHierarchy && body.linearVelocity.magnitude<=.12f &&
            body.angularVelocity.magnitude<=.12f && Math.Abs(p.lastConfirmedInput.Throttle)<.01f &&
            Live.VehicleWinch(p.vehicleBase) is VehicleWinchSystem w && !w.WinchIsAttached;
    }

    internal object Sample(List<FusionPlayer> players,FusionPlayer payer,uint id,bool parked)
    {
        // Caller already binds payer and available/equipped kit to this
        // exact runner and one input authority on both clients.
        if (!Armed() || !Live.Same(payer.CarInventory?.Object,payer.Object)) return null;
        var runner=payer.Object.Runner;
        if (runner==null || runner.IsServer!=(role=="Host") || runner.IsSinglePlayer ||
            payer.Object.HasInputAuthority!=(actor==role) || id==0) return null;
        FusionPlayer target=null;
        foreach (var candidate in players)
        {
            var obj=candidate?.Object;
            if (candidate==null || !candidate.isActiveAndEnabled || obj==null || !obj.IsValid ||
                obj.Id.Raw==0 || !Live.Same(obj.Runner,runner) || Live.Same(obj,payer.Object)) continue;
            if (target!=null || candidate.vehicleBase==null || obj.Id.Raw==payer.Object.Id.Raw ||
                !obj.InputAuthority.IsRealPlayer || !runner.IsPlayerValid(obj.InputAuthority) ||
                obj.InputAuthority==payer.Object.InputAuthority || obj.HasInputAuthority!=(role!=actor)) return null;
            target=candidate;
        }
        if (target==null) return null;
        var health=Health(target);
        var home=Health(payer);
        if (health==null || home==null || !Live.Same(health.Object,target.Object) ||
            !Live.Same(home.Object,payer.Object) || !float.IsFinite(health.MaxDamageAmount) ||
            !(health.MaxDamageAmount>0)) return null;
        var authority=target.Object.HasStateAuthority;
        var key=$"{run}|{payer.Object.InputAuthority.RawEncoded}|{payer.Object.Id.Raw}|{id}|{target.Object.InputAuthority.RawEncoded}|{target.Object.Id.Raw}";
        if (expected==null)
        {
            expected=key;
            item=id;
            owner=payer.Object.InputAuthority.RawEncoded;
            truck=payer.Object.Id.Raw;
            driver=target.Object.InputAuthority.RawEncoded;
            other=target.Object.Id.Raw;
            amount=health.MaxDamageAmount*.2f;
        }
        if (key!=expected || amount!=health.MaxDamageAmount*.2f || !(amount>0)) return null;
        bool still=Still(payer) && Still(target);
        if (!sent && parked && still && authority && runner.IsServer && runner.GameMode==GameMode.Host &&
            StockExercise.Top<StateGame>()!=null && home.DamageAmount==0 && health.DamageAmount==0 &&
            Matches("repair-ready",expected) && !File.Exists(FileFor("repair-applied")))
        {
            // Reserve before the native call. Even an uncertain result or a
            // re-created observer must never trigger a second application.
            using (new FileStream(FileFor("repair-applied"),FileMode.CreateNew,FileAccess.Write,FileShare.None)) { }
            sent=true;
            health.ApplyDamage(amount);
        }
        if (still && home.DamageAmount==0 && health.DamageAmount>0 && health.DamageAmount<=amount+.001f)
            seen=Environment.TickCount64;
        else seen=0;
        return new {driver,other,authority,still,sent,amount,damage=health.DamageAmount,max=health.MaxDamageAmount};
    }

    private FusionPlayer Active()
    {
        if (role!=actor || seen<=0 || Environment.TickCount64-seen>650 || used || !Armed() ||
            !Matches("repair-ready",expected) || !File.Exists(FileFor("repair-applied"))) return null;
        var obj=OverlandNetworkRunner.Instance?.LocalPlayerNetworkObject;
        if (obj==null || !obj.IsValid || !obj.HasInputAuthority || obj.Id.Raw!=truck ||
            obj.InputAuthority.RawEncoded!=owner || obj.Runner==null || !obj.Runner.IsRunning ||
            obj.Runner.IsSinglePlayer || obj.Runner.IsResimulation) return null;
        var p=Live.Component(obj,typeof(FusionPlayer)) as FusionPlayer;
        return p!=null && Still(p) ? p : null;
    }

    private UIButtonSelector Button()
    {
        if (selected || Active() is not FusionPlayer p) return null;
        return StockExercise.ToolButton(p,owner,item);
    }

    internal static bool Selectable()=>current?.Button()!=null;
    internal static UIButtonSelector Select()
    {
        var button=current?.Button();
        if (button!=null) current.selected=true;
        return button;
    }

    internal static bool PermitE(bool reserve)
    {
        if (current is not {selected:true} t || t.Active()==null ||
            StockExercise.Top<StateCarRepair>() is not StateCarRepair screen || screen.repairKitID!=t.item ||
            Live.Get(Melon<CrewMod>.Instance,"session") is not GameSession session ||
            session.Host?.Complete!=true || session.Host.Module<VehicleActionsModule>()?.ReadyToRepair!=true) return false;
        int match=0;
        var buttons=screen.contextUICarRepair?.CarRepairButtons;
        if (buttons==null) return false;
        foreach (var b in buttons)
        {
            var node=b?.WorldTrackingRectTransform;
            var obj=(node?.trackedObjectRoot ?? node?.transformToTrack)?.GetComponentInParent<FusionPlayer>()?.Object;
            if (obj!=null && obj.IsValid && obj.Id.Raw==t.other && obj.InputAuthority.RawEncoded==t.driver &&
                b.Button!=null && b.Button.isActiveAndEnabled && b.Button.IsInteractable()) match++;
        }
        if (match!=1) return false;
        if (reserve) t.used=true;
        return true;
    }
}
