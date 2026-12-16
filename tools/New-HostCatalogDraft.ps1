# Offline draft only. Input is a verified EvidenceSnapshot JSON, never a binary selected by filename.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SnapshotPath,
      [Parameter(Mandatory)][ValidateRange(1,1000000000)][long]$Revision,
      [string[]]$Groups=@(),[string]$ScalarEntriesPath,
      [Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSVersion -lt [version]'7.4'){throw 'Use PowerShell 7.4+'}
$members=@{
 FidelityFx=@('advanced_settings.hpp','xemfg/native_ffx.cpp')
 GenerationMethod=@('addon.cpp','xmx_generator.hpp','config_store.hpp')
 Borderless=@('addon.cpp','dlssg_display.hpp')
 Panel=@('addon.cpp','advanced_settings.hpp','config_store.hpp','panel_window.inl')
 XeMfgInputs=@('addon.cpp','advanced_settings.hpp','xemfg/native_bridge.cpp','xemfg/native_profiles.hpp')
 NativeLatency=@('addon.cpp','advanced_settings.hpp','xemfg/native_bridge.cpp','xemfg/native_controls.cpp','xemfg/vendor/sdk_pacing.cpp')
 NativeOutput=@('addon.cpp','advanced_settings.hpp','xemfg/native_bridge.cpp','xemfg/native_continuity.cpp')
}
if((!$Groups.Count -and !$ScalarEntriesPath) -or @($Groups|Sort-Object -Unique).Count -ne $Groups.Count){throw 'Empty or duplicate groups'}
$paths=@('backend_selection.hpp')
$scalars=@()
if($ScalarEntriesPath){
 if((Get-Item -LiteralPath $ScalarEntriesPath).Length -gt 1MB){throw 'Too large'}
 $scalars=@(Get-Content -LiteralPath $ScalarEntriesPath -Raw -Encoding utf8|ConvertFrom-Json -Depth 16)
 if($scalars.Count -notin 1..64){throw 'Expected 1..64 scalars'}
 $paths+=@('addon.cpp','advanced_settings.hpp','config_store.hpp')
 foreach($entry in $scalars){
    if($entry.File -cne 'MFGAdaUnlock.ini' -or $entry.Section -cnotin 'FrameWarp','Panel' -or
       $entry.Type -cnotin 'Integer','Boolean' -or $entry.Key -in 'Enabled','RuntimePath','TraceCsv','Window','WindowKey','WindowModifier'){throw 'Unsupported scalar'}
    if($entry.Section -ceq 'Panel'){$paths+='panel_window.inl'}else{$paths+='addon_framewarp.inl'}
 }
}
foreach($group in $Groups){
 if($members.Keys -cnotcontains $group){throw "Unknown group $group"}
 $paths+=$members[$group]
}
if((Get-Item -LiteralPath $SnapshotPath).Length -gt 64MB){throw 'Snapshot too large'}
$s=Get-Content -LiteralPath $SnapshotPath -Raw -Encoding utf8 | ConvertFrom-Json -Depth 32
$b=$s.Binding
if($b.AssetName -ceq 'mfgunlock-standalone.dll'){$paths+='standalone/standalone_main.cpp'}
elseif($b.AssetName -cne 'renodx-mfgunlock.addon64' -or $Groups.Count){throw 'Only scalar entries for Add-on'}
if( $b.Artifact.Sha256 -notmatch '^[a-f0-9]{64}$'){throw 'Missing Standalone binding'}
$hashes=[ordered]@{}
foreach($name in ($paths|Sort-Object -Unique)){
 $path='src/addons/mfgunlock/'+$name
 $source=@($s.Sources|Where-Object Path -CEQ $path)
 if($source.Count -ne 1){throw "Missing or ambiguous $path"}
 $bytes=[Text.Encoding]::UTF8.GetBytes($source[0].Text)
 $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
 if($digest -ne $source[0].Sha256){throw "Invalid digest $path"}
 $hashes[$path]=$digest
}
$contract=[ordered]@{AssetName=$b.AssetName;ReleaseId=$b.ReleaseId;AssetId=$b.AssetId;Tag=$b.Tag;Commit=$b.Commit;ArtifactSha256=$b.Artifact.Sha256;Api='D3D12';Groups=$Groups;Sources=$hashes;Scalars=$scalars}
$json=[ordered]@{Schema=2;Purpose='renodx-mfg-host-settings';KeyId='owner-release-2026';Revision=$Revision;Contracts=@($contract)}|ConvertTo-Json -Depth 12
$stream=[IO.File]::Open($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$stream.Write([Text.Encoding]::UTF8.GetBytes($json))}finally{$stream.Dispose()}
Write-Output 'Draft only. Review source, binary binding and contract semantics before signing.'
