using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace HillCrew.Local;

// Host-only initial staging visit on the guarded disposable profile.
// Observe the inventory first. Enter Garage only for a confirmed spare.
// Keep the receipt free of paths, account names and raw object names.
internal sealed class GarageStage
{
    private readonly string run,marker;
    private readonly FleetRequest request;
    private readonly Action<string> log;
    private readonly List<FleetOption> choices=new();
    private string phase="waiting";
    private uint initial,desired,current;
    private bool opening,focused,submitted,closing,depart,done;
    private int selector;
    private float started,attemptAt;
    private object button,truck;
    internal GarageStage(string dir,string role,Action<string> log)
    {
        if (role!="Host") throw new InvalidOperationException("Garage is host-only.");
        run=dir;
        this.log=log;
        var info=new FileInfo(Path.Combine(run,"garage"));
        if (!info.Exists || info.Length is <1 or >24) throw new InvalidDataException("Garage marker missing.");
        marker=File.ReadAllText(info.FullName).Trim();
        request=FleetRequest.Parse(marker);
        if (!Armed()) throw new InvalidOperationException("Expected supervised Controls.");
    }

    private bool Armed()=>File.Exists(Path.Combine(run,"live")) && !File.Exists(Path.Combine(run,"stop")) &&
        (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(run,"watch"))).TotalSeconds is >=0 and <60 &&
        File.ReadAllText(Path.Combine(run,"mode.txt")).Trim()=="Controls" &&
        File.ReadAllText(Path.Combine(run,"garage")).Trim()==marker;

    private void Note(string stage)
    {
        phase=stage;
        var json=JsonSerializer.Serialize(new {phase,marker,initial,desired,current,opening,focused,submitted,
            closing,skippedThumbnails=FieldSaves.SkippedThumbnails,depart,choices,button,truck});
        var path=Path.Combine(run,"Host.garage.json");
        File.WriteAllText(path+".tmp",json);
        File.Move(path+".tmp",path,true);
        log("garage "+stage);
    }

    private bool Stop(string reason)
    {
        done=true;
        Note(reason);
        return false;
    }

    private static uint Equipped() => InventoryUtility.GetCurrentVehicle()?.ItemId ?? 0;

    private static List<FleetOption> Catalog()
    {
        var options=new List<FleetOption>();
        var owned=InventoryUtility.GetOwnedVehicles();
        var all=InventoryUtility.GetAllVehicles();
        if (owned==null || all==null || owned.Count>128 || all.Count is <1 or >128) return null;
        for (int i=0;i<all.Count;i++)
        {
            var info=all[i]?.TryCast<CarInfo>();
            if (info==null || info.ItemId==0) return null;
            var key=info.ItemId;
            VehicleItem copy=null;
            for (int k=0;k<owned.Count;++k)
            {
                var v=owned[k];
                if (v==null || v.ItemId!=key) continue;
                if (copy!=null) return null;
                copy=v;
            }
            var dlc=DlcManager.GetRequiredDlc(info);
            bool used=InventoryUtility.IsInUse(info);
            options.Add(new(key,info.hasBed,copy?.Count ?? 0,copy!=null,InventoryUtility.IsOwned(info),
                used,copy!=null && !copy.InUse && InventoryUtility.IsOwnedAndNotInUse(info),
                InventoryUtility.IsAvailableToBuy(info),dlc==DlcId.None || DlcManager.IsOwned(dlc)));
        }
        return options;
    }

    private bool Lobby(StateLobbyMenu lobby,float now)
    {
        current=Equipped();
        if (current==0) return false;
        if (opening)
        {
            if (!submitted || current!=desired) return false;
            depart=true;
            Note("equipped in staging");
            return true;
        }
        var available=Catalog();
        if (available==null && now-started<4) return false;
        initial=current;
        if (available!=null) choices.AddRange(available);
        desired=request.Pick(initial,choices);
        if (request.Survey || desired==0 || desired==initial)
        {
            depart=true;
            Note(request.Survey ? "survey only" : desired==0 ? "requested vehicle unavailable" : "already equipped");
            return true;
        }
        opening=true;
        attemptAt=now;
        Note("opening stock garage");
        lobby.GarageButtonPressed(new InputAction.CallbackContext());
        return false;
    }

    private bool Garage(StateMerchantMenu menu,float now)
    {
        if (!opening || closing || !menu.IsGarage || !menu.IsInFocus || now<attemptAt+.5f) return false;
        if (submitted)
        {
            // Let the UI finish its transition before the normal Back handler.
            // Never accept a preview model alone as confirmation.
            if (menu.currentCar?.CarInfo?.ItemId!=desired ||
                !(menu.carChangeRequested || Equipped()==desired)) return false;
            closing=true;
            Note("leaving stock garage");
            menu.ClosingCallback();
            return false;
        }
        bool vehicles=menu.currentSubMenu==StateMerchantMenu.MerchantSubMenu.SelectVehicle;
        if (!vehicles || menu.buttonByInventoryItemSO==null || menu.selectables==null || menu.selectables.Count>256 ||
            menu.selectables.Count<1 || EventSystem.current==null) return false;
        UIMerchantButtonSelector choice=null;
        for (int i=0;i<menu.selectables.Count;i++)
        {
            var key=menu.selectables[i]?.TryCast<UIMerchantButtonSelector>();
            if (key==null || !menu.buttonByInventoryItemSO.TryGetValue(key,out var entry) || entry==null ||
                entry.ItemId!=desired || entry.TryCast<CarInfo>()==null) continue;
            if (choice!=null) return Stop("ambiguous vehicle control");
            choice=key;
        }
        if (choice==null || !choice.gameObject.activeInHierarchy || !choice.isActiveAndEnabled || !choice.IsInteractable())
            return false;
        bool spare=choice.IsOwnedAndNotInUse,sale=choice.IsAvailableToBuy,used=choice.IsInUse;
        button=new {spare,sale,used};
        if (Equipped()!=initial || !request.CanSubmit(initial,desired,desired,Catalog(),menu.IsGarage,
            vehicles,menu.IsInFocus,spare,sale,used)) return Stop("garage ownership not confirmed");
        if (!focused)
        {
            focused=true;
            selector=choice.GetInstanceID();
            attemptAt=now;
            Note("selecting owned icon");
            choice.Select();
            return false;
        }
        if (choice.GetInstanceID()!=selector || EventSystem.current.currentSelectedGameObject!=choice.gameObject)
            return Stop("garage icon changed");
        submitted=true;
        attemptAt=now;
        Note("submitting owned icon");
        choice.OnSubmit(new BaseEventData(EventSystem.current));
        return false;
    }

    // Return true only to let the original FieldMap request departure.
    internal bool Ready(StateLobbyMenu lobby,StateMerchantMenu menu,float now)
    {
        if (done) return false;
        try
        {
            if (!Armed() || !FieldSaves.Selected) return Stop("guard changed");
            if (depart) return lobby!=null && Equipped()==current;
            if (started==0) started=now;
            if (now-started>22) return Stop("garage timed out at "+phase);
            if (lobby!=null && !lobby.isSpawning) return Lobby(lobby,now);
            return menu!=null && Garage(menu,now);
        }
        catch (Exception e) { return Stop("garage "+e.GetBaseException().GetType().Name); }
    }

    internal void Observe(float now)
    {
        if (done || !depart) return;
        try
        {
            if (!Armed() || !FieldSaves.Selected) { Stop("guard changed"); return; }
            if (attemptAt==0) attemptAt=now;
            current=Equipped();
            if (current==0 || !GarageTruck.TryRead(current,out truck,out bool matched))
            {
                if (now-attemptAt>12) Stop("missing spawned truck");
                return;
            }
            Stop(!matched || current!=initial && !submitted || submitted && current!=desired ? "unexpected vehicle" :
                request.Survey ? "observed" : desired==0 ? "no eligible alternative" : "assigned");
        }
        catch (Exception e) { Stop("readback "+e.GetBaseException().GetType().Name); }
    }

    internal void Spawned(float now) => attemptAt=now;
    internal bool Pending => depart && !done;
}
