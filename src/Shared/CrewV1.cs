// Shared boundary for parallel branches. Data only. No game, loader or network dependencies.
// Compile into the single plugin. A owns changes. B chooses the wire encoding separately.
using System;

namespace HillCrew.V1
{
    public enum Mode { Driving, Walking, Riding }
    // Keep retired action numbers reserved. They are absent from the v5 controls and wire.
    public enum ActionKind
    {
        Exit, Board, Approve, Deny, ReturnHome, TakeHook, CancelHook, Clip, Plant,
        RequestControl, ReelIn, PayOut, Stop, Detach, Revoke
    }
    public enum TargetKind { None, Tree, Portable, Ground, Vehicle, World }
    public enum Direction { Neutral, In, Out }

    // IDs are per session. Zero generation is invalid. Never send Unity references.
    public readonly record struct Truck(uint NetworkId, uint Generation);
    public readonly record struct Vec(float X, float Y, float Z);
    // The camera, glove and held tools share the same unobstructed eye.
    // The camera's live sphere cast can only shorten this request.
    public static class FirstPersonEye
    {
        public const float Limit = .255f;
        private static float Ramp(float value)
        {
            float t = Math.Clamp(value,0,1);
            return t*t*(3-2*t);
        }
        public static float Forward(float pitch) => float.IsFinite(pitch)
            ? Limit * (.38f*Ramp((pitch-10)/30) + .62f*Ramp((pitch-30)/42)) : 0;
    }
    public readonly record struct Target(int Socket, TargetKind Kind, Vec World, uint ObjectId = 0)
    {
        // The source socket is on Intent.Truck. Identify the moving far end separately.
        // DestinationLocal is relative to the far vehicle's rigidbody. World is a UI sample.
        public Truck Destination { get; init; } = default;
        public int DestinationSocket { get; init; } = 0;
        public Vec DestinationLocal { get; init; } = default;
    }

    // A publishes local frame/reset events. Never transmit these objects.
    public readonly record struct Frame(uint Epoch, int Me, bool IsHost, long NowMs, float DeltaSeconds);
    public readonly record struct Reset(uint Epoch, string Reason);
    public readonly record struct Input(ActionKind Kind, bool Held);
    public readonly record struct TruckView(Truck Truck, int Driver, Vec Position, float SpeedMps);
    public readonly record struct TruckLost(Truck Truck);
    public readonly record struct Hand(int Player, Vec World);
    // Local requests are edges. Accepted stance is set by the movement controller
    // only after its capsule fits, and travels inside the next walking pose.
    public readonly record struct CrouchToggle;
    public readonly record struct StanceChanged(int Player, bool Crouched);

    // Boot contacts query only the supporting surface, in world metres.
    // Velocity is the velocity of the surface at the foot, not the actor.
    public enum GroundKind : byte { Unknown, Grass, Dirt, Gravel, Rock, Mud, Sand, Snow, Wood, Metal, ShallowWater }
    public readonly record struct BootSurface(GroundKind Kind, Vec Velocity, float Depth, Truck Support);
    public interface ISurfaceProbe { bool TrySurface(Vec boot, out BootSurface surface); }

    // Local input and confirmed presentation are distinct. A snapshot
    // restores a light silently. Steps and doors are never replayed to joiners.
    public readonly record struct LampAim(bool On, Vec Direction);
    public readonly record struct LampState(int Player, LampAim Value, bool Snapshot);
    public readonly record struct Footstep(GroundKind Kind, Vec World, float Strength, bool Left, bool Landing);
    public readonly record struct StepHeard(int Player, Footstep Value, uint Sequence);
    public readonly record struct DoorClosed(int Player, Truck Truck, int Seat, bool Entering, uint Sequence);

    // Contact and direction are in world space. Holding refreshes a single
    // contribution. A new shove requires release and a fresh press.
    public readonly record struct Shove(Truck Truck, Vec Contact, Vec Direction, bool Active);
    public readonly record struct ShoveApplied(int Player, uint Sequence, Shove Value);
    public readonly record struct ToolUse(Truck Inventory, Truck Target, uint Item, Vec Origin, Vec Contact)
    {
        public uint Attempt { get; init; } = 0;
    }
    public readonly record struct ToolGrant(int Player, uint Sequence, ToolUse Value);
    public enum ToolStatus : byte { Rejected, Pending, Applied, Uncertain, Cancelled }
    public readonly record struct ToolOutcome(int Player, uint Sequence, ToolUse Value,
        ToolStatus Status, int Quantity, float Damage);
    public interface IVehicleActions
    {
        void HoldPush(bool down);
        bool CanPush { get; }
        string PushPrompt { get; }
        string RepairPrompt { get; }
        bool ReadyToRepair { get; }
        bool BeginRepair();
        void CancelRepair();
        Truck? IgnitionTruck { get; }
    }
    // Read-only sample from the peer simulating this truck. It never drives game fields.
    public readonly record struct EngineReading(Truck Truck,uint Serial,bool Started,bool Starting);
    public readonly record struct IgnitionRequest(Truck Truck);
    public readonly record struct IgnitionAccepted(int Player, uint Sequence, Truck Truck);

