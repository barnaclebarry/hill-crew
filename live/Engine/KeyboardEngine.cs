using System;
using HillCrew.Host;

namespace HillCrew.Lab;

// Only runs in the isolated lab. Create one Unity virtual keyboard, check its
// actual state on successive updates, then remove only that device.
internal sealed class KeyboardEngine : IEngineCase
{
    private readonly Type input = Live.TypeOf("UnityEngine.InputSystem.InputSystem");
    private object device;
    private UnityKey enter;
    private int started=-1;
    private string phase="create";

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
                phase="press";
                enter.Press();
                started=frame;
                return false;
            }
            if (phase=="press")
            {
                if (!enter.Down && frame-started<6) return false;
                report("engine-key-press",enter.Down,"owned-keyboard");
                phase="release";
                enter.Release();
                return false;
            }
            if (!enter.Up && frame-started<12) return false;
            report("engine-key-release",enter.Up,"owned-keyboard");
            phase="cleanup";
            Dispose();
            report("engine-key-cleanup",device==null,"removed-keyboard");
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
        try { enter?.Release(); }
        finally
        {
            if (Live.Get(device,"added") is true) Live.Invoke(input,"RemoveDevice",out _,device);
            if (Live.Get(device,"added") is false) device=null;
        }
    }
}
