using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static void ArchiveChecks(string root)
        {
            string Fonts(params string[] names) => string.Join("/", ReplayFonts.Candidates(names));
            Check(Fonts("DejaVu Sans", "Liberation Sans", "Liberation Sans") == "Liberation Sans/DejaVu Sans",
                "Wine without Windows fonts only tries installed families once");
            Check(Fonts("Arial", "Bahnschrift") == "Bahnschrift/Arial", "Preserve installed Windows font preference");
            Check(Fonts("arial") == "arial", "Missing Bahnschrift never reaches Unity");
            Check(Fonts(null) == "" && Fonts() == "" && Fonts("Other") == "", "Allow the GUI default");

            var escape = new ArchiveEscape();
            escape.Reset(false);
            Check(escape.Poll(true, false) && !escape.KeyDown(true), "Escape works without GUI events and fires once");
            Check(!escape.Poll(true, false) && !escape.Poll(false, false), "Holding and releasing do not repeat Back");
            Check(escape.KeyDown(true) && !escape.KeyDown(true), "GUI-only Escape works once");
            escape.Reset(true);
            Check(!escape.Poll(true, false) && !escape.KeyDown(true), "Ignore held Escape on open");
            escape.Reset(false);
            Check(!escape.KeyDown(false) && !escape.Poll(true, true) && !escape.KeyDown(true),
                "Playback Escape never closes the archive");
            Check(!escape.Poll(false, false) && escape.Poll(true, false), "Next press closes the archive");
            Console.WriteLine("PASS • missing fonts, Wine alternatives, IMGUI default and Escape input");

            float referenceOffset = 0;
            foreach (int fps in new[] { 30, 60, 120 })
            {
                var scroll = new SmoothValue(.05f);
                for (int i = 0; i < 3; i++) scroll.Move(28, 0, 100);
                for (int i = 0; i < fps / 10; i++) scroll.Advance(1f / fps);
                if (fps == 30) referenceOffset = scroll.Current;
                Check(scroll.Current > 0 && scroll.Current < 84 && Math.Abs(scroll.Current - referenceOffset) < .01f,
                    $"Archive smooth scroll at {fps} FPS");
                for (int i = 0; i < fps; i++) scroll.Advance(1f / fps);
                Check(scroll.Current == 84, "Archive wheel steps accumulate");
                scroll.Move(84, 0, 100);
                for (int i = 0; i < fps; i++) scroll.Advance(1f / fps);
                Check(scroll.Current == 100, "Archive stops at bottom");
                scroll.Move(-120, 0, 100);
                scroll.Limit(100);
                scroll.Limit(100);
                scroll.Advance(1f / fps);
                Check(scroll.Current < 100 && scroll.Current > 0, "Archive scrolls up from bottom");
                for (int i = 0; i < fps; i++) scroll.Advance(1f / fps);
                Check(scroll.Current == 0, "Archive stops at top");
                scroll.Move(90, 0, 100);
                scroll.Advance(1f / fps);
                scroll.Snap(70);
                Check(!scroll.Advance(1f / fps) && scroll.Current == 70, "Scrollbar drag cancels wheel motion");
                scroll.Limit(40);
                Check(scroll.Current == 40, "Shorter archive clamps position");
                scroll.Limit(0);
                Check(scroll.Current == 0 && !scroll.Advance(1f / fps), "Empty archive resets scroll");
            }
            var swipe = new TabTransition();
            Check(!swipe.Active && swipe.Offset == 0, "No swipe on initial open");
            swipe.Start(Page.History, Page.Hits, 10);
            Check(swipe.Offset == 1 && swipe.Marker == 0, "Start with old page and tab marker visible");
            swipe.Advance(10.5);
            Check(swipe.Active && swipe.Offset > .5f && swipe.Offset < 1 && swipe.Marker > 0,
                "A long first frame cannot skip the swipe or the tab marker");
            float marker = swipe.Marker;
            float offset = swipe.Offset;
            Check(!swipe.CanStart(Page.Gear) && swipe.CanStart(Page.History),
                "A third page waits, but the outgoing page can reverse");
            swipe.Start(Page.Hits, Page.Gear, 10.5);
            Check(swipe.Offset == offset && swipe.Marker == marker && swipe.Previous == Page.History,
                "A third click cannot displace either visible page");
            swipe.Start(Page.Hits, Page.History, 10.5);
            Check(Math.Abs(swipe.Marker - marker) < .001 && Math.Abs(swipe.Offset - (offset - 1)) < .001,
                "Reversal keeps both panels and the tab marker in place");
            for (int i = 1; i <= 20; i++) swipe.Advance(10.5 + .01*i);
            Check(!swipe.Active && swipe.Offset == 0 && swipe.Marker == 0, "Reversal finishes");
            swipe.Start(Page.Gear, Page.Gear, 12);
            Check(!swipe.Active, "Same page stays still");
            foreach (int fps in new[] { 30, 60, 120, 144 })
            foreach (Page from in Enum.GetValues<Page>())
            foreach (Page to in Enum.GetValues<Page>())
            {
                if (from == to) continue;
                swipe.Start(from, to, 0);
                Check(swipe.SharedFooter == (from != Page.Hits && to != Page.Hits),
                    "Common footer stays still");
                Check(swipe.SharedDetails == ((from == Page.Gear && to == Page.History) ||
                    (from == Page.History && to == Page.Gear)), "Only shared raid details stay still");
                for (int frame = 1; frame <= fps; frame++)
                {
                    float prior = Math.Abs(swipe.Offset);
                    swipe.Advance((double)frame / fps);
                    Check(Math.Abs(swipe.Offset) <= prior && prior - Math.Abs(swipe.Offset) <=
                        1.5 / (TabTransition.Duration * fps) + .00001, "Bounded monotonic page motion");
                }
                Check(!swipe.Active && swipe.CanStart(Page.Settings) && swipe.Offset == 0,
                    "Queued destination unlocked at rest");
            }
            Console.WriteLine("PASS • archive tabs, reversal, third click, shared panels at 30/60/120/144 FPS");
            foreach (int width in new[] { 1365, 1904, 1920, 2560, 3440, 3840 })
            foreach (int direction in new[] { -1, 1 })
            {
                var from = direction > 0 ? Page.History : Page.Hits;
                swipe.Start(from, Page.Gear, 0);
                for (int ms = 0; ms <= 260; ms++)
                {
                    swipe.Advance(ms / 1000d);
                    if (ms == 120) Check(Math.Abs(swipe.Marker - ((int)from + 1) * .5f) < .01f,
                        "Tab marker moves with both pages");
                    if (!swipe.Active) continue;
                    int x = swipe.IncomingX(width);
                    int oldX = swipe.OutgoingX(x, width);
                    var reversed = swipe;
                    reversed.Start(Page.Gear, from, ms / 1000d);
                    Check(reversed.IncomingX(width) == oldX && reversed.OutgoingX(oldX, width) == x,
                        "Reversing a swipe keeps both pages on the same pixels");
                    Check(x * direction >= 0 && oldX * direction <= 0 &&
                        x - oldX == direction * width, "Swipe covers screen without gaps");
                }
                Check(!swipe.Active && swipe.Offset == 0 && swipe.Marker == 1, "Swipe finishes on selected tab");
            }
            Check(TabTransition.Fade(0) == 0 && TabTransition.Fade(.09) == .5f &&
                TabTransition.Fade(.181) == 1 && TabTransition.Fade(3) == 1, "Watch fade and black hold");
            foreach (int fps in new[] { 30, 60, 120, 144 })
            {
                var fade = new ScreenFade();
                double now = 0;
                Check(fade.Clear && !fade.Covered, "Archive starts visible");
                foreach (string screen in new[] { "loading", "replay", "unloading", "archive" })
                {
                    fade.Cover();
                    Check(!fade.Covered && fade.Paint(now) == 0, "Start covering " + screen);
                    float priorOpacity = 0;
                    for (int i = 0; i < fps / 4; i++)
                    {
                        now += 1d / fps;
                        float opacity = fade.Paint(now);
                        Check(opacity >= priorOpacity && opacity <= 1 && opacity == fade.Paint(now),
                            "Cover once per frame " + screen);
                        priorOpacity = opacity;
                    }
                    Check(fade.Covered && priorOpacity == 1, "Black before handoff " + screen);
                    fade.Reveal();
                    now += 2;
                    Check(!fade.Covered && fade.Paint(now) == 1, "First frame begins dark " + screen);
                    for (int i = 0; i < fps / 4; i++)
                    {
                        now += 1d / fps;
                        float opacity = fade.Paint(now);
                        Check(opacity <= priorOpacity && opacity >= 0, "Smooth reveal " + screen);
                        priorOpacity = opacity;
                    }
                    Check(fade.Clear && priorOpacity == 0, "Fully visible " + screen);
                }
                fade.Reveal();
                fade.Paint(now);
                float mid = fade.Paint(now += 1);
                Check(mid > 0 && mid < 1, "Stall cannot skip reveal");
                fade.Cover();
                Check(fade.Paint(now) == mid, "Cancel loading without an opacity jump");
                for (int i = 0; i < fps; i++)
                {
                    fade.Cover();
                    fade.Paint(now += 1d / fps);
                }
                Check(fade.Covered, "Repeated cancellation still reaches black");
            }
            Console.WriteLine("PASS • loading, replay, unload and return fades, cancellation and stalled frames");
            string path=Path.Combine(root,"replay.cfg");
            File.WriteAllText(path,"[Запись]\nВключить = false\nЧастота = 60\nДальние анимации = false\n");
            ReplaySettings Read()
            {
                var file=new ConfigFile(path,false);
                var config=RecordingConfig.Bind(file);
                Check(!config.Distant.Value && config.Hz.Definition.Section=="Recording" &&
                    config.Hz.Definition.Key=="Frame rate" && config.Record.Definition.Key=="Enable recording" &&
                    !System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path),"[а-яА-ЯёЁ]"),"English BepInEx configuration");
                return new ReplaySettings(file,config.Record,config.Hz);
            }
            Language.Update("ru");
            var options=Read();
            (int,int,int) Move(params KeyCode[] held)=>options.Camera.Direction(k=>Array.IndexOf(held,k)>=0);
            Check(Move(KeyCode.W,KeyCode.A,KeyCode.Q)==(-1,-1,1) && Move(KeyCode.Z)==(0,0,0),
                "Existing config keeps WASD and Q/E");
            options.Azerty.Value=true;
            Check(Move(KeyCode.Q)==(-1,0,0) && Move(KeyCode.A)==(0,-1,0) && Move(KeyCode.W)==(0,0,0),
                "AZERTY left and descend must be independent");
            Check(Move(KeyCode.Z,KeyCode.E,KeyCode.D)==(1,1,1) && Move(KeyCode.S)==(0,0,-1) &&
                Move(KeyCode.Z,KeyCode.S,KeyCode.Q,KeyCode.D,KeyCode.A,KeyCode.E)==(0,0,0),
                "AZERTY diagonal and opposite keys");
            Check(options.RecordingHz==0 && options.Hz.Value==60,"Existing recording switch and rate");
            Check(!options.AutoClean.Value && options.Zoom.Value==100,"No cleanup or zoom by default");
            Check(options.TrailSeconds(false)==.07f && options.TrailSeconds(true)==2.8f,"Default trails");
            var burst=new System.Collections.Generic.List<Shot>{
                new(){Actor=0,Time=0},new(){Actor=1,Time=.02f},
                new(){Actor=0,Time=.03f,Secondary=true},new(){Actor=0,Time=.08f}};
            BallisticEvents.IndexCadence(burst);
            Check(BoltClock.FireDuration(600,burst[0].NextShotDelay,1)==.08f &&
                BoltClock.FireDuration(600,burst[3].NextShotDelay,1)==.1f &&
                BoltClock.FireDuration(900,1,1)==60f/900 &&
                BoltClock.FireDuration(0,0,.8f)==.8f,"Bolt timing across actors and burst end");
            options.ShowNormalTrails.Value=false;
            Check(options.TrailSeconds(false)==0 && options.TrailSeconds(true)==2.8f,"Hide normal trails only");
            options.ShowNormalTrails.Value=true;
            options.Record.Value=true;
            options.AutoClean.Value=true;
            options.Limit.Value=3;
            options.Zoom.Value=110;
            options.TacticalPaths.Value=false;
            options.NormalPaths.Value=true;
            Language.Update("en");
            Check(Language.ArchiveSize(0)=="0 B" && Language.ArchiveSize(1536)=="1.5 KB" &&
                Language.ArchiveSize(5L<<30)=="5 GB" && Language.ArchiveSize(null)=="—","English archive size");
            options=Read();
            Check(Move(KeyCode.Z,KeyCode.Q)==(-1,0,1) && options.Camera.MoveLabel=="ZQSD" &&
                options.Camera.HeightLabel=="A E","AZERTY controls and hints survive reload and language switch");
            options.Azerty.Value=false;
            Check(Move(KeyCode.Q)==(0,-1,0) && options.Camera.MoveLabel=="WASD" &&
                options.Camera.HeightLabel=="Q E","Switch back without restarting");
            Language.Update("ru");
            Check(options.RecordingHz==60 && options.AutoClean.Value && options.Limit.Value==3 &&
                options.Zoom.Value==110 && options.TrailSeconds(false)==2.8f &&
                options.TrailSeconds(true)==.07f,"Settings persist independently");
            options.Limit.Value=0;
            options.Zoom.Value=900;
            Check(options.Limit.Value==1 && options.Zoom.Value==ReplaySettings.MaxZoom,"Settings bounds");

            string archive=Path.Combine(root,"favorites");
            Library Open() => new Library(archive,Console.WriteLine);
            var lib=Open();
            Check(Language.ArchiveSize(1572864)=="1,5 МБ" && Language.ArchiveSize(1L<<40)=="1 ТБ" &&
                lib.RecordingBytes(lib.All().ToArray())==0,"Russian archive size and empty folder");
            RaidInfo New(int day)
            {
                var item=new RaidInfo{Ended=new DateTime(2026,1,day),Actors={new Actor()}};
                string dir=lib.Folder(item);
                Directory.CreateDirectory(dir);
                Library.Commit(dir,item);
                return item;
            }
            var favorite=New(1);
            string metadata=Path.Combine(lib.Folder(favorite),"raid.json");
            var before=File.ReadAllText(metadata);
            var third=New(4);
            var first=New(2);
            var second=New(3);
            Check(lib.All().TrueForAll(r=>!r.Favorite),"Existing recordings default to regular");
            lib.SetFavorite(favorite,true);
            lib=Open();
            Check(lib.All().Find(r=>r.Id==favorite.Id).Favorite && before==File.ReadAllText(metadata),
                "Favorite persisted without rewriting recording");
            var foreign=new Library(Path.Combine(root,"another-profile"),Console.WriteLine);
            Directory.CreateDirectory(foreign.Folder(first));
            Library.Commit(foreign.Folder(first),first);
            string incomplete=lib.Folder(new RaidInfo());
            Directory.CreateDirectory(incomplete);
            string partial=Path.Combine(incomplete,"frames.rr");
            File.WriteAllText(partial,"unfinished");
            Check(lib.TrimForNext(0)==0 && lib.TrimForNext(4)==0,"Off and below limit");
            var frames=Path.Combine(lib.Folder(first),"frames.rr");
            File.WriteAllText(frames,"test");
            long ExpectedSize()
            {
                long bytes=0;
                foreach(var raid in lib.All())
                    foreach(var f in new DirectoryInfo(lib.Folder(raid)).GetFiles())bytes+=f.Length;
                return bytes;
            }
            long originalSize=ExpectedSize();
            string otherFile=Path.Combine(lib.Folder(favorite),"notes.txt");
            File.WriteAllText(otherFile,"not part of recording");
            Check(lib.RecordingBytes(lib.All().ToArray())==originalSize,"Size includes stars and excludes other profiles, notes and partial raids");
            File.Delete(otherFile);
            File.WriteAllBytes(Path.Combine(lib.Folder(favorite),HitTape.FileName),new byte[3072]);
            Check(lib.RecordingBytes(lib.All().ToArray())==originalSize+3072,"Recount includes hits without opening recording data");
            using(File.Open(Path.Combine(lib.Folder(first),"shots.rr"),FileMode.Open,FileAccess.Read,FileShare.None))
            {
                try { lib.TrimForNext(3); throw new Exception("Locked raid removed"); }
                catch(IOException) { Check(File.Exists(frames) && lib.All().Count==4,"Locked oldest preserved"); }
            }
            Check(lib.TrimForNext(3)==1 && !Directory.Exists(lib.Folder(first)) &&
                foreign.All().Count==1 && File.Exists(partial),"At limit only oldest regular in this profile removed");
            Check(lib.RecordingBytes(lib.All().ToArray())==ExpectedSize() &&
                lib.RecordingBytes(new[]{first})==null,"Size after deletion and unavailable recording");
            Console.WriteLine("PASS • profile recording size, favorites, hit data, deletion and units");
            var last=New(5);
            Check(lib.TrimForNext(2)==2 && lib.All().Count==2 && File.Exists(metadata) &&
                Directory.Exists(lib.Folder(last)),"Lowered limit reserves exactly one slot");
            Check(lib.TrimForNext(1)==1 && lib.TrimForNext(1)==0 && lib.All()[0].Favorite,
                "Limit one and all favorites");
            lib.SetFavorite(favorite,false);
            Check(!Open().All()[0].Favorite && lib.TrimForNext(1)==1,"Unstarred item eligible");
            var kept=New(7);
            lib.SetFavorite(kept,true);
            var movie=New(8);
            var project=Path.Combine(lib.Folder(movie),FilmProject.FileName);
            File.WriteAllText(project,"{}");
            File.WriteAllBytes(Path.Combine(lib.Folder(movie),"lighting.rr"),new byte[75]);
            Check(lib.TrimForNext(1)==0 && lib.All().Find(r=>r.Id==movie.Id).HasFilm &&
                lib.RecordingBytes(lib.All().ToArray())==ExpectedSize(),"FilmMaker project protected and counted");
            var confirmed=lib.All().ToArray();
            var later=New(9);
            foreach(var item in confirmed)lib.Delete(item);
            Check(!Directory.Exists(lib.Folder(kept)) && lib.All().Count==1 && lib.All()[0].Id==later.Id &&
                foreign.All().Count==1 && File.Exists(partial),"Explicit deletion includes stars and only confirmed items");
            Invalid(()=>lib.SetFavorite(new RaidInfo{Id=".."},true),"Unsafe favorite path");
            Console.WriteLine("PASS • profile isolation, favorite markers, cleanup, confirmation scope, stored settings and both trail modes");

            Check(LabCylinders.IsCylinder("INTERACTIVE_Gas_Cylinder_01_Red_A (12)") &&
                LabCylinders.IsCylinder("INTERACTIVE_Fire_Extinguisher_Attached") &&
                !LabCylinders.IsCylinder("Explosion_Damage") && !LabCylinders.IsCylinder("Loot"),"Lab mesh allowlist");
            var pivot=Point(20,40,-300);
            var other=Point(20,40,-300.1f);
            var shots=new List<Shot> { new Shot{Time=1,Points=new[]{other,pivot}} };
            Check(float.IsPositiveInfinity(LabCylinders.BurstTime(pivot,shots)),"Hit alone keeps cylinder visible");
            shots.Add(new Shot{Time=2,Points=new[]{Point(20.0001f,40,-300),other}});
            shots.Add(new Shot{Time=2.1f,Points=new[]{pivot,other}});
            Check(LabCylinders.BurstTime(pivot,shots)==2,"First fragment marks disappearance");
            Console.WriteLine("PASS • Lab cylinders, extinguishers, incoming hit and first fragment");
        }
    }
}
