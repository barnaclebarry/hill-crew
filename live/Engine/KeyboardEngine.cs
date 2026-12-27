#nullable disable
using System;
using HillCrew.Host;

namespace HillCrew.Lab;

// Only runs in the isolated lab. Create one Unity virtual keyboard, check its
// actual state on successive updates, then remove only that device.
internal sealed class KeyboardEngine : IEngineCase
{
    private readonly Type input = Live.TypeOf("UnityEngine.InputSystem.InputSystem");
    private readonly Type placement = Live.TypeOf("HillCrew.Hooks.PlacementUse");
    private object device, button, action;
    private UnityKey enter, use;
    private int started=-1;
    private string phase="create";

    private bool Waiting(bool pending, int frame)
    {
        if (pending && frame-started>=6) throw new TimeoutException();
        return pending;
    }

    // Both getters and ReadValueAsButton unbox the projected context in Unity.
    // Check the native action, state and owned E key without a placement screen.
    private string PressFailure()
    {
        var context=Live.Call(placement,"PerformedContext",action,button);
        if (Live.Get(button,"wasPressedThisFrame") is not true) return "missing-e-edge";
        if (Live.Call(action,"WasPerformedThisFrame") is not true) return "missing-e-action";
        if (!Live.Same(button,Live.Get(action,"activeControl"))) return "wrong-e-key";
        var state=Live.Get(Live.Get(action,"m_ActionMap"),"m_State");
        if (!Live.Alive(state) || Live.Get(action,"m_ActionIndexInState") is not int index || index<0 ||
            Live.Get(state,"totalActionCount") is not int count || index>=count) return "missing-action-state";
        if (context==null || Live.Get(context,"performed") is not true) return "missing-performed-context";
        if (!Live.Same(action,Live.Get(context,"action")) || !Live.Same(button,Live.Get(context,"control")) ||
            !Live.Same(state,Live.Get(context,"m_State")) || Live.Get(context,"actionIndex") is not int actual ||
            index!=actual) return "wrong-context-identity";
        return Live.Call(context,"ReadValueAsButton") is true ? null : "missing-e-value";
    }

    public bool Step(int frame,Action<string,bool,string> report)
    {
        try
        {
            if (started<0)
            {
                if (frame<3) return false;
                device=Live.Call(input,"AddDevice","Keyboard","HillCrewLabKeyboard",null);
                phase="device";
                var keyboard=UnityKey.Keyboard;
                if (device==null || Live.Get(device,"deviceId") is not int id ||
                    Live.Get(keyboard,"deviceId") is not int active || id!=active)
                    throw new InvalidOperationException();
                phase="bind";
                enter=new UnityKey(keyboard);
                use=new UnityKey(keyboard,"eKey");
                button=Live.Get(keyboard,"eKey");
                if (!Live.Same(device,Live.Get(button,"device"))) throw new InvalidOperationException();
                phase="enter-press";
                enter.Press();
                started=frame;
                return false;
            }
            if (!Live.Same(device,UnityKey.Keyboard)) throw new InvalidOperationException();
            if (phase=="enter-press")
            {
                if (Waiting(!enter.Down,frame)) return false;
                phase="enter-release";
                enter.Release();
                started=frame;
                return false;
            }
            if (phase=="enter-release")
            {
                if (Waiting(!enter.Up,frame)) return false;
                phase="e-action";
                action=Live.Call(placement,"CreateAction",button);
                if (Live.Get(action,"enabled") is not true || !use.Up ||
                    Live.Call(placement,"PerformedContext",action,button)!=null)
                    throw new InvalidOperationException();
                phase="e-press";
                use.Press();
                started=frame;
                return false;
            }
            if (phase=="e-press")
            {
                if (Waiting(!use.Down,frame)) return false;
                phase="e-context";
                var problem=PressFailure();
                report("engine-key-press",problem==null,problem ?? "enter-and-e-performed-context");
                phase="e-hold";
                started=frame;
                return false;
            }
            if (phase=="e-hold")
            {
                if (Waiting(Live.Get(button,"wasPressedThisFrame") is true,frame)) return false;
                if (!use.Down || Live.Call(action,"IsPressed") is not true ||
                    Live.Call(placement,"PerformedContext",action,button)!=null)
                    throw new InvalidOperationException();
                phase="e-release";
                use.Release();
                started=frame;
                return false;
            }
            if (Waiting(!use.Up,frame)) return false;
            report("engine-key-release",enter.Up && Live.Call(action,"WasReleasedThisFrame") is true &&
                Live.Call(action,"IsPressed") is false && Live.Call(placement,"PerformedContext",action,button)==null,
                "enter-and-e-neutral");
            phase="cleanup";
            Dispose();
            report("engine-key-cleanup",device==null && action==null,"disposed-action-removed-keyboard");
            return true;
        }
        catch (Exception ex)
        {
            report("engine-error",false,"keyboard-"+phase+"-"+ex.GetBaseException().GetType().Name);
            return true;
        }
    }

    public void Dispose()
    {
        if (device==null) return;
        try
        {
            try { enter?.Release(); }
            finally { use?.Release(); }
        }
        finally
        {
            try
            {
                var current=action;
                action=null;
                if (current!=null && Live.Call(placement,"CloseAction",current) is not true)
                    throw new InvalidOperationException();
            }
            finally
            {
                if (Live.Get(device,"added") is true) Live.Invoke(input,"RemoveDevice",out _,device);
                if (Live.Get(device,"added") is false) device=null;
            }
        }
    }
}
