using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using EFT.UI;

[assembly:AssemblyVersion(RaidReplay.Plugin.Version+".0")]
[assembly:AssemblyFileVersion(RaidReplay.Plugin.Version+".0")]
[assembly:AssemblyInformationalVersion(RaidReplay.Plugin.Version)]
[assembly:System.Runtime.Versioning.SupportedOSPlatform("windows")]
[assembly:AssemblyTitle("Raid Replay")]
namespace RaidReplay
{
    [BepInPlugin("local.spt.raidreplay","Raid Replay",Plugin.Version)]
    [BepInDependency(Plugin.SptCoreId, BepInDependency.DependencyFlags.HardDependency)]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed partial class Plugin : BepInEx.Unity.IL2CPP.BasePlugin
    {
        internal const string Version = "2.1.0";
        internal const string SptCoreId = "com.sptushonka.core";
        internal new static ReplayLog Log;
        ConfigEntry<int> hz;
        internal static ConfigEntry<bool> Distant;
        ConfigEntry<bool> record;
        ReplaySettings settings;
        string home;
        static string profile="local";
        RaidCapture capture;
        ArchiveUI archive;
        ReplayMap map;
        Viewer viewer;
        TapeWriter tape;
        ModelCapture visuals;
        EffectCapture effects;
        FilmLighting lighting;
        DoorTape doors;
        Library recording;
        Harmony hooks;
        int dropped;
        bool shut,ready;
        string lastError;
        float retry;

        bool soundEnabled,poseWarning,archiveEnabled;
        float languageCheck;
        public override void Load()
        {
            home=Path.Combine(BepInEx.Paths.BepInExRootPath,"RaidReplay");
            Log=new ReplayLog(base.Log,home);
            try
            {
                Log.Note("Loading plugin");
                (hz,record,Distant)=RecordingConfig.Bind(Config);
                Language.Update(System.Globalization.CultureInfo.CurrentUICulture.Name);
                settings=new ReplaySettings(Config,record,hz);
                hooks=new Harmony("local.raidreplay.preview");
                try { InstallCases(hooks); }
                catch(Exception e){Log.LogWarning("Запись гильз",e);}
                try { MenuButton.Install(hooks); archiveEnabled=true; }
                catch(Exception ex){ Log.LogError("Архив отключён, запись остаётся доступной", ex); }
                try { CharacterPanel.Install(hooks); }
                catch(Exception ex){ Log.LogError("Меню предметов архива отключено", ex); }
                try { Preview.Install(hooks); }
                catch(Exception ex){ Log.LogWarning("Выбор оружия для модели недоступен", ex); }
                try { EffectCapture.Install(hooks); soundEnabled=true; }
                catch(Exception ex){ Log.LogWarning("Запись звука недоступна", ex); }
                hooks.Patch(AccessTools.Method(typeof(MenuScreen),"Show",new[]{typeof(EFT.UI.Matchmaker.MatchmakerPlayersController),
                    typeof(EFT.Expansions.ExpansionsPlayerInfo),typeof(EFT.GameModeDescriptor),typeof(EFT.Profile),
                    typeof(EFT.SeasonalRewards.SeasonalRewardController)}),
                    postfix:new HarmonyMethod(typeof(Plugin),nameof(MenuShown)));
                archive=new ArchiveUI(Storage,(r,k,film)=>Open(r,null,k,film),settings);
                capture=new RaidCapture(()=>settings.RecordingHz,Begin,Sample,End,(i,p)=>visuals?.Add(i,p),
                    (i,p)=>visuals?.BindCorpse(i,p),p=>visuals?.Fill(p));
                ReplayLoop.Owner=this;
                AddComponent<ReplayLoop>();
                ready=true;
                Log.LogInfo($"Raid Replay {Version} | Готов к записи SPT {Log.SptVersion} | {hz.Value} Гц");
                Log.Note($"record={record.Value} distant={Distant.Value} archive={archiveEnabled} audio={soundEnabled}");
            }
            catch(Exception e){Log.LogError("Raid Replay | Ошибка запуска", e);Shutdown();}
        }
        static void MenuShown(EFT.Profile __3)
        {
            string key=__3?.Id;
            if(string.IsNullOrEmpty(key) || key.Length>64)return;
            foreach(char c in key) if(!char.IsLetterOrDigit(c) && c!='-' && c!='_')return;
            profile="p_"+key;
            Log.LogInfo("Главное меню • выбран архив профиля");
        }
        Library Storage()=>new Library(Path.Combine(home,"Raids",profile),s=>Log.Game.LogWarning(s),
            (stage,ex)=>Log.LogWarning(stage,ex));
        void Begin(RaidInfo info)
        {
            Log.Note($"Recording start | map={ReplayLog.Map(info.Map)} Hz={info.Hz} distant={Distant.Value}");
            StopViewer();
            archive.Close();
            recording=Storage();
            string folder=recording.Folder(info);
            if(settings.AutoClean.Value)
            {
                try
                {
                    int removed=recording.TrimForNext(settings.Limit.Value);
                    if(removed>0)Log.Note($"Auto cleanup | removed={removed}");
                }
                catch(Exception e){Log.LogWarning("Автоочистка архива",e);}
            }
            tape=new TapeWriter(folder);
            StartCases();
            lighting=new FilmLighting();
            visuals=new ModelCapture(folder,info);
            if(soundEnabled) effects=new EffectCapture(()=>capture.Elapsed);
            try{doors=DoorTape.Capture();}
            catch(Exception e){Log.LogWarning("Двери", e);}
            poseWarning=false;
            dropped=0;
            Log.Game.LogInfo("Начата запись • "+info.Map+" • "+info.Hz+" Гц");
        }
        bool Sample(Frame frame)
        {
            if(tape==null)return false;
            lighting?.Sample(frame.Time);
            SampleCases(frame.Time);
            try { visuals.Fill(frame); }
            catch(Exception e) { if(!poseWarning){poseWarning=true;Log.LogWarning("Запись скелета", e);} }
            effects?.Tick(frame.Time);
            if(doors!=null)
                try{doors.Sample(frame.Time);}
                catch(Exception e){doors=null;Log.LogWarning("Двери", e);}
            if(tape.Add(frame))return true;
            dropped++;
            return false;
        }
        void End(RaidInfo info)
        {
            Log.Note($"Recording finish | queued={tape?.Frames} dropped={dropped} t={info.Duration:F2}s");
            var saved=tape;
            FinishCases(recording.Folder(info));
            tape=null;
            var sound=effects;
            effects=null;
            sound?.Cancel();
            var motion=doors;
            doors=null;
            var light=lighting;
            lighting=null;
            try {visuals?.Dispose();}
            catch(Exception e){Log.LogWarning("Завершение записи моделей", e);}
            finally {visuals=null; saved?.Dispose();}
            if(saved==null || saved.Frames==0){ Log.LogWarning("No frames to save");return; }
            info.Duration=saved.LastTime;
            try{sound?.Finish(recording.Folder(info));}
            catch(Exception e){Log.LogWarning("Не удалось сохранить звуки", e);}
            try{light?.Save(recording.Folder(info));}
            catch(Exception e){Log.LogWarning("Не удалось сохранить свет",e);}
            try{motion?.Save(recording.Folder(info));}
            catch(Exception e){Log.LogWarning("Не удалось сохранить двери", e);}
            try
            {
                info.Grenades.Save(recording.Folder(info));
                Log.LogInfo($"Гранаты • записано {info.Grenades.Flights.Count} • срабатываний {info.Grenades.Flights.FindAll(g=>g.Detonated).Count}");
            }
            catch(Exception e){Log.LogWarning("Не удалось сохранить гранаты", e);}
            try
            {
                if(info.Hits!=null)
                {
                    info.Hits.Save(recording.Folder(info));
                    Log.LogInfo($"Попадания • всего {info.Hits.Events.Count} • по игроку {info.Hits.Incoming} • по другим через Fika {info.Hits.FikaCount}");
                }
            }
            catch(Exception e){Log.LogWarning("Не удалось сохранить попадания", e);}
            Library.Commit(recording.Folder(info),info);
            Log.LogInfo($"Записано • {ReplayLog.Map(info.Map)} • {saved.Frames} кадров • {info.Actors.Count} участников • {info.Shots.Count} выстрелов • {info.Result} • пропусков очереди {dropped}");
        }
        void Open(RaidInfo info,Gear gear,int kill=-1,bool film=false)
        {
            if(viewer!=null || capture.Active || !archive.Open)return;
            Log.Note($"Open replay | map={ReplayLog.Map(info.Map)} format={info.Version} Hz={info.Hz} duration={info.Duration:F2} actors={info.Actors.Count} killIndex={kill}");
            map ??= new ReplayMap();
            Log.BeginReplay();
            try { viewer=new Viewer(Storage(),map,info,gear,settings,kill,film); }
            catch { Log.EndReplay();throw; }
            archive.Suspend();
        }
        void StopViewer()
        {
            var old=viewer;
            viewer=null;
            try { old?.Dispose(); }
            finally { Log.EndReplay(); }
            if (old != null && archive != null && archive.Open) archive.Resume();
        }
        internal void LateUpdate()
        {
            if(!ready || shut)return;
            try
            {
                capture.Update();
                if(capture.Active || !archiveEnabled)return;
                ReplayUI.ScalePercent=settings.Zoom.Value;
                if (Time.unscaledTime >= languageCheck)
                {
                    languageCheck = Time.unscaledTime + 1;
                    var culture = EFT.LocalizationManager.Instance?.Culture;
                    if(culture!=null) Language.Update(culture);
                }
                if(viewer!=null)
                {
                    viewer.Update();
                    if(viewer.Done) StopViewer();
                }
                else if(Time.unscaledTime>=retry) archive.Update();
            }
            catch(Exception ex){Fault(ex);}
        }
        internal void OnGUI()
        {
            if(!ready || shut || !archiveEnabled || capture.Active)return;
            try
            {
                if(viewer!=null)viewer.Draw();
                else archive.Draw();
            }
            catch(Exception ex){Fault(ex);}
        }
        void Fault(Exception ex)
        {
            if(lastError!=ex.Message)Log.LogError("Plugin update | "+(viewer?.DiagnosticState ?? (capture.Active ? "recording" : "menu")),ex);
            lastError=ex.Message;retry=Time.unscaledTime+3;
            try{StopViewer();}finally{archive.Close();}
        }
        public override bool Unload()
        {
            Shutdown();
            return true;
        }
        internal void Shutdown()
        {
            if(shut)return;
            shut=true;
            if(ReplayLoop.Owner==this) ReplayLoop.Owner=null;
            void Safe(Action action){try{action();}catch(Exception e){Log.LogWarning("Shutdown",e);}}
            Safe(()=>capture?.Dispose());
            ClearCases();
            Safe(StopViewer);
            Safe(()=>archive?.Dispose());
            Safe(ReplayUI.Release);
            Safe(()=>map?.Dispose());
            Safe(()=>hooks?.UnpatchSelf());
            Log.Note("Shutdown complete");
        }
    }
}


