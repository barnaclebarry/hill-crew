// Compile only. No entry point. This project has no connection to the shipping plugin.
// Each method verifies parameter and result types of the projected API used by an adapter.
using Il2Cpp;
using Il2CppFusion;
using Il2CppInterop.Runtime;
using Il2CppVehiclePhysics;
using UnityEngine;
using UnityEngine.InputSystem;
using Button = Il2Cpp.NetworkInputData.VehicleButtons;

namespace HillCrew.BindingCheck;

internal static class Probes
{
    private static void Uses<T>(T value) { }

    private static void Session()
    {
        var game = OverlandNetworkRunner.Instance;
        NetworkRunner runner = game.NetworkRunner;
        Uses<bool>(runner.IsRunning && !runner.IsShutdown && !runner.IsResimulation);
        Uses<bool>(runner.IsServer || runner.IsSinglePlayer);
        Uses<bool>(runner.GameMode == GameMode.Single);
        PlayerRef me = runner.LocalPlayer;
        Uses<int>(me.RawEncoded);
        Uses<bool>(me.IsRealPlayer);
        Uses<PlayerRef>(OverlandSessionPlayers.Instance.HostPlayerRef);
        Uses<PlayerRef>(OverlandNetworkRunner.LocalPlayerRef);
        Uses<NetworkObject>(game.LocalPlayerNetworkObject);
        Uses<NetworkObject>(runner.GetPlayerObject(me));
        var peers = runner.ActivePlayers.GetEnumerator();
        Uses<bool>(peers.TryCast<Il2CppSystem.Collections.IEnumerator>().MoveNext());
        Uses<PlayerRef>(peers.Current);
        peers.TryCast<Il2CppSystem.IDisposable>().Dispose();
        var roster = game.SpawnedCharacters.Values.GetEnumerator();
        Uses<bool>(roster.MoveNext());
        NetworkObject obj = roster.Current;
        Uses<NetworkRunner>(obj.Runner);
        Uses<bool>(obj.HasInputAuthority && obj.IsValid);
        Uses<uint>(obj.Id.Raw);
        Uses<PlayerRef>(obj.InputAuthority);
        var fpType = Il2CppType.From(typeof(FusionPlayer));
        FusionPlayer player = obj.GetComponent(fpType).TryCast<FusionPlayer>();
        VehicleBase vehicle = player.vehicleBase;
        Uses<FusionPlayer>(vehicle.CachedFusionPlayer);
        Uses<Rigidbody>(vehicle.cachedRigidbody);
        Uses<Vector3>(player.rigidbody.linearVelocity);
        Uses<Vector3>(vehicle.transform.position);
        Uses<Vector3>(vehicle.transform.eulerAngles);
        Uses<NetworkObject>(player.Object);
        Uses<VehicleInput>(vehicle.GetComponent(Il2CppType.From(typeof(VehicleInput))).TryCast<VehicleInput>());
        Uses<VehicleWinchSystem>(vehicle.GetComponent(Il2CppType.From(typeof(VehicleWinchSystem))).TryCast<VehicleWinchSystem>());
    }

    private static void Input(VehicleInput controller, FusionPlayer player, NetworkRunner runner, NetworkInput packet)
    {
        Uses<NetworkObject>(controller.Object);
        controller.Fusion_INetworkRunnerCallbacks_OnInput(runner,packet);
        Uses<bool>(packet.IsValid);
        Uses<bool>(packet.TryGet<NetworkInputData>(out var data));
        controller.InjectCameraInfo(ref data);
        controller.UpdateHandbrakeInput(ref data);
        Uses<NetworkInputData>(player.GetFrameInput());
        data.Steering = data.Throttle = 0f;
        Uses<float>(data.Brake);
        Uses<float>(data.Clutch);
        NetworkButtons bits = data.Buttons;
        Uses<bool>(bits.IsSet((int)Button.ReleaseWinch));
        bits.Set((int)Button.AttachAndPullWinch, true);
        bits.Set((int)Button.ExtendWinch, false);
        data.Buttons = bits;
        Uses<bool>(packet.Set(data));
    }

