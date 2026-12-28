using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.Rendering;

namespace HillCrew.Local;

// Local field observer only. No game input or changes to the actor. Sampling
// a transform alone cannot detect reversed bind matrices or a frozen skin.
internal static class CharacterTrial
{
    private const int MaxStages=9;
    private readonly record struct Bake(int Frame,float Glove,float Boot);
    private static readonly Dictionary<(int Player,string Phase),Bake> bakes=new();
    private static readonly HashSet<string> pictures=new(StringComparer.Ordinal);
    private static readonly HashSet<string> requested=new(StringComparer.Ordinal);
    private static string pending;
    private static double changed;

    private static Vector3 Point(Vec v)=>new(v.X,v.Y,v.Z);

    private static string Phase(HumanRig human,WalkerModule walkers,int me)
    {
        if(human.Seated) return "Seat";
        if(human.Airborne) return "Air";
        if(Live.Get(human,"reaching") is float reach && reach is >.15f and <.30f) return "Reach";
        if(human.Carrying && Live.Get(human,"carried") is float hold && hold>.95f) return "Hook";
        if(Live.Get(human,"raised") is float remote && remote>.96f) return "Remote";
        if(human.Player==me)
        {
            if(Live.Get(walkers,"view") is ValueTuple<float,bool,bool> view && !view.Item2) return "Third";
            if(Live.Get(Live.Get(walkers,"motor"),"Pose") is HillCrew.V1.Pose pose &&
                pose.Player==me && pose.SpeedMps>1 && Live.Get(human,"gait") is float gait && gait>.79f)
                return pose.SpeedMps>3 ? "Sprint":"Walk";
        }
        return "Idle";
    }

    // The first row of each boot sole has a toe vertex 126 mm forward and
    // 2 mm above its sole reference. Finger tips have a rounded 5 mm cap.
    private static Vector3 Toe(RigContact sole)
    {
        var q=sole.Rotation;
        return Point(sole.World)+new Quaternion(q.X,q.Y,q.Z,q.W)*new Vector3(0,.002f,.126f);
    }

    private static float Surface(SkinnedMeshRenderer skin,Mesh mesh,Vector3 first,Vector3 second)
    {
        skin.BakeMesh(mesh,false);
        if(mesh.vertexCount!=skin.sharedMesh.vertexCount || mesh.vertexCount==0) return -1;
        var basis=skin.transform;
        first=basis.InverseTransformPoint(first);
        second=basis.InverseTransformPoint(second);
        var vertices=mesh.vertices;
        float a=100,b=100;
        for(int i=0;i<vertices.Length;i++)
        {
            var v=vertices[i];
            a=MathF.Min(a,(v-first).sqrMagnitude);
            b=MathF.Min(b,(v-second).sqrMagnitude);
        }
        return MathF.Sqrt(MathF.Max(a,b))*1000;
    }

    private static Bake Inspect(HumanRig human,string stage,object[] skins)
    {
        var key=(human.Player,stage);
        if(bakes.TryGetValue(key,out var known)) return known;
        if(bakes.Count>=2*MaxStages) return new(0,-1,-1);
        var result=new Bake(Time.frameCount,-1,-1);
        var mesh=new Mesh();
        try
        {
            float hand=Surface((SkinnedMeshRenderer)skins[3],mesh,
                Point(human.RightThumbPad.World),Point(human.RightIndexPad.World));
            float boots=Surface((SkinnedMeshRenderer)skins[1],mesh,Toe(human.LeftBoot),Toe(human.RightBoot));
            if(float.IsFinite(hand+boots)) result=new(Time.frameCount,hand,boots);
        }
        catch(Exception) { /* A missing surface must fail the observation, never the field session. */ }
        finally { UnityEngine.Object.Destroy(mesh); }
        bakes.Add(key,result);
        return result;
    }

