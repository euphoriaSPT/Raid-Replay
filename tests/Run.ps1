param([string]$Game,[string]$Dll)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$managed=Join-Path $Game 'BepInEx\interop'
$dir=Join-Path $root 'obj\checks'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
& node "$PSScriptRoot\Scenes.cjs" $Game
if($LASTEXITCODE){throw 'Несовпадение метаданных сцен'}
$version=(& dotnet --list-sdks | Select-Object -Last 1)
if ($version -notmatch '^(\S+) \[(.+)\]') {throw 'Нужен .NET SDK'}
$csc=Join-Path "$($Matches[2])\$($Matches[1])" 'Roslyn\bincore\csc.dll'
$files=@('src\BallisticEvents.cs','src\BoltClock.cs','src\Model.cs','src\Language.cs','src\GearLayout.cs','src\KillTimeline.cs','src\Tape.cs','src\Motion.cs','src\SoundTape.cs','src\GrenadeTape.cs','src\CaseTape.cs','src\ReplayItems.cs','tests\TapeChecks.cs','tests\MotionChecks.cs','tests\ReplayItemChecks.cs') | ForEach-Object {Join-Path $root $_}
$files+=@('src\LabCylinders.cs','src\ReplaySettings.cs','src\SettingsLanguage.cs','tests\ArchiveChecks.cs') | ForEach-Object {Join-Path $root $_}
$files+=@('src\HitTape.cs','src\HitCells.cs','src\HitFraming.cs','src\HitZoom.cs','tests\HitChecks.cs') | ForEach-Object {Join-Path $root $_}
$files+=Join-Path $root 'src\TabTransition.cs'
$files+=Join-Path $root 'src\ArchiveInput.cs'
$files+=Join-Path $root 'src\MotionCodec.cs'
$files+=Join-Path $root 'src\ReplayFonts.cs'
$files+=Join-Path $root 'src\ModelLoadGate.cs'
$files+=@('src\FilmProject.cs','tests\FilmProjectChecks.cs') | ForEach-Object {Join-Path $root $_}
$files+=@('src\FilmRig.cs','tests\FilmRigChecks.cs') | ForEach-Object {Join-Path $root $_}
$files+=@('src\FilmAudioMix.cs','src\FilmAudioWav.cs','tests\FilmAudioChecks.cs') | ForEach-Object {Join-Path $root $_}
$refs=Get-ChildItem "$Game\dotnet\*.dll" | Where-Object { $_.Name -match '^(mscorlib|netstandard|System\.)' -and $_.Name -notlike '*.Native.dll' }
$libs=@("$managed\UnityEngine.CoreModule.dll","$managed\Il2Cppmscorlib.dll","$Game\BepInEx\core\Il2CppInterop.Runtime.dll","$Game\BepInEx\core\Il2CppInterop.Common.dll")
$libs+="$Game\BepInEx\core\BepInEx.Core.dll","$Game\BepInEx\core\MonoMod.Backports.dll","$Game\BepInEx\core\SemanticVersioning.dll"
$flags=($refs.FullName + $libs) | ForEach-Object { "-r:$_" }
Copy-Item -LiteralPath $libs -Destination $dir -Force
& dotnet $csc -noconfig -nologo -nostdlib -optimize+ -target:exe -nowarn:0649 @flags "-resource:$root\assets\HitCells.bin,RaidReplay.HitCells.bin" "-out:$dir\Checks.dll" @files
if($LASTEXITCODE){throw 'Ошибка сборки тестов'}
'{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' | Set-Content -Path "$dir\Checks.runtimeconfig.json" -Encoding ASCII
& dotnet "$dir\Checks.dll" $dir
if($LASTEXITCODE){throw 'Ошибка проверки записи'}
# Exercise the exact adapter sources offline with a command-recording test double.
# The executable is isolated from the real game binaries and the plugin project.
$adapter=@('src\Motion.cs','src\AnimatorBindings.cs','src\ItemCommands.cs','src\RaidAnimation.cs','tests\RaidAnimationHarness.cs','src\ReplayAnimator.cs','src\WeaponContact.cs','tests\AnimatorHarness.cs','tests\AnimatorChecks.cs') |
    ForEach-Object {Join-Path $root $_}
