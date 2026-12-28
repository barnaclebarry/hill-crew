using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppFusion;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace HillCrew.Local;

// Test equipment is a single voluntary substitution in an isolated field
// session. No profile, merchant, item unlock or player build entry point.
internal sealed class FieldLoadout
{
    private readonly bool local;
    private readonly string gate, operation;
    private uint item, anchor, vehicle;
    private bool sent;
    private readonly RepairSetup repair;

    internal FieldLoadout(string dir,string role)
    {
        var setup=File.ReadAllText(Path.Combine(dir,"kit")).Split('|');
        if (setup.Length!=2 || setup[0] is not ("Host" or "Guest")) throw new InvalidDataException("Invalid fixture role.");
        local=setup[0]==role;
        operation=setup[1] switch {
            "Repair"=>"OpenRepairingUI","Plank"=>"OpenPortablePlankUI","Jack"=>"OpenPortableJackUI",
            _=>throw new InvalidDataException("Unknown test kit.")
        };
        gate=Path.Combine(dir,"kit-ready");
        if (setup[1]=="Repair" && File.Exists(Path.Combine(dir,"repair")))
            repair=new RepairSetup(dir,role,setup[0]);
    }

    private uint Resolve()
    {
        uint value=0;
        foreach(var panel in Resources.FindObjectsOfTypeAll<ContextUIAvailableToolsPanel>())
        {
            var list=panel?.usableItemOperations;
            if(list==null) continue;
            for(int i=0;i<list.Count;++i)
            {
                var entry=list[i];
                if(entry?.ScriptableObject==null || entry.Operation.ToString()!=operation) continue;
                uint id=entry.ScriptableObject.ItemId;
                if(id==0 || value!=0 && value!=id) return 0;
                value=id;
            }
        }
        return value;
    }

    internal object Sample(List<FusionPlayer> players,IntPtr runnerId,bool parked)
    {
        var runner=OverlandNetworkRunner.Instance?.NetworkRunner;
        if(!FieldSaves.Selected || runner==null || !runner.IsRunning || runner.IsShutdown || runner.IsResimulation ||
            runner.IsSinglePlayer || runner.Pointer!=runnerId || runner.GameMode is not (GameMode.Host or GameMode.Client))
            return null;
        if(anchor==0) anchor=FieldSurvey.AnchorItem()??0;
        if(item==0) item=Resolve();
        if(anchor==0 || item==0 || anchor==item) return new {phase="catalog",operation,item,anchor};
        foreach(var p in players)
        {
            var obj=p?.Object;
            if(obj==null || !obj.IsValid || obj.Runner?.Pointer!=runnerId || obj.Id.Raw==0 ||
                !obj.InputAuthority.IsRealPlayer || !runner.IsPlayerValid(obj.InputAuthority) ||
                obj.HasInputAuthority!=local || (obj.InputAuthority.RawEncoded==runner.LocalPlayer.RawEncoded)!=local) continue;
            var inventory=p.CarInventory;
            if(inventory==null) continue;
            var equipped=inventory.GetEquippedItems();
            var available=inventory.GetAvailableItems();
            if(equipped==null || available==null || equipped.Count is <1 or >32 || available.Count is <1 or >32)
                return new {phase="capacity",operation,item,anchor,capacity=equipped?.Count,slots=available?.Count};
            // Some trucks report empty equipment hardpoints as zero.
            // Preserve the complete native layout and the one occupied index.
            int index=-1;
            uint remaining=0;
            for(int i=0;i<equipped.Count;++i)
                if(equipped[i]!=0)
                {
                    if(index!=-1) return new {phase="multiple equipped",operation,item,anchor};
                    index=i;
                }
            for(int i=0;i<available.Count;++i)
                if(available[i]!=0)
                {
                    if(remaining!=0) return new {phase="multiple available",operation,item,anchor};
                    remaining=available[i];
                }
            if(index<0 || remaining==0) return new {phase="empty",operation,item,anchor};
            var loaded=equipped[index];
            if(vehicle==0) vehicle=obj.Id.Raw;
            if(vehicle!=obj.Id.Raw) return null;
            if(!sent && local && parked && loaded==anchor && remaining==anchor && File.Exists(gate))
            {
                sent=true;
                var ids=new Il2CppStructArray<uint>(equipped.Count);
                ids[index]=item;
                inventory.RPC_SetEquippedItems(ids,true);
            }
            return new {local,sent,vehicle,owner=obj.InputAuthority.RawEncoded,operation,item,anchor,
                loaded,remaining,index,capacity=equipped.Count,
                repair=loaded==item && remaining==item ? repair?.Sample(players,p,item,parked) : null};
        }
        return new {phase="authority",local,operation,item,anchor};
    }
}
