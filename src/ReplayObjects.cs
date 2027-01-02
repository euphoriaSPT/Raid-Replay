using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using UnityEngine;
using Object=UnityEngine.Object;
using EffectSet=Il2CppSystems.Effects.Effects;

namespace RaidReplay
{
    // Extract the main visible mesh only. Gameplay scripts, colliders and
    // controllers belonging to a live item must never run in the viewer.
    internal static class ItemMesh
    {
        internal static Mesh Geometry(Renderer r) => r.TryCast<SkinnedMeshRenderer>() is { } skin
            ? skin.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
        internal static Renderer Main(GameObject root)
        {
            Renderer best=null;
            float size=0;
            if(!root)return null;
            foreach(var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if(!r || !(r.TryCast<MeshRenderer>() || r.TryCast<SkinnedMeshRenderer>()))continue;
                string name=r.name.ToLowerInvariant();
                if(name.Contains("debug") || name.Contains("mining_kit") || name.Contains("muzzlejet") || name.Contains("lod1") ||
                   name.Contains("lod2") || name.Contains("lod3") || name.Contains("human"))continue;
                var mesh=Geometry(r);
                if(!mesh)continue;
                float squared=mesh.bounds.size.sqrMagnitude;
                if(squared>size && squared<4){best=r;size=squared;}
            }
            return best;
        }
    }

    internal sealed partial class ReplayObjects : IDisposable
    {
        const string EffectsKey="assets/systems/effects/particlesystems/effects.bundle";
        const string AudioKey="assets/content/audio/weapons/grenade.bundle";
        const string BankKey="assets/content/audio/banks/grenade.bundle";
        readonly WorldGraphics world;
        readonly RaidInfo info;
        readonly GrenadeTape tape;
        readonly Dictionary<int,float> releases=new();
        readonly Task loading;
        readonly Dictionary<string,Renderer> held=new(),thrown=new();
        readonly Dictionary<string,(Transform rig,RuntimeAnimatorController controller)> itemAssets=new();
        readonly Dictionary<int,ItemAnimation> animatedItems=new();
        readonly Dictionary<int,(float start,float end)> windows=new();
        readonly TapeReader recording;
        readonly Dictionary<string,AudioClip> audio=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,SoundBank> banks=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,GameObject> particles=new(StringComparer.OrdinalIgnoreCase);
        readonly List<GameObject> models=new();
        readonly List<Renderer> sources=new();
        readonly Dictionary<Flight,BurstView> bursts=new();
        readonly List<Flight> expired=new();
        int used;
        GameObject fragEffect, flashEffect;
        Action release;
        bool disposed;
        readonly HashSet<string> reported=new();
        public bool Loading=>!loading.IsCompleted;
        void Warn(string issue,Exception cause=null)
        {
            if(reported.Add(issue))Plugin.Log.LogWarning("Предметы повтора • "+issue, cause);
        }

