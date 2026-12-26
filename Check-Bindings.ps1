#Requires -Version 7.0
<#
.SYNOPSIS
Checks member names and kinds in existing MelonLoader interop metadata.
.DESCRIPTION
Defaults to a verified cached snapshot. Pass -GameDir to check a specific isolated reference root.
Reads generated DLL metadata without loading game code or modifying the install or saves.
Exit 0 means all names were present. Exit 1 means missing members or invalid metadata.
Exit 2 means required interop files are unavailable and the checks could not run.
#>
param([string]$GameDir)

$ErrorActionPreference = 'Stop'
if (!$GameDir) {
    $refs = & (Join-Path $PSScriptRoot 'sprint/DevRefs.ps1')
    if ($refs.Status -ne 'CURRENT') {
        Write-Output "No current reference snapshot ($($refs.Status)). $($refs.Message)"
        Write-Output 'No members tested. Offline development can continue.'
        exit 2
    }
    $GameDir = $refs.GameDir
}
$folder = Join-Path $GameDir 'MelonLoader\Il2CppAssemblies'
$checks = [ordered]@{
    'Assembly-CSharp.dll' = [ordered]@{
        'Il2Cpp.NetworkInputData' = @{ Field = 'Buttons' }
        'Il2Cpp.NetworkInputData+VehicleButtons' = @{ Field = 'AttachAndPullWinch','ExtendWinch','ReleaseWinch' }
        'Il2Cpp.FusionPlayer' = @{ Method = 'ButtonDown','ButtonPressed','GetFrameInput' }
        'Il2Cpp.VehicleWinchSystem' = @{
            Method = 'SelectWorldWinchPoint','SelectCarWinchPoint','IsAnchorInRange','DetachOwnWinch','FixedUpdateNetwork'
            Property = 'NormalizedTension'
        }
        'Il2Cpp.GameInput' = @{ Method = 'PushMap','PopMap' }
        'Il2Cpp.CameraFollowUpdater' = @{ Method = 'Debug_OverrideVehicleToTrack' }
        'Il2Cpp.VehicleInput' = @{ Method = 'EngageExternalHandbrake' }
        'Il2Cpp.StatePortableWinchAnchorPositioning' = @{ Method = 'CalculatePlacementValidity' }
        'Il2Cpp.MapNetworkManager' = @{ Property = 'PlayerRefToPortableWinchAnchorNetworkObject' }
        'Il2Cpp.OverlandNetworkRunner' = @{ Property = 'SpawnedCharacters' }
    }
    'UnityEngine.PhysicsModule.dll' = [ordered]@{
        'UnityEngine.CharacterController' = @{ Method = 'Move' }
    }
}

$passed = $failed = 0
Write-Output "Read-only interop metadata check in $folder"
$missing = @($checks.Keys | Where-Object { -not (Test-Path -LiteralPath (Join-Path $folder $_) -PathType Leaf) })
if ($missing.Count -gt 0) {
    Write-Output "BLOCKED. Missing generated files in the selected installation: $($missing -join ', ')."
    Write-Output 'No members tested. Check the game directory and run again after the test loader generates bindings.'
    exit 2
}
foreach ($file in $checks.Keys) {
    $expected = $checks[$file]
    $actual = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $stream = $pe = $null
    try {
        $stream = [System.IO.File]::OpenRead((Join-Path $folder $file))
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        foreach ($handle in $reader.TypeDefinitions) {
            $type = $reader.GetTypeDefinition($handle)
            if ($type.IsNested) { continue }
            $fullName = $reader.GetString($type.Namespace) + '.' + $reader.GetString($type.Name)
            if ($expected.Keys -cnotcontains $fullName) { continue }
            $targets = @($handle) + @($type.GetNestedTypes())
            foreach ($target in $targets) {
                $definition = $reader.GetTypeDefinition($target)
                $name = $fullName
                if ($definition.IsNested) { $name += '+' + $reader.GetString($definition.Name) }
                if ($expected.Keys -cnotcontains $name) { continue }
                foreach ($field in $definition.GetFields()) {
                    [void]$actual.Add("Field $name." + $reader.GetString($reader.GetFieldDefinition($field).Name))
                }
                foreach ($property in $definition.GetProperties()) {
                    [void]$actual.Add("Property $name." + $reader.GetString($reader.GetPropertyDefinition($property).Name))
                }
                foreach ($method in $definition.GetMethods()) {
                    [void]$actual.Add("Method $name." + $reader.GetString($reader.GetMethodDefinition($method).Name))
                }
            }
        }
    } catch {
        $actual.Clear()
        Write-Output "Cannot read $file. $($_.Exception.GetBaseException().Message)"
    } finally {
        if ($null -ne $pe) { $pe.Dispose() }
        if ($null -ne $stream) { $stream.Dispose() }
    }
    foreach ($name in $expected.Keys) {
        foreach ($kind in $expected[$name].Keys) {
            foreach ($member in $expected[$name][$kind]) {
                $key = "$kind $name.$member"
                if ($actual.Contains($key)) { $passed++; Write-Output "[PASS] $key" }
                else { $failed++; Write-Output "[FAIL] $key" }
            }
        }
    }
}
Write-Output "$passed passed, $failed failed, $($passed + $failed) total."
Write-Output 'Metadata only. Signatures, runtime behavior and multiplayer compatibility remain unverified.'
if ($failed) { exit 1 }
exit 0
