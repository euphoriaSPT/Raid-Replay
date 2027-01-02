using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using Projectile = EFT.Ballistics.Shot;

namespace RaidReplay
{
    // All reads of EFT and Unity objects happen on the game thread. No Frame is
    // retained after the sample callback returns.
    internal sealed partial class RaidCapture : IDisposable
    {
        private static RaidCapture current;
        private readonly Harmony hooks = new Harmony("local.raidreplay.capture");
        private readonly Func<int> getHz;
        private readonly Action<RaidInfo> start, finish;
        private readonly Func<Frame,bool> sample;
        private readonly Action<int, Player> visual;
        private readonly Action<Pose> fillPose;
        private readonly Dictionary<string, Rig> actors = new Dictionary<string, Rig>();
        private readonly List<Pose> deaths = new List<Pose>();
        readonly List<(float start,Player player,Pose pose,PlayerBones bones)> falling = new();
        readonly Action<int,PlayerBones> corpseRig;
        private readonly ProjectileLog shared = new ProjectileLog(), client = new ProjectileLog();
        private readonly HashSet<string> reported = new HashSet<string>();
        private GameWorld world;
        private RaidInfo info;
        private string ownId;
        private double startTime;
        private int lastTick;
        private bool stopping;
        long totalTicks, worstTicks;
        int samples, skippedTicks;
        bool deathSubscribed;
        public bool Active => info != null;
        internal float Elapsed => (float)Math.Max(0, Time.timeAsDouble - startTime);

