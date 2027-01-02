using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;


namespace RaidReplay
{
    // Runs the unmodified storage classes without starting Unity, EFT or a server.
    internal static partial class TapeChecks
    {
        const int Bones = 60;
        static int checks;
        static double maxPositionError, maxQuaternionError;

        static void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            checks++;
        }

        static void Invalid(Action action, string description)
        {
            try { action(); }
            catch (InvalidDataException) { checks++; return; }
            catch (EndOfStreamException) { checks++; return; }
            throw new InvalidOperationException(description);
        }

        static Vector3 Point(float x, float y, float z) => new Vector3 { x=x, y=y, z=z };
        static Quaternion Rotation(double angle)
        {
            double k = Math.Sin(angle) / Math.Sqrt(14);
            return new Quaternion { x=(float)k, y=(float)(-3*k), z=(float)(2*k), w=(float)Math.Cos(angle) };
        }

        static Frame Generate(int tick, int hz, int players)
        {
            float t = tick / (float)hz;
            var frame = new Frame { Time = t };
            frame.Poses.Capacity = players;
            for (int i = 0; i < players; i++)
            {
                double phase = t * (1.3 + i * .06) + i;
                float x = -741.356f + i * 22 + t * 1.55f;
                float y = 31.72f + (float)Math.Sin(phase);
                float z = 823.14f - i * 6.5f - t * 2.4f;
                // Include both the original rig and the extra animated weapon
                // transform. A weapon change may change the count mid-replay.
                int count = players == 2 && t >= 1.5f ? (i == 0 ? (t<2.5f ? 70 : 71) : 61) : Bones;
                var pose = new Pose
                {
                    Actor = i, HandsBusy = tick%4==0, Alive = i != 1 || t < 2.75f, ModelId = i + (t >= 1.5f ? 100 : 0),
                    Position = Point(x,y,z), Eye = Point(x+.1247f,y+1.6554f,z-.0137f),
                    Rotation = Rotation(phase), Look = Rotation(phase * 2), Fov = 52.147f + i,
                    Joints = new Vector3[18], BonePositions = new Vector3[count], BoneRotations = new Quaternion[count]
                };
                for (int j = 0; j < count; j++)
                {
                    var p = Point(x+.21712f * (float)Math.Sin(phase+j), y+.08f*j,
                        z+.34f * (float)Math.Cos(phase*j));
                    if (j < pose.Joints.Length) pose.Joints[j] = p;
                    pose.BonePositions[j] = p;
                    pose.BoneRotations[j] = Rotation(phase + j *.13);
                }
                frame.Poses.Add(pose);
            }
            return frame;
        }

        static void Position(Vector3 a, Vector3 b)
        {
            var error = Math.Max(Math.Abs(a.x-b.x), Math.Max(Math.Abs(a.y-b.y), Math.Abs(a.z-b.z)));
            maxPositionError = Math.Max(maxPositionError, error);
            Check(error <= .00058f, "Погрешность координаты больше 0,58 мм");
        }

        static void Orientation(Quaternion a, Quaternion b)
        {
            var error = Math.Max(Math.Max(Math.Abs(a.x-b.x), Math.Abs(a.y-b.y)),
                Math.Max(Math.Abs(a.z-b.z), Math.Abs(a.w-b.w)));
            maxQuaternionError = Math.Max(maxQuaternionError, error);
            Check(error < .00004f, "Искажение поворота");
        }

        static void Same(Frame original, Frame read)
        {
            Check(original.Time == read.Time && original.Poses.Count == read.Poses.Count, "Время или число игроков");
            for (int i = 0; i < original.Poses.Count; i++)
            {
                var a = original.Poses[i];
                var b = read.Poses[i];
                Check(a.Actor == b.Actor && a.ModelId == b.ModelId && a.Alive == b.Alive && a.HandsBusy == b.HandsBusy, "Актёр, модель и смерть");
                Check(Math.Abs(a.Fov-b.Fov) < .0051f, "Угол обзора");
                Position(a.Position,b.Position);
                Position(a.Eye,b.Eye);
                Orientation(a.Rotation,b.Rotation);
                Orientation(a.Look,b.Look);
                Check(a.Joints.Length == b.Joints.Length && a.BonePositions.Length == b.BonePositions.Length
                    && a.BoneRotations.Length == b.BoneRotations.Length, "Число суставов и костей");
                for (int j = 0; j < a.Joints.Length; j++) Position(a.Joints[j],b.Joints[j]);
                for (int j = 0; j < a.BonePositions.Length; j++)
                {
                    Position(a.BonePositions[j], b.BonePositions[j]);
                    Orientation(a.BoneRotations[j], b.BoneRotations[j]);
                }
            }
        }

        static void Enqueue(TapeWriter writer, Frame frame)
        {
            // The test produces frames well above real time. Wait only when
            // the bounded disk queue is full, never drop a generated sample.
            if (writer.Add(frame)) return;
            var timeout = Stopwatch.StartNew();
            while (!writer.Add(frame))
            {
                if (timeout.Elapsed.TotalSeconds > 10) throw new TimeoutException("Очередь записи");
                Thread.Sleep(1);
            }
        }

