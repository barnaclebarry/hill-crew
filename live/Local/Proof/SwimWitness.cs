using System;
using System.Collections;
using System.IO;
using System.Text.Json;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Observe the last RenderView callback used for an existing Aim photograph.
// A visible skinned renderer can be underwater or behind a bank. Check the
// projected head and the solid sightlines independently on this same frame.
internal static class SwimWitness
{
    private static bool armed;

    // A release acknowledgement records queuing. Check the applied devices on
    // both clients after returning to the trucks. Never record individual keys.
    internal static bool? Released(Keyboard keys,Vector2 delta)
    {
        if (!armed) return null;
        var mouse=Mouse.current;
        return keys!=null && keys.added && keys.enabled && mouse!=null && mouse.added && mouse.enabled &&
            delta.sqrMagnitude<.001f && !keys.eKey.isPressed && !keys.leftCtrlKey.isPressed &&
            !keys.homeKey.isPressed && !keys.leftShiftKey.isPressed && !keys.wKey.isPressed;
    }

    // A boulder can hide a treading swimmer even at 3.6 m. Suggest a short
    // walk along the bank only after an obstructed photograph. Measure actual
    // standing room at intervals smaller than a boot radius, plus one beyond
    // the destination for the last key tap. A prediction never counts as proof.
    private static object Sidestep(WalkerModule walker,Vector3 eye,Vector3 head,float water)
    {
        if (Live.Get(walker,"ground") is not IFootGround ground ||
            Live.Get(Live.Get(walker,"port"),"controller") is not CharacterController body ||
            body==null || !body.enabled || !body.gameObject.activeInHierarchy) return null;
        var start=body.transform.position;
        var toward=head-start;
        toward.y=0;
        if (toward.magnitude is <1.4f or >5.2f) return null;
        toward=toward.normalized;
        var side=new Vector3(-toward.z,0,toward.x);
        int best=12;
        object step=null;
        foreach (float angle in new[]{0f,-.45f,.45f,-1f,1f})
        foreach (int sign in new[]{1,-1})
        {
            var stride=(side*sign+toward*angle).normalized*.22f;
            var feet=start;
            bool open=false;
            for (int n=1;n<best;n++)
            {
                var next=feet+stride;
                if (!ground.TryFloor(RoofTrial.World(next),out var floor) ||
                    !(floor.NormalY>=.75f && floor.WaterDepth<=1 && water-floor.Height<=1) ||
                    MathF.Abs(floor.Height-feet.y)>.22f) break;
                next.y=floor.Height;
                if (!ground.CanStand(RoofTrial.World(next),ExitSolver.Radius,ExitSolver.Height)) break;
                if (open)
                {
                    step=new {start=At(start),target=At(feet),samples=n};
                    best=n;
                    break;
                }
                feet=next;
                var from=feet+(eye-start);
                if (n<2 || Vector3.Distance(from,head) is <1.8f or >4.8f) continue;
                var margin=Vector3.Cross(Vector3.up,head-from).normalized*.28f;
                bool Clear(Vector3 p) => !Physics.Linecast(from,p,~(1<<2),QueryTriggerInteraction.Ignore);
                open=Clear(head) && Clear(head-margin) && Clear(head+margin);
            }
        }
        return step;
    }

    internal static void Observe(string file,GameSession session,CrewState eye,int frame,long ms)
    {
        var dir=Path.GetDirectoryName(file);
        var marker=Path.Combine(dir,"swim-witness");
        if (!File.Exists(marker) || new FileInfo(marker).Length is <4 or >5) return;
        var role=File.ReadAllText(marker);
        if (role is not ("Host" or "Guest") ||
            !File.Exists(Path.Combine(dir,"live")) || File.Exists(Path.Combine(dir,"stop")) ||
            File.Exists(Path.Combine(dir,"far-bank")) || File.ReadAllText(Path.Combine(dir,"mode.txt"))!="Controls" ||
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is <0 or >20 ||
            !session.Scripted || session.Paused || !session.FirstPerson) return;
        armed=true;
        if (!Path.GetFileName(file).StartsWith(role+".view.",StringComparison.Ordinal) ||
            session.Host.Module<WalkerModule>() is not { } walker || !walker.Grounded ||
            Live.Get(walker,"actors") is not IDictionary actors || actors.Count!=2 ||
            Live.Get(Live.Get(Live.Get(walker,"port"),"view"),"models") is not IDictionary models) return;
        foreach (DictionaryEntry actor in actors)
        {
            if (Live.Get(actor.Value,"State") is not CrewState other || other.Player==eye.Player ||
                other.Mode!=Mode.Walking || other.Seat!=-1 ||
                !walker.TryGetHuman(other.Player,out var rig) || rig.Water!=WaterMotion.Swimming ||
                Live.Get(actor.Value,"WalkFeet") is not Vec feet || !walker.TryWaterSurface(feet,out float water) ||
                models[other.Player] is not object model ||
                Live.Get(model,"Bones") is not object[] bones || bones.Length!=55 ||
                bones[4] is not Transform head || head==null ||
                Live.Get(model,"Skins") is not object[] skins || skins.Length!=4) continue;
            var camera=Camera.main;
            var origin=camera.transform.position;
            var center=head.position;
            float range=Vector3.Distance(origin,center);
            if (range>8) continue;
            int mask=0;
            for (int i=0;i<skins.Length;i++)
                if (skins[i] is SkinnedMeshRenderer skin && skin!=null && skin.enabled &&
                    skin.gameObject.activeInHierarchy && skin.shadowCastingMode!=ShadowCastingMode.ShadowsOnly &&
                    skin.sharedMaterial?.shader?.isSupported==true && (camera.cullingMask&(1<<skin.gameObject.layer))!=0 &&
                    skin.isVisible) mask|=1<<i;

            // The authored face is just over 20 cm across the cheeks.
            var left=head.TransformPoint(-.10f,0,0);
            var right=head.TransformPoint(.10f,0,0);
            Vector3 Project(Vector3 p) => camera.WorldToScreenPoint(p);
            bool Clear(Vector3 p) => !Physics.Linecast(origin,p,~(1<<2),QueryTriggerInteraction.Ignore);
            bool clear=Clear(center) && Clear(left) && Clear(right);
            var receipt=new
            {
                run=Path.GetFileName(dir),pid=Environment.ProcessId,frame,ms,role,
                observer=eye.Player,home=eye.Home.NetworkId,generation=eye.Home.Generation,
                swimmer=other.Player,truck=other.Home.NetworkId,incarnation=other.Home.Generation,
                origin=At(origin),head=At(center),water,range,mask,rig.SurfaceY,
                facing=Vector3.Dot(head.forward,(origin-center).normalized),
                pixels=At(Project(center)),left=At(Project(left)),right=At(Project(right)),
                clear,step=!clear && Vector3.Dot(camera.transform.forward,(center-origin).normalized)>.93f
                    ? Sidestep(walker,origin,center,water) : null,
                width=Screen.width,height=Screen.height
            };
            File.WriteAllText(file+".sight.json",JsonSerializer.Serialize(receipt));
        }
    }
}