        public ReplayObjects(string folder,RaidInfo info,WorldGraphics world,TapeReader frames,List<Shot> shots)
        {
            this.world=world; this.info=info;
            recording=frames;
            try { cases=Codec.LoadCases(folder); }
            catch(Exception e){Warn("гильзы",e);}
            impacts=BallisticEvents.Impacts(shots);
            hasShots=shots.Count!=0;
            try{tape=GrenadeTape.Load(folder);}
            catch(Exception e){Warn("нет траекторий гранат",e);tape=new();}
            if(info.HandProps?.Count>0)
            {
                foreach(var flight in tape.Flights)
                {
                    frames.Seek(flight.Start,out var frame,out _,out _);
                    int model=flight.ReleasedModel(frame,info.HandProps);
                    if(model>=0)releases.TryAdd(model,flight.Start);
                }
            }
            loading=Load();
        }
        internal bool Released(Pose actor,float time)=>
            releases.TryGetValue(actor.ModelId,out float start) && time>=start;
        async Task Load()
        {
            try
            {
                var keys=new HashSet<string>();
                if(hasShots)keys.Add(EffectsKey);
                void Include(string path)
                {
                    if(keys.Count<128 && GrenadeTape.Allowed(path))keys.Add(path);
                }
                foreach(var f in tape.Flights)Include(f.Bundle);
                if(info.HandProps!=null)foreach(var key in info.HandProps.Values)Include(key);
                var consumables=new List<string>();
                foreach(var path in keys)
                    if(path.StartsWith(ItemFolder,StringComparison.Ordinal) && path.EndsWith("_container.bundle",StringComparison.Ordinal))
                        consumables.Add(path);
                foreach(var path in consumables)
                {
                    Include(path[..path.LastIndexOf('/')]+"/client_assets.bundle");
                    Include(path[..^"_container.bundle".Length]+".generated.bundle");
                    if(path.StartsWith(ItemFolder+"item_syringe/",StringComparison.Ordinal))
                        Include(ItemFolder+"item_syringe/item_syringe_container.bundle");
                }
                if(tape.Flights.Count>0)
                {
                    keys.Add(AudioKey);keys.Add(BankKey);keys.Add(EffectsKey);
                }
                if(keys.Count==0)return;
                var assets=Singleton<IEasyAssets>.Instance;
                keys.RemoveWhere(k=>!assets.System.Nodes.ContainsKey(k));
                if(keys.Count==0)return;
                var token=assets.Retain(GameThread.Keys(keys),null,Il2CppSystem.Threading.CancellationToken.None);
                release=()=>token.Release();
                await GameThread.Wait(EasyAssetsExtensions.LoadBundles(token));
                if(disposed)return;
                foreach(var path in consumables)
                {
                    try { BindItem(assets,path); }
                    catch(Exception e){Warn("загрузка анимации "+path,e);}
                }
                foreach(var key in keys)
                {
                    try
                    {
                        var entries=assets.System.Nodes[key].Data?.Assets;
                        if(entries==null)continue;
                        foreach(var entry in entries)
                        {
                            if(!entry)continue;
                            if(entry.TryCast<SoundBank>() is { } bank)banks[bank.name]=bank;
                            else if(entry.TryCast<AudioClip>() is { } clip)audio[clip.name]=clip;
                            else if(entry.TryCast<GameObject>() is { } root)
                            {
                                if(key==EffectsKey)ReadEffects(root);
                                else ReadItem(key,root);
                            }
                        }
                    }
                    catch(Exception e){Warn("ресурсы предмета",e);}
                }
                if(hasShots)Plugin.Log.Note($"Shot FX | materials={surfaces.Count} impacts={impacts.Count}");
                if(tape.Flights.Count>0)
                {
                    foreach(var c in Resources.FindObjectsOfTypeAll<AudioClip>())
                    {
                        if(!c)continue;
                        string name=c.name;
                        if(name.StartsWith("gren",StringComparison.OrdinalIgnoreCase) ||
                           name.StartsWith("rgo_rgn_",StringComparison.OrdinalIgnoreCase) ||
                           name.StartsWith("v40_explosion",StringComparison.OrdinalIgnoreCase))audio[name]=c;
                    }
                    Plugin.Log.LogInfo($"Гранаты • траекторий {tape.Flights.Count}, моделей {thrown.Count}, эффектов {particles.Count}, клипов {audio.Count}");
                }
            }
            catch(Exception e){Warn("подготовка",e);}
            finally{if(disposed)Release();}
        }