$systemRefs=$refs.FullName | ForEach-Object { "-r:$_" }
& dotnet $csc -noconfig -nologo -nostdlib -optimize+ -target:exe -nowarn:0649 @systemRefs "-out:$dir\AnimatorChecks.dll" @adapter
if($LASTEXITCODE){throw 'Ошибка сборки проверки Animator'}
& dotnet exec --runtimeconfig "$dir\Checks.runtimeconfig.json" "$dir\AnimatorChecks.dll"
if($LASTEXITCODE){throw 'Ошибка проверки Animator'}
& dotnet $csc -noconfig -nologo -nostdlib -optimize+ -target:exe @flags "-out:$dir\UnityCheck.dll" "$PSScriptRoot\UnityCheck.cs" "$PSScriptRoot\FilmLightingChecks.cs"
if($LASTEXITCODE){throw 'Ошибка сборки проверки DLL'}
& dotnet exec --runtimeconfig "$dir\Checks.runtimeconfig.json" "$dir\UnityCheck.dll" $Game $Dll
if($LASTEXITCODE){throw 'Ошибка загрузки типов DLL'}
Add-Type -Path "$Game\BepInEx\core\Mono.Cecil.dll"
$mod=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($Dll)
$gameAsm=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\Assembly-CSharp.dll")
try {
    $bodies=@($mod.MainModule.GetTypes())
    $plugin=$mod.MainModule.GetType('RaidReplay.Plugin')
    if($plugin.BaseType.FullName -ne 'BepInEx.Unity.IL2CPP.BasePlugin' -or 'Load' -notin $plugin.Methods.Name){throw 'Нет точки входа IL2CPP'}
    $core=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$Game\BepInEx\plugins\sptushonka\SPTushonka.Core.dll")
    try {
        # Cecil needs BepInEx.Core to decode the DependencyFlags enum.
        $mod.MainModule.AssemblyResolver.AddSearchDirectory("$Game\BepInEx\core")
        $dependency=$plugin.CustomAttributes | Where-Object {$_.AttributeType.Name -eq 'BepInDependency'}
        $spt=$core.MainModule.GetType('SPTushonka.Core.Plugin').CustomAttributes | Where-Object {$_.AttributeType.Name -eq 'BepInPlugin'}
        if(!$spt -or !$dependency.HasConstructorArguments -or $dependency.ConstructorArguments[0].Value -ne $spt.ConstructorArguments[0].Value){throw 'Не совпадает идентификатор ядра SPT'}
        $sptVersion=$spt.ConstructorArguments[2].Value
    } finally { $core.Dispose() }
    foreach($name in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','Il2CppInterop.Common'){
        $reference=$mod.MainModule.AssemblyReferences | Where-Object Name -eq $name
        $actual=[Reflection.AssemblyName]::GetAssemblyName("$Game\BepInEx\core\$name.dll")
        if($reference.Version -ne $actual.Version){throw "Версия ссылки на $name не совпадает с установленной"}
    }
    $project=[xml](Get-Content -Raw -LiteralPath "$root\RaidReplay.csproj")
    if($project.Project.PropertyGroup.Version -ne $mod.Name.Version.ToString(3)){throw 'Разные версии проекта и DLL'}
    Write-Output "PASS • SPT $sptVersion, идентификатор ядра и версии библиотек BepInEx и Il2CppInterop"
    if('LateUpdate' -notin $mod.MainModule.GetType('RaidReplay.ReplayLoop').Methods.Name){throw 'Нет цикла записи'}
    # Interop exposes CaptureScreenshotIntoRenderTexture, but EFT has no native implementation.
    if ('UnityEngine.ScreenCapture' -in $mod.MainModule.GetTypeReferences().FullName) {
        throw 'Архив не должен зависеть от захвата экрана Unity'
    }
    $preview=$mod.MainModule.GetType('RaidReplay.Preview')
    $calls=$preview.Methods.Where({$_.HasBody}).Body.Instructions.Operand | Where-Object {$_ -is [Mono.Cecil.MethodReference]} | ForEach-Object {$_.DeclaringType.FullName+'::'+$_.Name}
    if('MenuPlayerPoser::LateUpdate' -notin $calls -or 'UnityEngine.Transform::SetParent' -in $calls -or $mod.MainModule.GetType('RaidReplay.ArmFit')){throw 'Неверная привязка модели повтора'}
    if($gameAsm.MainModule.GetType('PlayerBones').Methods.Where({$_.Name -eq 'ShiftWeaponRoot'}).Count -ne 1){throw 'Изменился ShiftWeaponRoot'}
    Write-Output 'PASS • вызов MenuPlayerPoser.LateUpdate и наличие ShiftWeaponRoot в DLL'
    $effectsCalls=$bodies.Where({$_.Name -in 'ShotEmitter','ShotParticles','Preview','ReplayObjects'}).Methods.Where({$_.HasBody}).Body.Instructions.Operand |
        Where-Object {$_ -is [Mono.Cecil.MethodReference]} | ForEach-Object {$_.DeclaringType.FullName+'::'+$_.Name}
    foreach($api in 'FirearmsEffects::Init','MuzzleJet::RandomizeMaterial','MuzzleManager::SetT',
        'MuzzleLight::OnShot','MuzzleManager::LateUpdateLights','Il2CppSystems.Effects.Effects/Effect/ParticleSys::Emit',
        'Il2CppSystems.Effects.Effects/Effect::get_MaterialTypes'){
        if($api -notin $effectsCalls){throw "Отсутствует эффект EFT $api"}
    }
    foreach($api in 'UnityEngine.ParticleSystem::Emit','Il2CppSystems.Effects.Effects::Emit','MuzzleManager::Shot'){
        if($api -in $effectsCalls){throw "Ручная эмиссия или обращение к эффектам активного рейда $api"}
    }
    Write-Output 'PASS • FirearmsEffects, штатные кривые MuzzleManager и селектор попаданий EFT'
    $lab=$mod.MainModule.GetType('RaidReplay.LabLights')
    if(!$lab){throw 'Не восстанавливается яркость ламп Лаборатории'}
    $lightCalls=$lab.Methods.Where({$_.HasBody}).Body.Instructions.Operand | Where-Object {$_ -is [Mono.Cecil.MethodReference]} | ForEach-Object {$_.DeclaringType.FullName+'::'+$_.Name}
    foreach($method in 'CullingLightObject::get__maxLightIntensity','CullingAdvancedLightObject::get__maxLightIntensity',
        'UnityEngine.AnimationCurve::Evaluate','UnityEngine.Light::set_intensity',
        'RenderStackStructure.Features.CustomLights.BaseLight::set_m_Intensity'){
        if($method -notin $lightCalls){throw "Нет команды освещения $method"}
    }
    $renderCalls=$mod.MainModule.GetType('RaidReplay.WorldGraphics').Methods.Where({$_.Name -eq 'RenderRaid'}).Body.Instructions.Operand.Name
    if('Illuminate' -notin $renderCalls){throw 'Лампы Лаборатории не привязаны к камере повтора'}
    Write-Output 'PASS • значения и кривые освещения EFT для Лаборатории'
    $motionCalls=$bodies.Where({$_.Name -in 'ReplayAnimator','RaidAnimation','AnimatorReader','AnimatorBindings','Preview','GameLocomotion','Viewer','WorldGraphics'}).Methods.Where({$_.HasBody}).Body.Instructions.Operand |
        Where-Object {$_ -is [Mono.Cecil.MethodReference]} | ForEach-Object {$_.DeclaringType.FullName+'::'+$_.Name}
    foreach($call in 'IAnimator::GetFloat','IAnimator::GetBool','IAnimator::GetInteger','IAnimator::GetCurrentAnimatorStateInfo',
        'IAnimator::GetNextAnimatorStateInfo','IAnimator::GetLayerWeight','IAnimator::GetTransitionNormalizedTime',
        'UnityEngine.Animator::set_runtimeAnimatorController','UnityEngine.Animator::SetLayerWeight',
        'IAnimator::SetTrigger','IAnimator::ResetTrigger','IAnimator::Update',
        'EFT.NextObservedPlayer.ObservedPlayerAnimatorModel::Apply','EFT.PlayerAnimator::SetMovementDirection',
        'EFT.PlayerAnimator::SetAimAngle','FirearmsAnimator::SetGrenadeFire','FirearmsAnimator::SetGrenadeAltFire',
        'FirearmsAnimator::CheckAmmo','FirearmsAnimator::Reload','MenuPlayerPoser::ForceWeaponIdleState',
        'MenuPlayerPoser::set_Patrol','RaidReplay.ReplayOrigin::Place',
        'UnityEngine.Animator::SetFloat','UnityEngine.Animator::SetBool','UnityEngine.Animator::SetInteger',
        'UnityEngine.Animator::HasState','UnityEngine.Animator::Play','UnityEngine.Animator::CrossFade',
        'UnityEngine.Animator::Update','UnityEngine.Animator::Rebind','UnityEngine.Animator::GetCurrentAnimatorStateInfo',
        'RaidReplay.GameLocomotion::Attach','RaidReplay.GameLocomotion::Detach','RaidReplay.Preview::Animate',
        'RaidReplay.ReplayAnimator::Evaluate','RaidReplay.ReplayAnimator::Dispose'){
        if($call -notin $motionCalls){throw "Нет вызова $call"}
    }
    if('UnityEngine.AnimationClip::SampleAnimation' -in $motionCalls -or 'UnityEngine.Animations.AnimationClipPlayable::Create' -in $motionCalls){throw 'Ручная подстановка клипов в повторах'}
    foreach($method in 'RenderPlayback','RenderFilm'){
        if('RenderRaid' -notin $mod.MainModule.GetType('RaidReplay.Viewer').Methods.Where({$_.Name -eq $method}).Body.Instructions.Operand.Name){throw "Нет рендера EFT в $method"}
    }
    Write-Output 'PASS • параметры и слои EFT, управление временем, выгрузка контроллеров, единый рендер обычного повтора и FilmMaker'
    $grenadeHooks=@($gameAsm.MainModule.GetType('EFT.Grenade').Methods | Where-Object Name -eq 'Explosion')
    if ($grenadeHooks.Count -ne 2 -or !($grenadeHooks | Where-Object { !$_.IsStatic -and $_.Parameters.Count -eq 0 }) -or
        !($grenadeHooks | Where-Object { $_.IsStatic -and $_.Parameters.Count -eq 8 -and $_.Parameters[2].ParameterType.FullName -eq 'UnityEngine.Vector3' }) -or
        ($grenadeHooks.CustomAttributes | Where-Object {$_.AttributeType.Name -eq 'SharedBodyAttribute'})) { throw 'Изменились методы взрыва гранаты' }
    if ('EFT.UI.PlayerModelLoader::CreateWeapon' -notin $calls -or 'Switch' -notin $preview.Methods.Name -or
        'AlignPortrait' -notin $preview.Methods.Name -or 'RestorePortrait' -notin $preview.Methods.Name) {throw 'Нет смены предмета или привязки портрета'}
    Write-Output 'PASS • методы смены предмета, портрета и событий гранат'
    $cache=@{}
    try {
        foreach($line in Get-Content "$root\src\SceneTypes.cs"){
            if($line -notmatch '"([^"]+), ([^"]+)"'){continue}
            $typeName=$Matches[1];$assembly=$Matches[2]
            if(!$cache.ContainsKey($assembly)){$cache[$assembly]=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\$assembly.dll")}
            if(!$cache[$assembly].MainModule.GetType($typeName)){throw "Нет компонента $typeName"}
        }
    } finally {foreach($lib in $cache.Values){$lib.Dispose()}}
    $overloads=$gameAsm.MainModule.GetType('EFT.UI.MenuScreen').Methods | Where-Object {$_.Name -eq 'Show' -and $_.Parameters.Count -eq 5}
    if($overloads.Parameters[3].ParameterType.FullName -ne 'EFT.Profile'){throw 'Изменился аргумент профиля'}
    if(!($gameAsm.MainModule.GetType('BetterSource').Methods | Where-Object {$_.Name -eq 'Release' -and !$_.Parameters.Count})){throw 'Нет BetterSource.Release()'}
    foreach ($asset in 'RaidReplay.Controls.png','RaidReplay.Lucide-LICENSE.txt','RaidReplay.HitCells.bin') {
        if ($asset -notin $mod.MainModule.Resources.Name) {throw "В DLL нет ресурса $asset"}
    }
    $linePoints=0
    $previewCalls=0
    $sceneCalls=0
    $characterViews=@{}
    $detachedControllers=0
    $itemFilters=@{}
    $catalogReads=0
    $ammoReads=0
    $templateLookups=0
    $hitHook=@($gameAsm.MainModule.GetType('EFT.Player').Methods | Where-Object Name -eq ApplyDamageInfo)
    if ($hitHook.Count -ne 1 -or $hitHook[0].IsStatic -or
        ($hitHook[0].Parameters.ParameterType.FullName -join ',') -ne 'EFT.Ballistics.DamageInfo,EBodyPart,EBodyPartColliderType,System.Single' -or
        ($hitHook[0].CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'SharedBodyAttribute' })) {
        throw 'Изменился метод регистрации попадания EFT.Player.ApplyDamageInfo'
    }
    if ('Fika.Core' -in $mod.MainModule.AssemblyReferences.Name) { throw 'Fika должна оставаться необязательной' }
    $fikaPath=Join-Path $Game 'BepInEx\plugins\Fika\Fika.Core.dll'
    if (Test-Path -LiteralPath $fikaPath) {
        $fika=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($fikaPath)
        try {
            $observed=$fika.MainModule.GetType('Fika.Core.Main.Players.ObservedPlayer')
            $target=@($observed.Methods | Where-Object Name -eq ManageAggressor)
            if ($target.Count -ne 1 -or $target[0].IsStatic -or
                ($target[0].Parameters.ParameterType.FullName -join ',') -ne 'EFT.Ballistics.DamageInfo,EBodyPart,EBodyPartColliderType') {
                throw 'Изменился метод Fika ManageAggressor'
            }
            foreach ($name in 'ApplyShot','ApplyClientShot') {
                $body=$observed.Methods.Where({$_.Name -eq $name}).Body
                $calls=@($body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] })
                $send=@($calls | Where-Object {$_.Operand.Name -eq 'SendPlayerPacket'})
                $hit=@($calls | Where-Object {$_.Operand.Name -eq 'ManageAggressor'})
                if ($hit.Count -ne 1 -or $send.Count -ne 1 -or $hit[0].Offset -le $send[0].Offset) {
                    throw "Изменилась обработка попаданий Fika $name"
                }
            }
            Write-Output 'PASS • Fika: один вызов ManageAggressor после отправки у хоста и клиента'
        } finally { $fika.Dispose() }
    }
    $enums=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\PlayerEnums.dll")
    try {
        $parts=$enums.MainModule.GetType('EBodyPart').Fields.Where({$_.IsLiteral -and $_.Constant -lt 7}) | Sort-Object Constant
        if (($parts.Name -join ',') -ne 'Head,Chest,Stomach,LeftArm,RightArm,LeftLeg,RightLeg') { throw 'Изменились номера частей тела' }
    } finally { $enums.Dispose() }
    $targets=@{
        'EFT.UI.MenuScreen'='Show','TranslateCommand'
        'LocationScene'='Awake'
        'EFT.InputSystem.InputNodeAbstract'='TranslateInput'
        'EFT.UI.PlayerModelLoader'='GetItemInHands','CreateWeapon'
        'EFT.GameWorld'='OnGameStarted','Dispose','RegisterGrenade'
        'EFT.Grenade'='Explosion','OnExplosion'
        'SmokeGrenade'='OnExplosion'
        'VolumetricGrenade'='OnExplosion'
        'EFT.LocalGame'='Stop'
        'EFT.Ballistics.BallisticsCalculator'='UpdateShots'
        'EFT.ModernLoadScenesFromPreset'='LoadScene'
        'BetterSource'='Play','PlayScheduled','Release'
        'SuperSource'='SetScheduledEndTime'
        'SimpleSource'='SetScheduledEndTime'
    }
    foreach($name in $targets.Keys){
        $type=$gameAsm.MainModule.GetType($name)
        foreach($method in $targets[$name]){
            if(!($type.Methods | Where-Object {$_.Name -eq $method -and $_.HasBody})){throw "Нет метода $name.$method"}
        }
    }
    $menuHooks=@{
        'EFT.UI.BaseItemContextInteractions'='ExecuteInteractionInternal','IsActive','IsInteractive'
        'EFT.GameWorld'='RegisterGrenade'
        'EFT.Grenade'='OnExplosion'
        'SmokeGrenade'='OnExplosion'
        'VolumetricGrenade'='OnExplosion'
        'EFT.UI.OtherPlayerProfileItemContextInteraction'='get_AvailableInteractions'
        'EFT.UI.ItemUiContext'='InitSpecificationPanel'
    }
    foreach($name in $menuHooks.Keys) {
        $type=$gameAsm.MainModule.GetType($name)
        foreach($method in $menuHooks[$name]) {
            $matchesFound=@($type.Methods | Where-Object Name -eq $method)
            if($matchesFound.Count -ne 1 -or !$matchesFound[0].HasBody -or
                ($matchesFound[0].CustomAttributes | Where-Object {$_.AttributeType.Name -eq 'SharedBodyAttribute'})){
                throw "Недоступен метод штатного меню $name.$method"
            }
        }
    }
    foreach ($t in $bodies) {
        if ($t.FullName -match '^RaidReplay\.(MapCapture|MapFile|MapReadback|MapChecks)' -or 'TestOnly' -in $t.Methods.Name -or 'TestArchiveFrame' -in $t.Methods.Name){throw "Лишний код в сборке $t"}
        if ($t.FullName -match '^RaidReplay\.(Actor|Gear|RaidInfo|Kill|Frame|Pose|Shot|Cue|Effect|Flight|Flight/Sample|GrenadeTape|HitRecord|HitTape)$'){
            foreach($f in $t.Fields) {
                if ($f.FieldType.FullName -match 'EFT\.|JsonType\.|UnityEngine\.(Transform|Object|GameObject)') {throw "Игровой объект в снимке $f"}
            }
        }
        foreach($method in $t.Methods) {
            if(!$method.HasBody){continue}
            foreach($i in $method.Body.Instructions) {
                if($i.Operand -isnot [Mono.Cecil.MemberReference]) {continue}
                $api=$i.Operand.DeclaringType.FullName
                if($i.OpCode.Name -in 'call','callvirt','newobj'){
                    if ($api -in 'EFT.Grenade','GrenadeFactory','Throwable' -and $i.Operand.Name -notlike 'get_*') {throw "Игровое действие вместо чтения гранаты $i"}
                    if($api -eq 'UnityEngine.LineRenderer'){
                        if($i.Operand.Name -like 'SetPositions*'){throw 'Недоступный в EFT 48982 вызов LineRenderer.SetPositions'}
                        if($i.Operand.Name -eq 'SetPosition'){$linePoints++}
                    }
                    if($api -eq 'EFT.ModernLoadScenesFromPreset' -and $i.Operand.Name -eq 'LoadScene'){$sceneCalls++}
                    if($api -match '^EFT\.(TarkovApplication|BotController|BotsController|LocalGame$|ClientGame$|IBackendSession)' -or
                       $i.Operand.Name -match '^(CreateGameWorld|LoadMapAndData|SpawnLoot|SaveProfile|SendRaidResult|LocalGameCreate)' -or
                       ($api -match '^EFT\.GameWorld$' -and $i.Operand.Name -match '^(\.ctor|Create|Init|Spawn)')){throw "Запуск игрового рейда $i"}
                }
                if($t.FullName -match '^RaidReplay\.(ArchiveUI|HitView|Viewer|WorldGraphics|MenuButton|Figure)($|/)' -and $api -match '^EFT\.(InventoryLogic\.|Profile|ItemFactory|IEftSession|GameWorld)'){throw "Доступ интерфейса к инвентарю $i"}
                if($t.FullName -match '^RaidReplay\.(ArchiveItemContext|CharacterPanel)($|/)' -and
                    $api -match '^UnityEngine\.GUI(Layout)?$|^RaidReplay\.ReplayUI$'){throw "Ручная отрисовка меню предмета $i"}
                if($api -eq 'EFT.InventoryLogic.InventoryController'){
                    if ($t.FullName -ne 'RaidReplay.ReplayEquipment' -or $method.Name -ne 'Controller' -or
                        $i.OpCode.Name -ne 'newobj' -or $i.Previous.Previous.Operand.DeclaringType.FullName -ne 'EFT.NextObservedPlayer.ObservedPlayerInventoryInfo'){
                        throw "Нужен отдельный контроллер экипировки $i"
                    }
                    $detachedControllers++
                }
                if ($t.FullName -eq 'RaidReplay.CharacterPanel' -and $i.Operand.Name -eq 'Show' -and
                    $api -in 'EFT.UI.EquipmentTab','EFT.UI.ContainersPanel','EFT.UI.InfoWindow','EFT.UI.GridWindow','EFT.UI.SimpleContextMenu') {$characterViews[$api]=$true}
                if($api -eq 'RaidReplay.ReplayEquipment' -and $i.Operand.Name -eq 'FilterUnavailable'){
                    $itemFilters[$t.FullName+'::'+$method.Name]=$true
                }
                $readGrenades=$t.FullName -eq 'RaidReplay.ModelIndex' -and $method.Name -eq 'IndexGrenades'
                $readAmmo=$t.FullName -eq 'RaidReplay.RaidCapture' -and $method.Name -eq 'ReadAmmo'
                if($readGrenades -and $api -eq 'EFT.ItemFactory' -and $i.Operand.Name -eq 'get_ItemTemplates'){
                    $grenadeCatalog=$true
                } elseif($readAmmo -and $api -eq 'EFT.ItemFactory' -and $i.Operand.Name -eq 'get_ItemTemplates'){
                    $ammoReads++
                } elseif($api -eq 'EFT.ItemFactory' -and $i.Operand.Name -eq 'get_ItemTemplates' -and
                    $t.FullName -eq 'RaidReplay.ReplayEquipment' -and $method.Name -eq 'FilterUnavailable'){
                    $catalogReads++
                } elseif($api -match '^EFT\.(InventoryLogic\.Stash|IEftSession|ItemFactory)|^System\.Net\.|^UnityEngine\.Networking\.'){
                    throw "Неожиданная операция $i"
                }
                if($api -eq 'JsonType.ItemTemplates' -or $api -like '*Dictionary*<EFT.MongoID,EFT.InventoryLogic.ItemTemplate>'){
                    if ($readAmmo -and $i.Operand.Name -eq 'TryGetValue') { $templateLookups++ }
                    elseif ($readGrenades -and $i.Operand.Name -in 'GetEnumerator','get_Current','MoveNext') { $grenadeEnumerator=$true }
                    elseif ($i.Operand.Name -ne 'ContainsKey') { throw "Недопустимый доступ к каталогу предметов $i" }
                }
                if($api -match '^EFT\.(InventoryLogic\.(InventoryController|InventoryEquipment|Item)|Profile)$' -and $i.Operand.Name -match '^set_'){throw "Изменение игрового предмета $i"}
                if($i.OpCode.Name -in 'stfld','stsfld' -and $api -match '^EFT\.(InventoryLogic\.|Profile)'){throw "Запись в инвентарь $i"}
                if($api -eq 'EFT.UI.PlayerModelLoader' -and $i.Operand.Name -eq 'Load'){
                    $before=$i.Previous
                    for ($j=0; $j -lt 28 -and $null -ne $before; $j++) {
                        if ($before.OpCode.Name -eq 'ldc.r4' -and $before.Previous.OpCode.Name -eq 'ldnull') { $previewCalls++;break }
                        $before=$before.Previous
                    }
                }
            }
        }
    }
    if(!$grenadeCatalog -or !$grenadeEnumerator){throw 'Нет чтения шаблонов гранат'}
    if($catalogReads -ne 1 -or $itemFilters.Count -ne 2 -or !$itemFilters['RaidReplay.ModelIndex::Descriptor'] -or
        !$itemFilters['RaidReplay.ReplayEquipment::Load']){throw 'Нет проверки шаблонов при чтении моделей и экипировки'}
    Write-Output 'PASS • проверка шаблонов для моделей и экипировки, каталог доступен только для чтения'
    if ($ammoReads -ne 1 -or $templateLookups -ne 1) { throw 'Не подтверждено чтение патрона' }
    Write-Output 'PASS • метод попаданий, номера 7 частей тела, чтение шаблона патрона при записи'
    if (!$linePoints){throw 'Не найдена передача точек траектории'}
    Write-Output 'PASS • линии используют SetPosition без SetPositions_Injected'
    if ($previewCalls -ne 1){throw 'Не подтверждён вызов PlayerModelLoader.Load без контроллера инвентаря'}
    if ($sceneCalls -ne 1){throw 'Не подтверждена загрузка сцены штатным загрузчиком EFT'}
    if ($characterViews.Count -ne 5 -or $detachedControllers -ne 1 -or $mod.MainModule.Resources.Name -contains 'RaidReplay.Character.png'){
        throw 'Не подтверждены штатные панели персонажа и отдельный инвентарь'
    }
    Write-Output 'PASS • штатные панели EFT и изолированный контроллер снаряжения'
    Write-Output 'PASS • штатная загрузка сцены, без запуска рейда, генерации лута и отправки результата в профиль'
    Write-Output 'PASS • методы SPT найдены, снимки изолированы, нет записи в инвентарь и вызовов сети, в 3D-осмотр передан пустой контроллер'
}
finally {$mod.Dispose();$gameAsm.Dispose()}