        static void Grenades(string dir,RaidInfo info)
        {
            Check(GrenadeTape.Load(dir).Flights.Count==0,"Старый повтор без гранат");
            string key="assets/content/weapons/rgd5/weapon_grenade_rgd5_container.bundle";
            info.HandProps[100]=key;
            var g=new Flight{Bundle=key,Effect="test",Kind=Burst.Frag};
            info.Grenades.Flights.Add(g);
            Flight.Sample At(float t)=>new(t,Point(t,2,t*3),Rotation(t));
            g.Add(At(.5f),false);
            g.Add(At(1),false);
            g.Add(At(1),false);
            g.Add(At(1.5f),false);
            g.Add(At(1.5f),true);
            g.Add(At(1.6f),true);
            var noBurst=new Flight{Bundle=key,Kind=Burst.Smoke,EmissionSeconds=90f};
            noBurst.Add(At(.5f),false);
            noBurst.Add(At(1),false);
            info.Grenades.Flights.Add(noBurst);
            info.Grenades.Save(dir);
            var replay=GrenadeTape.Load(dir);
            Check(replay.Flights.Count==2 && !replay.Flights[1].Detonated,"Исчезновение без взрыва");
            Check(replay.Flights[1].EffectLife==90f && replay.Flights[1].Kind==Burst.Smoke,"Длительность дыма");
            var f=replay.Flights[0];
            var nearby=new Pose{Alive=true,ModelId=100,Eye=At(.5f).Position};
            var other=new Pose{Alive=true,ModelId=101,Eye=At(1).Position};
            var frame=new Frame{Poses={other,nearby}};
            var props=new System.Collections.Generic.Dictionary<int,string>{{100,key},{101,key}};
            Check(f.ReleasedModel(frame,props)==100,"Два бойца с одинаковыми гранатами");
            nearby.Alive=false;
            Check(f.ReleasedModel(frame,props)==101,"Бросок живого бойца");
            other.Eye=At(5).Position;
            Check(f.ReleasedModel(frame,props)==-1,"Дальняя граната остаётся в руке");
            nearby.Alive=true;
            props[100]="assets/content/weapons/other.bundle";
            Check(f.ReleasedModel(frame,props)==-1,"Другой тип гранаты остаётся в руке");
            Check(f.Points.Count==3 && f.Detonated && f.End==1.5f && f.Bundle==key && f.Effect=="test","Одно срабатывание");
            Check(!f.At(.49f,out _,out _,out _) && !f.At(1.5f,out _,out _,out _) &&
                !f.At(3,out _,out _,out _),"Видимость до броска и после взрыва");
            foreach(var time in new[]{.5f,1.25f,1.25f,.75f,1f})
            {
                Check(f.At(time,out var a,out var b,out var blend) && a.Time<=time && b.Time>time
                    && Math.Abs(a.Position.x+(b.Position.x-a.Position.x)*blend-time)<1e-6f
                    && a.Rotation.z==At(a.Time).Rotation.z,"Пауза и перемотка полёта");
            }
            Check(!GrenadeTape.Allowed("assets/content/weapons/../bad.bundle") &&
                !GrenadeTape.Allowed("assets/content/audio/test.bundle"),"Проверка ссылок на модели");
            var file=Path.Combine(dir,"grenades.rr");
            using(var stream=File.OpenWrite(file))stream.SetLength(stream.Length-1);
            Invalid(()=>GrenadeTape.Load(dir),"Оборванный файл гранат");
            g.Points[1]=At(.25f);
            info.Grenades.Save(dir);
            Invalid(()=>GrenadeTape.Load(dir),"Нарушена хронология полёта");
            g.Points[1]=At(1);
            info.Grenades.Save(dir);
            Console.WriteLine("PASS • гранаты, однократное срабатывание, пауза, перемотка, повреждение файла");
        }

