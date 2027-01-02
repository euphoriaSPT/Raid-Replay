param(
    [string]$Editor=$env:UNITY_EDITOR,
    [string]$Game=$env:SPT_GAME
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$project=Join-Path $root 'obj\UnityOriginCheck'
$content=Resolve-Path -LiteralPath "$Game\EscapeFromTarkov_Data\StreamingAssets\Windows\assets\content"
$log=Join-Path $project 'probe.log'
foreach($folder in 'Assets\Editor','ProjectSettings','Packages'){
    New-Item -ItemType Directory -Force -Path (Join-Path $project $folder) | Out-Null
}
Copy-Item -LiteralPath "$root\src\ReplayOrigin.cs","$root\src\WeaponContact.cs","$PSScriptRoot\UnityOriginCheck.cs" -Destination "$project\Assets\Editor" -Force
Set-Content -LiteralPath "$project\content.path" -Value $content.Path -Encoding utf8
Set-Content -LiteralPath "$project\ProjectSettings\ProjectVersion.txt" -Value 'm_EditorVersion: 6000.7.1f1' -Encoding ascii
Set-Content -LiteralPath "$project\Packages\manifest.json" -Encoding ascii -Value '{"dependencies":{"com.unity.modules.particlesystem":"1.0.0","com.unity.modules.animation":"1.0.0","com.unity.modules.assetbundle":"1.0.0"}}'
$arguments="-batchmode -nographics -quit -projectPath `"$project`" -executeMethod UnityOriginCheck.Run -logFile `"$log`""
$process=Start-Process -FilePath $Editor -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
$results=Get-Content -LiteralPath $log
$results | Select-String '^ReplayOrigin |^PASS ReplayOrigin|^Exception:|error CS'
if($process.ExitCode -ne 0 -or !($results -match '^PASS ReplayOrigin in Unity')){throw "Unity test failed. See $log"}

