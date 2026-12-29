using System;
using System.Collections;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.Rendering;

namespace HillCrew.Local;

// Read the actual skinned transforms on each client. Capture the release,
// airborne turn, first ground contact, quiet pose, half-rise and accepted
// stance from both sides. Renderer masks do not establish camera visibility.
internal static class RagdollFrames
{
    // Hip, chest, head. Then shoulder, elbow, wrist, thigh, knee, ankle
    // for the left and right sides. Match the mass model in BodyMass.
    private static readonly int[] Slots = { 0,2,4, 18,19,20,12,13,14, 21,22,23,15,16,17 };
    private static Vec World(Vector3 v) => new(v.x,v.y,v.z);

    // FieldProof polls in Update. At that point the camera may still be
    // using the previous frame's clearance. Return this frame's final pose
    // on the next poll, matched by frame number. Keep just one request.
    private static GameSession pending;
    private static int subject,requested=-1;
    private static object rendered;

    internal static void Reset()
    {
        pending=null;
        rendered=null;
        requested=-1;
    }

    internal static void Render()
    {
        if(pending==null) return;
        if(Time.frameCount!=requested) { pending=null; return; }
        // A late fallback can precede the stock Cinemachine callback.
        // Prefer the last pass in the requested frame.
        rendered=Read(pending,subject);
    }

    internal static object Sample(GameSession session,int player)
    {
        object prior=rendered;
        Reset();
        if(session?.Host?.Complete!=true || !session.Scripted) return null;
        subject=player;
        requested=Time.frameCount;
        pending=session;
        try
        {
            // Exposure is sampled in Update. Record its mask and lens here
            // too, without attributing these to the subsequent render.
            var walker=session.Host.Module<WalkerModule>();
            if(Live.Get(Live.Get(Live.Get(walker,"port"),"view"),"models") is not IDictionary models ||
                models[player] is not object model || Live.Get(model,"Skins") is not object[] skins ||
                skins.Length!=4) return null;
            bool local=player==session.Host.Bus.Current.Me;
            var view=local ? Live.Get(Live.Get(session.Host.Module<SeatModule>(),"runtime"),"walk") : null;
            var (drawn,shadow)=Masks(skins);
            // ScreenCapture is requested in this Update. The render receipt
            // above belongs to an earlier frame and cannot time the shutter.
            TerrainPictures.Flight? photo=null;
            if (walker.TryGetHuman(player,out var rig) && Live.Get(rig,"RecoveryWeight") is float rise &&
                Live.Get(rig,"Falling") is bool falling)
            {
                var pose=walker.Falling(player);
                if (!pose.HasValue || pose.Value.Player==player)
                    photo=new(requested,player,pose?.Id??0,pose?.Step??0,falling,pose?.Supported??false,rise);
            }
            return new {player,local,frame=requested,drawn,shadow,render=prior,photo,
                preferredEye=local ? Live.Get(view,"FirstPerson") : false,
                pullback=local ? Live.Get(view,"fallBlend") : 0f,
                eye=Live.Get(model,"EyeView") as bool?,covered=Live.Get(model,"BodyHidden") as bool?,
                inside=Live.Get(model,"ImpactInside") as bool?};
        }
        catch(Exception) { return null; }
    }

    private static (int,int) Masks(object[] skins)
    {
        int drawn=0,shadow=0;
        for(int i=0;i<skins.Length;++i)
        {
            var skin=(SkinnedMeshRenderer)skins[i];
            if(!skin.enabled || !skin.gameObject.activeInHierarchy) continue;
            if(skin.shadowCastingMode!=ShadowCastingMode.ShadowsOnly) drawn|=1<<i;
            if(skin.shadowCastingMode!=ShadowCastingMode.Off) shadow|=1<<i;
        }
        return (drawn,shadow);
    }

    // isVisible and the frustum alone accepted a rider completely
    // hidden behind the bank. Recheck the actual camera independently
    // on the shutter request and again on the final rendered frame.
    internal static bool InSight(Camera camera,Vec head,Vec hip)
    {
        const int mask=~(1<<2);
        var eye=camera.transform.position;
        var top=RoofTrial.V(head);
        var basePoint=RoofTrial.V(hip);
        bool Clear(Vector3 p)
        {
            var uv=camera.WorldToViewportPoint(p);
            return uv.z>camera.nearClipPlane && uv.z<camera.farClipPlane &&
                uv.x is >=0 and <=1 && uv.y is >=0 and <=1 &&
                !Physics.Linecast(eye,p,mask,QueryTriggerInteraction.Ignore);
        }
        return !Physics.CheckSphere(eye,.025f,mask,QueryTriggerInteraction.Ignore) &&
            Clear(top) && Clear(basePoint) && Clear(Vector3.Lerp(basePoint,top,.5f));
    }

