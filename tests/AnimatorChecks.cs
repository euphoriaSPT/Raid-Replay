using System;
using System.Linq;
using UnityEngine;
using K=UnityEngine.AnimatorControllerParameterType;

namespace RaidReplay
{
    internal static class AnimatorChecks
    {
        static int Hash(string s)=>Animator.StringToHash(s);
        static void Require(bool expected,string message)
        {
            if(!expected)throw new Exception(message);
        }
        static RuntimeAnimatorController Layout(string name,string[] layers,params (string name,K type)[] fields)=>
            new(){name=name,layers=layers,fields=fields.Select(f=>new Parameter(Hash(f.name),f.type)).ToArray(),
                states={42,43,44,Hash("Base Layer.StateMachine_Move.MOVE")}};

        static void CheckWallContact()
        {
            var root=new Transform{localPosition=new Vector3{x=9},localRotation=new Quaternion{w=1}};
            var mesh=new Transform{localPosition=new Vector3{x=10},localRotation=new Quaternion{w=1}};
            var goal=new Vector3{x=2,y=3,z=7};
            var rotation=new Quaternion{z=.70710678f,w=.70710678f};
            var contact=new WeaponContact();
            for(int i=0;i<30;i++)
            {
                contact.Apply(root,mesh,goal,rotation);
                var grip=root.position+root.rotation*new Vector3{x=.75f};
                Require(System.Numerics.Vector3.Distance(root.position,new System.Numerics.Vector3(2,2,7))<.0001f &&
                    System.Numerics.Vector3.Distance(grip,new System.Numerics.Vector3(2,2.75f,7))<.0001f,
                    "Weapon offset must rotate the whole assembly about its mesh before IK");
                contact.Restore();
                Require(root.position.x==9 && root.position.y==0 && root.position.z==0 && root.rotation.w==1,
                    "Contact leaked after releasing a wall or repeating a paused frame");
            }
            Console.WriteLine("PASS • weapon contact, rigid grip and restoration over 30 paused frames");
        }