        const string ItemFolder="assets/content/weapons/usable_items/";
        void BindItem(IEasyAssets assets,string path)
        {
            string stem=path[..^"_container.bundle".Length];
            string name=stem[(stem.LastIndexOf('/')+1)..];
            bool syringe=path.StartsWith(ItemFolder+"item_syringe/",StringComparison.Ordinal);
            RuntimeAnimatorController controller=null;
            Transform rig=null;
            void Read(string bundle)
            {
                if(!assets.System.Nodes.ContainsKey(bundle))return;
                var entries=assets.System.Nodes[bundle].Data?.Assets;
                if(entries==null)return;
                foreach(var entry in entries)
                {
                    if(!entry)continue;
                    if(entry.TryCast<RuntimeAnimatorController>() is { } asset &&
                        (asset.name.Equals(name,StringComparison.OrdinalIgnoreCase) ||
                         (syringe && asset.name=="item_syringe")))controller=asset;
                    if(entry.TryCast<GameObject>() is not { } go)continue;
                    if(go.name.Equals(name+".generated",StringComparison.OrdinalIgnoreCase))rig=go.transform;
                    if(!rig && go.name.EndsWith("_container",StringComparison.Ordinal))
                        foreach(var anim in go.GetComponentsInChildren<Animator>(true))
                            if(anim && anim.name.EndsWith(".generated",StringComparison.Ordinal) &&
                                !anim.name.EndsWith("_simple.generated",StringComparison.Ordinal)){rig=anim.transform;break;}
                }
            }
            Read(path);
            if(!rig)Read(stem+".generated.bundle");
            if(!controller && syringe)Read(ItemFolder+"item_syringe/item_syringe_container.bundle");
            // EasyAssets can expose only the container. Load its sibling
            // controller and full skeleton from the already retained bundle.
            T Load<T>(string file,string suffix) where T:UnityEngine.Object
            {
                if(!assets.System.Nodes.ContainsKey(file))return null;
                var bundle=assets.System.Nodes[file].Data?.TryCast<EasyBundle>()?._bundle;
                if(!bundle)return null;
                var assetPath=file.EndsWith("_container.bundle",StringComparison.Ordinal)
                    ? file[..^"_container.bundle".Length] : file[..^".bundle".Length];
                foreach(string actual in bundle.GetAllAssetNames())
                {
                    if(!actual.Equals(assetPath+suffix,StringComparison.OrdinalIgnoreCase))continue;
                    var entries=bundle.LoadAssetWithSubAssets_Internal(actual,
                        Il2CppInterop.Runtime.Il2CppType.Of<T>());
                    if(entries!=null)foreach(var entry in entries)
                        if(entry && entry.TryCast<T>() is { } result)return result;
                }
                return null;
            }
            if(!controller)controller=Load<RuntimeAnimatorController>(path,".controller");
            if(!controller && syringe)
                controller=Load<RuntimeAnimatorController>(ItemFolder+"item_syringe/item_syringe_container.bundle",".controller");
            if(!rig)
            {
                var generated=Load<GameObject>(path,".generated.prefab");
                if(!generated)generated=Load<GameObject>(stem+".generated.bundle",".prefab");
                if(generated)rig=generated.transform;
            }
            if(!controller && rig)controller=rig.GetComponent<Animator>()?.runtimeAnimatorController;
            if(!controller && rig)
                foreach(var loaded in Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>())
                    if(loaded && loaded.name.Equals(syringe ? "item_syringe" : name,StringComparison.OrdinalIgnoreCase))
                    {
                        controller=loaded;
                        break;
                    }
            if(controller && rig)
            {
                itemAssets[path]=(rig,controller);
                Plugin.Log.Note($"EFT item assets | {path} rig={rig.name} controller={controller.name}");
            }
        }

