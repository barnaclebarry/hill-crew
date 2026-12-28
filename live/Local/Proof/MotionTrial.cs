using System;
using System.Collections;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HillCrew.Local;

// Passive, opt-in field observation. Only the locally owned capsule, visible
// model and physical Unity controls supply evidence of the move.
internal static class MotionTrial
{
    private static Vector3 Position(Vec v) => new(v.X,v.Y,v.Z);

    internal static object Sample(FusionPlayer player,GameSession active)
    {
        var actor=player?.Object;
        var host=active?.Host;
        var walker=host?.Module<WalkerModule>();
        var keys=Keyboard.current;
        var camera=Camera.main;
        if (actor==null || !actor.IsValid || !actor.HasInputAuthority || walker==null ||
            !Live.Same(actor.Runner,active.Runner) || keys==null || !keys.added || !keys.enabled ||
            camera==null) return null;
        int owner=actor.InputAuthority.RawEncoded;
        if (owner!=host.Bus.Current.Me || !walker.TryGetHuman(owner,out var human) || human.Seated ||
            Live.Get(walker,"view") is not ValueTuple<float,bool,bool> view ||
            Live.Get(Live.Get(walker,"motor"),"Pose") is not HillCrew.V1.Pose pose || pose.Player!=owner)
            return null;

        var port=Live.Get(walker,"port");
        var controller=Live.Get(port,"controller") as CharacterController;
        if (controller==null || !controller.enabled || !controller.gameObject.activeInHierarchy ||
            Live.Get(Live.Get(port,"view"),"models") is not IDictionary models ||
            Live.Get(models[owner],"Bones") is not object[] pieces || pieces.Length!=55 ||
            pieces[0] is not Transform hip || hip==null ||
            pieces[^1] is not Transform glove || glove==null ||
            Live.Get(models[owner],"Skins") is not object[] skins || skins.Length!=4 ||
            skins[3] is not Renderer hand || hand==null || !hand.gameObject.activeInHierarchy ||
            Live.Get(models[owner],"UpperBody") is not IList upper || upper.Count==0)
            return null;
        int hidden=0;
        foreach (var item in upper)
        {
            if (item is not Renderer part || part==null || !part.gameObject.activeInHierarchy) return null;
            if (part.enabled && part.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) hidden++;
            else if (!part.enabled) return null;
        }
        var p=controller.transform.position;
        return new
        {
            frame=Time.frameCount, time=Time.timeAsDouble, owner, truck=actor.Id.Raw,
            x=p.x, y=p.y, z=p.z, speed=pose.SpeedMps, grounded=walker.Grounded,
            airborne=human.Airborne, carrying=human.Carrying,
            bodyYaw=hip.eulerAngles.y, viewYaw=view.Item1, cameraYaw=camera.transform.eulerAngles.y,
            firstPerson=view.Item2, upperHidden=hidden==upper.Count, upperVisible=hidden==0,
            gloveEnabled=hand.enabled && glove.gameObject.activeInHierarchy,
            handError=Vector3.Distance(glove.position,Position(human.CarryDisplay.World)),
            poseError=Vector3.Distance(p,Position(pose.Position)),
            input=new
            {
                x=(keys.dKey.isPressed ? 1 : 0)-(keys.aKey.isPressed ? 1 : 0),
                z=(keys.wKey.isPressed ? 1 : 0)-(keys.sKey.isPressed ? 1 : 0),
                sprint=keys.leftShiftKey.isPressed, jump=keys.spaceKey.isPressed
            }
        };
    }
}
