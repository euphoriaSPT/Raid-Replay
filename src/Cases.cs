using System;
using System.Collections.Generic;
using EFT;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    public sealed partial class Plugin
    {
        readonly List<CaseTrack> caseTracks=new();
        readonly Dictionary<IntPtr,(Shell shell,CaseTrack track)> flyingCases=new();
        readonly List<IntPtr> retiredCases=new();
        bool recordingCases;

        static void InstallCases(Harmony hooks)
        {
            hooks.Patch(AccessTools.Method(typeof(Shell),nameof(Shell.ActivatePhysics)),
                postfix:new HarmonyMethod(typeof(Plugin),nameof(CaseStarted)));
        }

        static void CaseStarted(Shell __instance,Vector3 __0)
        {
            var owner=ReplayLoop.Owner;
            if(owner==null || !owner.recordingCases || !__instance)return;
            try
            {
                var id=__instance.Pointer;
                owner.flyingCases.Remove(id);
                if(owner.caseTracks.Count>=Codec.CaseLimit || owner.flyingCases.Count>=128)return;
                byte kind=__instance._caliber switch
                {
                    ECaliber.Shell9Mm=>1,ECaliber.Shell12Cal=>2,ECaliber.ShellHeavy=>3,_=>0
                };
                var track=new CaseTrack{Kind=kind};
                track.Frames.Add(new(owner.capture.Elapsed,__0,__instance.transform.rotation));
                owner.caseTracks.Add(track);
                owner.flyingCases[id]=(__instance,track);
            }
            catch(Exception e){owner.StopCases(e);}
        }

        void ClearCases()
        {
            recordingCases=false;
            flyingCases.Clear();
            retiredCases.Clear();
            caseTracks.Clear();
        }
        void StartCases(){ClearCases();recordingCases=true;}
        void StopCases(Exception e)
        {
            recordingCases=false;
            flyingCases.Clear();
            Log.LogWarning("Запись гильз",e);
        }
        void SampleCases(float now)
        {
            if(flyingCases.Count==0)return;
            try
            {
                retiredCases.Clear();
                foreach(var pair in flyingCases)
                {
                    var (shell,track)=pair.Value;
                    if(!shell || !shell.gameObject.activeInHierarchy || now-track.Start>1.5f || track.Frames.Count>=96)
                    {
                        retiredCases.Add(pair.Key);
                        continue;
                    }
                    if(now<=track.End)continue;
                    shell.transform.GetPositionAndRotation(out var pos,out var rot);
                    // A pooled shell can return to its hidden parent between ticks.
                    if((pos-track.Frames[^1].Position).sqrMagnitude>4f){retiredCases.Add(pair.Key);continue;}
                    track.Frames.Add(new(now,pos,rot));
                }
                foreach(var id in retiredCases)flyingCases.Remove(id);
            }
            catch(Exception e){StopCases(e);}
        }
        void FinishCases(string folder)
        {
            try
            {
                recordingCases=false;
                caseTracks.RemoveAll(track=>track.Frames.Count<2);
                Codec.SaveCases(folder,caseTracks);
                Log.Note($"EFT cases | tracks={caseTracks.Count}");
            }
            catch(Exception e){Log.LogWarning("Сохранение гильз",e);}
            finally{ClearCases();}
        }
    }

    internal sealed partial class ReplayObjects
    {
        readonly List<CaseTrack> cases=new();
        readonly List<GameObject> casePool=new();
        Material brass,plastic;
        int shownCases;
        internal void DrawCases(float time,bool show)
        {
            int count=0;
            try
            {
                if(!show || cases.Count==0)return;
                int lo=0,hi=cases.Count;
                while(lo<hi)
                {
                    int mid=(lo+hi)/2;
                    if(cases[mid].Start<=time)lo=mid+1;
                    else hi=mid;
                }
                for(int i=lo-1;i>=0 && count<128;i--)
                {
                    var track=cases[i];
                    if(time-track.Start>1.51f)break;
                    if(time>track.End)continue;
                    track.Seek(time,out var a,out var b,out float t);
                    if(count==casePool.Count)
                    {
                        var go=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        go.SetActive(false);
                        var collider=go.GetComponent<Collider>();
                        if(collider){collider.enabled=false;Object.Destroy(collider);}
                        go.name="Replay casing";
                        go.layer=world.Layer;
                        go.transform.SetParent(world.Root.transform,false);
                        casePool.Add(go);
                    }
                    var model=casePool[count];
                    if(!brass)brass=world.Mat(new Color32(205,155,69,255),true);
                    if(!plastic)plastic=world.Mat(new Color32(148,39,26,255),true);
                    model.GetComponent<MeshRenderer>().sharedMaterial=track.Kind==2 ? plastic : brass;
                    model.transform.localScale=track.Kind switch
                    {
                        1=>new Vector3(.01f,.0095f,.01f),
                        2=>new Vector3(.02f,.033f,.02f),
                        3=>new Vector3(.014f,.027f,.014f),
                        _=>new Vector3(.01f,.022f,.01f)
                    };
                    model.transform.SetPositionAndRotation(Vector3.Lerp(a.Position,b.Position,t),
                        Quaternion.Slerp(a.Rotation,b.Rotation,t));
                    if(!model.activeSelf)model.SetActive(true);
                    count++;
                }
            }
            catch(Exception e){cases.Clear();Warn("гильзы",e);}
            finally
            {
                for(int i=count;i<shownCases;i++)casePool[i].SetActive(false);
                shownCases=count;
            }
        }
        void DisposeCases()
        {
            foreach(var model in casePool)if(model){model.SetActive(false);Object.Destroy(model);}
            casePool.Clear();
            cases.Clear();
        }
    }
}