    private static object Read(GameSession session,int player)
    {
        try
        {
            if (session?.Host?.Complete != true || !session.Scripted ||
                session.Host.Module<WalkerModule>() is not { } walker ||
                !walker.TryGetHuman(player,out var rig) ||
                Live.Get(Live.Get(Live.Get(walker,"port"),"view"),"models") is not IDictionary models ||
                models[player] is not object model || Live.Get(model,"Bones") is not object[] bones ||
                bones.Length != 55 || Live.Get(model,"Skins") is not object[] skins || skins.Length != 4)
                return null;
            var positions = new Vec[Slots.Length];
            float error = 0;
            for (int i=0; i<Slots.Length; ++i)
            {
                if (bones[Slots[i]] is not Transform t || t == null) return null;
                positions[i] = World(t.position);
            }
            void Segment(int i,float target)
            {
                var a = positions[i];
                var b = positions[i+1];
                float x = a.X-b.X, y = a.Y-b.Y, z = a.Z-b.Z;
                error = MathF.Max(error,MathF.Abs(MathF.Sqrt(x*x+y*y+z*z)-target));
            }
            for (int i=3; i<=9; i+=6)
            {
                Segment(i,.302f); Segment(i+1,.288f);
                Segment(i+3,.424f); Segment(i+4,.401f);
            }
            var (drawn,shadow)=Masks(skins);
            var camera = Camera.main;
            var frame = session.Host.Bus.Current;
            bool local=player==frame.Me;
            var view=local ? Live.Get(Live.Get(session.Host.Module<SeatModule>(),"runtime"),"walk") : null;
            if(camera==null || SkinBindingTrial.Read(rig,model,skins) is not { } skinFit ||
                Live.Get(rig,"RecoveryWeight") is not float rise) return null;
            // A remote correction can move the solver after Falling() cached
            // its fixed step. Read its current hip without advancing physics.
            bool falling=Live.Get(rig,"Falling") is true;
            var pose=walker.Falling(player);
            if(pose is FallSample flight)
            {
                if(walker.FallRig==null || !walker.FallRig.TrySample(player,flight.Id,out var actual)) return null;
                pose=actual;
            }
            var uv=camera.WorldToViewportPoint(RoofTrial.V(positions[0]));
            var body=(SkinnedMeshRenderer)skins[1];
            bool projected=(drawn&2)!=0 && (camera.cullingMask & (1<<body.gameObject.layer))!=0 &&
                body.isVisible && uv.z>camera.nearClipPlane && uv.z<camera.farClipPlane &&
                uv.x is >=0 and <=1 && uv.y is >=0 and <=1;
            bool framed=projected && InSight(camera,positions[2],positions[0]);
            return new
            {
                player, local, frame=Time.frameCount, ms=frame.NowMs,
                pose, falling,
                rise, grip=Live.Get(rig,"GripWeight"), deck=Live.Get(rig,"OnDeck"),
                projected, framed, driftMm=skinFit.DriftMm,
                landing=!falling && pose==null && rise==0 ? ImpactTrial.Landing(walker,skinFit) : null,
                preferredEye=local ? Live.Get(view,"FirstPerson") : false,
                pullback=local ? Live.Get(view,"fallBlend") : 0f,
                rig.Seated, rig.Crouched, rig.Airborne, positions, maxLinkMm=MathF.Round(error*1000,2),
                drawn, shadow, eye=Live.Get(model,"EyeView") as bool?,
                requestedEye=Live.Get(model,"RequestedEye") as bool?,
                covered=Live.Get(model,"BodyHidden") as bool?,
                inside=Live.Get(model,"ImpactInside") as bool?,
                cameraRoll=camera.transform.eulerAngles.z,
                cameraUp=World(camera.transform.up),cameraPosition=World(camera.transform.position)
            };
        }
        catch (Exception) { return null; }
    }
}