    internal static object Sample(GameSession active,int player)
    {
        try
        {
            var walkers=active?.Host?.Module<WalkerModule>();
            if(walkers==null || !walkers.TryGetHuman(player,out var human) ||
                Live.Get(Live.Get(Live.Get(walkers,"port"),"view"),"models") is not IDictionary models ||
                models[player] is not object model || Live.Get(model,"Skins") is not object[] skins ||
                skins.Length!=4 || Live.Get(model,"Bones") is not object[] bones || bones.Length!=55 ||
                bones[0] is not Transform hip || hip==null || bones[^1] is not Transform grip || grip==null ||
                Live.Get(model,"Material") is not Material material || material==null ||
                Live.Get(model,"Atlas") is not Texture2D atlas || atlas==null) return null;
            var stage=Phase(human,walkers,active.Host.Bus.Current.Me);
            // One bit per physical skin, in order head, coat and legs,
            // sleeves, gloves. The camera mask excludes shadow-only draws.
            int mask=0,shadowMask=0,shadowsOnly=0,vertices=0,faces=0;
            bool healthy=material.shader!=null && material.shader.isSupported &&
                Live.Same(material.mainTexture,atlas) && atlas.filterMode==FilterMode.Point;
            for(int i=0;i<skins.Length;i++)
            {
                if(skins[i] is not SkinnedMeshRenderer skin || skin==null || skin.sharedMesh==null) return null;
                if(skin.enabled && skin.gameObject.activeInHierarchy)
                {
                    var mode=skin.shadowCastingMode;
                    if(mode!=ShadowCastingMode.Off) shadowMask|=1<<i;
                    if(mode==ShadowCastingMode.ShadowsOnly) shadowsOnly|=1<<i;
                    else mask|=1<<i;
                }
                var mesh=skin.sharedMesh;
                vertices+=mesh.vertexCount;
                faces+=(int)mesh.GetIndexCount(0)/3;
                healthy &= Live.Same(skin.rootBone,hip) && Live.Same(skin.sharedMaterial,material) &&
                    skin.quality==SkinQuality.Bone2 && skin.updateWhenOffscreen;
            }
            var inspected=human.Seated?default:Inspect(human,stage,skins);
            float Error(Transform joint,Vec expected)=>Vector3.Distance(joint.position,Point(expected))*1000;
            float stride=hip.InverseTransformPoint(((Transform)bones[14]).position).z-
                hip.InverseTransformPoint(((Transform)bones[17]).position).z;
            float sleeve=hip.InverseTransformPoint(((Transform)bones[20]).position).z;
            float error=MathF.Max(Error(hip,human.Pelvis.World),Error(grip,human.CarryDisplay.World));
            if(!float.IsFinite(stride+sleeve+error)) return null;
            return new
            {
                frame=Time.frameCount,player,stage,first=Live.Get(model,"EyeView") is true,
                seated=human.Seated,crouched=human.Crouched,crouch=MathF.Round(human.Crouch,3),
                leftSoleY=human.LeftBoot.World.Y,rightSoleY=human.RightBoot.World.Y,
                mask,shadowMask,shadowsOnly,healthy,vertices,faces,joints=bones.Length,driftMm=error,
                strideMm=(int)Math.Round(1000*stride),sleeveMm=(int)Math.Round(1000*sleeve),
                bakeFrame=inspected.Frame,gloveMm=inspected.Glove,bootMm=inspected.Boot
            };
        }
        catch(Exception) { return null; }
    }

    // Only the supervised Controls route may request an additional frame.
    // The bounded list cannot be used to name an arbitrary output file.
    internal static bool Shot(string request,GameSession active,string stage)
    {
        if(stage is not ("BeforeQ" or "QOpen" or "QSockets" or "QPoints" or "QTools" or "QClosed" or
            "BFirst" or "BThird" or "Low" or "LowHook" or "LowRemote" or "Crouch" or "CrouchHook" or
            "CrouchRemote" or "CrouchBlocked" or "Rising" or "Jump" or "Reach" or "Gate" or "Clip" or
            "Cancel" or "Regrab" or "PartnerHook" or "PartnerCrouch" or "PartnerSeat" or "PartnerSun" or
            "PartnerNight" or "Seat" or "FailedExit" or "Reboard" or "Lamp" or "SeatLamp" or
            "PartnerLamp" or "PartnerSeatLamp" or "PassengerMap")) return false;
        try
        {
            if(active?.Host?.Complete!=true || active.Paused || !active.Scripted) return false;
            if(requested.Contains(stage)) return true;
            if(!Save(request,stage)) return false;
            requested.Add(stage);
            return true;
        }
        catch(Exception) { return false; }
    }

    private static bool Save(string request,string stage)
    {
        if(Path.GetFileName(request) is not ("Host.view" or "Guest.view")) return false;
        var run=Path.GetDirectoryName(request);
        var watch=Path.Combine(run,"watch");
        if(!File.Exists(Path.Combine(run,"live")) || File.Exists(Path.Combine(run,"stop")) ||
            !File.Exists(watch) || (DateTime.UtcNow-File.GetLastWriteTimeUtc(watch)).TotalSeconds is <0 or >60 ||
            File.ReadAllText(Path.Combine(run,"mode.txt")).Trim()!="Controls") return false;
        string file=Path.ChangeExtension(request,".character."+stage+".png");
        if(!File.Exists(file)) ScreenCapture.CaptureScreenshot(file);
        return true;
    }

    // At most nine automatic captures, without polling files between poses.
    internal static void Capture(string request,GameSession active)
    {
        try
        {
            if(pictures.Count>=MaxStages || active?.Host?.Complete!=true || active.Paused || !active.Scripted) return;
            int me=active.Host.Bus.Current.Me;
            var walkers=active.Host.Module<WalkerModule>();
            if(walkers==null || !walkers.TryGetHuman(me,out var human)) return;
            string stage=active.Swimming ? (active.FirstPerson ? "WaterEye" : "WaterFollow")
                : Phase(human,walkers,me);
            // The first follow frame is still inside the avatar. Wait for
            // the camera to pull back and for the wrist to finish the draw.
            // Keep short phases such as a pickup within the contact window.
            double now=Time.realtimeSinceStartupAsDouble;
            if(stage!=pending) { pending=stage; changed=now; return; }
            if(pictures.Contains(stage)) return;
            double settle=stage switch
            {
                "WaterFollow"=>.48, "WaterEye"=>.25,
                "Third"=>.39, "Hook"=>.16, "Remote"=>.14, "Reach"=>.036,
                "Air"=>.17, "Walk" or "Sprint"=>.072, _=>.12
            };
            if(now-changed<settle || !pictures.Add(stage) || requested.Contains(stage)) return;
            Save(request,stage);
        }
        catch(Exception) { /* Optional pictures never interrupt a running trial. */ }
    }
}
