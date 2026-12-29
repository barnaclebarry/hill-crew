using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.RoofTrial;

namespace HillCrew.Local;

// Only the supervised roof-edge trial observes the final camera. Update
// requests a single render, collected by frame on the following sample.
internal static class GripPresentation
{
    private static string file;
    private static int shot,requested;
    private static GameSession pending;
    private static GripTrial.Actor actor;
    private static Vec anchor,normal;
    private static object rendered;

    internal static void Configure(string path,bool enabled)
    {
        file=enabled ? path : null;
        shot=0;
        Clear();
    }

    private static void Clear()
    {
        pending=null;
        actor=default;
        rendered=null;
        requested=-1;
    }

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        if (file==null) return;
        records.Add(bus.On<RenderView>(_=>Render()));
        records.Add(bus.On<MemberLeft>(_=>Clear()));
        records.Add(bus.On<Reset>(_=>Clear()));
    }

    internal static object Read(GameSession session,GripTrial.Actor a,bool resolved,Vec point,Vec outward)
    {
        if (file==null) return null;
        var prior=rendered;
        Clear();
        if (resolved && a.Pose.Hanging && a.Pose.Grip.Part==GripPart.RoofEdge &&
            RiderLoadTrial.Enabled && session.Scripted && !session.Paused && FieldSaves.Selected)
        {
            pending=session;
            requested=Time.frameCount;
            actor=a;
            anchor=point;
            normal=outward;
        }
        return prior;
    }

    private static void Render()
    {
        if (pending==null || Time.frameCount!=requested) return;
        try { rendered=Measure(); }
        catch (Exception e) { rendered=new {frame=requested,issue=e.GetBaseException().GetType().Name}; }
    }

    private static void Picture()
    {
        if (shot!=0 || Path.GetFileName(file)!="Guest.view") return;
        var dir=Path.GetDirectoryName(file);
        string Local(string name)=>Path.Combine(dir,name);
        if (!File.Exists(Local("live")) || File.Exists(Local("stop")) ||
            File.ReadAllText(Local("mode.txt"))!="Controls" || File.ReadAllText(Local("grip-hang"))!="Host" ||
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Local("watch"))).TotalSeconds is <0 or >20 ||
            File.Exists(file+".Hang.png")) return;
        ScreenCapture.CaptureScreenshot(file+".Hang.png");
        shot=requested;
    }

    private static object Measure()
    {
        var grip=actor.Pose.Grip;
        int id=actor.Pose.Player;
        var camera=Camera.main;
        if (pending.Host?.Complete!=true || pending.Paused || !pending.Scripted || camera==null ||
            pending.Host.Bus.FindTruck(grip.Truck) is not VehicleBase car || car==null || car.cachedRigidbody==null ||
            RiderPoseTrial.ReadSkin(actor.Walker,id) is not { } skin ||
            Live.Get(Live.Get(Live.Get(actor.Walker,"port"),"view"),"models") is not IDictionary models ||
            models[id] is not object model || Live.Get(model,"Skins") is not object[] skins ||
            SkinBindingTrial.Read(actor.Rig,model,skins) is not { } fit ||
            Live.Get(actor.Rig,"GripWeight") is not float weight) return null;
        var body=car.cachedRigidbody;
        var up=body.rotation*Vector3.up;
        var n=V(normal).normalized;
        var outside=(n-up*Vector3.Dot(up,n)).normalized;
        var across=new Vector3(-n.z,0,n.x).normalized;
        var eye=camera.transform.position;
        var feet=V(actor.Feet);
        var glove=(SkinnedMeshRenderer)skins[3];
        bool visible=glove.isVisible && (camera.cullingMask&(1<<glove.gameObject.layer))!=0;
        Transform Bone(int i)=>(Transform)skin.Bones[i];
        const int mask=~(1<<2);

        // The solver uses one approved anchor. Independently re-probe the
        // real truck beside each rendered glove, including the roof return.
        object Side(int sign,Vector3 palm,Vec boot)
        {
            var target=V(anchor)+across*(sign*.17f);
            if (!Physics.Raycast(target+n*.24f,-n,out var face,.32f,mask,QueryTriggerInteraction.Ignore) ||
                !Live.Same(face.rigidbody,body) ||
                !Physics.Raycast(target-outside*.065f+up*.16f,-up,out var cap,.22f,mask,QueryTriggerInteraction.Ignore) ||
                !Live.Same(cap.rigidbody,body) || Vector3.Dot(cap.normal,up)<.80f) return null;
            var wrist=Bone(sign<0?20:23).position;
            var middle=Bone(sign<0?32:47).TransformPoint(0,-.021f,0);
            var thumb=Bone(sign<0?26:41).TransformPoint(0,-.026f,0);
            var uv=camera.WorldToViewportPoint(palm);
            var sole=V(boot);
            return new
            {
                palm=FieldSurvey.At(palm),palmGap=Vector3.Distance(palm,target),faceGap=Vector3.Distance(palm,face.point),
                capRise=Vector3.Dot(cap.point-target,up),tip=Vector3.Dot(middle-cap.point,cap.normal),
                outside=Vector3.Dot(thumb-face.point,face.normal),
                raised=sole.y-feet.y,back=Vector3.Dot(sole-feet,new Vector3(n.x,0,n.z).normalized),
                free=!Physics.CheckSphere(sole,.045f,mask,QueryTriggerInteraction.Ignore),
                clear=!Physics.Linecast(eye,wrist,mask,QueryTriggerInteraction.Ignore),uv=FieldSurvey.At(uv)
            };
        }
        var left=Side(-1,skin.Left,fit.Left);
        var right=Side(1,skin.Right,fit.Right);
        if (actor.Local && visible && skin.First && weight==1 && left!=null && right!=null) Picture();
        return new
        {
            frame=requested,player=id,local=actor.Local,truck=grip.Truck.NetworkId,generation=grip.Truck.Generation,
            first=skin.First,mask=skin.Mask,shadow=skin.Shadow,weight,hang=Live.Get(actor.Rig,"Hanging"),
            visible,fit.DriftMm,left,right,shot=shot==requested,
            eye=FieldSurvey.At(eye),forward=FieldSurvey.At(camera.transform.forward),
            eyeGap=Vector3.Distance(eye,feet+Vector3.up*1.55f),roll=Mathf.DeltaAngle(0,camera.transform.eulerAngles.z)
        };
    }
}
