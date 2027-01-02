using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    // Use the installed container's own EFT controller on a visual-only rig.
    // No inventory components or animation event receivers enter the replay.
    internal sealed class ItemAnimation : IDisposable
    {
        readonly GameObject root;
        readonly Animator animator;
        Transform origin,left,right;
        readonly Dictionary<IntPtr,Transform> nodes=new();
        readonly List<(int state,float length)> stages=new();
        readonly bool third,variant;
        readonly Quaternion basis;
        readonly Vector3 pivot;
        internal bool Visible;
        int lastModel=-1;
        internal string Key;
        internal void Hide()
        {
            if(root && root.activeSelf)root.SetActive(false);
        }

        internal ItemAnimation(WorldGraphics world,Transform source,RuntimeAnimatorController asset)
        {
            root=world.Child(source.name);
            root.SetActive(false);
            try
            {
                Copy(source,root.transform);
                foreach(var renderer in source.GetComponentsInChildren<Renderer>(true))
                    CopyRenderer(renderer);
                nodes.Clear();
                if(!origin || !left || !right)throw new InvalidOperationException("Нет костей предмета "+source.name);
                basis=Quaternion.Inverse(origin.rotation);
                pivot=origin.position-root.transform.position;
                animator=root.AddComponent<Animator>();
                try { animator.fireEvents=false; }
                catch(Exception e){Plugin.Log.LogWarning("События Animator предмета EFT",e);}
                animator.applyRootMotion=false;
                animator.runtimeAnimatorController=asset;
                animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                root.SetActive(true);
                animator.speed=0;
                animator.Update(0);
                foreach(var parameter in animator.parameters)
                {
                    if(parameter.name=="ThirdPerson" && parameter.type==AnimatorControllerParameterType.Float)third=true;
                    if(parameter.name=="AnimationVariant" && parameter.type==AnimatorControllerParameterType.Int)variant=true;
                }
                if(third)animator.SetFloat("ThirdPerson",1f);
                AddStage("OUT TO USE","OUT_TO_USE","OUT TO USE S","START","DRAW");
                AddStage("USE","USE 0","USE S","USE MIDDLE","USE TOP","USE BOTTOM","USE FIRST","IDLE");
                AddStage("USE TO OUT","USE_TO_OUT","END","USE TO OUT S","USE TO OUT FULL","USE TO OUT MIDDLE","HIDE");
                Plugin.Log.Note($"EFT item | {asset.name} stages={stages.Count} third={third}");
            }
            catch {Dispose();throw;}
        }

        readonly Transform[] fingers=new Transform[30];
        void Copy(Transform source,Transform target)
        {
            nodes[source.Pointer]=target;
            string name=source.name;
            if(name=="Weapon_root")origin=target;
            if(name=="Base HumanLPalm")left=target;
            if(name=="Base HumanRPalm")right=target;
            if(name.Length==18 && name.StartsWith("Base Human",StringComparison.Ordinal) &&
                name.Substring(11,5)=="Digit" && name[16] is >= '1' and <= '5' && name[17] is >= '1' and <= '3')
                fingers[(name[10]=='L' ? 0 : 15)+(name[16]-'1')*3+name[17]-'1']=target;
            for(int i=0;i<source.childCount;i++)
            {
                var child=source.GetChild(i);
                var go=new GameObject(child.name){layer=root.layer};
                go.SetActive(child.gameObject.activeSelf);
                var bone=go.transform;
                bone.SetParent(target,false);
                bone.localPosition=child.localPosition;
                bone.localRotation=child.localRotation;
                bone.localScale=child.localScale;
                Copy(child,bone);
            }
        }

        void CopyRenderer(Renderer source)
        {
            if(!source || !source.enabled || source.name.Contains("Human",StringComparison.OrdinalIgnoreCase) ||
                source.name.Contains("MuzzleJet",StringComparison.OrdinalIgnoreCase))return;
            var target=nodes[source.transform.Pointer].gameObject;
            Renderer result;
            if(source.TryCast<SkinnedMeshRenderer>() is { } skin && skin.sharedMesh)
            {
                var links=skin.bones;
                for(int i=0;i<links.Length;i++)
                {
                    if(!links[i] || !nodes.TryGetValue(links[i].Pointer,out var bone))return;
                    links[i]=bone;
                }
                var copy=target.AddComponent<SkinnedMeshRenderer>();
                copy.sharedMesh=skin.sharedMesh;
                copy.bones=links;
                if(skin.rootBone && nodes.TryGetValue(skin.rootBone.Pointer,out var anchor))copy.rootBone=anchor;
                copy.updateWhenOffscreen=true;
                result=copy;
            }
            else if(source.TryCast<MeshRenderer>() is { } && source.GetComponent<MeshFilter>() is { } filter && filter.sharedMesh)
            {
                target.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                result=target.AddComponent<MeshRenderer>();
            }
            else return;
            result.sharedMaterials=source.sharedMaterials;
        }

        void AddStage(params string[] names)
        {
            foreach(var name in names)
            {
                int hash=Animator.StringToHash("Hands."+name);
                if(!animator.HasState(0,hash))continue;
                animator.Play(hash,0,0);
                animator.Update(0);
                float duration=animator.GetCurrentAnimatorStateInfo(0).length;
                if(duration is >.001f and <120f){stages.Add((hash,duration));return;}
            }
        }

        internal bool Show(Preview preview,Pose a,Pose b,float t,float time,List<UseSample> samples,
            (float start,float end) window)
        {
            if(!a.Anchor(Rig.Weapon,out var start))return false;
            if(!b.Anchor(Rig.Weapon,out var end))end=start;
            int state=0;
            float phase=0;
            if(samples is {Count:>0})
            {
                int lo=0,hi=samples.Count;
                while(lo+1<hi)
                {
                    int mid=(lo+hi)/2;
                    if(samples[mid].Time<=time)lo=mid;
                    else hi=mid;
                }
                var sample=samples[lo];
                if(sample!=null && float.IsFinite(sample.Phase) && animator.HasState(0,sample.State))
                {
                    state=sample.State;
                    phase=sample.Phase;
                    if(variant)animator.SetInteger("AnimationVariant",sample.Variant);
                    if(hi<samples.Count && samples[hi] is { } next && next.State==state && next.Time>sample.Time)
                        phase=Mathf.Lerp(phase,next.Phase,(time-sample.Time)/(next.Time-sample.Time));
                }
            }
            bool recorded=state!=0;
            if(state==0)
            {
                if(stages.Count==0)return false;
                float length=0;
                foreach(var stage in stages)length+=stage.length;
                float elapsed=Mathf.InverseLerp(window.start,window.end,time)*length;
                foreach(var stage in stages)
                {
                    state=stage.state;
                    phase=Mathf.Clamp01(elapsed/stage.length);
                    if(elapsed<=stage.length)break;
                    elapsed-=stage.length;
                }
            }
            if(!root.activeSelf)root.SetActive(true);
            if(!root.activeInHierarchy)return false;
            var rotation=Quaternion.Slerp(start.Rotation,end.Rotation,t)*basis;
            root.transform.SetPositionAndRotation(Vector3.Lerp(start.Position,end.Position,t)-rotation*pivot,rotation);
            if(!float.IsFinite(phase))return false;
            animator.Play(state,0,phase);
            animator.Update(0);
            if(animator.GetCurrentAnimatorStateInfo(0).fullPathHash==0)return false;
            preview.ItemPalms(left,right,fingers);
            if(lastModel!=a.ModelId)
            {
                lastModel=a.ModelId;
                Plugin.Log.Note($"EFT item playback | model={a.ModelId} item={Key} recorded={recorded} state={state} time={time:F3}");
            }
            Visible=true;
            return true;
        }

        public void Dispose()
        {
            if(root){root.SetActive(false);Object.Destroy(root);}
        }
    }
}
