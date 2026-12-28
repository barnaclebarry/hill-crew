using System;
using HillCrew.V1;

namespace HillCrew.Host;

// The co-op Polaroid follows a child of the home truck at zero range.
// Give the stock controller an empty local target for this one Q session.
// Never move the original target or the truck. Rotation and zoom belong to
// the stock movement component as soon as it has received the initial view.
internal sealed class PhotoOrigin : IDisposable
{
    private readonly object camera,seat;
    private readonly Vec position,angles;
    private readonly long expires;
    private object anchor,original,source,controller;
    private bool entered,placed;

    private PhotoOrigin(object lens,object parent,Vec point,Vec turn,long deadline)
    {
        camera=lens; seat=parent; position=point; angles=turn; expires=deadline;
    }

    internal static PhotoOrigin Capture(object seat,long now)
    {
        try
        {
            var lens=Live.Get(Live.TypeOf("UnityEngine.Camera"),"main");
            var eye=Live.Get(lens,"transform");
            if(!Live.Alive(lens) || !Live.Alive(eye) ||
                !Live.TryPosition(Live.Get(eye,"position"),out var p) ||
                !Live.TryPosition(Live.Get(eye,"eulerAngles"),out var r)) return null;
            return new PhotoOrigin(lens,seat,p,r,now+1500);
        }
        catch(Exception) { return null; }
    }

    internal bool Update(long now)
    {
        try
        {
            var state=InstalledWheel.State();
            bool fixedEye=Live.Project(state,Live.TypeOf("Il2Cpp.StatePolaroidModeMenu"))!=null;
            if(!fixedEye && Live.Project(state,Live.TypeOf("Il2Cpp.StatePhotoModeMenu"))==null)
                return !entered && now<=expires && Live.Project(state,Live.TypeOf("Il2Cpp.StateGame"))!=null;
            entered=true;
            if(!Live.Alive(camera) || !Live.Same(camera,Live.Get(Live.TypeOf("UnityEngine.Camera"),"main")))
                return false;
            if(placed) return Live.Alive(anchor) && Live.Alive(controller) &&
                Live.Same(source,Live.Get(controller,"followTarget"));
            if(now>expires) return false;
            var manager=Live.Get(Live.TypeOf("Il2Cpp.FreeCameraManager"),"Instance");
            if(!Live.Alive(manager) || Live.Get(manager,"IsActive") is not true) return true;

            var motion=Live.Get(manager,"freeCameraMovement");
            var free=Live.Get(manager,"cmFreeLook");
            var pivot=Live.Get(motion,"transform");
            var eye=Live.Get(camera,"transform");
            var vehicle=Live.Get(motion,"carTransform");
            var follow=Live.Get(motion,"followTarget");
            // Only initialize the stock movement camera, never an arbitrary scene transform.
            if(!Live.Alive(motion) || !Live.Alive(free) || !Live.Alive(pivot) || !Live.Alive(eye) ||
                !Live.Same(free,Live.Get(motion,"cinemachineVirtualCamera")) ||
                !Live.Same(pivot,Live.Get(free,"transform")) || Live.Same(pivot,eye) ||
                Live.Same(vehicle,pivot) || Live.Same(follow,pivot) || Live.Same(vehicle,eye) || Live.Same(follow,eye))
                return false;
            var point=Live.Vector(position);
            var turn=Live.Vector(angles);
            if(fixedEye && !Live.Alive(follow)) return true;
            if(Live.Alive(follow))
            {
                anchor=Activator.CreateInstance(Live.TypeOf("UnityEngine.GameObject"),"HillCrew Photo Eye");
                source=Live.Get(anchor,"transform");
                if(!Live.Alive(source) || !Live.Set(source,"position",point) || !Live.Set(source,"eulerAngles",turn))
                    return false;
                if(seat!=null && (!Live.Alive(seat) || !Live.Invoke(source,"SetParent",out _,seat,true))) return false;
                original=follow;
                controller=motion;
                if(!Live.Invoke(motion,"SetFollowTarget",out _,source) ||
                    !Live.Same(source,Live.Get(motion,"followTarget"))) return false;
            }
            var pitch=MathF.IEEERemainder(angles.X,360f);
            var yaw=MathF.IEEERemainder(angles.Y,360f);
            if(!Live.Invoke(motion,"SetInternalRotation",out _,pitch,yaw) ||
                !Live.Set(pivot,"position",point) || !Live.Set(pivot,"eulerAngles",turn)) return false;
            // In some frames activation follows input and has already made
            // a Cinemachine pass. Avoid flashing the roof for that one frame.
            Live.Set(eye,"position",point);
            Live.Set(eye,"eulerAngles",turn);
            placed=true;
            return anchor!=null;
        }
        catch(Exception) { return false; }
    }

    public void Dispose()
    {
        try
        {
            // Close normally clears the follow target itself. Do not
            // overwrite a new owner if the menu handed off to another view.
            if(Live.Alive(controller) && Live.Alive(source) &&
                Live.Same(source,Live.Get(controller,"followTarget")))
                Live.Invoke(controller,"SetFollowTarget",out _,Live.Alive(original) ? original : null);
        }
        catch(Exception) { /* the UI may already have been retired */ }
        finally
        {
            try { if(Live.Alive(anchor)) Live.Call(Live.TypeOf("UnityEngine.Object"),"Destroy",anchor); }
            catch(Exception) { /* scene unloaded */ }
            anchor=original=controller=source=null;
        }
    }
}