        public RaidCapture(Func<int> getHz, Action<RaidInfo> start, Func<Frame,bool> sample,
            Action<RaidInfo> finish, Action<int, Player> visual, Action<int,PlayerBones> corpseRig, Action<Pose> fillPose)
        {
            this.getHz = getHz;
            this.start = start;
            this.sample = sample;
            this.finish = finish;
            this.visual = visual;
            this.fillPose = fillPose;
            this.corpseRig=corpseRig;
            try
            {
                hooks.Patch(AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted)),
                    postfix: new HarmonyMethod(typeof(RaidCapture), nameof(Started)));
                hooks.Patch(AccessTools.Method(typeof(LocalGame), nameof(LocalGame.Stop)),
                    prefix: new HarmonyMethod(typeof(RaidCapture), nameof(Stopping)));
                hooks.Patch(AccessTools.Method(typeof(GameWorld), nameof(GameWorld.Dispose)),
                    prefix: new HarmonyMethod(typeof(RaidCapture), nameof(Disposing)));
                try
                {
                    hooks.Patch(AccessTools.Method(typeof(BallisticsCalculator), nameof(BallisticsCalculator.UpdateShots)),
                        postfix: new HarmonyMethod(typeof(RaidCapture), nameof(ShotsUpdated)));
                }
                catch (Exception ex) { Report("нет записи траекторий", ex); }
                try
                {
                    onDeath=Death;
                    Player.OnPlayerDeadStatic += onDeath;
                    deathSubscribed=true;
                }
                catch (Exception ex) { Report("нет событий смерти", ex); }
                InstallGrenades();
                InstallHits();
                current = this;
            }
            catch
            {
                hooks.UnpatchSelf();
                throw;
            }
        }

        readonly Action<Player,IPlayer,DamageInfo,EBodyPart> onDeath;

        public void Dispose()
        {
            if (current != this) return;
            current = null;
            try { if(deathSubscribed) Player.OnPlayerDeadStatic -= onDeath; }
            catch(Exception ex) { Report("отключение событий",ex); }
            End();
            hooks.UnpatchSelf();
        }

        private void Report(string area, Exception error)
        {
            if (reported.Add(area))
                Plugin.Log.LogWarning($"RaidReplay • {area} • frame={samples}", error);
        }

        private static void Started(GameWorld __instance)
        {
            var c = current;
            if (c == null) return;
            try
            {
                if (!__instance.IsLocalGame() || __instance.TryCast<HideoutGameWorld>() != null || __instance.TryCast<NarrateGameWorld>() != null)
                    return;
                if (c.world == __instance) return;
                c.End();
                c.reported.Clear();
                c.world = __instance;
                Plugin.Log.LogInfo("Получено событие начала локального рейда");
            }
            catch (Exception ex) { c.Report("старт рейда", ex); }
        }

        private static void Stopping(LocalGame __instance, string __0, ExitStatus __1)
        {
            var c = current;
            if (c == null || !c.Active || c.stopping) return;
            try
            {
                if (__instance.GameWorld != c.world || __0 != c.ownId) return;
                c.info.Result = Result(__1);
                // Stop can run inside damage processing. Wait until LateUpdate so
                // the lethal shot, death event and final pose have all arrived.
                c.stopping = true;
            }
            catch (Exception ex) { c.Report("итог рейда", ex); }
        }

        private static void Disposing(GameWorld __instance)
        {
            var c = current;
            if (c != null && GameThread.Same(c.world, __instance)) c.End();
        }

        private void Begin(Player me)
        {
            string key = string.IsNullOrEmpty(world.LocationId) ? me.Location : world.LocationId;
            ownId = me.ProfileId;
            int hz = getHz();
            if (hz <= 0 || string.Equals(key, "hideout", StringComparison.OrdinalIgnoreCase))
            {
                Plugin.Log.Note(hz <= 0 ? "Recording disabled" : "Hideout excluded");
                world = null;
                return;
            }
            info = new RaidInfo
            {
                Version = 2,
                MapKey = key ?? "",
                Map = key ?? "",
                Hz = hz == 20 || hz == 60 ? hz : 30
            };
            info.LocalActor = Identify(me).Index;
            if (hitsEnabled)
            {
                info.Hits = new HitTape(info.LocalActor);
                InstallFikaHits();
            }
            try { CaptureGear(me.Profile.Inventory?.Equipment); }
            catch (Exception ex) { Report("снаряжение", ex); }
            try
            {
                var health = me.HealthController;
                string Meter(EFT.HealthSystem.ValueStruct v) => $"{v.Current:0}/{v.Maximum:0}";
                info.Health = Meter(health.GetBodyPartHealth(EBodyPart.Common, false));
                info.Hydration = Meter(health.Hydration);
                info.Energy = Meter(health.Energy);
            }
            catch (Exception ex) { Report("состояние персонажа", ex); }
            startTime = Time.timeAsDouble;
            samples = skippedTicks = 0;
            totalTicks = worstTicks = 0;
            lastTick = -1;
            start(info);
        }

        public void Update()
        {
            if (!world)
            {
                if (Active) End();
                return;
            }
            try
            {
                if (!Active)
                {
                    var me = world.MainPlayer;
                    if (!me || me.Profile?.Id == null || !me.PlayerBones) return;
                    Begin(me);
                    if (!Active) return;
                }

                // Preserve game timestamps. A low frame rate must never generate
                // duplicate poses to fill missing ticks or make the replay slower.
                float now = Elapsed;
                int tick = (int)(now * info.Hz + 0.0001f);
                if (tick > lastTick || (stopping && now > info.Duration))
                {
                    skippedTicks += Math.Max(0,tick-lastTick-1);
                    lastTick = tick;
                    long mark = System.Diagnostics.Stopwatch.GetTimestamp();
                    SampleGrenades(now);
                    CaptureFrame(now);
                    long ticks = System.Diagnostics.Stopwatch.GetTimestamp()-mark;
                    totalTicks += ticks;
                    worstTicks = Math.Max(worstTicks,ticks);
                    samples++;
                    if(samples == 1) Plugin.Log.LogInfo($"Первый замер • участников {info.Actors.Count}");
                    if(samples % (info.Hz*60) == 0) ReportTiming();
                }
                if (stopping) End();
            }
            catch (Exception ex)
            {
                Report("остановка записи", ex);
                End();
            }
        }

        void ReportTiming()
        {
            if(samples == 0) return;
            double ms = 1000d / System.Diagnostics.Stopwatch.Frequency;
            Plugin.Log.LogInfo($"Сбор кадров • замеров {samples}, среднее {ms*totalTicks/samples:0.00} мс, максимум {ms*worstTicks:0.00} мс, пропусков по времени {skippedTicks}");
        }

        private void End()
        {
            try
            {
                if (!Active) return;
                if (world)
                {
                    try
                    {
                        shared.Flush(this, world.SharedBallisticsCalculator);
                        if (!GameThread.Same(world.SharedBallisticsCalculator, world.ClientBallisticCalculator))
                            client.Flush(this, world.ClientBallisticCalculator);
                    }
                    catch (Exception ex) { Report("последние выстрелы", ex); }
                }
                info.Shots.Sort((a, b) => a.Time.CompareTo(b.Time));
                info.Ended = DateTime.Now;
                ReportTiming();
                finish(info);
            }
            catch (Exception ex) { Report("сохранение", ex); }
            finally
            {
                world = null;
                info = null;
                ownId = null;
                foreach(var rig in actors.Values)rig.Commands.Clear();
                actors.Clear();
                shared.Clear();
                client.Clear();
                deaths.Clear();
                falling.Clear();
                airborne.Clear();
                flightSamples=0;
                stopping = false;
            }
        }

        private Rig Identify(Player player)
        {
            string id = player.ProfileId;
            if (actors.TryGetValue(id, out Rig known)) return known;
            var rig = new Rig { Index = info.Actors.Count };
            var profile = player.Profile;
            info.Actors.Add(new Actor
            {
                Name = profile.Nickname ?? "—",
                Level = profile.Info.Level,
                Side = Side(profile)
            });
            actors.Add(id, rig);
            return rig;
        }

        private void CaptureFrame(float now)
        {
            var frame = new Frame { Time = now };
            var players = world.AllAlivePlayersList;
            var local = world.MainPlayer;
            int playerCount = players?.Count ?? 0;
            frame.Poses.Capacity = playerCount + deaths.Count + 1;
            bool foundMe = false;
            for (int i = 0; i < playerCount; i++)
            {
                var player = players[i];
                if (player == local) foundMe = true;
                CapturePlayer(player, frame);
            }
            if (!foundMe) CapturePlayer(local, frame);
            for(int i=falling.Count-1;i>=0;i--)
            {
                var fall=falling[i];
                if(now-fall.start>5f){falling.RemoveAt(i);continue;}
                if(!fall.player && !fall.bones)continue;
                try
                {
                    var pb=fall.bones;
                    if(!pb && fall.player)
                    {
                        pb=fall.player.Corpse?.PlayerBody?.PlayerBones;
                        if(pb)
                        {
                            corpseRig(fall.pose.Actor,pb);
                            falling[i]=(fall.start,fall.player,fall.pose,pb);
                        }
                    }
                    if(!pb || !pb.Pelvis?.Original) continue;
                    var origin=fall.pose.Position;
                    if((pb.Pelvis.Original.position-origin).sqrMagnitude>100)continue;
                    frame.Poses.Add(new Pose{Actor=fall.pose.Actor,Alive=false,Position=origin,
                        Rotation=fall.pose.Rotation,Eye=fall.pose.Eye,Look=fall.pose.Look,Joints=fall.pose.Joints});
                }
                catch(Exception ex){Report("положение тела",ex);falling.RemoveAt(i);}
            }
            frame.Poses.AddRange(deaths);
            foreach(var pose in deaths)
                foreach(var rig in actors.Values)
                    if(rig.Index==pose.Actor && rig.Player){falling.Add((now,rig.Player,pose,null)); break;}

            deaths.Clear();
            if (frame.Poses.Count == 0) return;
            info.Duration = now;
            if(sample(frame))return;
            foreach(var pose in frame.Poses)
            {
                if(pose.Motion is not {Commands:true} motion || (motion.Triggers|motion.Resets)==0)continue;
                foreach(var rig in actors.Values)
                    if(rig.Index==pose.Actor)rig.Commands.Retry(motion);
            }
        }

        private void CapturePlayer(Player player, Frame frame)
        {
            try
            {
                if (!player || player.Profile?.Id == null || !player.PlayerBones) return;
                var rig = Identify(player);
                if (rig.Dead || player.HealthController?.IsAlive == false) return;
                RefreshModel(player, rig, frame.Time);
                frame.Poses.Add(rig.Read(player, rig.Index == info.LocalActor, frame.Time));
            }
            catch (Exception ex) { Report("поза игрока", ex); }
        }

        private void RefreshModel(Player player, Rig rig, float time)
        {
            var hands = player.HandsController;
            var held = hands ? hands.Item : null;
            bool refresh = rig.Player != player || !GameThread.Same(held, rig.Held) || hands != rig.Hands;
            try { refresh = rig.EquipmentChanged(player, time, refresh) || refresh; }
            catch (Exception ex) { Report("смена экипировки", ex); }
            if (!refresh) return;
            if (rig.Player != player)
            {
                rig.Bind(player);
                bool bot=rig.Index!=info.LocalActor && player.IsAI;
                string controller=null;
                try
                {
                    var source=player.BodyAnimatorCommon;
                    var original=player._createdRuntimeAnimatorController;
                    if (!original) original=source?.runtimeAnimatorController;
                    controller=original ? original.name : source?.name;
                }
                catch(Exception e) { Report("тип контроллера персонажа",e); }
                info.Actors[rig.Index].Rig=CharacterControllers.Select(controller,bot);
            }
            if(hands!=rig.Hands || !GameThread.Same(held,rig.Held))rig.Commands.Clear();
            rig.Held = held;
            rig.Hands = hands;
            rig.UsingConsumable=held!=null && (held.TryCast<Meds>()!=null || held.TryCast<FoodDrink>()!=null);
            try { visual(rig.Index, player); }
            catch (Exception ex) { Report("модель игрока", ex); }
        }

        private void Death(Player victim, IPlayer attacker, DamageInfo hit, EBodyPart part)
        {
            if (!Active || !victim) return;
            try
            {
                var rig = Identify(victim);
                if (rig.Dead) return;
                rig.Commands.Clear();
                rig.Dead = true;
                if (rig.Index == info.LocalActor) info.Result = Result(ExitStatus.Killed);
                if (rig.Index != info.LocalActor && attacker?.ProfileId == ownId)
                {
                    try { CaptureKill(victim, attacker, hit, part, info.Actors[rig.Index]); }
                    catch (Exception ex) { Report("сведения об убийстве", ex); }
                    try { info.Hits?.ConfirmFikaKill(rig.Index, (int)part, hit?.HitPoint); }
                    catch (Exception ex) { Report("смертельное попадание Fika", ex); }
                }
                if (victim.PlayerBones)
                {
                    rig.Player=victim;
                    deaths.Add(rig.Read(victim, false));
                }
            }
            catch (Exception ex) { Report("смерть игрока", ex); }
        }

        private static void ShotsUpdated(BallisticsCalculator __instance)
        {
            var c = current;
            if (c == null || !c.Active || !c.world) return;
            try
            {
                // Exclude the ballistic prewarmer and prediction calculators.
                if (GameThread.Same(c.world.SharedBallisticsCalculator, __instance))
                    c.shared.Update(c, __instance);
                else if (GameThread.Same(c.world.ClientBallisticCalculator, __instance))
                    c.client.Update(c, __instance);
            }
            catch (Exception ex) { c.Report("траектория", ex); }
        }

        private sealed class ProjectileLog
        {
            // A completed projectile can remain in Shots while its fragments
            // are flying. The game pools it after it leaves the list.
            private HashSet<Projectile> previous = new HashSet<Projectile>();
            private HashSet<Projectile> next = new HashSet<Projectile>();

            internal void Update(RaidCapture capture, BallisticsCalculator calculator)
            {
                var shots = calculator.Shots;
                next.Clear();
                if (shots != null)
                {
                    for (int i = 0; i < shots.Count; i++)
                    {
                        var s = shots[i];
                        if (s != null && s.IsShotFinished && next.Add(s) && !previous.Contains(s))
                            capture.AppendShot(s);
                    }
                }
                var swap = next;
                next = previous;
                previous = swap;
            }

            internal void Flush(RaidCapture capture, IBallisticsCalculator calculator)
            {
                if (calculator == null) return;
                for (int i = 0; i < calculator.ActiveShotsCount; i++)
                {
                    var s = calculator.GetActiveShot(i);
                    if (s != null && !previous.Contains(s)) capture.AppendShot(s);
                }
            }

            internal void Clear() { previous.Clear(); next.Clear(); }
        }

        private void AppendShot(Projectile s)
        {
            var path = s.PositionHistory;
            int pathCount=path?.Count ?? 0;
            if (pathCount < 2) return;
            int index = -1;
            if (s.Player?.iPlayer?.ProfileId is string shooter && actors.TryGetValue(shooter, out var known))
                index = known.Index;
            int n = Math.Min(64, pathCount);
            var points = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                var p = path[i * (pathCount - 1) / (n - 1)];
                if (!(p.sqrMagnitude < 1e12f)) return;
                points[i] = p;
            }
            float now=Elapsed;
            var shot=new Shot
            {
                Actor=index, Time=Math.Max(0f,now-s.TimeSinceShot), Points=points,
                Secondary=s.Parent!=null, Surface=ImpactKind.Miss
            };
            info.Shots.Add(shot);
            if(!s.HasAchievedTarget)return;
            var hit=s.HitPoint;
            var normal=s.HitNormal;
            if(!(hit.sqrMagnitude<1e12f && normal.sqrMagnitude is >.01f and <4f))return;
            shot.ImpactTime=now;
            shot.Impact=hit;
            shot.Normal=normal;
            var material=s.HittedBallisticCollider?.TypeOfMaterial ?? MaterialType.None;
            shot.MaterialId=(int)material;
            // Group retained for viewers from 2.4.0.
            shot.Surface=material switch
            {
                MaterialType.MetalThin or MaterialType.MetalThick or MaterialType.MetalNoDecal or
                MaterialType.Helmet or MaterialType.HelmetRicochet or MaterialType.BodyArmor or
                MaterialType.Chainfence or MaterialType.Grate or MaterialType.GarbageMetal=>ImpactKind.Metal,
                MaterialType.Glass or MaterialType.GlassShattered or MaterialType.GlassVisor=>ImpactKind.Glass,
                MaterialType.WoodThin or MaterialType.WoodThick=>ImpactKind.Wood,
                MaterialType.Water or MaterialType.WaterPuddle=>ImpactKind.Water,
                MaterialType.Body=>ImpactKind.Body,
                MaterialType.Concrete or MaterialType.Stone or MaterialType.Tile or MaterialType.Asphalt=>ImpactKind.Concrete,
                _=>ImpactKind.Dust
            };
        }
    }
}
