param(
    [string]$Editor=$env:UNITY_EDITOR,
    [string]$Game=$env:SPT_GAME
)
$ErrorActionPreference='Stop'
$project=Join-Path $PSScriptRoot '..\obj\ItemAnimationCheck'
foreach($folder in 'Assets\Editor','ProjectSettings','Packages'){
    New-Item -ItemType Directory -Force -Path (Join-Path $project $folder) | Out-Null
}
Copy-Item -LiteralPath "$PSScriptRoot\ItemUnityCheck.cs" -Destination "$project\Assets\Editor" -Force
$content=Resolve-Path -LiteralPath "$Game\EscapeFromTarkov_Data\StreamingAssets\Windows\assets\content"
Set-Content "$project\content.path" -Value $content.Path -Encoding utf8
Set-Content "$project\ProjectSettings\ProjectVersion.txt" 'm_EditorVersion: 6000.7.1f1' -Encoding ascii
Set-Content "$project\Packages\manifest.json" '{"dependencies":{"com.unity.modules.animation":"1.0.0","com.unity.modules.assetbundle":"1.0.0"}}' -Encoding ascii
$log=Join-Path $project 'items.log'
$argsUnity="-batchmode -nographics -quit -projectPath `"$project`" -executeMethod ItemUnityCheck.Run -logFile `"$log`""
$process=Start-Process -FilePath $Editor -ArgumentList $argsUnity -WindowStyle Hidden -PassThru -Wait
$results=Get-Content $log
$results | Select-String '^ItemPose |^Hand range|^Exception:|error CS|^PASS EFT item playback'
if($process.ExitCode -ne 0 -or !($results -match '^PASS EFT item playback')){throw "Unity check failed. See $log"}

