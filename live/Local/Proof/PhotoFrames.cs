using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Only the walking operator of the supervised six-action wheel check. Keep
// native camera diagnostics out of telemetry and make a single private write.
// No camera setters, screen captures, photo action or character writes.
internal sealed partial class RadioTrial
{
    private readonly List<object> photos=new();
    private const int MaxPhotoFrames=192;
    private bool recording,photoFault;
    private long photoStart,photoFocus;
    private int photoPass=-1;
    private string photoYield;

    private static object TryPhoto(Func<object> inspect)
    {
        try { return inspect(); } catch(Exception e) { return new {error=e.GetBaseException().GetType().Name}; }
    }

    private void StartPhoto()
    {
        if(screenRole is not ("Host" or "Guest") || !Armed()) return;
        recording=true;
        photoStart=Environment.TickCount64;
        listeners.Add(bus.On<RenderView>(_=>RecordPhoto("render")));
        RecordPhoto("before");
        try { MelonCoroutines.Start(PhotoEnd(new WaitForEndOfFrame())); }
        catch(Exception e) { photoYield=e.GetBaseException().GetType().Name; }
    }

    private IEnumerator PhotoEnd(WaitForEndOfFrame end)
    {
        while(recording && Current==this && Environment.TickCount64<deadline)
        {
            yield return end;
            if(recording && Current==this) RecordPhoto("end");
        }
    }

    private object PhotoCameras(Camera camera)
    {
        var main=camera.transform;
        var manager=FreeCameraManager.Instance;
        var movement=manager?.freeCameraMovement;
        var car=movement?.carTransform;
        var follow=movement?.followTarget;
        Transform TransformOf(object c)=>Live.Get(c,"transform") as Transform;
        object Where(Transform t)
        {
            if(t==null) return null;
            return new {id=t.GetInstanceID(),parent=t.parent?.GetInstanceID(),pos=At(t.position),rot=At(t.eulerAngles),
                direction=At(t.forward),local=At(t.localPosition),active=t.gameObject.activeInHierarchy,
                camera=t==main,car=t==car,follow=t==follow};
        }
        object Lens(Camera c)
        {
            if(c==null) return null;
            var p=c.projectionMatrix;
            return new {pose=Where(c.transform),c.isActiveAndEnabled,fov=c.fieldOfView,near=c.nearClipPlane,
                far=c.farClipPlane,c.orthographic,p.m00,p.m11,p.m02,p.m12,
                aim=At(c.WorldToViewportPoint(priorOrigin+priorDirection*3))};
        }
        object Virtual(object c)
        {
            if(c==null) return null;
            return new {pose=Where(TransformOf(c)),
                follow=TryPhoto(()=>Where(Live.Get(c,"Follow") as Transform)),
                target=TryPhoto(()=>Where(Live.Get(c,"LookAt") as Transform)),
                enabled=TryPhoto(()=>Live.Get(c,"isActiveAndEnabled") as bool?),
                priority=TryPhoto(()=>Live.Get(c,"Priority") as int?)};
        }
        return new {main=TryPhoto(()=>Lens(camera)),manager=manager!=null,active=manager?.IsActive,
            move=TryPhoto(()=>Where(movement?.transform)),yaw=movement?.currentYaw,pitch=movement?.currentPitch,
            maxDistance=movement?.maxDistance,car=TryPhoto(()=>Where(car)),follow=TryPhoto(()=>Where(follow)),
            free=TryPhoto(()=>Virtual(Live.Get(manager,"cmFreeLook"))),
            primary=TryPhoto(()=>Virtual(Live.Get(manager,"cmMainFreeLook"))),
            movementCamera=TryPhoto(()=>Virtual(Live.Get(movement,"cinemachineVirtualCamera"))),
            animals=TryPhoto(()=>Lens(manager?.AnimalsDetectionCamera))};
    }

    private void RecordPhoto(string pass)
    {
        if(!recording || Current!=this || photos.Count>=MaxPhotoFrames || session?.Scripted!=true) return;
        try
        {
            int frame=Time.frameCount;
            if(pass=="render")
            {
                if(frame==photoPass) return;
                photoPass=frame;
            }
            var camera=Camera.main;
            if(camera==null || !camera.isActiveAndEnabled) {photoFault=true;return;}
            bool context=PhotoContext(out string state,out bool capturing);
            var maps=GameInput.GetActiveMaps();
            string top=maps!=null && maps.Length!=0 ? maps[0].ToString() : "";
            bool exit=GameInput.PlayerInputActions.m_PhotoMode_ExitPhotoMode.enabled;
            float distance=Vector3.Distance(priorOrigin,camera.transform.position);
            float angle=Vector3.Angle(priorDirection,camera.transform.forward);
            var ms=Environment.TickCount64;
            photos.Add(new {frame,ms=ms-photoStart,pass,state=state??(StockExercise.Top<StateGame>()!=null?"Game":"Other"),
                context,capturing,top,exit,observed=reading.observed,cancelled=reading.cancels,session.Paused,
                originM=distance,angle,focusMs=photoFocus==0?-1:ms-photoFocus,
                optics=TryPhoto(()=>PhotoCameras(camera))});
        }
        catch(Exception) {photoFault=true;}
    }

    private void SavePhoto()
    {
        if(!recording) return;
        recording=false;
        try
        {
            string path=Path.Combine(dir,screenRole+".photo.json");
            if(!Armed() || File.Exists(path) || File.Exists(Path.Combine(dir,screenRole+".stop")) ||
                (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is <0 or >60) return;
            File.WriteAllText(path,JsonSerializer.Serialize(new {prior=At(priorOrigin),direction=At(priorDirection),
                photoYield,photoFault,limit=MaxPhotoFrames,photos},new JsonSerializerOptions {
                NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
            }));
        }
        catch(Exception) { /* Never interfere with restoring the original wheel and inputs. */ }
    }
}