        static RaidInfo RoundTrip(Library lib, int hz)
        {
            var raid = new RaidInfo
            {
                Map = "bigmap", MapKey = "bigmap", Result = "ВЫЖИЛ",
                Ended = new DateTime(2026,1,1,12,hz/2,0), Hz = hz, Duration = 3.5f, LocalActor = 0
            };
            raid.Actors.Add(new Actor { Name = "Игрок", Side = "USEC", Level = 42 });
            raid.Actors.Add(new Actor { Name = "Бот", Side = "ДИКИЙ", Level = 12 });
            raid.Equipment.Add(new Gear { Name = "Предмет", Slot = "На ремне", Template = "sample", ModelId = 4,
                Children = { new Gear { Name = "Вложение", Details = "Тест", Count = 3 } } });
            raid.Kills.Add(new Kill { Name = "Бот", Side = "ДИКИЙ", BodyPart = "Голова", Distance = 15.25f,
                Time = 2.75f, Level = 12, Weapon = "Предмет", Ammo = "Вложение" });
            foreach (float time in new[] {2.7f,.25f,1.9f})
                raid.Shots.Add(new Shot { Actor = 0, Time = time, Points = new[] {
                    Point(15,1,time), Point(16,2,time), Point(17,3,time) } });

            raid.Shots[0].Surface=ImpactKind.Miss;
            raid.Shots[1].Surface=ImpactKind.Metal;
            raid.Shots[1].MaterialId=17;
            raid.Shots[1].ImpactTime=2.2f;
            raid.Shots[1].Impact=Point(17,3,.25f);
            raid.Shots[1].Normal=Point(0,0,-1);
            raid.Shots[2].Secondary=true;
            raid.Shots[2].Surface=ImpactKind.Wood;
            raid.Shots[2].ImpactTime=1.92f;
            raid.Shots[2].Impact=Point(17,3,1.9f);
            raid.Shots[2].Normal=Point(0,1,0);
            string dir = lib.Folder(raid);
            int last = (int)(raid.Duration * hz);
            using (var writer = new TapeWriter(dir))
            {
                for (int i = 0; i <= last; i++) Enqueue(writer, Generate(i,hz,2));
                Check(writer.Frames == last + 1 && writer.LastTime == raid.Duration, "Счётчик записи");
                Check(!writer.Add(Generate(last,hz,2)) && !writer.Add(Generate(0,hz,2)), "Повтор или возврат времени");
            }
            var bodies=TapeReader.ReadDeaths(dir,CancellationToken.None);
            Check(bodies.Bodies.Count==1 && bodies.Bodies.ContainsKey(1),"Только погибшие");
            var body=bodies.Bodies[1];
            Check(body.Start==(float)Math.Ceiling(2.75*hz)/hz && body.LastTime==raid.Duration &&
                !body.Visible(body.Start-.01f) && body.Visible(body.Start) && body.Visible(body.Start+59.99f) &&
                !body.Visible(body.Start+60) && body.Visible(body.Start+12) && body.HasFall,"Минута на шкале и перемотка");
            Check(!lib.All().Exists(a => a.Id == raid.Id), "Незавершённый рейд попал в список");
            Check(SoundTape.Load(dir).Cues.Count==0,"Нет записи звуков");
            var audio=new SoundTape();
            audio.Effects.Add(new Effect{Name="effect",Bundle="assets/content/audio/test.bundle",Samples=44000,Frequency=44100});
            foreach(float at in new[]{3f,.25f,1f})
                audio.Cues.Add(new Cue{Time=at,Volume=.8f,Pitch=1,Range=15,Duration=.9f,Loop=false,
                    Position=Point(1,2,at),Effect=0});
            audio.Save(dir);
            var copy=SoundTape.Load(dir);
            Check(copy.Cues.Count==3 && copy.Cues[0].Time==.25f && copy.Cues[2].Position.z==3 &&
                copy.Effects[0].Frequency==44100 && !copy.Cues[1].Loop,"Порядок звуков");
            audio.Cues[0].Effect=10;
            audio.Save(dir);
            Invalid(()=>SoundTape.Load(dir),"Ошибочный индекс звука");
            audio.Cues[0].Effect=0;
            audio.Save(dir);
            Grenades(dir,raid);
            Check(Codec.LoadCases(dir).Count==0,"Legacy replay without spent cases");
            var shell=new CaseTrack{Kind=2};
            shell.Frames.Add(new(4,Point(1,2,3),Rotation(.2)));
            shell.Frames.Add(new(4.5f,Point(2,2,3),Rotation(.4)));
            shell.Frames.Add(new(5,Point(2,1,3),Rotation(.8)));
            Codec.SaveCases(dir,new(){shell});
            var used=Codec.LoadCases(dir)[0];
            used.Seek(4.75f,out var leftCase,out var rightCase,out float mixCase);
            Check(used.Kind==2 && leftCase.Time==4.5f && rightCase.Time==5 && mixCase==.5f,"Case seek");
            used.Seek(4.125f,out leftCase,out rightCase,out mixCase);
            Check(leftCase.Time==4 && mixCase==.25f,"Rewind a case");
            shell.Frames.Add(shell.Frames[0]);
            Codec.SaveCases(dir,new(){shell});
            Invalid(()=>Codec.LoadCases(dir),"Reject reversed case time");
            Library.Commit(dir,raid);
            var info = lib.All().Find(a => a.Id == raid.Id);
            Check(info.HandProps[100]==raid.HandProps[100] && info.Grenades.Flights.Count==0,"Модель в руках и независимый файл полёта");
            Check(info != null && info.Hz == hz && info.Map == raid.Map && info.Ended == raid.Ended
                && info.Duration == raid.Duration && info.Result == raid.Result && info.LocalActor == 0, "Сведения о рейде");
            Check(info.Actors.Count == 2 && info.Actors[0].Name == "Игрок" && info.Actors[1].Side == "ДИКИЙ", "Участники");
            var item = info.Equipment[0];
            Check(item.Template == "sample" && item.ModelId == 4 && item.Children[0].Name == "Вложение"
                && item.Children[0].Count == 3 && item.Children[0].Details == "Тест", "Вложенные предметы");
            item.Children[0].Count = 99;
            Check(lib.All().Find(a => a.Id == raid.Id).Equipment[0].Children[0].Count == 3, "Снимки должны быть независимы");
            Check(info.Kills.Count == 1 && info.Kills[0].Distance == 15.25f && info.Kills[0].Ammo == "Вложение"
                && info.Kills[0].BodyPart == "Голова" && info.Kills[0].Weapon == "Предмет", "Убийства");
            var shots = lib.Shots(info);
            Check(shots.Count == 3 && shots[0].Time == .25f && shots[1].Time == 1.9f && shots[2].Time == 2.7f, "Порядок выстрелов");
            Check(shots[1].Actor == 0 && shots[1].Points.Length == 3 && shots[1].Points[2].z == 1.9f, "Траектория");
            Check(shots[0].Surface==ImpactKind.Metal && shots[0].MaterialId==17 && shots[0].Normal.z==-1 && shots[0].Impact.z==.25f &&
                  shots[1].Secondary && shots[1].Surface==ImpactKind.Wood,"Материал и направление удара");
            var impacts=BallisticEvents.Impacts(shots);
            Check(impacts.Count==2 && impacts[0]==shots[1] && impacts[1]==shots[0],"Порядок ударов и промах");
            Check(BallisticEvents.Impacts(new(){shots[0],shots[0],shots[1]}).Count==2,"Повторный контакт");
            Check(BallisticEvents.After(impacts,2,true)==1 && BallisticEvents.After(impacts,2.2f,true)==2 &&
                  BallisticEvents.After(impacts,1,true)==0,"Перемотка через попадание");
            float lastFlash=-1;
            Check(!ShotFilter.Accept(shots[1],shots[1].Points[0],ref lastFlash),"Осколок дал вспышку");

            using (var reader = new TapeReader(dir))
            {
                for (int i = 0; i <= last; i++)
                {
                    var original = Generate(i,hz,2);
                    reader.Seek(original.Time,out var a,out var b,out var mix);
                    Same(original,a);
                    Check(mix == 0 && b.Time == Math.Min(last, i+1)/(float)hz, "Следующий кадр");
                }
                foreach (int i in new[] {3*hz-1, 0, hz-1, 2*hz, 2*hz-1, last-1, hz, hz-1})
                {
                    reader.Seek((i+.5f)/hz,out var a,out var b,out var mix);
                    Same(Generate(i,hz,2),a);
                    Same(Generate(i+1,hz,2),b);
                    Check(Math.Abs(mix-.5f) < .00005f, "Интерполяция на границе блока");
                }
                reader.Seek(-100,out var first,out _,out var before);
                reader.Seek(100,out var end,out var afterEnd,out var after);
                Check(first.Time == 0 && before == 0 && end.Time == raid.Duration && end.Time == afterEnd.Time && after == 0,
                    "Границы перемотки");
            }
            Console.WriteLine("OK {0} Hz, {1} frames", hz, last+1);
            return raid;
        }