    private static void Seats(VehicleInput input, Transform target)
    {
        var updater = CameraFollowUpdater.ActiveCameraUpdater;
        Uses<Transform>(updater.parent);
        updater.Debug_OverrideVehicleToTrack(target);
        input.EngageExternalHandbrake();
        Uses<bool>(input.handbrakeState == VehicleInput.HandbrakeState.ExternallyEngaged);
        input.handbrakeState = VehicleInput.HandbrakeState.AutoHandbrake;
        Il2CppSystem.Guid token = GameInput.PushMap(GameInput.Map.UIWithCameraZoomAndOrbit, 0);
        Uses<bool>(GameInput.GetActiveMaps()[0] == GameInput.Map.Driving);
        GameInput.PopMap(token);
        Uses<bool>(Application.isFocused && Keyboard.current.leftCtrlKey.isPressed);
        Uses<bool>(Keyboard.current.leftBracketKey.isPressed || Keyboard.current.rightBracketKey.isPressed ||
            Keyboard.current.backslashKey.isPressed || Keyboard.current.homeKey.isPressed || Keyboard.current.f9Key.isPressed);
        Uses<Vector2>(Gamepad.current.leftStick.ReadValue());
    }

    private static void Foot(Vector3 feet, GameObject body, CharacterController walker)
    {
        Uses<bool>(WaterBodyRegistry.TryGetWaterSurface(feet, out float surface));
        Uses<float>(surface);
        int mask = LayerMask.NameToLayer("Water");
        Uses<bool>(Physics.Raycast(feet, Vector3.down, out RaycastHit hit, 1.94f, mask, QueryTriggerInteraction.Ignore));
        Uses<Vector3>(hit.point);
        Uses<Vector3>(hit.normal);
        Uses<Rigidbody>(hit.rigidbody);
        Uses<bool>(Physics.CheckCapsule(feet,feet,.25f,mask,QueryTriggerInteraction.Ignore));
        body.SetActive(false);
        body.layer = 2;
        body.transform.position = feet;
        Uses<CharacterController>(body.AddComponent(Il2CppType.From(typeof(CharacterController))).TryCast<CharacterController>());
        walker.height = walker.radius = walker.stepOffset = walker.slopeLimit = walker.skinWidth = walker.minMoveDistance = 1f;
        walker.center = feet;
        walker.Move(feet);
        var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.transform.SetParent(body.transform, false);
        part.transform.SetPositionAndRotation(feet,Quaternion.identity);
        part.transform.localScale = feet;
        part.GetComponent(Il2CppType.From(typeof(Collider))).TryCast<Collider>().enabled = false;
        part.GetComponent(Il2CppType.From(typeof(Renderer))).TryCast<Renderer>().material.color = Color.white;
        UnityEngine.Object.Destroy(part);
    }

    private static void Winch(VehicleWinchSystem system, Transform socket, Vector3 at)
    {
        Uses<float>(system.MaxWinchRange);
        Uses<VehicleInput>(system.vehicleInput);
        Uses<float>(system.MaxRopeLength);
        Uses<float>(system.RopeLength);
        Uses<float>(system.NormalizedTension);
        Uses<bool>(system.WinchIsAttached);
        Uses<bool>(system.IsSlipping);
        Uses<bool>(system.IsStalled);
        Vector3Compressed anchor = system.WinchAnchorPoint;
        Uses<float>(anchor.X + anchor.Y + anchor.Z);
        Uses<Vector3Compressed>(system.WinchAttachPointInCar);
        Uses<Transform>(system.CarWinchPoints[0]);
        Uses<int>(system.UpdatePotentialAnchorPoints(socket,false,Camera.main.transform.forward));
        VehicleWinchSystem.AnchorPoint candidate = system.WorldAnchorPoints[0];
        Uses<Collider>(candidate.Collider);
        Uses<Vector3>(candidate.Position);
        Uses<bool>(candidate.IsRigidbody);
        Uses<bool>(system.IsAnchorInRange(candidate, socket.position));
        Uses<bool>(Physics.Linecast(at,candidate.Position,out RaycastHit hit));
        Uses<int>(hit.collider.GetInstanceID());
        var local = VehicleWinchSystem.ToLocal(system.carRigidbody, socket.position);
        system.AttachToAnchorPoint(candidate, local);
        Uses<Vector3>(VehicleWinchSystem.ToWorld(system.carRigidbody, local));
        Uses<NetworkObject>(system.WinchedMovableObjectRigidbody.Object);
        Uses<Rigidbody>(system.WinchedMovableObjectRigidbody.Rigidbody);
        Uses<bool>(system.WinchedMovableObjectRigidbody.Rigidbody.isKinematic);
    }