        static void Main()
        {
            CheckWallContact();
            var body=Layout("PlayerAnimController",new[]{"Base Layer","Additive_FP_Offsets","Weapon","Other"},
                ("Level",K.Float),("Speed",K.Float),("Direct_X",K.Float),("Tilt",K.Float),("Aim_angle",K.Float),
                ("WeaponTypeFloat",K.Float),("WeaponType",K.Int),("ThirdPersonFloat",K.Float),("ThirdPerson",K.Bool),
                ("Sprint",K.Bool),("Direct_Y",K.Float),("LeftStance",K.Bool),("Debug",K.Float),("DoClimb",K.Trigger));
            var item=Layout("item",new[]{"Hands","Catch","Hammer","Selector"},
                ("AmmoInMag",K.Float),("Malfunction",K.Int),("Fire",K.Bool),("Sprint",K.Bool),("Reload",K.Trigger),("CheckAmmo",K.Trigger),
                ("Grip",K.Bool),("GripWeight",K.Float),("RollToZeroCamora",K.Bool),("ThirdPerson",K.Float),("Patrol",K.Bool));
            var menu=Layout("menu",new[]{"invalid"});
            var source=new Animator{runtimeAnimatorController=body,enabled=true,speed=1.25f};
            source.current[0]=new State(42,.1f);
            source.future[0]=new State(43,.2f);
            source.current[2]=new State(44,.5f);
            source.weights[1]=1;
            source.weights[2]=.75f;
            source.mix=.4f;
            source.SetFloat(Hash("Speed"),.3f);
            source.SetFloat(Hash("Tilt"),-3);
            source.SetFloat(Hash("Level"),.4f);
            source.SetFloat(Hash("Direct_X"),.8f);
            source.SetBool(Hash("Sprint"),true);
            source.SetBool(Hash("LeftStance"),true);
            source.SetInteger(Hash("WeaponType"),1);
            var reader=new AnimatorReader(false);
            var a=new MotionFrame();
            Require(reader.Read(source,a.Body),"Reader rejected supported rig");
            Require(a.Body.Layers.Select(x=>x.Id).SequenceEqual(new byte[]{0,1,11}),"Layer order");
            Require(a.Body.Layers[0]==new LayerSample(0,42,.1f,1,43,.2f,.4f) &&
                a.Body.Layers[1]==new LayerSample(1,44,.5f,.75f),"Body and action state clocks");
            Require(a[Axis.Speed]==.3f && a[Axis.Tilt]==-3 && a.Has(Switch.Sprint) &&
                a.Has(Switch.LeftStance) && a.Body.Integers[0]==1 && a.Body.Rate==1.25f,"Typed channels");
            var b=new MotionFrame();
            source.SetFloat(Hash("Speed"),.9f);
            source.SetBool(Hash("Sprint"),false);
            source.weights[2]=.25f;
            Require(reader.Read(source,b.Body),"Second sample");
            var target=new Animator{runtimeAnimatorController=menu};
            using(var player=new ReplayAnimator(target,body,false))
            {
                player.Evaluate(a.Body,b.Body,.5f,false,-1,new(true,0,0),a,0);
                Require(Math.Abs(target.GetFloat(Hash("Speed"))-.6f)<.00001f && target.GetBool(Hash("Sprint")) &&
                    target.GetBool(Hash("ThirdPerson")) && target.GetFloat(Hash("ThirdPersonFloat"))==1 &&
                    target.GetInteger(Hash("WeaponType"))==1 && target.weights[1]==1 && target.weights[2]==1,
                    "Interpolation, discrete actions or viewpoint");
                Require(target.current[0].fullPathHash==42 && target.future[0].fullPathHash==43 && target.mix==.4f &&
                    target.blends==1 && target.current[2].fullPathHash==44 && target.plays==2,"Recreate interrupted transition");
                Require(!target.bools.ContainsKey(Hash("DoClimb")) && !target.floats.ContainsKey(Hash("Debug")),
                    "Unexpected trigger or parameter");
                for(int i=0;i<60;i++)player.Evaluate(a.Body,b.Body,.5f,false,-1,default,a,0);
                Require(target.updates==0 && target.plays==2 && target.blends==1 && target.speed==0,"Paused replay advanced");
                player.Evaluate(a.Body,b.Body,1,false,-1,new(false,3,.01f),a,.03f);
                Require(Math.Abs(target.elapsed-.0375f)<.00001f && !target.GetBool(Hash("Sprint")) && target.updates==3 &&
                    target.blends==1 && target.plays==2 && target.rebinds==0,"Native transition was restarted");
                player.Evaluate(a.Body,null,0,true,4,new(true,0,0),a,.01f);
                Require(!target.GetBool(Hash("ThirdPerson")) && target.weights[1]==1 && target.weights[2]==0 && target.rebinds==1 &&
                    target.GetInteger(Hash("WeaponType"))==4 && target.GetFloat(Hash("WeaponTypeFloat"))==4,"Seek and POV");
                var untrusted=new MotionFrame();
                untrusted.Body.Layers=new[]{new LayerSample(0,int.MaxValue,.1f,1)};
                player.Evaluate(untrusted.Body,null,0,false,-1,new(true,0,0),untrusted,25);
                Require(!target.InvalidState,"Played a foreign state hash");
                var old=new MotionFrame();
                old.Set(Switch.Inert,true);
                player.Evaluate(old.Body,null,0,false,-1,new(true,0,0),old,4.65f);
                Require(target.current[0].fullPathHash==Hash("Base Layer.StateMachine_Move.MOVE") &&
                    Math.Abs(target.current[0].normalizedTime-.65f)<.00001f,"Legacy native entry");
            }
            Require(target.runtimeAnimatorController==menu && target.speed==1.5f && !target.enabled &&
                target.applyRootMotion && target.fireEvents && target.cullingMode==AnimatorCullingMode.CullCompletely &&
                GameLocomotion.owned.Count==0 && source.runtimeAnimatorController==body && source.enabled && source.fireEvents &&
                source.updates==0 && source.plays==0,"Leaked controller state or changed live actor");
            Require(Plugin.Log.warnings.Count==0,"Unexpected warning on normal playback");
            var gun=new Animator{runtimeAnimatorController=item};
            gun.current[0]=new State(0,.35f,42);
            gun.SetFloat(Hash("AmmoInMag"),9);
            gun.SetInteger(Hash("Malfunction"),2);
            gun.SetBool(Hash("RollToZeroCamora"),true);
            var hands=new AnimatorReader(true);
            var handInput=new AnimatorInput(true);
            Require(hands.Read(gun,handInput) && handInput.Layers[0].State==42,"Fallback to short name");
            target.noParameters=true;
            using(var playback=new ReplayAnimator(target,item,true))
            {
                playback.Evaluate(handInput,null,0,false,-1,new(true,0,0),null,.5f);
                Require(target.GetFloat(Hash("AmmoInMag"))==9 && target.GetInteger(Hash("Malfunction"))==2 &&
                    target.GetBool(Hash("RollToZeroCamora")) && target.GetFloat(Hash("ThirdPerson"))==1 &&
                    !target.bools.ContainsKey(Hash("Reload")),"Wrong hand bindings");
            }
            var capture=new ItemCommands();
            Require(capture.Bind(gun) && capture.Bind(gun),"Trigger listener");
            gun.current[0]=new State(Hash("Hands.IDLE"),0);
            MotionFrame Capture()
            {
                var m=new MotionFrame{Commands=true,Hands=new(true)};
                Require(hands.Read(gun,m.Hands,weightsOnly:true) && m.Hands.Layers.All(s=>s.State==0),
                    "Recorded state clocks on the command track");
                capture.Sample(m);
                return m;
            }
            Require(Capture().HandsIdle,"Expected natural idle");
            gun.wrapper.OnTriggerChanged(Hash("Reload"),true);
            var first=Capture();
            Require(first.Triggers==1 && !first.HandsIdle,"Reload tag");
            gun.future[0]=new State(Hash("Hands.RELOAD START"),0);
            Require(Capture().Triggers==0,"Duplicate accepted trigger");
            gun.future[0]=default;
            Require(Capture().HandsIdle,"Missing idle after reload");
            gun.wrapper.OnTriggerChanged(Hash("CheckAmmo"),true);
            gun.wrapper.OnTriggerChanged(Hash("CheckAmmo"),false);
            gun.future[0]=new State(Hash("Hands.CHECK"),0);
            var accepted=Capture();
            Require(accepted.Triggers==4 && accepted.Resets==0,"Lost short check");
            capture.Retry(accepted);
            Require(Capture().Triggers==4 && Capture().Triggers==0,"Dropped sample retry");
            capture.Clear();
            Require(gun.wrapper.OnTriggerChanged==null,"Leaked listener");
            var moving=new Animator{runtimeAnimatorController=menu};
            using(var playback=new ReplayAnimator(moving,body,false))
            {
                a.Commands=true;
                a.Triggers=1;
                playback.PlayCommands(new(){new(.2f,a)},true,float.NaN,.3f,a.Body,null,0,false);
                Require(moving.GetBool(Hash("Sprint")) && moving.plays==0 && moving.blends==0 &&
                    moving.events.Count==0 && moving.elapsed>.12f,"Body must use native transitions");
                Require(moving.weights[2]==1 && moving.weights[1]==1,"Third person weapon and additive layers");
                playback.PlayCommands(new(),false,.3f,.3f,a.Body,null,0,true);
                Require(moving.weights[2]==0 && moving.weights[1]==1,"First person while paused");
                playback.PlayCommands(new(),false,.3f,.3f,a.Body,null,0,false);
                Require(moving.weights[2]==1 && moving.weights[1]==1,"Return to third person while paused");
            }
            var commandTarget=new Animator{runtimeAnimatorController=menu};
            var poser=new MenuPlayerPoser();
            using(var playback=new ReplayAnimator(commandTarget,item,true,poser))
            {
                var idle=new MotionFrame{Commands=true,Hands=new(true),HandsIdle=true};
                idle.Hands.Flags=1UL<<Array.IndexOf(AnimatorNames.HandBools,"Patrol");
                var reload=new MotionFrame{Commands=true,Hands=new(true),Triggers=1};
                var check=new MotionFrame{Commands=true,Hands=new(true),Triggers=4|8,Resets=1};
                reload.Set(Switch.Sprint,true);
                reload.Hands.Flags=1UL<<Array.IndexOf(AnimatorNames.HandBools,"Sprint");
                var samples=new System.Collections.Generic.List<MotionSample>{new(1.05f,reload),new(1,idle)};
                playback.PlayCommands(samples,true,float.NaN,1.1f,reload.Hands,null,0,false);
                Require(!poser.patrol,"Menu patrol grip survived the switch to raid reload");
                int changes=poser.patrolChanges;
                Require(commandTarget.events.Count==1 && commandTarget.events[0].hash==Hash("Reload") &&
                    Math.Abs(commandTarget.events[0].time-.05f)<.00001f && commandTarget.GetBool(Hash("Sprint")) &&
                    !commandTarget.bools.ContainsKey(Hash("Grip")) && !commandTarget.floats.ContainsKey(Hash("GripWeight")) &&
                    commandTarget.plays==0 && poser.idle==1,"Reload while sprinting or grip override");
                samples.Clear();
                playback.PlayCommands(samples,false,1.1f,1.1f,reload.Hands,null,0,true);
                Require(!poser.patrol && poser.patrolChanges==changes,"Paused frame restarted grip transition");
                Require(commandTarget.events.Count==1 && commandTarget.GetFloat(Hash("ThirdPerson"))==0 &&
                    commandTarget.rebinds==0,"Paused POV repeated action");
                samples.Add(new(1.2f,check));
                playback.PlayCommands(samples,false,1.1f,1.24f,check.Hands,null,0,true);
                Require(commandTarget.events.Count==3 && !commandTarget.events[1].active &&
                    commandTarget.events[2].hash==Hash("CheckAmmo") &&
                    Math.Abs(commandTarget.events[2].time-.2f)<.00001f &&
                    Math.Abs(commandTarget.elapsed-.24f)<.00001f,"Skipped frame, cancel or unsupported trigger");
                samples.Clear();
                samples.Add(new(1,idle));
                playback.PlayCommands(samples,true,1.24f,1,idle.Hands,null,0,false);
                Require(poser.patrol,"Seek did not restore recorded patrol state");
                Require(commandTarget.rebinds==1 && commandTarget.events.Count==3,"Seek into idle");
                poser.unavailable=true;
                playback.PlayCommands(new(){new(1.05f,reload)},false,1,1.1f,reload.Hands,null,0,false);
                Require(commandTarget.events.Count==4 && !commandTarget.GetBool(Hash("Patrol")),
                    "Missing menu grip stopped item commands");
                poser.unavailable=false;
            }
            var grenade=Layout("RGD5",new[]{"Hands"},("Active",K.Bool),("GrenadeFire",K.Int),("GrenadeAltFire",K.Int));
            var held=new Animator{runtimeAnimatorController=menu};
            using(var playback=new ReplayAnimator(held,grenade,true,poser))
            {
                foreach(string action in new[]{"GrenadeFire","GrenadeAltFire"})
                {
                    float clock=0;
                    foreach(int value in new[]{0,1,2,0})
                    {
                        var f=new MotionFrame{Commands=true,Hands=new(true){Flags=1}};
                        f.Hands.Integers[Array.IndexOf(AnimatorNames.HandIntegers,action)]=value;
                        playback.PlayCommands(new(){new(clock,f)},clock==0,clock-.1f,clock,f.Hands,null,0,false);
                        Require(held.GetInteger(Hash(action))==value && held.GetBool(Hash("Active")) &&
                            held.plays==0 && held.blends==0,"Grenade state "+action+" "+value);
                        clock+=.1f;
                    }
                }
            }
            Console.WriteLine("PASS • EFT movement and grenade commands, normal and alternate throw, no forced clips");
            Require(!reader.Read(null,new AnimatorInput(false)) && !reader.Read(gun,new AnimatorInput(false)) &&
                reader.Read(source,new AnimatorInput(false)),"Reader did not recover on change");
            source.noRate=source.noTransitions=true;
            var degraded=new AnimatorInput(false);
            Require(reader.Read(source,degraded) && degraded.Rate==1 && degraded.Layers[0].State==42 &&
                degraded.Layers[0].Next==0,"Partial controller interface");
            target.noRebind=target.noStates=true;
            using(var playback=new ReplayAnimator(target,body,false))
            {
                playback.Evaluate(a.Body,b.Body,.5f,false,-1,new(true,0,0),a,.5f);
                playback.Evaluate(a.Body,b.Body,0,false,-1,new(true,0,0),a,.2f);
                Require(target.GetFloat(Hash("Speed"))==.3f && target.speed==0,"Unavailable seek prevented playback");
            }
            target.throwOnUpdate=true;
            try { using var failing=new ReplayAnimator(target,body,false); throw new Exception("Expected setup failure"); }
            catch(InvalidOperationException e) when(e.Message=="test"){}
            Require(target.runtimeAnimatorController==menu && target.fireEvents && !target.enabled &&
                GameLocomotion.owned.Count==0,"Failed setup leaked animation state");
            Console.WriteLine("PASS • animator adapter with test doubles, parameters, layer remapping, pause, transitions, seek, POV, restoration and missing calls");
        }
    }
}
