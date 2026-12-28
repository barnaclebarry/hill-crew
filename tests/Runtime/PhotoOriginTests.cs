using HillCrew.Host;
using Il2Cpp;
using UnityEngine;
using States = Il2CppFunCore.Managers.GameStateManager;

namespace Il2Cpp
{
    public sealed class FreeCameraManager
    {
        public static FreeCameraManager Instance;
        public bool IsActive;
        public readonly FreeCameraMovement freeCameraMovement=new();
        public PhotoLens cmFreeLook=>freeCameraMovement.Camera;
    }
    public sealed class PhotoLens { public Transform transform; }
    public sealed class FreeCameraMovement
    {
        public readonly PhotoLens Camera=new();
        public PhotoLens cinemachineVirtualCamera;
        public Transform transform=new(),carTransform=new(),followTarget;
        public float currentYaw,currentPitch;
        public int adjustments;
        public FreeCameraMovement()
        {
            Camera.transform=transform;
            cinemachineVirtualCamera=Camera;
        }
        public void SetFollowTarget(Transform t) => followTarget=t;
        public void SetInternalRotation(float pitch,float yaw)
        {
            ++adjustments;
            currentPitch=pitch;
            currentYaw=yaw;
        }
    }
}

internal static partial class Program
{
    private static void PhotoOriginTests()
    {
        var oldCamera=Camera.main;
        var oldState=States.Instance.Top;
        var oldManager=FreeCameraManager.Instance;
        try
        {
            var manager=FreeCameraManager.Instance=new();
            var player=Camera.main=new();
            var eye=new Vector3(-1056.214f,163.776f,-433.189f);
            var heading=new Vector3(0f,358.227f,0);
            var roof=new Vector3(-1054.069f,165.199f,-433.478f);
            var pitch=new Vector3(39.80555f,358.227f,0);
            var anchor=new Transform{position=roof};
            var motion=manager.freeCameraMovement;
            motion.followTarget=anchor;
            player.transform.position=eye;
            player.transform.eulerAngles=heading;
            motion.carTransform.position=new Vector3(-1054.586f,162.361f,-433.298f);
            var parked=motion.carTransform.position;
            States.Instance.Top=new StateGame();
            using(var lease=PhotoOrigin.Capture(null,10))
            {
                Assert(lease.Update(26) && motion.adjustments==0,"Photo waits for the native menu");
                States.Instance.Top=new StatePolaroidModeMenu();
                Assert(lease.Update(42) && motion.followTarget==anchor && player.transform.position==eye,
                    "a focused Polaroid frame can precede activation by one update");
                manager.IsActive=true;
                motion.transform.position=player.transform.position=roof;
                motion.transform.eulerAngles=player.transform.eulerAngles=pitch;
                Assert(lease.Update(58) && motion.followTarget!=anchor && motion.followTarget.position==eye &&
                    player.transform.position==eye && motion.transform.position==eye &&
                    player.transform.eulerAngles==heading && motion.currentPitch==0 &&
                    System.MathF.Abs(motion.currentYaw+1.773f)<.001f && motion.adjustments==1,
                    "the first active lens stays at the walker after the stock roof reset");
                var target=motion.followTarget;
                motion.currentPitch=12;
                motion.transform.eulerAngles=new Vector3(12,21,0);
                Assert(lease.Update(2800) && motion.adjustments==1 && motion.currentPitch==12 &&
                    motion.transform.eulerAngles.y==21 && target==motion.followTarget,
                    "later zoom and aim are free of repeated initialization");
                States.Instance.Top=new StateGame();
                Assert(!lease.Update(2900) && anchor.position==roof && motion.carTransform.position==parked,
                    "closing Photo leaves the original truck and follow point intact");
                lease.Dispose();
                Assert(motion.followTarget==anchor && target.owner.Dead,"release returns and retires only the borrowed target");
            }
            States.Instance.Top=new StatePolaroidModeMenu();
            using(var lease=PhotoOrigin.Capture(null,10))
            {
                Assert(lease.Update(26),"second Photo opens after restoration");
                var different=new Transform();
                motion.followTarget=different;
                Assert(!lease.Update(46),"a replacement target releases the previous handoff");
                lease.Dispose();
                Assert(motion.followTarget==different,"cleanup preserves the replacement target");
            }
            motion.followTarget=anchor;
            int count=motion.adjustments;
            motion.cinemachineVirtualCamera=new PhotoLens();
            using(var lease=PhotoOrigin.Capture(null,10))
                Assert(!lease.Update(26) && motion.adjustments==count && motion.followTarget==anchor,
                    "an unrelated active virtual camera is never changed");
            motion.cinemachineVirtualCamera=motion.Camera;
            using(var lease=PhotoOrigin.Capture(null,10))
                Assert(!lease.Update(1600) && motion.adjustments==count,"expired Photo invocation cannot take over");
            States.Instance.Top=new StateMusicMenu();
            using(var lease=PhotoOrigin.Capture(null,10))
                Assert(!lease.Update(50) && motion.adjustments==count,"different menu cancels pending Photo");
            States.Instance.Top=new StatePhotoModeMenu();
            motion.followTarget=null;
            using(var lease=PhotoOrigin.Capture(null,10))
                Assert(!lease.Update(40) && motion.adjustments==count+1 && motion.followTarget==null,
                    "unbound photo editor starts from the requested view without a fixed target");
        }
        finally
        {
            Camera.main=oldCamera;
            FreeCameraManager.Instance=oldManager;
            States.Instance.Top=oldState;
        }
    }
}
