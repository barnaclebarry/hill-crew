#Requires -Version 7.2
# Inspect the managed payload as data. Never initialize MelonLoader, Harmony or any game code.
[CmdletBinding()]
param([string]$Dll = (Join-Path $PSScriptRoot 'Plugin/bin/Release/net6.0/HillCrew.dll'))
$ErrorActionPreference = 'Stop'
$stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $Dll).Path)
try {
    $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
    $md = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $machine = $pe.PEHeaders.CoffHeader.Machine.ToString()
    if ($machine -ne 'Amd64') { throw "Expected x64. Found $machine." }
    $assembly = $md.GetAssemblyDefinition()
    $name = $md.GetString($assembly.Name)
    if ($name -cne 'HillCrew') { throw "Unexpected assembly $name." }
    $version = $assembly.Version.ToString(3)
    $refs = @{}
    foreach ($ref in $md.AssemblyReferences) {
        $a = $md.GetAssemblyReference($ref)
        $key = $md.GetString($a.Name)
        if ($key -notmatch '^System\.' -and $key -notin 'MelonLoader','0Harmony') { throw "Unexpected dependency $key" }
        $refs[$key] = $a.Version.ToString()
    }
    if ($refs['MelonLoader'] -ne '0.7.3.0' -or !$refs['0Harmony']) { throw 'Unexpected loader or Harmony reference.' }
    $attrs = @{}
    foreach ($item in $assembly.GetCustomAttributes()) {
        $attr = $md.GetCustomAttribute($item)
        if ($attr.Constructor.Kind -ne 'MemberReference') { continue }
        $ctor = $md.GetMemberReference([Reflection.Metadata.MemberReferenceHandle]$attr.Constructor)
        if ($ctor.Parent.Kind -ne 'TypeReference') { continue }
        $type = $md.GetTypeReference([Reflection.Metadata.TypeReferenceHandle]$ctor.Parent)
        $key = $md.GetString($type.Name)
        if ($key -in 'MelonInfoAttribute','MelonGameAttribute') {
            $attrs.Add($key,[Text.Encoding]::UTF8.GetString($md.GetBlobBytes($attr.Value)))
        }
    }
    if ($attrs['MelonInfoAttribute'] -cnotmatch 'HillCrew\.Host\.CrewMod' -or
        !$attrs['MelonInfoAttribute'].Contains($version) -or
        $attrs['MelonGameAttribute'] -cnotmatch 'Funselektor.over the hill') { throw 'Missing game or mod identity.' }
    $entry = @()
    $classes = @{}
    foreach ($t in $md.TypeDefinitions) {
        $type = $md.GetTypeDefinition($t)
        $full = $md.GetString($type.Namespace) + '.' + $md.GetString($type.Name)
        if ($full -match '(^|\.)Tests(\.|$)|^UnityEngine\.|^Il2Cpp\.|^MelonLoader\.|^HarmonyLib\.') {
            throw "Test type in release $full"
        }
        $classes[$full] = $true
        if ($type.BaseType.Kind -ne 'TypeReference') { continue }
        $parent = $md.GetTypeReference([Reflection.Metadata.TypeReferenceHandle]$type.BaseType)
        if ($md.GetString($parent.Name) -ne 'MelonMod') { continue }
        $entry += $full
        $methods = foreach ($h in $type.GetMethods()) { $md.GetString($md.GetMethodDefinition($h).Name) }
        foreach ($method in 'OnInitializeMelon','OnUpdate','OnGUI','OnDeinitializeMelon','Initialize','UpdateSession','Release','PostReturn','PostOutgoing','PostOutput') {
            if ($methods -cnotcontains $method) { throw "Missing $method in loader entry." }
        }
    }
    if ($entry.Count -ne 1 -or $entry[0] -cne 'HillCrew.Host.CrewMod') { throw 'Expected one Hill Crew entry point.' }
    foreach ($module in 'Foot.WalkerModule','Net.NetworkModule','Hooks.HookModule','Seats.SeatModule','Winch.WinchModule',
        'Net.HillNetTransport','Foot.UnityFootPort','Seats.UnitySeatPort','Winch.NativeWinchPort','Hooks.NativeHookPort') {
        if (!$classes["HillCrew.$module"]) { throw "Missing $module" }
    }
    [pscustomobject]@{ Name=$name; Version=$version; Machine=$machine; Entry=$entry[0]; Loader=$refs['MelonLoader'];
        Harmony=$refs['0Harmony']; Modules=5; SHA256=(Get-FileHash -LiteralPath $Dll -Algorithm SHA256).Hash.ToLowerInvariant() }
} finally {
    if ($pe) { $pe.Dispose() }
    $stream.Dispose()
}