        static void CorruptionAndDeletion(string root, Library lib, RaidInfo raid)
        {
            string dir = lib.Folder(raid);
            string file = Path.Combine(dir,"frames.rr");
            using (var stream = File.OpenWrite(file)) stream.SetLength(stream.Length - 1);
            Invalid(() => { using (new TapeReader(dir)) {} }, "Оборванный блок принят");
            string path=Path.Combine(dir,"shots.rr");
            using (var stream=File.OpenWrite(path))stream.SetLength(stream.Length-1);
            Invalid(()=>lib.Shots(raid),"Неполная запись попадания");
            using (var stream=File.OpenWrite(path))stream.SetLength(8+3*(10+3*12)+8+3+2*28);
            var v240=lib.Shots(raid);
            Check(v240[0].MaterialId<0 && v240[0].Surface==ImpactKind.Metal,"2.4.0 grouped material");
            using (var stream=File.OpenWrite(path))stream.SetLength(8+3*(10+3*12));
            var legacy=lib.Shots(raid);
            Check(legacy.Count==3 && BallisticEvents.Impacts(legacy).Count==3 &&
                  legacy[0].Surface==ImpactKind.Legacy && legacy[0].ImpactTime>legacy[0].Time,"Старый формат выстрелов");
            using (var stream = File.OpenWrite(path)) stream.SetLength(10);
            Invalid(() => lib.Shots(raid), "Оборванный выстрел принят");
            using (var stream = File.OpenWrite(Path.Combine(dir,"effects.rr"))) stream.SetLength(10);
            Invalid(() => SoundTape.Load(dir), "Оборванный звук принят");
            using (var w = new BinaryWriter(File.Create(file)))
            {
                w.Write(Codec.Magic); w.Write(0f); w.Write(91); w.Write(1); w.Write(1); w.Write((byte)0);
            }
            Invalid(() => { using (new TapeReader(dir)) {} }, "Неверный размер блока принят");
            var other = Path.Combine(root,"other");
            Directory.CreateDirectory(other);
            var sentinel = Path.Combine(other,"frames.rr");
            File.WriteAllText(sentinel,"other");
            foreach (string forged in new[] {Path.Combine("..","other"), other, raid.Id + Path.DirectorySeparatorChar + ".."})
                Invalid(() => lib.Delete(new RaidInfo { Id = forged }), "Выход за каталог архива");
            Check(File.ReadAllText(sentinel) == "other", "Удалён посторонний файл");
            string extra = Path.Combine(dir,"my-note.txt");
            File.WriteAllText(extra,"keep");
            lib.Delete(raid);
            Check(!File.Exists(Path.Combine(dir,"grenades.rr")),"Удаление файла гранат");
            Check(File.ReadAllText(extra) == "keep" && !File.Exists(file) && !File.Exists(Path.Combine(dir,"raid.json"))
                && !File.Exists(Path.Combine(dir,"shots.rr")), "Удаление записи затронуло другие файлы");
            Check(lib.All().Count == 2, "После удаления исчез соседний рейд");
        }

