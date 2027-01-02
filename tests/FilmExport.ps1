param([string]$Game=$env:SPT_GAME, [switch]$Keep)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dir=Join-Path $root 'obj\film-export-checks'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$version=(& dotnet --list-sdks | Select-Object -Last 1)
if ($version -notmatch '^(\S+) \[(.+)\]') {throw 'Нужен .NET SDK'}
$csc=Join-Path "$($Matches[2])\$($Matches[1])" 'Roslyn\bincore\csc.dll'
$files=@('src\Language.cs','src\FilmAudioWav.cs','src\FilmExportWriter.cs','src\FilmExportPng.cs','tests\FilmExportChecks.cs') |
    ForEach-Object {Join-Path $root $_}
$refs=Get-ChildItem "$Game\dotnet\*.dll" | Where-Object { $_.Name -match '^(mscorlib|netstandard|System\.)' -and $_.Name -notlike '*.Native.dll' }
$flags=$refs.FullName | ForEach-Object { "-r:$_" }
& dotnet $csc -noconfig -nologo -nostdlib -optimize+ -target:exe @flags "-out:$dir\FilmExportChecks.dll" @files
if($LASTEXITCODE){throw 'Ошибка сборки проверки видео'}
'{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' |
    Set-Content -Path "$dir\FilmExportChecks.runtimeconfig.json" -Encoding ASCII
& dotnet "$dir\FilmExportChecks.dll" $dir (Get-Command ffmpeg.exe).Source (Get-Command ffprobe.exe).Source $Keep.IsPresent
if($LASTEXITCODE){throw 'Ошибка проверки видео'}