        void ReadItem(string key,GameObject root)
        {
            if(root.GetComponent<GrenadePrefab>() is { } grenade && grenade.GrenadeItself)
            {
                var visual=ItemMesh.Main(grenade.GrenadeItself.gameObject);
                if(visual)thrown[key]=visual;
            }
            var prefab=root.GetComponent<WeaponPrefab>();
            if(!itemAssets.ContainsKey(key) && prefab && key.StartsWith(ItemFolder,StringComparison.Ordinal))
            {
                var controller=prefab._originalAnimatorController;
                if(!controller)controller=prefab.AnimatorController;
                foreach(var rig in root.GetComponentsInChildren<Animator>(true))
                {
                    if(!rig || !rig.name.EndsWith(".generated",StringComparison.Ordinal) ||
                        rig.name.EndsWith("_simple.generated",StringComparison.Ordinal))continue;
                    if(!controller)controller=rig.runtimeAnimatorController;
                    if(controller)itemAssets[key]=(rig.transform,controller);
                    break;
                }
                if(!itemAssets.ContainsKey(key) && controller && prefab.Hierarchy)
                    itemAssets[key]=(prefab.Hierarchy.transform,controller);
            }
            if(!prefab && held.ContainsKey(key))return;
            var renderer=ItemMesh.Main(prefab && prefab._weaponObject ? prefab._weaponObject : root);
            if(renderer)held[key]=renderer;
        }

        void ReadEffects(GameObject root)
        {
            if(!root.name.Equals("Effects",StringComparison.OrdinalIgnoreCase))return;
            var set=root.GetComponent<EffectSet>();
            if(!set)return;
            if(hasShots && set.EffectsArray!=null)ReadShotEffects(set);
            if(tape.Flights.Count==0)return;
            foreach(var child in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                if(child.name=="Effect Grenade Expl New (1)")fragEffect=child.gameObject;
                if(child.name=="Effect Flash")flashEffect=child.gameObject;
            }
            if(set.EmissionEffects!=null)foreach(var entry in set.EmissionEffects)
                if(entry!=null && !string.IsNullOrEmpty(entry.Key) && entry.Instance && entry.Instance._particleSystem)
                    particles[entry.Key]=entry.Instance._particleSystem.gameObject;
            if(set.EffectsArray==null)return;
            foreach(var effect in set.EffectsArray)
            {
                if(effect==null || string.IsNullOrEmpty(effect.Name))continue;
                if(effect.Sound)banks[effect.Name]=effect.Sound;
                var mediator=effect.BasicParticleSystemMediator;
                if(!mediator)continue;
                var list=mediator._particleSystems;
                if(list!=null && list.Length>0 && list[0])particles[effect.Name]=list[0].gameObject;
            }
        }

        AudioClip Clip(Flight f,float distance,bool indoor,int seed)
        {
            try
            {
                string effect=f.Bundle.Contains("/v40/") ? "grenadeBank_v40" : f.Effect;
                if(!banks.TryGetValue(effect,out var bank) && f.Kind==Burst.Frag)
                {
                    var name=f.Bundle.Contains("/rgn/") ? "grenadeBank_rgn" : "grenadeBank";
                    banks.TryGetValue(name,out bank);
                }
                if(bank && bank.Environments is {Length:>0} envs)
                {
                    var ranges=envs[indoor && envs.Length>1 ? 1 : 0]?.Clips;
                    if(ranges!=null && ranges.Length>0)
                    {
                        int index=Math.Min(ranges.Length-1,distance<35 ? 0 : distance<100 ? 1 : 2);
                        var choices=ranges[index]?.Clips;
                        if(choices!=null && choices.Length>0 && choices[seed%choices.Length])return choices[seed%choices.Length];
                    }
                }
            }
            catch(Exception e){Warn("банк звуков",e);}
            string fallback=f.Kind switch
            {
                Burst.Flash => "grenade_flash_start_"+(indoor?"indoor":"outdoor")+(distance<60?"_close":"_distant"),
                Burst.Smoke => "grenade_smoke_start",
                Burst.Frag => "gren_expl"+(2+seed%2)+(distance<35?"_close":distance<100?"_dist1":"_dist2"),
                _ => ""
            };
            if(audio.TryGetValue(fallback,out var clip))return clip;
            if(f.Kind==Burst.Frag && audio.TryGetValue("grenade_explosion1",out clip))return clip;
            Warn("нет звука • "+f.Kind);
            return null;
        }
        public void AddSounds(ReplaySound sound,bool indoor)
        {
            for(int i=0;i<tape.Flights.Count;i++)
            {
                var flight=tape.Flights[i];
                int seed=i;
                if(flight.Detonated)sound.AddBurst(flight,distance=>Clip(flight,distance,indoor,seed));
            }
            sound.OrderBursts();
        }