        static void Benchmark(Library lib,int hz=30,int players=20,int seconds=120)
        {
            int count = hz * seconds;
            var raid = new RaidInfo();
            string dir = lib.Folder(raid);
            var sw = Stopwatch.StartNew();
            using (var writer = new TapeWriter(dir))
            {
                for (int i = 0; i < count; i++) Enqueue(writer,Generate(i,hz,players));
                Check(writer.Frames == count, "Пропуски в нагрузочном тесте");
            }
            double elapsed = sw.Elapsed.TotalSeconds;
            long bytes = new FileInfo(Path.Combine(dir,"frames.rr")).Length;
            sw.Restart();
            using (var reader = new TapeReader(dir))
            {
                for (int i = 0; i < count; i++)
                {
                    reader.Seek(i/(float)hz, out var a, out _, out _);
                    Check(a.Time == i/(float)hz && a.Poses.Count == players, "Ошибка чтения длинной записи");
                }
                reader.Seek(0, out var first, out _, out _);
                Same(Generate(0,hz,players),first);
            }
            Console.WriteLine("Synthetic {0}s / {1} Hz / {2} actors / {3} bones + 18 joints: {4} bytes, write incl. generation {5:F3}s, read {6:F3}s",
                seconds,hz,players,Bones,bytes,elapsed,sw.Elapsed.TotalSeconds);
            lib.Delete(raid);
        }

        // Optional audit, isolated from the real archive. Report current behavior
        // instead of treating a known issue as a passing regression assertion.
        static void Review(string directory)
        {
            string root=Path.Combine(Path.GetFullPath(directory),"review-"+Guid.NewGuid().ToString("N"));
            var diagnostics=new List<string>();
            var lib=new Library(root,_=>{},(stage,error)=>diagnostics.Add(stage+" "+error?.GetType().Name));
            RaidInfo NewRaid(Actor actor,int hz=30)
            {
                var data=new RaidInfo{Actors={actor},Hz=hz};
                var folder=lib.Folder(data);
                using(var writer=new TapeWriter(folder))Enqueue(writer,Generate(0,30,1));
                Library.Commit(folder,data);
                return data;
            }
            var normal=NewRaid(new Actor());
            var noActor=NewRaid(null);
            var zeroHz=NewRaid(new Actor(),0);
            var unfinished=new RaidInfo();
            using(var writer=new TapeWriter(lib.Folder(unfinished)))Enqueue(writer,Generate(0,30,1));
            var corrupt=NewRaid(new Actor());
            File.WriteAllText(Path.Combine(lib.Folder(corrupt),"raid.json"),"{");
            var all=lib.All();
            Check(all.Exists(d=>d.Id==normal.Id) && !all.Exists(d=>d.Id==corrupt.Id || d.Id==unfinished.Id),"Archive isolation");
            Check(diagnostics.Exists(s=>s.Contains("JsonException")) && diagnostics.Exists(s=>s.Contains("missing raid.json=1")),"Missing diagnostic");
            foreach(var s in diagnostics)Console.WriteLine("DIAG "+s);
            if(all.Exists(d=>d.Actors[d.LocalActor]==null)) Console.WriteLine("ISSUE archive accepted a null local actor");
            if(all.Exists(d=>d.Hz==0)) Console.WriteLine("ISSUE archive accepted 0 Hz");
            if(File.Exists(Path.Combine(lib.Folder(unfinished),"frames.rr"))) Console.WriteLine("ISSUE unfinished frames remain outside the archive list");
            var dir=lib.Folder(normal);
            using (var locked=File.Open(Path.Combine(dir,"shots.rr"),FileMode.Open,FileAccess.Read,FileShare.None))
            {
                try { lib.Delete(normal); }
                catch(IOException)
                {
                    if(!File.Exists(Path.Combine(dir,"frames.rr")) && File.Exists(Path.Combine(dir,"raid.json")))
                        Console.WriteLine("ISSUE locked shots.rr leads to partial deletion");
                }
            }
            foreach(var data in new[]{normal,noActor,zeroHz,unfinished,corrupt})lib.Delete(data);
            Benchmark(lib,60,40,30);
            Directory.Delete(root);
        }

        static void TimelineChecks()
        {
            var raid = new RaidInfo { Duration = 180, Result = "УБИТ", Shots = { new Shot { Time = 7 } } };
            var empty = new KillTimeline(raid);
            empty.Layout(1408);
            Check(empty.Rows == 0 && empty.Points.Length == 0 && empty.Bubbles.Count == 0 &&
                  empty.Adjacent(0, -1, true) < 0 && empty.Nearest(0, 9) < 0, "Нет меток выстрела или своей гибели");
            foreach (float time in new[] { 0, .1f, 1, 1, 90, 90.01f, 100, 176, 179, 180 })
                raid.Kills.Add(new Kill { Time = time });
            var markers = new KillTimeline(raid);
            foreach (int width in new[] { 1408, 2260, 1408 })
            {
                markers.Layout(width);
                Check(markers.Rows == 2 && markers.Points[0] == 0 && markers.Points[9] == width &&
                      markers.Points[4] == width / 2 && markers.Nearest(width / 2, 9) == 4, "Координаты убийств");
                int next = 0;
                var end = new float[2];
                foreach (var b in markers.Bubbles)
                {
                    Check(b.Left >= end[b.Row] && b.Left + markers.LabelWidth <= width, "Подписи не перекрываются");
                    Check(b.First == next && b.Last >= b.First && b.Next(b.Last) == b.First, "Состав группы убийств");
                    for (int i = b.First; i < b.Last; i++) Check(b.Next(i) == i + 1, "Перебор группы");
                    next = b.Last + 1;
                    end[b.Row] = b.Left + markers.LabelWidth;
                }
                Check(next == raid.Kills.Count, "Каждое убийство попало в подпись");
            }
            Check(markers.LeadIn(0) == 0 && markers.LeadIn(4) == 88 && markers.LeadIn(9) == 178, "За две секунды до убийства");
            Check(markers.Adjacent(0, -1, true) == 0 && markers.Adjacent(0, 0, true) == 1 &&
                  markers.Adjacent(0, 3, false) == 2 && markers.Adjacent(89, -1, true) == 4 &&
                  markers.Adjacent(88, 4, true) == 5 && markers.Adjacent(179, 9, true) == -1, "Переходы J и K");
            var zero = new KillTimeline(new RaidInfo { Kills = { new Kill() } });
            zero.Layout(1408);
            Check(zero.Points[0] == 0 && zero.LeadIn(0) == 0, "Короткая запись");
            Console.WriteLine("PASS • только убийства, раскладка, близкие события и переходы по шкале");
        }

