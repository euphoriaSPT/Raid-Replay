param([string]$Editor=$env:UNITY_EDITOR)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$project=Join-Path $root 'obj\TimingProbe'
foreach($folder in 'Assets','ProjectSettings','Packages'){
    New-Item -ItemType Directory -Force -Path (Join-Path $project $folder) | Out-Null
}
Copy-Item -LiteralPath "$root\src\ReplayRenderGate.cs","$PSScriptRoot\TimingProbe.cs" -Destination "$project\Assets" -Force
Set-Content -LiteralPath "$project\ProjectSettings\ProjectVersion.txt" -Value 'm_EditorVersion: 6000.7.1f1' -Encoding ascii
Set-Content -LiteralPath "$project\Packages\manifest.json" -Encoding ascii -Value '{"dependencies":{"com.unity.modules.imgui":"1.0.0","com.unity.modules.animation":"1.0.0","com.unity.modules.screencapture":"1.0.0"}}'
$log=Join-Path $root 'obj\timing.log'
$arguments="-batchmode -force-d3d11 -projectPath `"$project`" -executeMethod TimingProbe.Run -logFile `"$log`""
$process=Start-Process -FilePath $Editor -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
$result=Get-Content -LiteralPath $log | Where-Object {$_ -like 'TimingProbe max pixels*'}
$result
if($process.ExitCode -ne 0 -or !$result){throw "TimingProbe failed. See $log"}

