using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    // Sample EFT on a detached hierarchy. Sampling a fire clip directly on
    // the player would overwrite the arms, locomotion and reload layers.
    internal sealed class BoltPlayback : IDisposable
    {
        readonly GameObject sample;
        readonly AnimationClip fire,cycle;
        readonly List<(Transform live,Transform source)> parts=new();
        readonly List<(Vector3 position,Quaternion rotation)> saved=new();

        internal BoltPlayback(Transform model,RuntimeAnimatorController asset)
        {
            foreach(var clip in asset.animationClips)
            {
                if(!clip || clip.length<=0)continue;
                string name=clip.name.ToLowerInvariant();
                if(name.Contains("dry") || name.Contains("misfire") || name.Contains("mis_fire") ||
                    name.Contains("jam") || name.Contains("firemode"))continue;
                if(name.EndsWith("_fire",StringComparison.Ordinal) || name=="fire")fire=clip;
                else if((name.Contains("_fire_chambering") || name.Contains("_fire_reload") ||
                    name.Contains("_fire_rechamber")) && (!cycle || name.EndsWith("_0",StringComparison.Ordinal)))cycle=clip;
                else if(!fire && (name.EndsWith("_fire_0",StringComparison.Ordinal) ||
                    name.EndsWith("_fire_1",StringComparison.Ordinal) || name.EndsWith("_fire_sa",StringComparison.Ordinal) ||
                    name.EndsWith("_shot",StringComparison.Ordinal)))fire=clip;
            }
            if(!fire && !cycle)return;
            sample=new GameObject("Replay • EFT fire");
            sample.hideFlags=HideFlags.HideAndDontSave;
            try
            {
                foreach(var bone in model.GetComponentsInChildren<Transform>(true))
                {
                    if(!bone || bone==model)continue;
                    string name=bone.name.ToLowerInvariant();
                    if(!MovingPart(name))continue;
                    parts.Add((bone,Mirror(bone,model)));
                }
                sample.AddComponent<Animator>().applyRootMotion=false;
            }
            catch {Dispose();throw;}
        }

        static bool MovingPart(string name)
        {
            if(name is "mod_reciever" or "mod_receiver" or "shellport" or "patron_in_weapon")return true;
            if(!name.StartsWith("weapon_",StringComparison.Ordinal) || name.Contains("marker"))return false;
            return name.Contains("bolt") || name.Contains("slide") || name.Contains("spring") ||
                name.Contains("hammer") || name.Contains("extractor") || name.Contains("pump") ||
                name.Contains("carrier") || name.Contains("charging_handle") || name.Contains("barrel") ||
                name.Contains("cylinder") || name.Contains("piston") || name.Contains("shutter");
        }

        Transform Mirror(Transform source,Transform model)
        {
            if(source==model)return sample.transform;
            var parent=Mirror(source.parent,model);
            var child=parent.Find(source.name);
            if(child)return child;
            child=new GameObject(source.name).transform;
            child.SetParent(parent,false);
            child.localPosition=source.localPosition;
            child.localRotation=source.localRotation;
            child.localScale=source.localScale;
            return child;
        }

        internal void Restore()
        {
            for(int i=0;i<saved.Count;i++)
            {
                var part=parts[i].live;
                if(!part)continue;
                part.localPosition=saved[i].position;
                part.localRotation=saved[i].rotation;
            }
            saved.Clear();
        }

        internal void Apply(float age,int rpm=0,float interval=0)
        {
            Restore();
            if(!sample || age<0)return;
            var clip=fire;
            if(fire && !cycle)
            {
                float duration=BoltClock.FireDuration(rpm,interval,fire.length);
                if(age>=duration)return;
                age=age/duration*fire.length;
            }
            if(cycle && (!fire || age>=fire.length))
            {
                if(fire)age-=fire.length;
                clip=cycle;
            }
            if(!clip || age>=clip.length)return;
            clip.SampleAnimation(sample,age);
            foreach(var pair in parts)
            {
                if(!pair.live){saved.Add(default);continue;}
                saved.Add((pair.live.localPosition,pair.live.localRotation));
                pair.live.localPosition=pair.source.localPosition;
                pair.live.localRotation=pair.source.localRotation;
            }
        }
        public void Dispose()
        {
            Restore();
            if(sample)Object.Destroy(sample);
        }
    }
}