    private static void Anchors(PlayerRef player)
    {
        var points = MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject;
        Uses<bool>(points.TryGet(player,out NetworkObject portable));
        Uses<uint>(portable.Id.Raw);
        var walk = points.GetEnumerator();
        Uses<bool>(walk.MoveNext());
        Uses<NetworkObject>(walk.Current.Value);
        walk.Dispose();
        var collider = portable.GetComponent(Il2CppType.From(typeof(Collider)));
        Uses<NetworkObject>(collider.GetComponentInParent(Il2CppType.From(typeof(NetworkObject))).TryCast<NetworkObject>());
        Uses<Vector3>(StatePortableWinchAnchorPositioning.AnchorAttachPointOffset);
    }

    private static void Portable(RadialMenu radial, ContextUIAvailableToolsPanel panel,
        StatePortableWinchAnchorPositioning anchor, FusionPlayer player, InputAction.CallbackContext input)
    {
        var states = Il2CppFunCore.Managers.GameStateManager.Instance;
        Uses<bool>(Il2CppFunCore.Managers.GameStateManager.Initialised());
        var top = states.PeekState();
        Uses<StateGame>(top.TryCast<StateGame>());
        Uses<StateSelectTool>(top.TryCast<StateSelectTool>());
        Uses<StatePortableWinchAnchorPositioning>(top.TryCast<StatePortableWinchAnchorPositioning>());
        Uses<UnityEngine.Object>(Resources.FindObjectsOfTypeAll(Il2CppType.From(typeof(RadialMenu)))[0]);
        Uses<bool>(radial.gameObject.activeInHierarchy && radial.firstTimeRegistered);
        Uses<bool>(radial.isActiveAndEnabled && !radial.isOpen && !radial.tutorialRestrictsMenuToWinch);
        Uses<VehicleWinchSystem>(radial.localPlayerCarWinchSystem);
        Uses<VehicleInput>(radial.localPlayerCarWinchSystem.vehicleInput);
        Uses<NetworkObject>(radial.localPlayerVehicleInput.Object);
        Uses<ContextUIRadialMenuItem>(radial.toolsMenuItem);
        radial.OpenRadialMenu();
        radial.PerformToolsMenuAction();
        if (radial.isOpen) radial.CloseRadialMenu(false);

        // Compile-only signatures for comparing the stock selection and
        // placement trace. The plugin leaves these callbacks to the game.
        var pair = panel.usableItemOperations[0];
        Uses<bool>(pair.Operation == ContextUIAvailableToolsPanel.UsableItemsOperation.OpenPortableWinchAnchorUI);
        Uses<uint>(pair.ScriptableObject.ItemId);
        Uses<PlayerRef>(panel.currentPlayerRef);
        Uses<CarInventory>(panel.carInventory);
        Uses<ContextUIAvailableToolsPanel>(top.TryCast<StateSelectTool>().contextUISelectTool.AvailableToolsPanels[0]);
        StateTerrainObjectPlacement placement = anchor;
        Uses<NetworkObject>(placement.VehicleWinchSystem.Object);
        Uses<uint>(placement.consumableItemId);
        Uses<bool>(placement.HasCursorHit);
        Uses<Vector3>(placement.CursorWorldPosition);
        Uses<Vector3>(placement.candidatePoint);
        anchor.CalculatePlacementValidity();
        placement.PlaceObjectIfValidPoint(input);
        Uses<NetworkObject>(player.CarInventory.Object);
        Uses<uint>(player.CarInventory.GetEquippedItems()[0]);
        Uses<uint>(player.CarInventory.GetAvailableItems()[0]);
    }

    private static void Draw(LineRenderer line, Vector3 point, Rect rect)
    {
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = line.endWidth = .02f;
        line.startColor = line.endColor = Color.white;
        line.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
        line.SetPosition(0,point);
        GUI.Box(rect, "");
        GUI.Label(rect, "");
    }
}
