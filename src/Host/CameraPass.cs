#if HILLCREW_MELON
using System;
using System.Reflection;
using HarmonyLib;
using HillCrew.Seats;

namespace HillCrew.Host;

// The stock manual Cinemachine tick owns the last movement of the camera.
// Render one local adjustment after it. Keep this hook independent of the
// driver input patch so an input sampler retry cannot remove the camera.
public sealed partial class CrewMod
{
#if !CREW_LOADER_TEST
    private static CrewMod cameraMod;
    private HarmonyLib.Harmony cameraPatch;
    private int lastCameraFrame = -100;
    private Type unityTime;

    private void StartCamera()
    {
        try
        {
            unityTime=Live.TypeOf("UnityEngine.Time");
            var method=Live.TypeOf("Il2Cpp.CinemachineManualUpdateDriver")?.GetMethod("LateUpdate",
                BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,Type.EmptyTypes,null);
            if(method==null || method.ReturnType!=typeof(void)) return;
            cameraPatch=new HarmonyLib.Harmony("HillCrew.Camera.AfterManualUpdate");
            cameraPatch.Patch(method,postfix:new HarmonyMethod(typeof(CrewMod).GetMethod(nameof(AfterStockView),
                BindingFlags.Static|BindingFlags.NonPublic)));
            cameraMod=this;
        }
        catch(Exception ex) { LoggerInstance.Warning("Using the loader's late camera pass: "+ex.GetBaseException().Message); }
    }

    private static void AfterStockView() => cameraMod?.RenderCamera(true);

    public override void OnLateUpdate() => RenderCamera(false);

    private void RenderCamera(bool stock)
    {
        if(!running || session?.Host==null || Environment.CurrentManagedThreadId!=gameThread) return;
        try
        {
            if (Live.Get(unityTime,"frameCount") is int frame)
            {
                // A loader callback may be earlier than Cinemachine. Only a real
                // stock callback suppresses the fallback in subsequent frames.
                if (stock) lastCameraFrame=frame;
                else if (cameraMod==this && frame-lastCameraFrame is >=0 and <3) return;
            }
            session.RenderCamera();
        }
        catch(Exception ex)
        {
            session.Interrupted("Camera " + ex.GetBaseException().GetType().Name);
            LoggerInstance.Warning("Camera control returned to the game: "+ex.GetBaseException().Message);
        }
    }

    private void StopCamera()
    {
        if (cameraMod==this) cameraMod=null;
        cameraPatch?.UnpatchSelf();
        cameraPatch=null;
    }
#else
    private void StartCamera() {}
    private void StopCamera() {}
#endif
}
#endif
