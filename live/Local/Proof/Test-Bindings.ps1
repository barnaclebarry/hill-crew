#Requires -Version 7.2
# Read the pinned IL2CPP projections as metadata. Never load or execute the game.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
if (![IO.File]::Exists((Join-Path $env:LOCALAPPDATA 'HillCrew/Lab/current.txt'))) {
    throw 'A prepared Hill Crew lab cache is required. No snapshot was taken.'
}
$cache=& (Join-Path $PSScriptRoot '../../Lab/Prepare.ps1')
$loader=Join-Path $cache 'game/MelonLoader'
Add-Type -LiteralPath (Join-Path $loader 'net6/Mono.Cecil.dll')
$issues=[Collections.Generic.List[string]]::new()
$counts=@{Assemblies=0; Members=0}

# A short overload may forward to a generated NotSupportedException stub.
# Follow calls within this type only, without resolving external assemblies.
function Find-BindingFailure($Method,$Seen) {
    if (!$Seen.Add($Method.FullName)) { return }
    if (!$Method.HasBody) { return 'missing body' }
    $code=$Method.Body.Instructions
    if ($code.Operand -ccontains 'Method unstripping failed' -and $code.OpCode.Name -ccontains 'throw') {
        return "stripped throw in $($Method.FullName)"
    }
    foreach ($op in $code) {
        if ($op.OpCode.Name -cne 'call' -or
            $op.Operand.DeclaringType.FullName -cne $Method.DeclaringType.FullName) { continue }
        $target=$Method.DeclaringType.Methods.Where({$_.FullName -ceq $op.Operand.FullName},'First')
        if ($target.Count) {
            $issue=Find-BindingFailure $target[0] $Seen
            if ($issue) { return $issue }
        }
    }
}

# Each row names the declaring type, then its methods by signature or fields by name.
# Keep out parameters and the exact interop array element type in the signature.
function Test-BindingSet([string]$Assembly,[string[]]$Rows) {
    $path=Join-Path $loader "Il2CppAssemblies/$Assembly.dll"
    if (![IO.File]::Exists($path)) { $issues.Add("Missing assembly $Assembly"); return }
    $module=[Mono.Cecil.ModuleDefinition]::ReadModule($path)
    try {
        $counts.Assemblies++
        foreach ($row in $Rows) {
            $name,$members=$row -split ' '
            $type=$module.GetType($name)
            if (!$type) { $issues.Add("Missing type $name in $Assembly"); continue }
            foreach ($member in $members) {
                $counts.Members++
                $id="$name.$member"
                if (!$member.Contains('(')) {
                    if ($type.Fields.Name -cnotcontains $member) { $issues.Add("Missing field $id") }
                    continue
                }
                $methodName=$member.Split('(')[0]
                $bound=$null
                foreach ($method in $type.Methods) {
                    if ($method.Name -cne $methodName) { continue }
                    $parameters=foreach ($p in $method.Parameters) {
                        $t=$p.ParameterType
                        if ($t.IsGenericInstance) {
                            $t.Name.Split('`')[0]+'<'+($t.GenericArguments.Name -join ',')+'>'
                        } else { $t.Name }
                    }
                    if ("$methodName($($parameters -join ','))" -ceq $member) { $bound=$method; break }
                }
                if (!$bound) { $issues.Add("Missing method $id"); continue }
                $failure=Find-BindingFailure $bound ([Collections.Generic.HashSet[string]]::new())
                if ($failure) { $issues.Add("$id - $failure") }
                Write-Verbose $bound.FullName
            }
        }
    } finally { $module.Dispose() }
}