        void Draw(Renderer source,Vector3 position,Quaternion rotation)
        {
            if(!source || used>=256)return;
            if(used==models.Count)
            {
                var go=world.Child("Предмет");
                go.AddComponent<MeshFilter>();
                go.AddComponent<MeshRenderer>();
                models.Add(go);
                sources.Add(null);
            }
            var model=models[used++];
            var filter=model.GetComponent<MeshFilter>();
            var mesh=ItemMesh.Geometry(source);
            if(filter.sharedMesh!=mesh || sources[used-1]!=source)
            {
                filter.sharedMesh=mesh;
                model.GetComponent<MeshRenderer>().sharedMaterials=source.sharedMaterials;
                sources[used-1]=source;
            }
            model.transform.localScale=source.transform.lossyScale;
            model.transform.SetPositionAndRotation(position,rotation);
            if(!model.activeSelf)model.SetActive(true);
        }

        bool PlayItem(string key,Pose a,Pose b,float alpha,Preview preview,float time)
        {
            if(!itemAssets.TryGetValue(key,out var asset))
            {
                if(!Loading)Warn("нет контроллера предмета "+key);
                return false;
            }
            try
            {
                if(!animatedItems.TryGetValue(a.Actor,out var item) || item.Key!=key)
                {
                    item?.Dispose();
                    animatedItems.Remove(a.Actor);
                    item=new ItemAnimation(world,asset.rig,asset.controller){Key=key};
                    animatedItems.Add(a.Actor,item);
                }
                List<UseSample> samples=null;
                info.ItemAnimations?.TryGetValue(a.ModelId,out samples);
                if(!windows.TryGetValue(a.ModelId,out var window))
                    windows[a.ModelId]=window=recording.ItemWindow(a,time);
                if(item.Show(preview,a,b,alpha,time,samples,window))return true;
                Warn("нет состояния анимации EFT "+key);
                return false;
            }
            catch(Exception e)
            {
                itemAssets.Remove(key);
                Warn("контроллер EFT "+key,e);
                return false;
            }
        }

