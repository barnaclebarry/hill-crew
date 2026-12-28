using System;
using System.Collections.Generic;
using HillCrew.Host;
using Il2Cpp;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace HillCrew.Local;

// Passive, two-client control runs only. Read actual enabled actions and
// keyboard assignments, including secondary controls. Do not subscribe,
// modify an action, send input or record the player's keyboard activity.
internal sealed class GripBindingsTrial
{
    private string previous;
    private long repeatAt;
    private int observations;

    internal void Observe(StockTrace log,string mode,object grip,string state,bool paused,long time)
    {
        if(observations>=24) return;
        try
        {
            if(!GameInput.IsReady) return;
            var board=Keyboard.current;
            var actions=GameInput.PlayerInputActions;
            var maps=GameInput.GetActiveMaps();
            if(board==null || !board.added || !board.enabled || actions==null || maps==null ||
               maps.Length is <1 or >16) return;
            string top=maps[0].ToString();
            bool feedbackScreen=state==nameof(StateFeedbackMenu) || top=="FeedbackMenu";
            if(!feedbackScreen && (paused || mode is not ("Walking" or "Driving" or "Riding") ||
               top is not ("Driving" or "UIWithCameraZoomAndOrbit"))) return;
            string phase=feedbackScreen ? "Feedback" : mode;
            if(!feedbackScreen && mode=="Walking" && Live.Get(grip,"local") is true)
            {
                if(Live.Get(grip,"hanging") is true) phase="Hanging";
                else if(Live.Get(grip,"grip")!=null) phase="Gripping";
                else if(Live.Get(grip,"down") is true) phase="Attempt";
                else if(Live.Get(grip,"offer")!=null) phase="Offered";
            }
            var action=actions.m_Universal_OpenFeedbackState;
            bool feedback=action.enabled;
            bool universal=actions.m_Universal.enabled;
            bool driving=actions.m_Driving.enabled;
            string key=phase+"/"+top+"/"+universal+"/"+feedback+"/"+driving;
            if(key==previous && time<repeatAt) return;
            // Record each transition, plus a second steady reading to
            // disambiguate the immediate input-map edge on dismount.
            repeatAt=key==previous ? long.MaxValue : time+250;
            previous=key;
            observations++;
            string[] stack=new string[maps.Length];
            for(int i=0;i<maps.Length;i++) stack[i]=maps[i].ToString();
            var taken=new SortedDictionary<string,List<string>>();
            int scanned=0,enabled=0,keys=0,feedbackEntries=0;
            foreach(var p in typeof(PlayerInputActions).GetProperties())
            {
                if(!p.Name.StartsWith("m_",StringComparison.Ordinal) ||
                   p.PropertyType!=typeof(InputAction) || p.GetIndexParameters().Length!=0) continue;
                if(p.GetValue(actions) is not InputAction a || ++scanned>256)
                    throw new InvalidOperationException();
                if(p.Name=="m_Universal_OpenFeedbackState") feedbackEntries++;
                if(!a.enabled) continue;
                enabled++;
                var inputs=a.controls;
                if(inputs.Count>256) throw new InvalidOperationException();
                for(int i=0;i<inputs.Count;i++)
                {
                    var control=inputs[i].TryCast<KeyControl>();
                    if(control==null || !Live.Same(board,control.device)) continue;
                    keys++;
                    string name=control.keyCode.ToString();
                    if(name.Length!=1 && name is not ("LeftAlt" or "LeftShift" or "LeftCtrl" or "Space" or
                        "Tab" or "CapsLock" or "Digit1" or "Digit2" or "Digit3" or "Digit4" or "Digit5")) continue;
                    if(!taken.TryGetValue(name,out var bindings)) taken.Add(name,bindings=new());
                    bindings.Add(p.Name[2..]);
                }
            }
            if(scanned==0 || enabled==0 || keys==0 || feedbackEntries!=1)
                throw new InvalidOperationException();
            log.Record("gripBindings",new {mode,phase,state,paused,top,stack,universal,feedback,driving,
                frame=UnityEngine.Time.frameCount,scanned,enabled,keys,taken});
        }
        catch(Exception e)
        {
            observations=24;
            log.Record("gripBindings",new {error=e.GetBaseException().GetType().Name});
        }
    }
}