Test-BindingSet UnityEngine.PhysicsModule @(
    'UnityEngine.Physics SphereCastNonAlloc(Vector3,Single,Vector3,Il2CppStructArray<RaycastHit>,Single,Int32,QueryTriggerInteraction)'
    'UnityEngine.Physics SphereCast(Vector3,Single,Vector3,RaycastHit&,Single,Int32,QueryTriggerInteraction)'
    'UnityEngine.Physics Raycast(Vector3,Vector3,RaycastHit&,Single,Int32,QueryTriggerInteraction) OverlapSphere(Vector3,Single,Int32,QueryTriggerInteraction)'
    'UnityEngine.Physics Linecast(Vector3,Vector3,RaycastHit&,Int32,QueryTriggerInteraction) Linecast(Vector3,Vector3,RaycastHit&)'
    'UnityEngine.Physics CheckCapsule(Vector3,Vector3,Single,Int32,QueryTriggerInteraction)'
    'UnityEngine.QueryTriggerInteraction Ignore Collide'
    'UnityEngine.RaycastHit get_point() get_normal() get_distance() get_collider() get_transform()'
    'UnityEngine.Rigidbody get_linearVelocity() get_position()'
    'UnityEngine.Collider get_enabled()'
)
Test-BindingSet UnityEngine.CoreModule @(
    'Unity.Collections.NativeArray`1 Dispose()'
    'UnityEngine.Camera get_main() get_fieldOfView() set_fieldOfView(Single) get_nearClipPlane() set_nearClipPlane(Single) WorldToScreenPoint(Vector3)'
    'UnityEngine.Transform get_position() set_position(Vector3) get_eulerAngles() set_eulerAngles(Vector3) set_rotation(Quaternion)'
    'UnityEngine.Transform get_forward() get_right() get_up() TransformPoint(Vector3) InverseTransformPoint(Vector3) InverseTransformDirection(Vector3) IsChildOf(Transform)'
    'UnityEngine.RectTransform get_rect()'
    'UnityEngine.Texture get_width() get_height()'
    'UnityEngine.Object FindObjectsOfType(Type) FindObjectsOfType() Destroy(Object)'
    'UnityEngine.Component get_transform() get_gameObject() GetComponentsInChildren(Type,Boolean)'
    'UnityEngine.GameObject .ctor(String) GetComponent(Type) get_layer() get_activeInHierarchy()'
    'UnityEngine.Behaviour get_isActiveAndEnabled()'
    'UnityEngine.Renderer get_enabled() set_enabled(Boolean)'
    'UnityEngine.Time get_frameCount() get_timeAsDouble()'
    'UnityEngine.Application get_isFocused()'
    'UnityEngine.Cursor get_lockState() set_lockState(CursorLockMode) get_visible() set_visible(Boolean)'
    'UnityEngine.CursorLockMode Locked'
    'UnityEngine.Vector3 .ctor(Single,Single,Single) x y z Angle(Vector3,Vector3) Distance(Vector3,Vector3) get_magnitude() get_sqrMagnitude() get_zero() get_up() get_down()'
    'UnityEngine.Vector2 .ctor(Single,Single) x y Distance(Vector2,Vector2) get_zero()'
    'UnityEngine.Mathf DeltaAngle(Single,Single)'
    'UnityEngine.Quaternion .ctor(Single,Single,Single,Single)'
    'UnityEngine.Rect .ctor(Single,Single,Single,Single)'
    'UnityEngine.Color .ctor(Single,Single,Single,Single)'
    'UnityEngine.Screen get_width() get_height()'
)
Test-BindingSet Il2CppGameAnalyticsSDK 'Il2CppGameAnalyticsSDK.Wrapper.GA_Wrapper configureLegacyWritablePath() gameAnalytics_configureWritablePath(String) SetEnabledEventSubmission(Boolean)'
Test-BindingSet UnityEngine.ScreenCaptureModule 'UnityEngine.ScreenCapture CaptureScreenshot(String)'
Test-BindingSet UnityEngine.TextRenderingModule 'UnityEngine.TextAnchor MiddleCenter'
Test-BindingSet UnityEngine.IMGUIModule @(
    'UnityEngine.GUI get_skin() Box(Rect,String) Label(Rect,String) Label(Rect,String,GUIStyle) BeginGroup(Rect) EndGroup() DrawTexture(Rect,Texture)'
    'UnityEngine.GUISkin get_label()'
    'UnityEngine.GUIStyle .ctor(GUIStyle) set_fontSize(Int32) set_richText(Boolean) set_wordWrap(Boolean) set_alignment(TextAnchor) get_normal()'
    'UnityEngine.GUIStyleState set_textColor(Color)'
    'UnityEngine.Event get_current() get_type()'
)
Test-BindingSet Unity.InputSystem @(
    'UnityEngine.InputSystem.Mouse get_current() get_leftButton() get_rightButton() get_scroll()'
    'UnityEngine.InputSystem.Pointer get_delta() get_position()'
    'UnityEngine.InputSystem.InputDevice get_added() get_enabled() get_deviceId()'
    'UnityEngine.InputSystem.InputControl`1 ReadValue()'
    'UnityEngine.InputSystem.InputControlExtensions QueueValueChange(InputControl<TValue>,TValue,Double) WriteValueIntoEvent(InputControl<TValue>,TValue,InputEventPtr)'
    'UnityEngine.InputSystem.LowLevel.StateEvent From(InputDevice,InputEventPtr&,Allocator)'
    'UnityEngine.InputSystem.LowLevel.InputEventPtr get_valid() get_deviceId()'
    'UnityEngine.InputSystem.InputSystem QueueEvent(InputEventPtr)'
    'UnityEngine.InputSystem.Controls.ButtonControl get_isPressed()'
    'UnityEngine.InputSystem.Keyboard get_current() get_wKey() get_aKey() get_sKey() get_dKey() get_spaceKey() get_leftShiftKey() get_eKey() get_qKey() get_bKey() get_zKey()'
    'UnityEngine.InputSystem.InputAction get_controls() get_enabled()'
    'UnityEngine.InputSystem.InputActionMap get_enabled()'
    'UnityEngine.InputSystem.Controls.KeyControl get_keyCode()'
)
Test-BindingSet Il2CppFusion.Runtime @(
    'Il2CppFusion.SimulationBehaviour get_Object()'
    'Il2CppFusion.NetworkObject get_IsValid() get_HasInputAuthority() get_Id() get_Runner() get_InputAuthority()'
    'Il2CppFusion.NetworkId Raw'
    'Il2CppFusion.NetworkRunner get_IsResimulation()'
    'Il2CppFusion.PlayerRef get_RawEncoded()'
)
Test-BindingSet Assembly-CSharp @(
    'Il2Cpp.CarThumbnailRenderer Capture(String)'
    'Il2Cpp.CinemachineManualUpdateDriver LateUpdate()'
    'Il2Cpp.CameraFollowUpdater get_ActiveCameraUpdater() get_parent() Debug_OverrideVehicleToTrack(Transform)'
    'Il2Cpp.VehicleCameraController get_localPlayer() get_SelectedView() get_LiveView() HasView(VehicleCameraView) TrySelect(VehicleCameraView) get_anchors() get_mousePixelsForFullLook()'
    'Il2Cpp.VehicleCameraView Orbit Hood'
    'Il2Cpp.VehicleCameraAnchor get_View() get_MaxLookYaw() get_MaxLookPitchUp() get_MaxLookPitchDown() GetLookDownOffset(Single)'
    'Il2CppVehiclePhysics.VehicleBase get_CachedFusionPlayer() get_cachedRigidbody() get_wheelState() GetWheelLocalPosition(WheelColliderBehaviour)'
    'Il2CppVehiclePhysics.VehicleBase/WheelState get_wheelCol()'
    'Il2CppVehiclePhysics.WheelColliderBehaviour get_tireRadius()'
    'Il2Cpp.FusionPlayer get_vehicleBase() get_lastConfirmedInput()'
    'Il2Cpp.NetworkInputData Steering'
    'Il2Cpp.Layers get_TerrainLayerMask()'
    'Il2Cpp.GameInput PushMap(Map,Int32) PopMap(Guid) GetActiveMaps() IsMapActive(Map) get_PlayerInputActions()'
    'Il2Cpp.GameInput/Map Driving UIWithCameraZoomAndOrbit FeedbackMenu'
    'Il2Cpp.PlayerInputActions get_m_UI_Point() get_m_Universal() get_m_Driving() get_m_Universal_OpenFeedbackState()'
    'Il2Cpp.MapManager get_Instance() get_MapTexture() get_MapWidth() get_FogOfWarManager()'
    'Il2Cpp.FogOfWarManager WorldToGridPosition(Vector3) ScaleToGridSize(Single) get_FogOfWarTexture()'
    'Il2Cpp.StateMapScreen get_IsOpen()'
    'Il2Cpp.MapView get_IsInitialized() get_IsSpawningMap() get_mapRawImage() get_fogOfWarRawImage() WorldToUIPosition(Vector3) UIToWorldPosition(Vector2,Boolean)'
    'Il2Cpp.VehicleWinchSystem get_carRigidbody() get_WinchIsAttached() get_WinchPointsDisabled() get_CarWinchPoints() ToLocal(Rigidbody,Vector3) ToWorld(Rigidbody,Vector3)'
    'Il2Cpp.StateTerrainObjectPlacement get_camera() get_playerCarTransform() get_cursorWithinViewport() get_HasCursorHit() get_CursorWorldPosition() get_candidatePoint() get_consumableItemId() HasObstacleClearance(Vector3)'
)
if ($issues.Count) { throw ($issues -join [Environment]::NewLine) }
"PASS $($counts.Members) projected bindings in $($counts.Assemblies) cached assemblies"