        static void CharacterChecks()
        {
            var old = System.Text.Json.JsonSerializer.Deserialize<Gear>("{\"Slot\":\"Карманы\",\"Children\":[{\"Name\":\"Бинт\"},{\"Name\":\"Шина\"}]}",Library.Settings);
            var legacy = new GearLayout(old, true);
            Check(legacy.Sections.Count == 4 && legacy.Sections[1].Items[0].Item.Name == "Шина", "Карманы старой записи");
            var bag = new Gear { Grids = new List<GearGrid> { new GearGrid { Width = 3, Height = 2 } } };
            bag.Children.Add(new Gear { Name = "Аптечка", Width = 1, Height = 2, X = 1, Y = 1, Grid = 0, Rotated = true });
            bag.Children.Add(new Gear { Name = "Еда", Width = 1, Height = 1, X = 1, Y = 1, Grid = 0 });
            bag.Children.Add(new Gear { Name = "Компас", Slot = "Установлено", Special = 2 });
            var copy = System.Text.Json.JsonSerializer.Deserialize<Gear>(System.Text.Json.JsonSerializer.Serialize(bag,Library.Settings),Library.Settings);
            var layout = new GearLayout(copy, true);
            var meds = layout.Sections[0].Items[0];
            Check(meds.X == 1 && meds.Y == 1 && meds.W == 2 && meds.H == 1 && meds.Turn && meds.Item.Name == "Аптечка", "Поворот и положение предмета");
            Check(layout.Sections[0].Items[1].Y == 0, "Предметы не перекрываются");
            Check(layout.Special[2]?.Name == "Компас" && layout.Special[0] == null, "Спецслоты");
            Check(new GearLayout(null, true).Sections.Count == 4, "Пустые карманы");
        }

        static void PlaybackChecks()
        {
            var shot=new Shot{Time=0,Points=new[]{Point(.6f,1.5f,.2f),Point(12,1,1)}};
            float last=-1;
            Check(ShotFilter.Accept(shot,default,ref last),"Первый выстрел");
            shot.Time=.01f;
            Check(!ShotFilter.Accept(shot,default,ref last),"Несколько дробин");
            shot.Time=.25f;
            Check(!ShotFilter.Accept(shot,Point(24,0,0),ref last) && ShotFilter.Accept(shot,default,ref last),
                "Вторичная траектория не заглушает выстрел");
            Console.WriteLine("PASS • выстрелы и отсев вторичных траекторий");
        }

        // Check the container boundaries without trying to instantiate EFT models or doors.
        static HashSet<int> CheckModels(string dir)
        {
            var ids = new HashSet<int>();
            using var r = new BinaryReader(File.OpenRead(Path.Combine(dir,"models.rr")));
            var stream = r.BaseStream;
            Check(r.ReadInt32()==Codec.Magic,"Model format");
            while(stream.Position<stream.Length)
            {
                Check(ids.Add(Codec.Count(r.ReadInt32(),4100)),"Duplicate model");
                Check(r.ReadInt32() is >= -1 and <= 3,"Unexpected model slot");
                int n=Codec.Count(r.ReadInt32(),1024*1024);
                Check(n>0 && stream.Position+n<=stream.Length,"Model length");
                stream.Position+=n;
            }
            return ids;
        }

        static int CheckDoors(string dir)
        {
            string path=Path.Combine(dir,"doors.rr");
            if(!File.Exists(path))return 0;
            using var r=new BinaryReader(File.OpenRead(path));
            Check(r.ReadInt32()==Codec.Magic && r.BaseStream.Length<=16*1024*1024,"Door format");
            var ids=new HashSet<string>();
            int count=Codec.Count(r.ReadInt32(),8192), left=300000;
            for(int j=0;j<count;j++)
            {
                Check(ids.Add(r.ReadString()),"Duplicate door");
                int n=Codec.Count(r.ReadInt32(),left);
                left-=n;
                float last=-1;
                for(int i=0;i<n;i++)
                {
                    float time=r.ReadSingle();
                    Check(time>=0 && time>last && time<86500,"Invalid door time");
                    last=time;
                    Codec.Get(r);
                    float norm=0;
                    for(int k=0;k<4;k++){float v=r.ReadSingle();norm+=v*v;}
                    Check(Math.Abs(norm-1)<.01f,"Invalid door rotation");
                }
            }
            Check(r.BaseStream.Position==r.BaseStream.Length,"Trailing data in doors.rr");
            return count;
        }

