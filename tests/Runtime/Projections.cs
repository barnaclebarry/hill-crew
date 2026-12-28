// Managed doubles for callback wiring. No loader, game process, third-party framework or native hooks.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Il2Cpp;
using Il2CppFusion;

#if !CREW_MANAGED_HARMONY
namespace HarmonyLib
{
    public sealed class HarmonyMethod
    {
        public MethodInfo Method { get; }
        public HarmonyMethod(MethodInfo method) => Method = method;
    }
    public sealed class MockHooks
    {
        public MethodInfo Callback;
        public int Patches, Removed;
        public void Patch(MethodInfo method, HarmonyMethod postfix)
        {
            if (method.Name != "Fusion_INetworkRunnerCallbacks_OnInput") throw new InvalidOperationException("Unexpected target");
            Callback = postfix.Method;
            Patches++;
        }
        public void UnpatchSelf() { Callback = null; Removed++; }
        public NetworkInputData Sample(FusionPlayer owner)
        {
            var outgoing = new NetworkInput();
            var input = owner.vehicleBase.vehicleInput;
            input.Fusion_INetworkRunnerCallbacks_OnInput(OverlandNetworkRunner.Instance.NetworkRunner, outgoing);
            Callback.Invoke(null, new object[] { input, outgoing });
            // Model stock consumption only after the outgoing sample was committed.
            if (outgoing.Value.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ReleaseWinch))
                owner.vehicleBase.winch.ApplyReleaseInput();
            return outgoing.Value;
        }
    }
}

#endif
namespace MelonLoader
{
    public sealed class MelonInfoAttribute : Attribute
    {
        public MelonInfoAttribute(Type type, string name, string version, string author) {}
    }
    public sealed class MelonGameAttribute : Attribute
    {
        public MelonGameAttribute(string developer, string game) {}
    }
    public sealed class Log
    {
        public readonly List<string> Lines = new();
        public void Msg(string s) => Lines.Add(s);
        public void Warning(string s) => Lines.Add("Warning: " + s);
        public void Error(string s) => throw new Exception("Loader error: " + s);
    }
    public class MelonMod
    {
        public Log LoggerInstance { get; } = new();
#if CREW_MANAGED_HARMONY
        public HarmonyLib.Harmony HarmonyInstance { get; } = new("HillCrew.Test.LocalCallbacks");
#else
        public HarmonyLib.MockHooks HarmonyInstance { get; } = new();
#endif
        public virtual void OnInitializeMelon() {}
        public virtual void OnUpdate() {}
        public virtual void OnFixedUpdate() {}
        public virtual void OnGUI() {}
        public virtual void OnApplicationQuit() {}
        public virtual void OnDeinitializeMelon() {}
    }
}