    // Radio transmits only a selection of already installed content.
    public readonly record struct RadioChoice(Truck Truck, int Album, int Track, bool Playing, bool Restart);
    public readonly record struct RadioState(int Player, uint Sequence, RadioChoice Value, bool Snapshot);
    public enum TrailStep : byte { Start, Waypoint, Restart, Abandon, Finish, Progress }
    public readonly record struct TrailSignal(Truck Truck,uint Trail,uint Attempt,TrailStep Step,int Index,int Count,int ElapsedMs);
    public readonly record struct TrailState(int Driver,uint Sequence,TrailSignal Value,bool Snapshot);
    public readonly record struct CameraTarget(Vec World, float Yaw);
    public readonly record struct SeatPose(Truck Truck, int Seat, Vec World, Vec EulerDegrees);
    // Vehicle-relative geometry resolved independently on each client. Never
    // accept remote seat coordinates or allow an unmeasured rear position.
    public readonly record struct CabinSeat(Truck Truck, int Seat, Vec LocalPosition, Vec LocalDoor, Vec LocalView);
    public readonly record struct BrakeHold(Truck Truck, int Seat, uint Sequence, bool Held);
    public readonly record struct BrakeState(int Player, BrakeHold Value);
    public readonly record struct ExitCheck(Truck Truck, int Seat, bool Safe, Vec Ground);

    // The connection supplies sender and sequence. The first motor press has
    // Ref zero. Further commands identify that same continuous press.
    public readonly record struct Intent(ActionKind Kind, Truck Truck, int Seat = 0,
        Target Target = default, uint Ref = 0, uint Cable = 0);
    public readonly record struct Request(uint Epoch, int Sender, uint Sequence, Intent Intent);
    // Retained for compatibility tests. No current session publishes this message.
    public readonly record struct Pending(uint Id, Request Request);
    public readonly record struct Decision(Request Request, bool Accepted, string Reason);

    // 0 drives, 1 front passenger, 2 and 3 rear if measured. Exterior riders stay on foot (-1).
    public readonly record struct CrewState(int Player, Mode Mode, Truck Home, Truck Current,
        int Seat, Vec Position);
    public readonly record struct MemberLeft(int Player, Truck Home);
    public readonly record struct Control(Truck Truck, uint Cable, uint Grant, int Operator);
    public readonly record struct DriveWinch(Truck Truck, uint Cable, uint Grant, Direction Direction,
        long ExpiresLocalMs);
    // The server resolves the local point against the current rigid body.
    // Release velocity is a local observation and never supplied by a peer.
    public readonly record struct RideContact(Truck Truck, Vec LocalPoint, Vec LocalNormal);
    public enum GripPart : byte { None, Door, Bumper, Ladder, RollBar, RoofRack, RoofEdge=6 }
    public readonly record struct GripContact(Truck Truck, GripPart Part, Vec LocalPoint, Vec LocalNormal);
    // Distances from the two hands to the feet. Both endpoints derive the
    // same placement from the live face, never from a rider-supplied offset.
    public readonly record struct RoofHang(float Outward, float Drop)
    {
        // The roof hop uses up to three quarters of the ordinary jump
        // speed (4.2 m/s at 18 m/s²). Named handles retain their reach.
        public static bool Reachable(GripPart part,float rise) =>
            rise>=.09f && rise<=(part==GripPart.RoofEdge ? .49f : .32f);

        public static RoofHang At(GripPart part, float normalY)
        {
            if (part!=GripPart.RoofEdge || !(normalY>0)) return new(.34f,1.77f);
            // The lower sphere is 1.355 m below the grip at the top.
            // Allow another 10 cm of leg extension during takeoff. At a
            // measured 0.226 tilt the first clear central stand was 67 cm
            // from the lip. The entire capsule must still clear the climb.
            float t=Math.Min(.30f,normalY);
            float outward=Math.Min(.74f,.04f+(.30f+1.455f*t)/MathF.Sqrt(1-t*t));
            // Draw the shoulders up as the rider leans back to keep the
            // palms over the lip without extending the length of the arms.
            float w=Math.Clamp((outward-.40f)/.21f,0,1);
            // A second rider rolling the truck can move the uphill side
            // another 6 cm under the knees. Pull up by at most 33 mm.
            return new(outward,1.77f-.06f*w*w*(3-2*w)-.55f*MathF.Max(0,outward-.68f));
        }

        // Reject a roll that consumes even the last 2 cm of room with
        // the hips fully drawn in. Use the actual face, not the capped
        // pose angle. This is in addition to the swept solid checks.
        public bool ClearsPanel(float normalY)
        {
            if (!(MathF.Abs(normalY)<.65f)) return false;
            if (normalY<=0) return true;
            const float radius=.30f, footLift=.115f; // UnityFootPort.CanStand
            return Outward*MathF.Sqrt(1-normalY*normalY)-(Drop-radius-footLift)*normalY>=radius+.02f;
        }
    }
    public readonly record struct GripHold(bool Held);
    public readonly record struct BedToggle;
    public readonly record struct GripReleased(int Player, GripContact Contact, Vec Velocity);
    public readonly record struct SupportMotion(int Player, RideContact Contact, Vec World, Vec Velocity, Vec Delta);
    public readonly record struct SupportReleased(int Player, RideContact Contact, Vec Velocity, bool Jumped);
    public enum WaterMotion : byte { Dry, Wading, Swimming }
    // Local measurements only. The peer simulating the truck resolves the
    // contact and load independently. No sender chooses an impulse or mass.
    public readonly record struct RiderWeight(int Player, Truck Truck, Vec Contact, Vec Velocity,
        Vec Center, float Kilograms, float Fraction, float Newtons, Vec EffectivePoint);
    public readonly record struct RiderOff(int Player, Truck Truck, Vec Contact, Vec Velocity);