        public void Hand(int actor,Pose a,Pose b,float alpha,Preview preview,float time)
        {
            if(info.HandProps==null || !info.HandProps.TryGetValue(a.ModelId,out var key) ||
               key==null)return;
            bool usable=info.UseItemPose(a);
            if(usable && PlayItem(key,a,b,alpha,preview,time))return;
            if(usable)preview.RecordedPalms(a,b,alpha);
            if(!held.TryGetValue(key,out var renderer))return;
            try
            {
                if(a.ModelId!=b.ModelId)b=a;
                int index=a.ItemPoint;
                if(index<0 || !a.Anchor(index,out var from))return;
                if(!b.Anchor(index,out var to))to=from;
                var position=Vector3.Lerp(from.Position,to.Position,alpha);
                var rotation=Quaternion.Slerp(from.Rotation,to.Rotation,alpha);
                if(usable)
                {
                    var mesh=ItemMesh.Geometry(renderer);
                    if(!mesh)return;
                    var offset=rotation*Vector3.Scale(mesh.bounds.center,renderer.transform.lossyScale);
                    position=preview.HeldCenter(position+offset)-offset;
                }
                Draw(renderer,position,rotation);
            }
            catch(Exception e){Warn("предмет в руках "+actor,e);}
        }
        public void EndFrame()
        {
            foreach(var item in animatedItems.Values)if(!item.Visible)item.Hide();
            for(int i=used;i<models.Count;i++)if(models[i].activeSelf)models[i].SetActive(false);
        }
        public void Begin(float time)
        {
            foreach(var item in animatedItems.Values)item.Visible=false;
            used=0;
            expired.Clear();
            foreach(var pair in bursts)
            {
                float age=time-pair.Key.End;
                if(age<0 || age>=pair.Key.EffectLife)expired.Add(pair.Key);
            }
            foreach(var f in expired){bursts[f].Dispose();bursts.Remove(f);}
            foreach(var f in tape.Flights)
            {
                if(time<f.Start || time>=f.End+f.EffectLife)continue;
                try
                {
                    if(f.At(time,out var a,out var b,out var blend))
                    {
                        if(!thrown.TryGetValue(f.Bundle,out var mesh) && !held.TryGetValue(f.Bundle,out mesh))
                        {Warn("нет модели • "+f.Kind);continue;}
                        var rot=Quaternion.Slerp(a.Rotation,b.Rotation,blend);
                        var pos=Vector3.Lerp(a.Position,b.Position,blend);
                        if(thrown.ContainsKey(f.Bundle))
                        {
                            var origin=mesh.GetComponentInParent<GrenadeSettings>(true);
                            if(origin)
                            {
                                pos+=rot*origin.transform.InverseTransformPoint(mesh.transform.position);
                                rot=rot*Quaternion.Inverse(origin.transform.rotation)*mesh.transform.rotation;
                            }
                        }
                        Draw(mesh,pos,rot);
                    }
                    else if(f.Detonated && time>=f.End)
                    {
                        if(!bursts.TryGetValue(f,out var view))
                        {
                            if(bursts.Count>=32)continue;
                            if(!particles.TryGetValue(f.Effect,out var prefab))
                                prefab=f.Kind switch { Burst.Flash=>flashEffect, Burst.Frag=>fragEffect, _=>null };
                            if(!prefab){Warn("нет эффекта • "+f.Kind);continue;}
                            bursts.Add(f,view=new BurstView(world,prefab,f.Points[^1].Position));
                        }
                        view.Show(time-f.End);
                    }
                }
                catch(Exception e){Warn("показ гранаты",e);}
            }
        }

        sealed class BurstView : IDisposable
        {
            readonly GameObject root;
            readonly ParticleSystem system;
            float previous=-1;
            public BurstView(WorldGraphics world,GameObject prefab,Vector3 position)
            {
                root=world.Child("Взрыв");
                root.SetActive(false);
                try
                {
                    root.transform.position=position;
                    var obj=Object.Instantiate(prefab,root.transform,false);
                    obj.transform.localPosition=Vector3.zero;
                    foreach(var child in obj.GetComponentsInChildren<Transform>(true))child.gameObject.layer=world.Layer;
                    foreach(var component in obj.GetComponentsInChildren<MonoBehaviour>(true))if(component)component.enabled=false;
                    foreach(var source in obj.GetComponentsInChildren<AudioSource>(true))source.enabled=false;
                    foreach(var lamp in obj.GetComponentsInChildren<Light>(true))lamp.enabled=false;
                    foreach(var group in obj.GetComponentsInChildren<LODGroup>(true))group.enabled=false;
                    uint seed=1;
                    foreach(var part in obj.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        part.useAutoRandomSeed=false;
                        part.randomSeed=seed++;
                    }
                    system=obj.GetComponent<ParticleSystem>();
                    obj.SetActive(true);
                    root.SetActive(true);
                }
                catch { Dispose();throw; }
            }
            public void Show(float age)
            {
                if(age==previous)return;
                bool restart=previous<0 || age<previous || age-previous>.35f;
                if(system)system.Simulate(restart?age:age-previous,true,restart,false);
                previous=age;
            }
            public void Dispose(){if(root){root.SetActive(false);Object.Destroy(root);}}
        }
        void Release(){var a=release;release=null;a?.Invoke();}
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            DisposeImpacts();
            DisposeCases();
            foreach(var item in animatedItems.Values)item.Dispose();
            animatedItems.Clear();
            foreach(var pair in bursts)pair.Value.Dispose();
            foreach(var model in models)if(model){model.SetActive(false); Object.Destroy(model);}
            if(!Loading)Release();
        }
    }
}
