using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using V=System.Numerics.Vector3;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static void MotionChecks(string root)
        {
            ModelLoads();
            foreach(var rig in Enum.GetValues<CharacterRig>())
            {
                if(rig==CharacterRig.Unknown)continue;
                Check(CharacterControllers.Select(CharacterControllers.Name(rig)+" (Clone)",false)==rig,"Controller ID");
                Check(CharacterControllers.Asset(rig).StartsWith("assets/content/characters/controllers/") &&
                    !CharacterControllers.Asset(rig).Contains(".."),"Controller asset");
            }
            Check(CharacterControllers.Select(null,true)==CharacterRig.Bot &&
                CharacterControllers.Select("other",false)==CharacterRig.Player,"Unknown controller");
            Check(Enum.GetValues<Switch>().Select((s,i)=>(uint)s==(1u<<i)).All(v=>v),"Stable flag IDs");
            Check(AnimatorNames.Layers.Distinct().Count()==AnimatorNames.Layers.Length &&
                AnimatorNames.HandBools.Length<64 && (int)Axis.Count==35 && AnimatorNames.FlagCount<=32 &&
                AnimatorNames.HandIntegers.Length+AnimatorNames.HandFloats.Length<64 &&
                AnimatorNames.Integers.Length+(int)Axis.Count<64,"Channel layout");

            var move=new MotionFrame();
            LegacyMotion.Movement(move,new V(0,0,3.36f));
            Check(move.Has(Switch.Inert) && !move.Has(Switch.Sprint) && move[Axis.Speed]>.99f &&
                move[Axis.Direct_Y]==1 && MotionSync.Entry(move).EndsWith(".MOVE"),"Walking");
            LegacyMotion.Movement(move,new V(-4,0,5));
            Check(move[Axis.Direct_X]==-.8f && move[Axis.Direct_Y]==1 && move.Has(Switch.Sprint) &&
                MotionSync.Entry(move).EndsWith(".Sprint"),"Diagonal sprint");
            LegacyMotion.Movement(move,new V(0,0,-6));
            Check(!move.Has(Switch.Sprint) && move[Axis.Direct_Y]==-1 && move[Axis.Direct]==3,"Backwards sprint");
            LegacyMotion.Movement(move,new V(0,0,15));
            Check(!move.Has(Switch.Inert) && MotionSync.Entry(move).EndsWith(".Idle_Aim"),"Teleport");
            var idle=new Pose{Position=Point(5,1,2),Rotation=new Quaternion{w=1},Look=new Quaternion{w=1},
                Stance=.35f,Alive=true,HandsBusy=true,Prone=true};
            var copy=new Pose{Position=Point(5.1f,1,2),Alive=true};
            var old=LegacyMotion.From(idle,copy,.05f,true);
            Check(old[Axis.Level]==.35f && old[Axis.Direct_X]==1 && old[Axis.Direct_Y]==0 && old.Bot &&
                old.Has(Switch.ProneReload) && MotionSync.Entry(old).EndsWith(".Prone"),"Old raid");
            Check(!LegacyMotion.From(idle,copy,0,false).Has(Switch.Inert),"Zero interval");
            copy.Alive=false;
            Check(!LegacyMotion.From(idle,copy,.05f,false).Has(Switch.Inert),"Death boundary");
            LegacyMotion.Look(move,new Quaternion{w=1},new Quaternion{x=.38268343f,w=.9238795f});
            Check(Math.Abs(move[Axis.Aim_angle]-45)<.01f,"Pitch");
            LegacyMotion.Look(move,new Quaternion{w=1},new Quaternion{y=.38268343f,w=.9238795f});
            Check(Math.Abs(move[Axis.DeltaRotation]-45)<.01f,"Heading");

            var a=new LayerSample(0,11,.9f,.2f,12,.1f,.3f);
            var b=new LayerSample(0,11,.1f,.8f,12,.3f,.9f);
            var mid=a.Blend(b,.5f);
            Check(Math.Abs(mid.Phase)<.00001f && Math.Abs(mid.NextPhase-.2f)<.00001f &&
                Math.Abs(mid.Mix-.6f)<.00001f && mid.Weight==.5f,"State wrap or transition");
            Check(a.Blend(b,1)==b && a.Blend(b,0)==a && a.Blend(b with {Id=1},.5f)==a,"Layer endpoints");
            Check(a.Blend(b with {State=12},.75f).Mix>.8f &&
                a.Blend(b with {State=21},.75f).State==11,"Transitions and cuts");
            var x=new AnimatorInput(false){Layers=new[]{a}};
            var y=new AnimatorInput(false){Layers=new[]{b with {Id=1},b}};
            Check(x.Sample(0,y,.5f)==mid,"Layer index mapping");
            Check(!MotionSync.Correct(a,11,.93f,12,false) && MotionSync.Correct(a,11,.93f,0,false) &&
                MotionSync.Correct(a,11,.93f,12,true) && !MotionSync.Correct(a,12,0,0,false) &&
                !MotionSync.Correct(default,0,0,0,true),"Native transition retained or missed action corrected");
            Check(AnimationStep.Between(7,7,false)==new AnimationStep(false,0,0) &&
                AnimationStep.Between(4,3,false).Seek && AnimationStep.Between(1,2,false).Seek &&
                AnimationStep.Between(1,1.05f,true).Seek && AnimationStep.Between(float.NaN,0,false).Seek,
                "Pause, reverse, discontinuity and explicit seek");
            foreach(int fps in new[]{24,30,60})foreach(float speed in new[]{.25f,1,2,4})
            {
                double elapsed=0;
                for(int i=1;i<=fps*30;i++)
                {
                    var s=AnimationStep.Between((i-1)*speed/fps,i*speed/fps,false);
                    Check(!s.Seek && s.Count is >0 and <=15 && s.Delta<=.016667f,"Frame step limit");
                    elapsed+=s.Delta*s.Count;
                }
                Check(Math.Abs(elapsed-30*speed)<.0001,"Animation drift at "+fps+" fps");
            }
            TapeMotionChecks(root);
            ActionTrackChecks(root);
            Console.WriteLine("PASS • EFT input channels, layer clocks, transitions, legacy motion, 24/30/60 fps, pause, seeks");
        }

        static void ModelLoads()
        {
            var gate=new ModelLoadGate();
            try { gate.TryStart(1,0,false,()=>throw new InvalidOperationException("constructor")); }
            catch(InvalidOperationException ex) when(ex.Message=="constructor") { }
            Check(!gate.Busy,"A model constructor failure must not block exit");
            gate=new ModelLoadGate();
            int starts=0;
            void Begin()=>starts++;
            Check(gate.TryStart(10,0,false,Begin),"First model starts immediately");
            Check(!gate.TryStart(11,.25,true,Begin) && gate.Busy && starts==1,"Seeking cannot reuse an unfinished or cancelled loader");
            gate.Finish(12);
            Check(!gate.Busy && !gate.TryStart(12,.3,true,Begin) && !gate.TryStart(13,.31,true,Begin),
                "A full frame separates completion and reuse");
            Check(gate.TryStart(14,.32,true,Begin),"Seek may continue after the frame boundary");
            gate.Finish(14);
            Check(!gate.TryStart(16,.34,false,Begin) && starts==2,"Hot cache cannot spawn a burst during playback");
            using var old=new MemoryStream();
            using var last=new MemoryStream();
            var current=old;
            var replacement=last;
            gate.Retire(16,ref current);
            Check(current==null,"A failed switch must detach the old model before a reverse seek");
            gate.Retire(17,ref replacement);
            gate.Collect(17);
            Check(old.CanWrite && last.CanWrite,"No immediate recycling of a rendered model");
            gate.Collect(18);
            Check(!old.CanWrite && last.CanWrite,"Recycle only after a complete frame");
            gate.Collect(18,closing:true);
            Check(!last.CanWrite,"Closing drains remaining models");
            // Repeat issue #1 with synchronous cache hits and asynchronous loads.
            foreach(int fps in new[]{30,60,144})
            {
                var ids=new Queue<int>(new[]{47,51,53,55,57,49,61});
                gate=new ModelLoadGate();
                int done=-1,previous=-fps;
                for(int frame=0;frame<fps*3 && (ids.Count>0 || gate.Busy);frame++)
                {
                    if(frame==done)gate.Finish(frame);
                    if(ids.Count==0 || !gate.TryStart(frame,(double)frame/fps,false,Begin))continue;
                    Check(frame-previous>=fps*.1 && !gate.TryStart(frame,(double)frame/fps,false,Begin),
                        "Starts must be serialized even when multiple actors appear in one tick");
                    previous=frame;
                    int id=ids.Dequeue();
                    done=frame+id%4;
                    if(frame==done)gate.Finish(frame);
                }
                Check(ids.Count==0 && !gate.Busy,"All seven models must finish");
            }
            Console.WriteLine("PASS • serialized model loads, seeks, cancelled loads, seven arrivals at 30/60/144 fps");
        }

        static void ActionTrackChecks(string root)
        {
            var lib=new Library(Path.Combine(root,"action-archive"),_=>{});
            var info=new RaidInfo{Version=2,Duration=2,Actors={new Actor(),new Actor()}};
            string dir=lib.Folder(info);
            using(var writer=new TapeWriter(dir))
            {
                for(int tick=0;tick<=60;tick++)
                {
                    var frame=Controls(tick);
                    var m=frame.Poses[0].Motion;
                    m.Commands=true;
                    m.HandsIdle=tick<29 || tick==39;
                    m.Triggers=tick switch {29=>1u,40=>4u,_=>0u};
                    m.Resets=tick==37 ? 1u:0;
                    m.Body.Layers=Array.Empty<LayerSample>();
                    m.Hands.Layers=Array.Empty<LayerSample>();
                    Enqueue(writer,frame);
                }
            }
            Library.Commit(dir,info);
            using(var tape=new TapeReader(dir))
            {
                var history=new System.Collections.Generic.List<MotionSample>();
                void Seek(int tick,float previous=float.NaN)
                {
                    tape.Seek(tick/30f,out var frame,out _,out _);
                    tape.MotionHistory(frame.Poses[0],previous,float.IsNaN(previous),history,hands:true);
                }
                Seek(38);
                tape.Seek(38/30f,out var selected,out _,out _);
                var span=tape.ItemWindow(selected.Poses[0],selected.Time);
                Check(span.start==0 && Math.Abs(span.end-44/30f)<.001f,"Use animation stops at the equipment change");
                tape.Seek(1.7f,out selected,out _,out _);
                span=tape.ItemWindow(selected.Poses[0],selected.Time);
                Check(span.start==1.5f && Math.Abs(span.end-2)<.001f,"Seek into the second item");
                Check(history.Count==11 && history[^1].Motion.HandsIdle && history[^2].Motion.Triggers==1 &&
                    history[^2].Motion.Has(Switch.Sprint) && history[1].Motion.Resets==1,"Action across chunks");
                Seek(41,38/30f);
                Check(history.Count==3 && history[1].Motion.Triggers==4,"Crossed magazine check");
                Seek(41,41/30f);
                Check(history.Count==0,"Paused command");
                Seek(47);
                Check(history.Count==3 && history.All(x=>x.Motion.Triggers==0),"Previous weapon command");
                Seek(42);
                Check(history.Count==4 && history[^1].Motion.HandsIdle,"Backwards into check");
            }
            lib.Delete(info);
            Console.WriteLine("PASS • command track, sprint + reload, magazine check, skipped frames, cuts and weapon change");
        }

        static Frame Controls(int tick,int hz=30)
        {
            var frame=Generate(tick,hz,2);
            foreach(var p in frame.Poses)
            {
                if(!p.Alive)continue;
                var m=p.Motion=new MotionFrame {Bot=p.Actor>0,Imitation=p.Actor>0 && tick%7==0};
                m[Axis.Speed]=.628f;
                m[Axis.Tilt]=-2.25f;
                m[Axis.Direct_X]=-.66f;
                m[Axis.Level]=.65f;
                m.Set(Switch.Sprint,true);
                m.Set(Switch.Inert,true);
                m.Set(Switch.BtrItemUse,true);
                m.Body.Integers[0]=1;
                m.Body.Rate=1.5f;
                m.Body.Integers[1]=-1;
                m.Body.Layers=new[]{new LayerSample(0,2134,tick*.04f,1,123,.19f,.42f),
                    new LayerSample(1,-20,1.2f,.25f),new LayerSample(15,0,0,0)};
                if(!m.Imitation)
                {
                    m.Hands=new AnimatorInput(true){Flags=(1UL<<53)|134,Layers=new[]{new LayerSample(0,-13,.5f,1)}};
                    m.Hands.Integers[0]=27;
                    m.Hands.Values[0]=1.25f;
                    m.Hands.Values[^1]=.5f;
                    m.Hands.Integers[^1]=-22;
                }
                var weapon=Point(p.Position.x,p.Position.y+1.4f,p.Position.z+.24f);
                m.Weapon=new ItemAnchor(weapon,p.Rotation);
                if(p.Actor>0)m.Prop=new ItemAnchor(p.Joints[16],p.Look);
                p.BonePositions=null;
                p.BoneRotations=null;
            }
            return frame;
        }

        static void TapeMotionChecks(string root)
        {
            byte[] Encode(Frame frame)
            {
                using var buf=new MemoryStream();
                using var w=new BinaryWriter(buf);
                Codec.Encode(w,frame);
                return buf.ToArray();
            }
            Frame Decode(byte[] data,bool compact=true,bool dead=false)
            {
                using var r=new BinaryReader(new MemoryStream(data));
                var frame=Codec.Decode(r,dead,compact);
                Check(r.BaseStream.Position==data.Length,"Motion boundary");
                return frame;
            }
            var contact=Controls(4);
            Check(MotionFrame.ContactDegrees(.4206543f,0f) is >29f and <30f &&
                MotionFrame.ContactDegrees(.4206543f,35f)==0 && MotionFrame.ContactDegrees(0,-5f)==0,
                "Factory 16s: level mesh, existing deflection and release");
            var moving=contact.Poses[0];
            var free=Controls(3).Poses[0];
            Check(!moving.Contact(free,.5f,out _,out _),"No pose correction during normal movement");
            moving.Motion.RecordOverlap(true,.375f);
            moving=Decode(Encode(contact)).Poses[0];
            Check(moving.Motion[Axis.WeaponOverlapFloat]==.375f && moving.Motion.Body.Integers[2]==1 &&
                moving.Contact(free,0,out _,out _) && moving.Contact(free,.7f,out _,out _) &&
                free.Contact(moving,.3f,out _,out _),"Wall contact, entry and exit recorded on the original channels");
            Check(!free.Contact(moving,0,out _,out _) && !moving.Contact(free,1,out _,out _),
                "Pause and exact unblocked endpoints must preserve the native hold");
            var anchor=moving.Motion.Weapon;
            moving.Motion.Weapon=null;
            Check(!free.Contact(moving,.5f,out _,out _),"No correction towards a missing contact anchor");
            moving.Motion.Weapon=anchor;
            free.ModelId++;
            Check(moving.Contact(free,.5f,out var left,out var right) && left.Position.x==right.Position.x &&
                !free.Contact(moving,.5f,out _,out _),"No interpolation across equipment changes");
            moving.Motion.Imitation=true;
            Check(!moving.Contact(moving,0,out _,out _),"Ignore stale simulated skeletons");
            moving.Motion.Imitation=false;
            moving.Motion.Weapon=new ItemAnchor(Point(400,0,0),moving.Rotation);
            Check(!moving.Contact(moving,0,out _,out _),"Reject untrusted offsets");
            var badContact=new MotionFrame();
            badContact.RecordOverlap(false,float.NaN);
            Check(badContact[Axis.WeaponOverlapFloat]==0 && badContact.Body.Integers[2]==0,"Invalid overlap strength");

            var use=Generate(78,30,2);
            var kitCenter=Pose.HoldItem(Point(-.04f,.09f,.02f),Point(.48f,1.20f,.19f),Point(.48f,1.32f,-.16f));
            Check(kitCenter.y is >1.25f and <1.27f,"Factory 76s: Salewa follows both palms");
            Check(Pose.HoldItem(Point(.56f,1.30f,0),Point(.49f,1.29f,.10f),Point(.49f,1.22f,-.13f)).x<.55f,
                "Factory 90s: blister stays within reach");
            var hand=use.Poses[0];
            var raid=new RaidInfo();
            foreach(string kit in new[]{"item_meds_afak","item_food_oatmeal","item_drink_purewater"})
            {
                raid.HandProps[hand.ModelId]=$"assets/content/weapons/usable_items/{kit}/{kit}_container.bundle";
                hand.BonePositions[70]=hand.Joints[9];
                hand.HandsBusy=false; // Early full-pose archives never set this bit for consumables.
                var saved=Decode(Encode(use)).Poses[0];
                Check(raid.UseItemPose(saved) && saved.Anchor(FilmRig.Prop,out _),"Restore both hands with "+kit);
                Position(hand.BonePositions[12],saved.BonePositions[12]);
                Position(hand.BonePositions[23],saved.BonePositions[23]);
                Check(raid.ItemEnd(hand,saved)==saved,"Interpolate prop and hands together");
                saved.Imitation=true;
                Check(raid.ItemEnd(hand,saved)==hand,"Stop both the prop and hands before an imitated pose");
                Check(!raid.UseItemPose(saved),"Ignore a culled rig");
                saved.Imitation=false;
                var previousProp=saved.BonePositions[70];
                saved.BonePositions[70]=saved.Position;
                Check(raid.ItemEnd(hand,saved)==hand,"Hold hands if the next prop anchor is missing");
                saved.BonePositions[70]=previousProp;
                saved.BonePositions[12]=saved.Position;
                Check(raid.ItemEnd(hand,saved)==hand,"Do not move a prop away from a missing hand");
                Check(!raid.UseItemPose(saved),"Missing palm falls back to native animation");
            }
            raid.HandProps[hand.ModelId]="assets/content/weapons/f1/weapon_grenade_f1_container.bundle";
            Check(!raid.UseItemPose(hand),"Leave the grenade controller in charge");
            raid.HandProps.Clear();
            hand.HandsBusy=true;
            Check(!raid.UseItemPose(hand),"Reload is not a consumable");
            Console.WriteLine("PASS • wall contact, pauses, model changes, stale bones, meds, food and drink");

            var legacy=Generate(15,30,2);
            var original=Encode(legacy);
            Same(legacy,Decode(original,false));
            Same(legacy,Decode(original));
            var sample=Controls(15);
            var commands=Controls(15);
            var action=commands.Poses[0].Motion;
            action.Commands=true;
            action.Triggers=1u<<21;
            Check(Decode(Encode(commands)).Poses[0].Motion.Triggers==action.Triggers,"High command bit");
            action.Resets=action.Triggers;
            Invalid(()=>Encode(commands),"Contradictory trigger");
            action.Resets=0;
            action.Triggers=1u<<AnimatorNames.HandTriggers.Length;
            Invalid(()=>Encode(commands),"Unknown trigger");
            var compact=Encode(sample);
            Check(compact.Length<original.Length/2,"Compact format kept the whole skeleton");
            var decoded=Decode(compact);
            var p=decoded.Poses[0];
            Check(p.Motion!=null && p.BonePositions.Length==0 && p.BoneRotations.Length==0 &&
                p.Stance is >.649f and <.651f && p.Sprint && !p.Prone && p.Motion.Has(Switch.BtrItemUse),"Body channels");
            Check(p.Motion.Body.Rate==1.5f && p.Motion.Hands?.Flags==((1UL<<53)|134) && p.Motion.Hands.Integers[0]==27 && p.Motion.Hands.Values[0]==1.25f &&
                p.Motion.Hands.Values[^1]==.5f && p.Motion.Hands.Integers[^1]==-22 &&
                p.Motion.Body.Integers[1]==-1 && p.Motion.Body.Layers[0].Next==123 &&
                Math.Abs(p.Motion.Body.Layers[0].Mix-.42f)<.002f && p.Motion.Body.Layers[1].State==-20 &&
                Math.Abs(p.Motion[Axis.Speed]-.628f)<.0005f && p.Motion[Axis.Tilt]==-2.25f,"Item, layers, signed inputs");
            Position(sample.Poses[0].Joints[17],p.Joints[17]);
            Check(p.Anchor(FilmRig.Mesh,out var item) && !p.Anchor(FilmRig.Prop,out _) &&
                decoded.Poses[1].Anchor(FilmRig.Prop,out _) && !p.Anchor(10,out _),"Rigid anchors");
            Position(sample.Poses[0].Motion.Weapon.Value.Position,item.Position);
            Check(FilmRig.Resolve(FilmMount.Weapon,p,p,.5f,FilmRig.Calibrate(p,p,0),out _,out var q) &&
                Math.Abs(q.Length()-1)<.00001f,"FilmMaker mount using compact pose");
            Check(Decode(compact,true,true).Poses.Count==0 && Decode(Encode(Controls(89)),true,true).Poses.Count==1,
                "Fast death scan with mixed poses");
            Invalid(()=>Decode(compact,false),"Old reader accepted new tag");
            for(int i=0;i<compact.Length;i++)Invalid(()=>Decode(compact[..i]),"Truncated control block "+i);
            void Damage(int offset,params byte[] bytes)
            {
                var bad=(byte[])compact.Clone();
                bytes.CopyTo(bad,offset);
                Invalid(()=>Decode(bad),"Invalid control bytes at "+offset);
            }
            Damage(8,0);
            Damage(50,0,0);
            Damage(50,255,255);
            Damage(52,255);
            Damage(82,255); // first actor has a single anchor
            Damage(83,0,0); // invalid animator speed
            Damage(85,0,124); // nonfinite Half
            Damage(50,(byte)(compact[50]-1),compact[51]);
            var invalid=Controls(1);
            invalid.Poses[0].Motion.Body.Layers=new[]{new LayerSample(0,1,1,1),new LayerSample(0,1,2,1)};
            Invalid(()=>Encode(invalid),"Duplicate layers");
            invalid.Poses[0].Motion.Body.Layers=Array.Empty<LayerSample>();
            invalid.Poses[0].Motion[Axis.Speed]=float.NaN;
            Invalid(()=>Encode(invalid),"Nonfinite input");

            var lib=new Library(Path.Combine(root,"control-archive"),_=>{});
            var info=new RaidInfo{Version=2,Duration=4,Map="factory4_day",MapKey="factory4_day",Actors={
                new Actor{Rig=CharacterRig.Player},new Actor{Rig=CharacterRig.Bot}}};
            string dir=lib.Folder(info);
            using(var writer=new TapeWriter(dir))
                for(int tick=0;tick<=120;tick++)Enqueue(writer,Controls(tick));
            Library.Commit(dir,info);
            Check(lib.All().Single().Actors[1].Rig==CharacterRig.Bot,"Saved rig identity");
            var deaths=TapeReader.ReadDeaths(dir,CancellationToken.None);
            Check(deaths.Bodies.Count==1 && deaths.Bodies[1].Start==83/30f,"Compact death index");
            using(var reader=new TapeReader(dir))
            {
                foreach(float t in new[]{.1f,1,2.95f,1.2f,3.8f,4f,0,.998f})
                {
                    reader.Seek(t,out var one,out var two,out float blend);
                    Check(one.Time<=t && two.Time>=t && blend is >=0 and <=1 &&
                        Math.Abs(one.Poses[0].Motion.Body.Layers[0].Phase-one.Time*1.2f)<.0001f,"Compact seek "+t);
                    if(one.Time>=2.75f)Check(one.Poses[1].Motion==null && one.Poses[1].BonePositions.Length>=29,
                        "Ragdoll removed");
                }
            }
            lib.Delete(info);
            Console.WriteLine($"PASS • RRP1/RRP2 roundtrip, mixed bodies, damage checks, raw fixture {original.Length} -> {compact.Length} bytes");
        }
    }
}