    // The rider integrates its joints at fixed steps. Every remote copy starts
    // from the same contact and receives bounded root samples until recovery.
    public enum FallCause : byte { None, Brake, Impact, Rollover, Bump }
    public readonly record struct FallStart(int Player, uint Id, Truck Truck, FallCause Cause,
        Vec Feet, float Yaw, Vec Contact, Vec Velocity, Vec AngularVelocity);
    public readonly record struct FallSample(int Player, uint Id, uint Step, Vec Pelvis,
        Vec Velocity, Vec Up, Vec Forward, float MaxSpeed, bool Supported);
    public readonly record struct FallRecovery(int Player, uint Id, uint Step, Vec Feet,
        float Yaw, bool Crouched)
    {
        // A rider can land back on a now-stationary bed or roof.
        public RideContact Support { get; init; } = default;
        public bool Swimming { get; init; } = false;
        public float SurfaceY { get; init; } = 0;
    }
    public readonly record struct FallDeclined(int Player, uint Id, Vec LastAccepted);

    // Visual only. Blend per surface and body area. Late joiners get current
    // amounts, never a replay of already expired spray.
    public readonly record struct AreaWear(byte Mud, byte Sand, byte Snow, byte Wetness);
    public readonly record struct Wear(AreaWear Boots, AreaWear Hands, AreaWear Coat, AreaWear Skin);
    public readonly record struct WearState(int Player, Wear Value, bool Snapshot);
    public readonly record struct WheelSpray(Truck Truck, int Wheel, GroundKind Kind, Vec Origin,
        Vec Velocity, float Strength);
    public readonly record struct SpraySeen(int Player, WheelSpray Value, uint Sequence);
    public readonly record struct Pose(int Player, Vec Position, float Yaw, float SpeedMps, bool Carrying)
    {
        public bool Crouched { get; init; } = false;
        public RideContact Support { get; init; } = default;
        public GripContact Grip { get; init; } = default;
        public bool Hanging { get; init; } = false;
        public bool BedSeated { get; init; } = false;
        public WaterMotion Water { get; init; } = WaterMotion.Dry;
        public float SurfaceY { get; init; } = 0;
        public float Stroke { get; init; } = 0;
        public Vec SwimDirection { get; init; } = default;
    }
    public readonly record struct LocalPose(Pose Value);
    public readonly record struct RemotePose(Pose Value);
    public readonly record struct WinchReadback(Truck Truck, uint Cable, bool Attached, float LengthM,
        float NormalizedTension, bool Stalled, bool Slipping)
    {
        public const float MaxOperatorDistanceM = 60;
    }

    // One in-process bus per plugin instance. Subscribe in Bind, dispose on plugin unload.
    // A queues callbacks onto the game thread. Unity objects are resolved locally by Truck key.
    public interface ICrew
    {
        Frame Current { get; }
        IDisposable On<T>(Action<T> callback);
        void Emit<T>(T message);
        object FindTruck(Truck truck); // Local VehicleBase or null when missing
        void Report(string component, string message);
    }
    public interface IModule : IDisposable
    {
        void Bind(ICrew crew);
    }
}
