using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer : IDisposable
    {
        sealed class Track : IDisposable
        {
            public Pose A,B;
            public float Blend;
            public Preview Model,Next;
            public int FailedId=-1;
            public float Flash;
            public float LastShot=-1;
            public float FallAge=-1;
            public Vector3 Position,Eye;
            public Quaternion Look;
            public readonly Vector3[] AimLine=new Vector3[2];
            public void Dispose(){Model?.Dispose(); Next?.Dispose(); Model=Next=null; FailedId=-1;}
        }
        readonly ReplayMap map;
        readonly RaidInfo info;
        readonly Gear gear;
        readonly WorldGraphics world;
        readonly TapeReader tape;
        readonly System.Threading.CancellationTokenSource scan=new();
        readonly Task<BodyTimeline> bodyScan;
        int motionRevision;
        float sampleSeconds;
        GameLocomotion locomotion;
        BodyTimeline bodies;
        readonly ModelIndex models;
        readonly string directory;
        ReplaySound sound;
        ReplayObjects objects;
        readonly Dictionary<AudioSource,bool> music = new();
        float musicCheck,groupCheck;
        bool musicWarning;
        void SilenceMenu()
        {
            void Remember(AudioSource source)
            {
                if(source && !music.ContainsKey(source)) music.Add(source,source.mute);
            }
            if(Time.unscaledTime>=musicCheck)
            {
                musicCheck=Time.unscaledTime+.5f;
                try
                {
                    var gui=Comfort.Common.Singleton<EFT.UI.GUISounds>.Instantiated ?
                        Comfort.Common.Singleton<EFT.UI.GUISounds>.Instance : UnityEngine.Object.FindObjectOfType<EFT.UI.GUISounds>();
                    if(gui)
                    {
                        Remember(gui._backgroundMusicAudioSource);
                        Remember(gui._shopMusicAudioSource);
                        Remember(gui._musicPlayer?._sourceA);
                        Remember(gui._musicPlayer?._sourceB);
                    }
                    if(Time.unscaledTime>=groupCheck)
                    {
                        groupCheck=Time.unscaledTime+2;
                        var group=gui ? gui.MusicMixerGroup : null;
                        foreach(var source in Resources.FindObjectsOfTypeAll<AudioSource>())
                        {
                            if(!source || !source.isActiveAndEnabled)continue;
                            var output=source.outputAudioMixerGroup;
                            if(output && (output==group || output.name.IndexOf("music",StringComparison.OrdinalIgnoreCase)>=0))
                                Remember(source);
                        }
                    }
                }
                catch(Exception e)
                {
                    if(!musicWarning)Plugin.Log.LogWarning("Музыка меню", e);
                    musicWarning=true;
                }
            }
            foreach(var pair in music) if(pair.Key && !pair.Key.mute) pair.Key.mute=true;
        }
        DoorTape doors;
        bool ownsLocation,waitForModels=true;
        int missing,pending;
        float checkScenes;
        readonly List<Shot> shots;
        readonly KillTimeline timeline;
        int selectedKill = -1;
        int nextReport;
        bool indoor;
        readonly Track[] tracks;
        readonly ModelLoadGate loads=new();
        readonly List<int> alive=new List<int>();
        readonly List<int> visible=new List<int>();
        readonly float[] rates={.1f,.25f,.5f,1,1.5f,2,4,8};
        readonly int opened=Time.frameCount;
        readonly Dictionary<Camera,int> masks=new Dictionary<Camera,int>();
        Task loading,leaving;
        ScreenFade screenFade;
        bool firstFrameReady, exitRequested, showUnload;
        double unloadAt;
        string unloadStatus;
        Preview inspection;
        Camera Cam=>world.Camera;
        Transform Lens=>Cam.transform;
        int speed=3, vision, selected=-1, attached=-1;
        float time, yaw, pitch, zoom=1, scroll, hintStart;
        float nextStatus;
        bool paused,tactical,hidden,help,seekDrag,started,closed;
        string failure;
        Vector3 lastMouse;
        bool flying;
        public bool Done { get;private set; }

        readonly ReplaySettings settings;
        public Viewer(Library library,ReplayMap map,RaidInfo info,Gear gear,ReplaySettings settings,int kill=-1,bool filmmaker=false)
        {
            screenFade.Reveal();
            this.settings=settings;
            this.map=map; this.info=info; this.gear=gear;
            try
            {
                string dir=directory=library.Folder(info);
                if(filmmaker) OpenFilm();
                models=new ModelIndex(dir,gear==null ? info:null);
                if(gear==null)
                {
                    tape=new TapeReader(dir);
                    var token=scan.Token;
                    bodyScan=Task.Run(()=>TapeReader.ReadDeaths(dir,token),token);
                    shots=library.Shots(info);
                    BallisticEvents.IndexCadence(shots);
                    string location=info.Map.ToLowerInvariant();
                    indoor=location=="interchange" || location.StartsWith("factory") || location.StartsWith("laboratory") || location=="labyrinth";
                    timeline=new KillTimeline(info);
                    if(kill >= 0 && kill < info.Kills.Count) FocusKill(kill);
                    tracks=new Track[info.Actors.Count];
                    SilenceMenu();
                    for(int i=0;i<tracks.Length;i++) tracks[i]=new Track();
                }
                world=new WorldGraphics();
                if(gear==null) world.LoadRaidLighting(directory);
                foreach(var camera in Camera.allCameras)
                {
                    if(camera==Cam || (camera.cullingMask & world.Mask)==0) continue;
                    masks[camera]=camera.cullingMask;
                    camera.cullingMask &= ~world.Mask;
                }
                if(gear==null)
                {
                    renderGate=new ReplayRenderGate(RenderPreparedFrame);
                    loading=map.Load(info,world);
                    ownsLocation=true;
                }
                else
                {
                    inspection=new Preview(models,gear.ModelId,world.Root.transform,world.Layer,true);
                    yaw=90; pitch=8;
                }
            }
            catch{Dispose();throw;}
        }
        readonly ReplayRenderGate renderGate;
        void Leave()
        {
            if(exitRequested)return;
            exitRequested=true;
            screenFade.Cover();
            sound?.Silence();
            Plugin.Log.Note("Leave replay | "+DiagnosticState);
        }
        void BeginUnload()
        {
            if(gear!=null){Done=true;return;}
            sound?.Dispose();
            world?.ReleaseRaidRenderer();
            foreach(var tr in tracks)tr?.Dispose();
            loads.Collect(Time.frameCount,closing:true);
            objects?.Dispose();
            locomotion?.Dispose();
            unloadAt=Time.unscaledTimeAsDouble;
            leaving=UnloadAfterModels();
        }
        async Task UnloadAfterModels()
        {
            while(loads.Busy)await GameThread.NextFrame();
            await map.Unload();
        }
        public void Update()
        {
            if(Done || opened==Time.frameCount)return;
            if(gear==null)SilenceMenu();
            if(exitRequested)
            {
                if(leaving==null)
                {
                    if(screenFade.Covered)BeginUnload();
                    return;
                }
                if(!leaving.IsCompleted)
                {
                    // A quick cancellation goes straight back to the archive.
                    // Only expose progress if unloading actually takes time.
                    if(!showUnload && Time.unscaledTimeAsDouble-unloadAt>.35)
                    {
                        showUnload=true;
                        screenFade.Reveal();
                    }
                    if(!string.IsNullOrEmpty(map.Progress))unloadStatus=map.Progress;
                    return;
                }
                screenFade.Cover();
                if(!screenFade.Covered)return;
                if(leaving.IsFaulted)Plugin.Log.LogError("Unload replay", leaving.Exception);
                Done=true;
                return;
            }
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                if(viewSettings){viewSettings=false;return;}
                if(started && failure==null && film!=null){FilmBack();return;}
                if(help){help=false;return;}
                Leave();return;
            }
            if(failure!=null) return;
            if(firstFrameReady && !started)
            {
                if(!screenFade.Covered)return;
                started=true;
                hintStart=Time.unscaledTime;
                screenFade.Reveal();
                return;
            }
            // Keep the first rendered frame still and silent until it is visible.
            if(started && !screenFade.Clear)return;
            try
            {
                if(loading!=null)
                {
                    if(!loading.IsCompleted)return;
                    loading.GetAwaiter().GetResult();loading=null;
                    if(map.Cylinders.Count>0)
                    {
                        int bursts=map.Cylinders.Match(shots);
                        Plugin.Log.Note($"Lab cylinders | models={map.Cylinders.Count} explosions={bursts}");
                    }
                    sound=new ReplaySound(directory,world);
                    objects=new ReplayObjects(directory,info,world,tape,shots);
                    if(gear==null)locomotion=new GameLocomotion(info);
                    try{doors=DoorTape.Load(directory,map.Doors);}
                    catch(Exception error){Plugin.Log.LogWarning("Движение дверей", error);}
                }
                if(gear!=null) {Inspect();return;}
                if(Time.unscaledTime>=checkScenes)
                {
                    if(!map.Intact)throw new InvalidOperationException(Language.Pick("Игра выгрузила локацию. Откройте повтор заново.", "The game unloaded the map. Reopen the replay."));
                    checkScenes=Time.unscaledTime+1;
                }
                if(Time.unscaledTime>=nextStatus)
                {
                    nextStatus=Time.unscaledTime+30;
                    Plugin.Log.Note($"Playback | loadingSound={sound.Loading} loadingItems={objects.Loading} scanning={!bodyScan.IsCompleted} " + DiagnosticState);
                }
                if(sound.Loading || objects.Loading || locomotion.Loading || !bodyScan.IsCompleted)return;
                if(bodies==null)
                {
                    if(bodyScan.IsCompletedSuccessfully)
                    {
                        bodies=bodyScan.Result;
                    }
                    else { bodies=new BodyTimeline(); Plugin.Log.LogWarning("Индекс погибших", bodyScan.Exception); }
                    Plugin.Log.LogInfo($"Погибших в записи • {bodies.Bodies.Count}");
                }
                if(film!=null)
                {
                    if(started && !FilmTick())return;
                }
                else
                {
                    if(Input.GetKeyDown(KeyCode.F1)) {help=!help; viewSettings=false; hidden=false;seekDrag=false;}
                    if(Input.GetKeyDown(KeyCode.H) && !help) {hidden=!hidden;seekDrag=false;}
                    if(!help) Controls();
                    if(!paused && !help && !seekDrag && started && !waitForModels)
                    {
                        time=Mathf.Min(info.Duration,time+Time.unscaledDeltaTime*rates[speed]);
                        if(time>=info.Duration) paused=true;
                    }
                }
                Locate();
                doors?.Apply(time);
                map.Cylinders.Apply(time);
                if(film!=null) FilmPose();
                else
                {
                    if(!started)
                    {
                        if(visible.Count==0) throw new InvalidOperationException(Language.Pick("В первом кадре нет персонажей.", "No characters in the first frame."));
                        Approach(alive.Contains(info.LocalActor) ? info.LocalActor : visible[0]);
                    }
                    if(attached>=0 && !alive.Contains(attached)) Detach();
                    if(!help) Navigate();
                    Follow();
                }
                DrawScene();
                // Resolve mounted cameras again after the EFT weapon animator and IK.
                if(film!=null)FilmPose();
                if(waitForModels && pending==0)
                {
                    if(!started)
                    {
                        sound.ResolveClips();
                        objects.AddSounds(sound,indoor);
                    }
                    waitForModels=false;
                }
                if(!started && waitForModels)return;
                if(started)
                {
                    bool hold=paused || help || seekDrag || waitForModels || export!=null;
                    sound.Sync(time,PlaybackSpeed,hold);
                    if(!hold)PlayReports();
                }
                renderGate.Queue();
            }
            catch(Exception e){PlaybackFailure(e);}
        }
        void RenderPreparedFrame()
        {
            if(closed || exitRequested || failure!=null)return;
            try
            {
                RenderPlayback();
                if(!started)
                {
                    FirstFrame();
                    Plugin.Log.Note("Playback started | "+DiagnosticState);
                }
            }
            catch(Exception e){PlaybackFailure(e);}
        }
        void PlaybackFailure(Exception e)
        {
            sound?.Silence();
            if(export!=null){FinishExport(false,e);return;}
            if(film!=null)CleanView(false);
            failure=e.GetBaseException().Message;
            Plugin.Log.LogError("Не удалось воспроизвести запись | "+DiagnosticState, e);
        }
        float PlaybackSpeed => film?.Speed ?? rates[speed];
        internal string DiagnosticState => $"t={time:F2}s speed={PlaybackSpeed} film={film!=null} paused={paused} help={help} seek={seekDrag} " +
            $"tactical={tactical} vision={vision} camera={attached} visible={visible.Count} missing={missing} pending={pending} scenes={map.LoadedCount}";
        void PlayReports()
        {
            while(nextReport<shots.Count && shots[nextReport].Time<=time)
            {
                var shot=shots[nextReport++];
                if(sound.Muted || shot.Actor<0 || shot.Actor>=tracks.Length || time-shot.Time>.35f*PlaybackSpeed) continue;
                var tr=tracks[shot.Actor];
                if(tr.A==null || tr.Model?.Ready!=true || !tr.Model.Armed || tr.A.ModelId!=tr.Model.Id ||
                    !ShotFilter.Accept(shot,tr.Position,ref tr.LastShot))continue;
                sound.Report(shot,tr.Model.Audio,indoor,PlaybackSpeed,nextReport);
            }
        }
        void FirstFrame()
        {
            if(firstFrameReady)return;
            firstFrameReady=true;
            screenFade.Cover();
        }
        void Inspect()
        {
            if(inspection.Failed) throw new InvalidOperationException(Language.Pick("Игра не смогла загрузить эту модель оружия.", "Could not load this weapon model."));
            if(!inspection.Ready)return;
            var bounds=inspection.InspectionBounds();
            if(Input.GetMouseButton(0) || Input.GetMouseButton(1)) MouseLook(.35f);
            else lastMouse=Input.mousePosition;
            zoom=Mathf.Clamp(zoom-Input.mouseScrollDelta.y*.1f,.45f,3.5f);
            Cam.fieldOfView=29;
            Lens.rotation=Quaternion.Euler(pitch,yaw,0);
            Lens.position=bounds.center-Lens.forward*Mathf.Max(.17f,bounds.extents.magnitude*3.1f*zoom);
            world.Render(0,true,false);
            FirstFrame();
        }
        void Controls()
        {
            if(Input.GetKeyDown(KeyCode.Space)) TogglePause();
            if(Input.GetKeyDown(KeyCode.LeftArrow)) Seek(time-5);
            if(Input.GetKeyDown(KeyCode.RightArrow)) Seek(time+5);
            if(Input.GetKeyDown(KeyCode.Comma)) { paused=true; Seek(time-1f/info.Hz); }
            if(Input.GetKeyDown(KeyCode.Period)) { paused=true; Seek(time+1f/info.Hz); }
            if(Input.GetKeyDown(KeyCode.Tab)) Tactical();
            if(Input.GetKeyDown(KeyCode.L)) Vision();
            if(Input.GetKeyDown(KeyCode.M)) sound.Muted=!sound.Muted;
            if(Input.GetKeyDown(KeyCode.Minus)) speed=Math.Max(0,speed-1);
            if(Input.GetKeyDown(KeyCode.Equals)) speed=Math.Min(rates.Length-1,speed+1);
            if(Input.GetKeyDown(KeyCode.J)) JumpKill(false);
            if(Input.GetKeyDown(KeyCode.K)) JumpKill(true);
        }
        void TogglePause()
        {
            if(time>=info.Duration) {Seek(0);paused=false;} else paused=!paused;
        }
        void Seek(float value)
        {
            ++motionRevision;
            selectedKill=-1;
            time=Mathf.Clamp(value,0,info.Duration);
            int low=0,high=shots.Count;
            while(low<high){int mid=(low+high)/2;if(shots[mid].Time<time)low=mid+1;else high=mid;}
            nextReport=low;
            if(tracks!=null) foreach(var tr in tracks) if(tr!=null)tr.LastShot=-1;
            waitForModels=true;
            sound?.Silence();
        }
        void Tactical(){tactical=!tactical;map.SetTactical(tactical);}
        void Vision()
        {
            for(int attempt=0;attempt<3;attempt++)
            {
                vision=(vision+1)%3;
                if(world.TryVision(vision))return;
            }
        }
        void JumpKill(bool forward) => FocusKill(timeline.Adjacent(time,selectedKill,forward));
        void FocusKill(int index)
        {
            if(index < 0)return;
            Seek(timeline.LeadIn(index));
            selectedKill=index;
        }
        void Locate()
        {
            tape.Seek(time,out var a,out var b,out float t);
            sampleSeconds=b.Time-a.Time;
            foreach(int i in visible) tracks[i].A=tracks[i].B=null;
            alive.Clear();visible.Clear();
            foreach(var p in a.Poses)
            {
                if(p.Actor>=tracks.Length || tracks[p.Actor].A!=null) continue;
                var tr=tracks[p.Actor];
                tr.FallAge=-1;
                tr.A=tr.B=p;visible.Add(p.Actor);
                if(p.Alive) alive.Add(p.Actor);
            }
            foreach(var p in b.Poses)
                if(p.Actor<tracks.Length && tracks[p.Actor].A!=null) tracks[p.Actor].B=p;
            foreach(var pair in bodies.Bodies)
            {
                int id=pair.Key;
                var body=pair.Value;
                if(id<0 || id>=tracks.Length || !body.Visible(time)) continue;
                var tr=tracks[id];
                if(tr.A==null)
                {
                    tr.FallAge=-1;
                    tr.A=tr.B=body.Last;
                    visible.Add(id);
                }
                if(!tr.A.Alive && !body.HasFall) tr.FallAge=time-body.Start;
            }
            foreach(int i in visible)
            {
                var tr=tracks[i];
                // A new item cuts the hand track only. Keep the root moving
                // with the recorded eye and position across the switch.
                tr.Blend=t;
                tr.Position=Vector3.Lerp(tr.A.Position,tr.B.Position,t);
                tr.Eye=Vector3.Lerp(tr.A.Eye,tr.B.Eye,t);
                tr.Look=Quaternion.Slerp(tr.A.Look,tr.B.Look,t);
            }
            alive.Sort();
        }
        void Step(int dir)
        {
            if(alive.Count==0)return;
            int n=alive.IndexOf(selected);
            if(n<0) n=dir>0 ? -1 : 0;
            n=(n+dir+alive.Count)%alive.Count;
            Approach(alive[n]);
            scroll=Mathf.Clamp(scroll,(n+1)*Row-ListHeight,n*Row);
        }
        void Approach(int index)
        {
            selected=index; attached=-1;
            var tr=tracks[index];
            var horizontal=Vector3.ProjectOnPlane(tr.Look*Vector3.forward,Vector3.up).normalized;
            if(horizontal.sqrMagnitude<.1f) horizontal=Vector3.forward;
            var focus=Vector3.Lerp(tr.Position,tr.Eye,.7f);
            Lens.position=focus-horizontal*2.7f+Vector3.up*1.05f;
            Lens.LookAt(focus);
            SyncAngles(); zoom=1;
        }
        void SyncAngles(){yaw=Lens.eulerAngles.y; pitch=Mathf.DeltaAngle(0,Lens.eulerAngles.x);lastMouse=Input.mousePosition;}
        void Detach(){attached=-1;Lens.position-=Lens.forward*.75f;SyncAngles();}
        void Select(int index)
        {
            if(attached>=0) {Detach();return;}
            if(index==selected && (tracks[index].Eye-Lens.position).sqrMagnitude<49) attached=index;
            else Approach(index);
        }
        void MouseLook(float scale)
        {
            var mouse=Input.mousePosition;
            Vector3 delta=mouse-lastMouse;
            yaw+=delta.x*scale; pitch=Mathf.Clamp(pitch-delta.y*scale,-89,89);
            lastMouse=mouse;
        }
        void Navigate()
        {
            if(Input.GetKeyDown(KeyCode.UpArrow))Step(-1);
            if(Input.GetKeyDown(KeyCode.DownArrow))Step(1);
            var p=Input.mousePosition;
            bool panel=!hidden && OverControls(p) && !flying;
            if(!panel && Input.GetMouseButtonDown(0) && !seekDrag)
            {
                if(attached>=0){Detach();return;}
                int hit=Pick(p);
                if(hit>=0){Select(hit);return;}
            }
            if(attached>=0)return;
            if(!panel && Input.GetMouseButton(1))
            {
                if(!flying) lastMouse=p;
                MouseLook(.21f);
                Lens.rotation=Quaternion.Euler(pitch,yaw,0);
                flying=true;
            }
            else {flying=false;lastMouse=p;}
            var dir=settings.Camera.Direction(Input.GetKey);
            var motion=Lens.forward*dir.z + Lens.right*dir.x + Vector3.up*dir.y;
            bool shift=Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrl=Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            float speed=shift ? (ctrl ? 72 : 32) : ctrl ? 1.4f : 7;
            Lens.position+=motion.normalized*(speed*Time.unscaledDeltaTime);
            if(!panel)zoom=Mathf.Clamp(zoom-Input.mouseScrollDelta.y*.06f,.25f,1.45f);
        }
        int Pick(Vector3 mouse)
        {
            int best=-1;float min=float.PositiveInfinity;
            foreach(int i in alive)
            {
                var tr=tracks[i];
                var top=Cam.WorldToScreenPoint(tr.Eye);
                var down=Cam.WorldToScreenPoint(tr.Position);
                if(top.z<=0 || down.z<=0) continue;
                var delta=(Vector2)(top-down);
                var offset=(Vector2)(mouse-down);
                float t=Mathf.Clamp01(Vector2.Dot(delta,offset)/Mathf.Max(1,delta.sqrMagnitude));
                float dist=(offset-t*delta).magnitude;
                if(dist<Mathf.Max(14*Scale,delta.magnitude*.23f) && dist<min){min=dist;best=i;}
            }
            return best;
        }
        void Follow()
        {
            if(attached<0){Cam.fieldOfView=62*zoom;return;}
            var tr=tracks[attached];
            Lens.SetPositionAndRotation(tr.Eye,tr.Look);
            Cam.fieldOfView=Mathf.Clamp(Mathf.Lerp(tr.A.Fov,tr.B.Fov,tr.Blend),15,120);
        }
        void RenderPlayback()
        {
            world.SetReplayTime(time);
            if(film!=null) RenderFilm();
            else if(tactical) world.Render(vision,false,true);
            else world.RenderRaid(Math.Max(1,Screen.width),Math.Max(1,Screen.height),vision);
        }
        void Retire(ref Preview model)
        {
            if(model==null)return;
            if(!model.Ready){model.Dispose();model=null;return;}
            model.Hide();
            loads.Retire(Time.frameCount,ref model);
        }
        void StartModel(Track tr,int actor,int wanted)
        {
            int frame=Time.frameCount;
            loads.TryStart(frame,Time.unscaledTimeAsDouble,waitForModels || export!=null,()=>
            {
                Plugin.Log.Note($"Model load | actor={actor} model={wanted} t={time:F3} frame={frame} visible={visible.Count}");
                tr.Next=new Preview(models,wanted,world.Root.transform,world.Layer,false,loads:loads);
            });
        }
        void DrawScene()
        {
            world.BeginLines();
            objects.Begin(time);
            missing=pending=0;
            int frame=Time.frameCount;
            loads.Collect(frame);
            for(int i=0;i<tracks.Length;i++)
            {
                var tr=tracks[i];
                if(tr.A==null)
                {
                    Retire(ref tr.Model);
                    Retire(ref tr.Next);
                    tr.FailedId=-1;
                    continue;
                }
                if(tr.Next!=null && tr.Next.Id!=tr.A.ModelId)Retire(ref tr.Next);
                tr.Flash=0;
            }
            foreach(int i in visible)
            {
                var tr=tracks[i];
                int wanted=tr.A.ModelId;
                if(wanted>=0 && tr.Model?.Id!=wanted && tr.Next==null && tr.FailedId!=wanted && !seekDrag)
                {
                    if(tr.Model?.Switch(models,wanted)!=true)
                    {
                        // Failed switches may already have cleared the old bindings.
                        // Even a seek to its original ID now requires a fresh model.
                        Retire(ref tr.Model);
                        StartModel(tr,i,wanted);
                    }
                }
                if(tr.Next?.Ready==true)
                {
                    // Commit the replacement only when it can be posed this frame.
                    tr.Model=tr.Next; tr.Next=null; tr.FailedId=-1;
                    Plugin.Log.Note($"Model ready | actor={i} model={wanted} t={time:F3} frame={frame}");
                }
                else if(tr.Next?.Failed==true)
                {
                    tr.FailedId=wanted;tr.Next.Dispose();tr.Next=null;
                }
                if(wanted<0 || tr.FailedId==wanted)missing++;
                else if(tr.Model?.Id!=wanted)pending++;
                if(tr.Model?.Id!=wanted)tr.Model?.Hide();
                else if(tr.Model.Ready)
                {
                    tr.Model.Tactical(tactical && vision!=2 ? world.Side(info,i) : null,world.Rifle,tactical);
                    var rig=GameLocomotion.Resolve(info,i);
                    var end=tr.B;
                    if(info.UseItemPose(tr.A))
                    {
                        end=info.ItemEnd(tr.A,tr.B);
                        tr.Model.PlaceItemPose(tr.A,end,tr.Blend,i==attached);
                    }
                    else tr.Model.Animate(tr.A,tr.B,tr.Blend,i==attached,time,sampleSeconds,motionRevision,
                        locomotion.For(rig),rig is CharacterRig.Bot or CharacterRig.Boar or CharacterRig.Tagilla,tape);
                    if(tr.A.Alive)
                    {
                        if(tr.Model.HasGrenade)
                            tr.Model.ShowGrenade(!objects.Released(tr.A,time));
                        else objects.Hand(i,tr.A,end,tr.Blend,tr.Model,time);
                    }
                    if(tr.FallAge>=0) tr.Model.Settle(tr.Position,tr.Look,tr.FallAge);
                }
                if(tactical && i!=attached && tr.A.Alive)
                {
                    tr.AimLine[0]=tr.Eye; tr.AimLine[1]=tr.Eye+tr.Look*Vector3.forward*3;
                    world.Stroke(tr.AimLine,world.Aim,.015f);
                }
            }
            DrawShots();
            objects.EndFrame();
            if(film!=null)return;
            float ttl=settings.TrailSeconds(tactical);
            if(ttl<=0)return;
            float window=tactical ? Math.Max(.16f,ttl) : ttl;
            int lo=0, hi=shots.Count;
            while(lo<hi){int mid=(lo+hi)/2;if(shots[mid].Time<time-window) lo=mid+1; else hi=mid;}
            for(int i=lo;i<shots.Count && shots[i].Time<=time;i++)
            {
                var s=shots[i];
                float age=time-s.Time;
                if(tactical && !s.Secondary && age<.16f)
                {
                    int actor=s.Actor;
                    if(actor<0)actor=NearestMuzzle(s.Points[0]);
                    if(actor>=0 && actor<tracks.Length)
                        tracks[actor].Flash=1f-age/.16f;
                }
                if(age>ttl)continue;
                world.Stroke(s.Points,tactical ? world.Side(info,s.Actor) : world.Amber,
                    tactical ? Mathf.Lerp(.042f,.008f,(time-s.Time)/ttl) : .014f);
            }
        }
        readonly Dictionary<int,Shot> reports=new();
        void DrawShots()
        {
            bool show=film!=null || !tactical;
            objects.DrawImpacts(time,show);
            objects.DrawCases(time,show);
            reports.Clear();
            if(show)
            {
                for(int i=BallisticEvents.After(shots,time,false)-1;i>=0;i--)
                {
                    var shot=shots[i];
                    float age=time-shot.Time;
                    if(age>2.5f)break;
                    if(shot.Secondary)continue;
                    var start=shot.Points[0];
                    int actor=shot.Actor<0 ? NearestMuzzle(start):shot.Actor;
                    if((uint)actor>=(uint)tracks.Length || reports.ContainsKey(actor))continue;
                    var tr=tracks[actor];
                    if(tr.A==null || !tr.A.Alive || (start-tr.Position).sqrMagnitude>9)continue;
                    reports.Add(actor,shot);
                }
            }
            foreach(int actor in visible)
            {
                var tr=tracks[actor];
                if(tr.Model?.Ready!=true)continue;
                reports.TryGetValue(actor,out var shot);
                if(tr.Model.Id!=tr.A.ModelId)shot=null;
                tr.Model.ShowMuzzle(shot!=null && time-shot.Time<=1f ? shot:null,time,world.Mask);
                tr.Model.ShowBolt(shot,time);
            }
        }

        int NearestMuzzle(Vector3 origin)
        {
            float nearest=.45f*.45f;
            int match=-1;
            foreach(int i in alive)
            {
                var joints=tracks[i].A.Joints;
                if(joints.Length<18)continue;
                float distance=(origin-joints[17]).sqrMagnitude;
                if(distance>=nearest)continue;
                nearest=distance;
                match=i;
            }
            return match;
        }
        public void Dispose()
        {
            if(closed)return;
            closed=true;
            renderGate?.Dispose();
            if(film!=null) DisposeFilm();
            scan.Cancel();scan.Dispose();
            foreach(var pair in music) if(pair.Key) pair.Key.mute=pair.Value;
            music.Clear();
            try
            {
                inspection?.Dispose();
                sound?.Dispose();
                world?.ReleaseRaidRenderer();
                if(tracks!=null) foreach(var tr in tracks)tr?.Dispose();
                loads.Collect(Time.frameCount,closing:true);
                objects?.Dispose();
                locomotion?.Dispose();
                if(ownsLocation && leaving==null) _=map.Unload();
            }
            finally
            {
                foreach(var kv in masks)
                    if(kv.Key && world!=null) kv.Key.cullingMask |= kv.Value & world.Mask;
                tape?.Dispose(); models?.Dispose(); world?.Dispose();
            }
        }
    }
}
