using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// Check the skinned rig Unity actually received. A healthy palette and an
// enabled renderer alone cannot detect a detached or stale avatar.
internal readonly record struct SkinBindingTrial(float DriftMm,Vec Left,Vec Right)
{
    internal static SkinBindingTrial? Read(HumanRig rig,object model,object[] skins)
    {
        if(Live.Get(model,"Bones") is not object[] bones || bones.Length!=55 ||
            bones[0] is not Transform hip || hip==null || !hip.gameObject.activeInHierarchy ||
            Live.Get(model,"Material") is not Material material || material==null ||
            Live.Get(model,"Atlas") is not Texture2D atlas || atlas==null ||
            !Live.Same(material.mainTexture,atlas) || atlas.filterMode!=FilterMode.Point ||
            material.shader==null || !material.shader.isSupported || skins.Length!=4) return null;
        foreach(var raw in skins)
            if(raw is not SkinnedMeshRenderer skin || skin==null || skin.sharedMesh==null ||
                !Live.Same(skin.rootBone,hip) || !Live.Same(skin.sharedMaterial,material) ||
                !skin.updateWhenOffscreen || skin.quality!=SkinQuality.Bone2) return null;

        float error=0;
        Vec Check(int index,Vec expected,bool boot=false)
        {
            var bone=(Transform)bones[index];
            // Same sole reference as Leg and RefreshContacts, transformed
            // independently through the live ankle (including rotation).
            var p=boot ? bone.TransformPoint(0,-.10f,.045f) : bone.position;
            error=MathF.Max(error,Vector3.Distance(p,RoofTrial.V(expected)));
            return new(p.x,p.y,p.z);
        }
        Check(0,rig.Pelvis.World);
        Check(20,rig.LeftWrist.World);
        Check(23,rig.RightWrist.World);
        var left=Check(14,rig.LeftBoot.World,true);
        var right=Check(17,rig.RightBoot.World,true);
        return float.IsFinite(error) ? new(MathF.Round(error*1000,3),left,right) : null;
    }
}
