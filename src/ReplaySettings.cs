using System.ComponentModel;
using BepInEx.Configuration;
using UnityEngine;

namespace RaidReplay
{
    internal readonly record struct CameraKeys(KeyCode Forward,KeyCode Left,KeyCode Down)
    {
        internal string MoveLabel => $"{Forward}{Left}SD";
        internal string HeightLabel => $"{Down} E";
        internal (int x,int y,int z) Direction(System.Func<KeyCode,bool> held)
        {
            int Key(KeyCode c)=>held(c) ? 1 : 0;
            return (Key(KeyCode.D)-Key(Left),Key(KeyCode.E)-Key(Down),Key(Forward)-Key(KeyCode.S));
        }
    }

    internal sealed class ReplaySettings
    {
        // Keep enough width for all three archive columns at maximum zoom.
        internal const int MinZoom=80, MaxZoom=115, MaxLimit=9999;
        internal readonly ConfigEntry<int> Hz, Zoom, Limit;
        internal readonly ConfigEntry<bool> Record, AutoClean, NormalPaths, TacticalPaths, Azerty;
        internal CameraKeys Camera => Azerty.Value
            ? new(KeyCode.Z,KeyCode.Q,KeyCode.A) : new(KeyCode.W,KeyCode.A,KeyCode.Q);
        internal int RecordingHz => Record.Value ? Hz.Value : 0;
        internal readonly ConfigEntry<bool> ShowNormalTrails;
        internal float TrailSeconds(bool tactical) => !tactical && !ShowNormalTrails.Value ? 0f :
            (tactical ? TacticalPaths : NormalPaths).Value ? 2.8f : .07f;

        internal ReplaySettings(ConfigFile file, ConfigEntry<bool> record, ConfigEntry<int> hz)
        {
            Record=record;
            Hz=hz;
            ConfigEntry<T> Bind<T>(string key,T value,AcceptableValueBase limits=null) =>
                file.Bind("Raid Replay",key,value,new ConfigDescription("",limits,new BrowsableAttribute(false)));
            Zoom=Bind("ScalePercent",100,new AcceptableValueRange<int>(MinZoom,MaxZoom));
            NormalPaths=Bind("LongTrailsNormal",false);
            ShowNormalTrails=Bind("ShowTrailsNormal",true);
            TacticalPaths=Bind("LongTrailsTactical",true);
            Azerty=Bind("FreeCameraAZERTY",false);
            AutoClean=Bind("AutoCleanup",false);
            Limit=Bind("RecordingLimit",30,new AcceptableValueRange<int>(1,MaxLimit));
        }
    }
}