        // Read a finished recording without starting EFT or changing any file in the archive.
        static void VerifyRecording(string path,int actor)
        {
            string dir = Path.GetFullPath(path);
            var info = System.Text.Json.JsonSerializer.Deserialize<RaidInfo>(
                File.ReadAllText(Path.Combine(dir,"raid.json")), Library.Settings);
            Check(info.Id==Path.GetFileName(dir),"Unexpected recording ID");
            var models=CheckModels(dir);
            var hits = HitTape.Load(dir, info);
            if (hits != null)
                foreach (var hit in hits.Events)
                    Check(hit.Pose == null || models.Contains(hit.Pose.ModelId), "Hit model ID");
            Console.WriteLine(hits == null ? "No hit data" : $"Hits {hits.Events.Count}, received {hits.Incoming}");
            int doors=CheckDoors(dir);
            Check(info.LocalActor>=0 && info.LocalActor<info.Actors.Count && info.Actors.TrueForAll(a=>a!=null),"Local actor");
            Check(info.Hz is 20 or 30 or 60,"Frame rate");
            Check(info.EquipmentSnapshot is {Length: > 0 and <= 1048576},"No gear snapshot");
            if(info.HandProps!=null)
                foreach(var pair in info.HandProps)
                    Check(models.Contains(pair.Key) && GrenadeTape.Allowed(pair.Value),"Hand prop link");
            using var reader = new TapeReader(dir);
            FilmRigChecks.Verify(reader,info);
            if (hits != null)
            {
                int pairs = 0;
                foreach (var hit in hits.Events)
                {
                    int source = HitTape.ShooterIndex(info,hit);
                    reader.Seek(hit.Time,out var a,out var b,out var blend);
                    var frame = blend < .5f ? a : b;
                    var shooter = hit.ShooterPose ?? frame.Poses.Find(p=>p.Actor==source && p.Alive && p.ModelId>=0 && p.BonePositions?.Length>=29);
                    if (shooter == null || hit.Pose == null || source == hit.Victim || Math.Abs(frame.Time-hit.Time)>.25f) continue;
                    pairs++;
                    var p = hit.Pose.Position;
                    var q = shooter.Position;
                    float range = MathF.Sqrt((q.x-p.x)*(q.x-p.x)+(q.y-p.y)*(q.y-p.y)+(q.z-p.z)*(q.z-p.z));
                    var view=HitFraming.Choose(hit.Pose,shooter,hit.Point,0,0,1800,984,null);
                    bool framed=VisiblePair(view,hit.Pose,shooter,hit.Point,1800,984);
                    Console.WriteLine($"Hit {hit.Time:F2} • pair {range:F1} m, model {hit.Pose.ModelId}, attacker model {shooter.ModelId}, both visible={framed}, camera={view.Distance:F2} m");
                }
                Console.WriteLine($"Verified pairs {pairs}/{hits.Events.Count}");
            }
            var read = typeof(TapeReader).GetMethod("Read",System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var index = (System.Collections.ICollection)typeof(TapeReader).GetField("index",System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(reader);
            var bodies=TapeReader.ReadDeaths(dir,CancellationToken.None);
            int native=0, inferred=0, actions=0;
            var previousPoses=new Pose[info.Actors.Count];
            var timestamps=new float[info.Actors.Count];
            var dead=new HashSet<int>();

            var sizes=new Dictionary<int,int>();
            int total=0, missing=0, gaps=0;
            float last=-1;
            for(int i=0;i<index.Count;i++)
            {
                foreach(var frame in (Frame[])read.Invoke(reader,new object[]{i}))
                {
                    Check(frame.Time>last && frame.Poses.Count>0,"Invalid frame");
                    if(last>=0 && frame.Time-last>2f/info.Hz)gaps++;
                    var seen=new HashSet<int>();
                    foreach(var pose in frame.Poses)
                    {
                        Check(pose.Actor>=0 && pose.Actor<info.Actors.Count,"Actor index");
                        Check(seen.Add(pose.Actor),"Duplicate actor in frame");
                        int id=pose.Actor;
                        if(pose.Motion!=null)
                        {
                            Check(pose.Alive && pose.BonePositions.Length==0 && pose.Joints.Length==18,"Bad compact pose");
                            Check(!Array.Exists(pose.Motion.Body.Values,v=>!float.IsFinite(v)),"Bad controller channels");
                            if(pose.Motion.Hands!=null)actions++;
                            native++;
                        }
                        if(previousPoses[id] is {Alive:true, Motion:null} prior)
                        {
                            var inputs=LegacyMotion.From(prior,pose,frame.Time-timestamps[id],id!=info.LocalActor);
                            Check(!Array.Exists(inputs.Body.Values,v=>!float.IsFinite(v)) &&
                                inputs[Axis.Level] is >=0 and <=1 && Math.Abs(inputs[Axis.Direct_X])<=1 &&
                                Math.Abs(inputs[Axis.Direct_Y])<=1,"Legacy input conversion");
                            inferred++;
                        }
                        previousPoses[id]=pose;
                        timestamps[id]=frame.Time;
                        if(pose.ModelId<0)missing++;
                        else Check(models.Contains(pose.ModelId),"Broken link to models.rr");
                        if(pose.Alive && (actor<0 || pose.Actor==actor))
                        {
                            int n=pose.BonePositions.Length;
                            sizes.TryGetValue(n,out int samples);
                            sizes[n]=samples+1;
                        }
                        if(!pose.Alive && dead.Add(pose.Actor))
                            Check(bodies.Bodies[pose.Actor].Start==frame.Time,"Death time");
                    }
                    total++;
                    last=frame.Time;
                }
            }
            Check(Math.Abs(last-info.Duration)<.01f,"Incomplete recording");
            Check(dead.SetEquals(bodies.Bodies.Keys),"All deaths indexed");
            var rng=new System.Random(471);
            for(int i=0;i<80;i++)
            {
                float time=(float)rng.NextDouble()*last;
                reader.Seek(time,out var a,out var b,out var blend);
                Check((time>=a.Time || blend==0) && b.Time>=time && blend>=0 && blend<=1,"Random seek");
            }
            foreach(var kill in info.Kills)
            {
                Check(kill.Time>=0 && kill.Time<last+1,"Kill timestamp");
                reader.Seek(Math.Max(0,kill.Time-2),out var before,out _,out _);
                Check(before.Time<=kill.Time,"Kill lead-in");
            }
            Console.WriteLine($"EFT controls • direct={native} items={actions} inferred={inferred}");
            Console.WriteLine($"Models {models.Count}, poses without model {missing}, doors {doors}, gaps >2 ticks {gaps}");
            var tracks = new Library(Directory.GetParent(dir).FullName,Console.WriteLine).Shots(info);
            int shots=tracks.Count;
            Console.WriteLine($"PASS {dead.Count} deaths");
            foreach(var pair in sizes)Console.WriteLine($"Bones {pair.Key}: {pair.Value} samples");
            if(actor>=0)
            {

                float previous=-1;
                int accepted=0,count=0;
                foreach(var shot in tracks)
                {
                    if(shot.Actor!=actor)continue;
                    count++;
                    reader.Seek(shot.Time,out var near,out _,out _);
                    var pose=near.Poses.Find(p=>p.Actor==actor);
                    if(pose!=null && ShotFilter.Accept(shot,pose.Position,ref previous))
                    {
                        Console.WriteLine($"Report {shot.Time:F2}s, model {pose.ModelId}");
                        accepted++;
                    }
                }
                Console.WriteLine($"Actor {actor}, {accepted}/{count} trajectories");
                if(bodies.Bodies.TryGetValue(actor,out var body))
                    Console.WriteLine($"Body {body.Start:F2} to {body.Start+BodyTimeline.Lifetime:F2}s, recorded fall = {body.HasFall}");
            }
            int sounds = SoundTape.Load(dir).Cues.Count;
            var grenades=GrenadeTape.Load(dir);
            foreach(var flight in grenades.Flights)
            {
                if(flight.Points.Count>1)
                    Check(flight.At((flight.Start+flight.End)*.5f,out _,out _,out float fraction) &&
                        fraction>=0 && fraction<=1,"Grenade mid-flight");
                Check(!flight.At(flight.End,out _,out _,out _),"Grenade after end");
            }
            Console.WriteLine($"Grenades {grenades.Flights.Count}, detonated {grenades.Flights.FindAll(g=>g.Detonated).Count}, hand props {info.HandProps?.Count}");
            Console.WriteLine($"PASS {info.Map}: {total} frames, {last:F2}s, {info.Actors.Count} actors, {shots} shots, {sounds} sounds");
        }

        public static int Main(string[] args)
        {
            try
            {
                if(args.Length>=2 && args[0]=="--verify") { VerifyRecording(args[1],args.Length>2?int.Parse(args[2]):-1); return 0; }
                if(args.Length==2 && args[0]=="--review") { Review(args[1]); return 0; }
                foreach (string culture in new[] { "ru", "RU-ru", "en", "de", "fr", null, "ru" })
                {
                    Language.Update(culture);
                    bool ru = culture == "ru" || culture == "RU-ru";
                    if (Language.Pick("Запись", "Recording") != (ru ? "Запись" : "Recording")
                        || Language.Saved("ВЫЖИЛ") != (ru ? "ВЫЖИЛ" : "SURVIVED")
                        || Language.Saved("ДИКИЙ") != (ru ? "ДИКИЙ" : "SCAV")
                        || Language.Saved("USEC") != "USEC")
                        throw new Exception("Ошибка языка " + culture);
                }
                if (args.Length != 1) throw new ArgumentException("Нужен путь для данных теста");
                string root = Path.Combine(Path.GetFullPath(args[0]),"tape-"+Guid.NewGuid().ToString("N"));
                var warnings = new List<string>();
                var lib = new Library(Path.Combine(root,"archive"),warnings.Add);
                ArchiveChecks(root);
                FilmProjectChecks.Run(root);
                FilmRigChecks.Run();
                FilmAudioChecks.Run(root);
                HitChecks(root);
                ReplayItemChecks();
                MotionChecks(root);
                PlaybackChecks();
                CharacterChecks();
                TimelineChecks();
                var a = RoundTrip(lib,30);
                var b = RoundTrip(lib,60);
                var c = RoundTrip(lib,20);
                var all = lib.All();
                Check(all.Count == 3 && all[0].Id == b.Id && all[1].Id == a.Id && all[2].Id == c.Id,
                    "Порядок рейдов по времени завершения");
                CorruptionAndDeletion(root,lib,a);
                Check(warnings.Count == 0, "Лишние предупреждения при чтении");
                Benchmark(lib);
                Console.WriteLine("PASS {0} checks. Max coordinate error {1:F4} mm, max quaternion component error {2:F7}",
                    checks,maxPositionError*1000,maxQuaternionError);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}