namespace UnityEngine
{
    public static class Application { public static bool isFocused = true; }
    public readonly record struct Rect(float x, float y, float width, float height);
    public static partial class GUI
    {
        public static readonly List<string> Text = new();
        public static Rect Panel { get; private set; }
        public static void Box(Rect rect, string s) { Panel = rect; }
        public static void Label(Rect rect, string s) => Text.Add(s);
    }
    public static partial class Physics
    {
        public static bool Linecast(Vector3 from, Vector3 to, out RaycastHit hit) { hit = default; return false; }
    }
    public static class SystemInfo
    {
        public static string graphicsDeviceType = "Direct3D11";
    }
    public sealed class Shader : Object
    {
        public bool isSupported { get; init; }
        public static Shader Find(string name) => new()
        {
            isSupported = SystemInfo.graphicsDeviceType != "Null" && name != "Universal Render Pipeline/Lit"
        };
    }
    public partial class Material
    {
        public Shader shader = new();
        public Material() {}
        public Material(Shader shader) { this.shader = shader; }
    }
    public sealed class LineRenderer : Renderer
    {
        public bool useWorldSpace;
        public int positionCount;
        public float startWidth, endWidth;
        public Color startColor, endColor;
        public void SetPosition(int index, Vector3 point)
        {
            if ((uint)index >= positionCount) throw new ArgumentOutOfRangeException();
        }
    }
    public class Rigidbody
    {
        public Vector3 linearVelocity { get; set; }
        public Vector3 position;
        public bool isKinematic;
        public int GetInstanceID() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
}

namespace UnityEngine.InputSystem
{
    public partial class Keyboard
    {
        public bool added = true, enabled = true;
        public Button anyKey = new(), enterKey = new();
        public Button leftCtrlKey = new(), eKey = new(), fKey = new(), zKey = new(), jKey = new(), gKey = new(), cKey = new(), homeKey = new(),
            rKey = new(), leftBracketKey = new(), rightBracketKey = new(), f9Key = new(), xKey = new(),
            yKey = new(), nKey = new(), vKey = new(), bKey = new(), qKey = new(), tKey = new(), tabKey = new();
    }
}

namespace Il2Cpp
{
    public static class WaterBodyRegistry
    {
        public static float? Surface { get; set; }
        public static int Probes { get; private set; }
        public static bool TryGetWaterSurface(Vector3 worldPos, out float surfaceY)
        {
            Probes++;
            surfaceY = Surface ?? -1000;
            return Surface.HasValue;
        }
    }
    public readonly record struct PlayerRef(int RawEncoded)
    {
        public int PlayerId => RawEncoded - 1;
        public bool IsRealPlayer => RawEncoded > 0;
    }
}

namespace Il2CppFusion
{
    public readonly struct NetworkInput
    {
        private sealed class Slot { internal NetworkInputData Value; }
        private readonly Slot slot;
        public NetworkInput() => slot = new();
        public NetworkInputData Value => slot.Value;
        public bool IsValid => slot != null;
        public static bool ReadFault, FalseOnWrite, IgnoreWrite;
        public bool TryGet<T>(out T value) where T : new()
        {
            if (ReadFault) throw new InvalidOperationException("Simulated unavailable generic input binding");
            value = (T)(object)slot.Value;
            return true;
        }
        public bool Set<T>(T value) where T : new()
        {
            if (!IgnoreWrite) slot.Value = (NetworkInputData)(object)value;
            return !FalseOnWrite;
        }
    }
    public class NetworkRunner
    {
        private bool running = true;
        public bool Interrupted, IsServer = true, IsResimulation;
        public bool IsRunning
        {
            get => Interrupted ? throw new ObjectDisposedException("Projected runner") : running;
            set => running = value;
        }
        public PlayerRef LocalPlayer = new(1);
        public object ActivePlayers = new PlayerRef[] { new(1), new(2) };
        public string GameMode = "Single";
    }
}

namespace Il2Cpp
{
    public sealed class OverlandNetworkRunner
    {
        public static OverlandNetworkRunner Instance = new();
        public NetworkRunner NetworkRunner = new();
        public Dictionary<PlayerRef, NetworkObject> SpawnedCharacters = new();
    }
    public sealed class MapNetworkManager
    {
        public static MapNetworkManager Instance = new();
        public Dictionary<PlayerRef,NetworkObject> PlayerRefToPortableWinchAnchorNetworkObject = new();
    }
}
namespace Il2CppFusion
{
    public class NetworkObject
    {
        public PlayerRef InputAuthority = new(1);
        public bool IsValid = true, HasInputAuthority = true, HasStateAuthority = true;
        public object Id = new { Raw = 10u };
        public NetworkRunner Runner => OverlandNetworkRunner.Instance.NetworkRunner;
        public FusionPlayer Player;
        public object GetComponent(Type type) => type == typeof(FusionPlayer) ? Player : null;
    }
}
namespace Il2Cpp
{
    public sealed class FusionPlayer
    {
        public NetworkObject Object
        {
            get => vehicleBase.vehicleInput.Object;
            set => vehicleBase.vehicleInput.Object = value;
        }
        public Vehicle vehicleBase = new();
        public Rigidbody rigidbody = new();
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public NetworkInputData GetFrameInput() => NetworkInputData.Standard;
    }
    public struct NetworkInputData
    {
        public enum VehicleButtons { ParkingBrake, Headlights, ToggleHiLow, AttachAndPullWinch, ReleaseWinch, ExtendWinch }
        public static NetworkInputData Standard => new() { Steering = .73f, Throttle = .4f, Buttons = new() { Mask = 2 } };
        public float Steering, Throttle;
        public NetworkButtons Buttons;
    }
    public struct NetworkButtons
    {
        public int Mask;
        public bool IsSet(int bit) => (Mask & (1 << bit)) != 0;
        public void Set(int bit, bool value) => Mask = value ? Mask | (1 << bit) : Mask & ~(1 << bit);
    }
    public sealed class CarIgnition
    {
        public NetworkObject Object;
        public bool IsEngineStarted,IsEngineStarting,EngineStartBlocked;
    }
    public sealed class Vehicle
    {
        public CarIgnition Ignition;
        public Transform transform = new() { position = new Vector3(0, .5f, 0) };
        public VehicleInput vehicleInput = new();
        public VehicleWinchSystem winch = new();
        public bool ChildMount { get; set; }
        public int ChildLookups { get; private set; }
        public object GetComponent(Type type) => type==typeof(CarIgnition) ? Ignition :
            !ChildMount && type == typeof(VehicleWinchSystem) ? winch : null;
        public object GetComponentInChildren(Type type)
        {
            ChildLookups++;
            return type == typeof(VehicleWinchSystem) ? new ComponentView(winch) : null;
        }
        private sealed record ComponentView(object Value)
        {
            public T TryCast<T>() where T : class => Value as T;
        }
    }
    public sealed class VehicleInput
    {
        public NetworkObject Object;
        public int Toggles;
        public void SendIgnitionToggleInput() => ++Toggles;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void Fusion_INetworkRunnerCallbacks_OnInput(NetworkRunner runner, NetworkInput input)
        {
            var data = NetworkInputData.Standard;
            UpdateHandbrakeInput(ref data);
            InjectCameraInfo(ref data);
            input.Set(data);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void InjectCameraInfo(ref NetworkInputData data) {}
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void UpdateHandbrakeInput(ref NetworkInputData data) {}
        public enum Brake { AutoHandbrake, ExternallyEngaged }
        public Brake handbrakeState = Brake.AutoHandbrake;
        public void EngageExternalHandbrake() => handbrakeState = Brake.ExternallyEngaged;
    }
    public sealed class CameraFollowUpdater
    {
        public static CameraFollowUpdater ActiveCameraUpdater = new();
        public Transform parent = new();
        public void Debug_OverrideVehicleToTrack(Transform target) => parent = target;
    }
    public static class GameInput
    {
        public enum Map { Driving, UIWithCameraZoomAndOrbit, LoadingScreen, GameHasNoFocus,
            RadialMenuNavigation, UIWithCameraZoomOrbitAndMouse }
        public static Map CurrentMap = Map.Driving;
        public static bool Covered;
        public static Map[] Overlay { get; set; }
        public static Map[] GetActiveMaps() => Overlay ?? (Covered ? new[] { Map.LoadingScreen, CurrentMap } : new[] { CurrentMap });
        private static Guid map;
        public static bool IsMapActive(Map mode) => mode == CurrentMap;
        public static Guid PushMap(Map next, int priority)
        {
            if (map != Guid.Empty) throw new InvalidOperationException("A map is active");
            CurrentMap = next;
            return map = Guid.NewGuid();
        }
        public static void PopMap(Guid token)
        {
            if (map != token || token == Guid.Empty) throw new InvalidOperationException("Wrong token");
            CurrentMap = Map.Driving;
            map = Guid.Empty;
        }
    }
    public sealed class VehicleWinchSystem
    {
        public int GetInstanceID() => 73;
        public bool IsStaticAnchor => !WorldAnchorPoints[0].IsRigidbody;
        public string WinchState => !WinchIsAttached ? "Disabled" :
            IsStaticAnchor ? "AttachedToStaticObject" : "AttachedToMovableObject";
        public object WinchedMovableObjectRigidbody => IsStaticAnchor ? null : new {
            Object = WorldAnchorPoints[0].Collider.Parent, Rigidbody = WorldAnchorPoints[0].Collider.attachedRigidbody };
        public static Vector3 ToWorld(Rigidbody rb, Vector3 p) =>
            new(rb.position.x+p.x, rb.position.y+p.y, rb.position.z+p.z);
        public Rigidbody carRigidbody = new();
        public static Vector3 ToLocal(Rigidbody rb, Vector3 world) => world; // Identity body in this projection
        public FusionPlayer fusionPlayer { get; set; }
        public VehicleInput vehicleInput { get; set; }
        public Vehicle NearestVehicle { get; set; }
        public object GetComponentInParent(Type type) => type == typeof(Vehicle) ? NearestVehicle : null;
        public sealed class AnchorCollider : Collider
        {
            public NetworkObject Parent;
            public Rigidbody attachedRigidbody;
            public object GetComponentInParent(Type t) => t == typeof(NetworkObject) ? Parent : null;
        }
        public sealed class Anchor
        {
            public bool IsRigidbody;
            public AnchorCollider Collider = new();
            public Vector3 Position = new(-2.55f, 1, .5f);
        }
        public Transform[] CarWinchPoints = { new() { position = new Vector3(-1.3f, .92f, .42f) } };
        public List<Anchor> WorldAnchorPoints = new() { new() };
        public bool WinchIsAttached, IsStalled, IsSlipping;
        public float MaxRopeLength = 24, MaxWinchRange = 22, RopeLength = 1.5f, NormalizedTension = .21f;
        public Vector3 WinchAttachPointInCar => CarWinchPoints[0].position;
        public Vector3 WinchAnchorPoint => IsStaticAnchor ? WorldAnchorPoints[0].Position : new Vector3(0,.9433594f,0);
        public int Clips, Releases;
        public bool IsAnchorInRange(Anchor point, Vector3 pos) => point == WorldAnchorPoints[0];
        public int UpdatePotentialAnchorPoints(Transform socket, bool filterByCameraForwardDirection, Vector3 cameraForward)
        {
            float d = cameraForward.x*cameraForward.x + cameraForward.y*cameraForward.y + cameraForward.z*cameraForward.z;
            if (filterByCameraForwardDirection || MathF.Abs(d-1) > .0001f) throw new InvalidOperationException("Expected a unit vector");
            return 0;
        }
        public void AttachToAnchorPoint(Anchor point, Vector3 local)
        {
            if (point != WorldAnchorPoints[0] || !local.Equals(WinchAttachPointInCar))
                throw new InvalidOperationException("Unexpected stock anchor or body-local socket");
            WinchIsAttached = true;
            Clips++;
        }
        public void ApplyReleaseInput() { WinchIsAttached = false; Releases++; }
    }
}
