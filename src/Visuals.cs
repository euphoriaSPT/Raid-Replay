using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EFT;
using EFT.UI;
using EFT.InventoryLogic;
using EFT.BinarySerialization;
using UnityEngine;
using HarmonyLib;

namespace RaidReplay
{
    internal static class Rig
    {
        // PlayerBones' serialized references differ between MenuPlayer, Player and
        // PlayerSimple. All three share these actual named transforms in EFT 48982.
        static readonly string[] Names=BodyNames();
        internal const int Weapon=FilmRig.Root, Fingers=30, WeaponMesh=FilmRig.Mesh, Prop=FilmRig.Prop;
        // Indices 0..60 are part of the existing tape format.
        internal static readonly ECharacterWeaponBones[] Links={
            ECharacterWeaponBones.Weapon_root_anim, ECharacterWeaponBones.weapon,
            ECharacterWeaponBones.Bend_Goal_Left, ECharacterWeaponBones.Bend_Goal_Right,
            ECharacterWeaponBones.weapon_L_hand_marker,ECharacterWeaponBones.weapon_R_hand_marker,
            ECharacterWeaponBones.weapon_L_IK_marker,ECharacterWeaponBones.weapon_R_IK_marker,
            ECharacterWeaponBones.HumanLPalm,ECharacterWeaponBones.HumanRPalm
        };
        internal static Transform[] WeaponBones(TransformLinks links)
        {
            if(!links)return null;
            var result=new Transform[Links.Length];
            for(int i=0;i<Links.Length;i++)
                result[i]=links.GetTransformOutOfRangeSafe(Links[i]);
            return result;
        }
        static string[] BodyNames()
        {
            var list=new List<string>{"Pelvis","Spine1","Spine2","Spine3","Ribcage","Neck","Head"};
            foreach(var s in new[]{"L","R"})
                foreach(var name in new[]{"Collarbone","Upperarm","Forearm1","Forearm2","Forearm3","Palm",
                    "Thigh1","Thigh2","Calf","Foot","Toe"})list.Add(s+name);
            list.Add(null);
            foreach(var s in new[]{"L","R"})
                for(int digit=1;digit<=5;digit++)for(int n=1;n<=3;n++)list.Add(s+"Digit"+digit+n);
            return list.ToArray();
        }
        // Parents before children. World poses also work with the different menu and raid root transforms.
        public static Transform[] Bones(PlayerBones b, Transform weapon)
        {
            Transform root=b.Neck;
            while(root && !root.name.EndsWith("HumanPelvis",StringComparison.Ordinal))root=root.parent;
            if(!root)root=b.transform;
            var byName=new Dictionary<string,Transform>(StringComparer.Ordinal);
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
            {
                if(weapon && t.IsChildOf(weapon))continue;
                string n=t.name;
                if(n.StartsWith("Base Human",StringComparison.Ordinal))n=n.Substring(10);
                else if(n.StartsWith("Human",StringComparison.Ordinal))n=n.Substring(5);
                else continue;
                if(!byName.ContainsKey(n))byName.Add(n,t);
            }
            var result=new Transform[Names.Length];
            for(int j=0;j<result.Length;j++)if(j!=Weapon)byName.TryGetValue(Names[j],out result[j]);
            // The weapon animator also has HumanLPalm/HumanRPalm links.
            // Prefer the body references, including when a pooled rig changes order.
            if(b.LeftPalm)result[12]=b.LeftPalm;
            if(b.RightPalm)result[23]=b.RightPalm;
            result[Weapon]=weapon;
            return result;
        }
    }

    // The menu model uses side, clothing and visible item meshes. Skip profile health,
    // statistics, account IDs and non-visual containers, including the stash.
    internal static class Outfit
    {
        public static byte[] Encode(EPlayerSide side, BodyCustomization look, InventoryEquipmentDescriptor equipment)
        {
            var w=new Mirror.NetworkWriter();
            w.WriteByte((byte)side);
            w.WriteByte((byte)Codec.Count(look.Count,64));
            foreach(var pair in look)
            {
                w.WriteByte((byte)pair.Key);
                MongoIdBinaryConverter.WriteMongoId(w,pair.Value);
            }
            BinarySerializationMirrorExtensions.WriteEFTInventoryEquipmentDescriptor(w,equipment);
            return w.ToArray();
        }
        public static PlayerVisualRepresentationDescriptor Decode(byte[] bytes)
        {
            var r=new Mirror.NetworkReader(new Il2CppSystem.ArraySegment<byte>(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(bytes)));
            var side=(EPlayerSide)r.ReadByte();
            var look=new Il2CppSystem.Collections.Generic.Dictionary<EBodyModelPart,MongoID>();
            int count=Codec.Count(r.ReadByte(),64);
            for(int i=0;i<count;i++)look.Add((EBodyModelPart)r.ReadByte(),MongoIdBinaryConverter.ReadMongoId(r));
            return new PlayerVisualRepresentationDescriptor{Info=new JsonType.PlayerInfo{ Side=side },Customization=look,
                Equipment=BinarySerializationMirrorExtensions.ReadEFTInventoryEquipmentDescriptor(r)};
        }
    }

    internal sealed class ModelCapture : IDisposable
    {
        readonly RaidInfo info;
        readonly BinaryWriter file;
        readonly Dictionary<int,Transform[]> rigs=new Dictionary<int,Transform[]>();
        readonly Dictionary<int,int> current=new Dictionary<int,int>();
        readonly Dictionary<int,Player> itemPlayers=new();
        readonly Dictionary<int,AnimatorReader> itemReaders=new();
        int nextId;
        public ModelCapture(string dir,RaidInfo info)
        {
            this.info=info;
            file=new BinaryWriter(File.Create(Path.Combine(dir,"models.rr")));
            file.Write(Codec.Magic);
        }
        public void Add(int actor,Player player)
        {
            try
            {
                var hands=player.HandsController;
                itemPlayers.Remove(actor);
                itemReaders.Remove(actor);
                var links=hands?.HandsHierarchy;
                var root=links ? links.GetTransformOutOfRangeSafe(ECharacterWeaponBones.Weapon_root) : null;
                var rig=Rig.Bones(player.PlayerBones,root ? root : player.PlayerBones.WeaponRoot?.Original);
                var targets=Rig.WeaponBones(links);
                if(targets!=null && targets[1])
                {
                    Array.Resize(ref rig,Rig.WeaponMesh+targets.Length);
                    rig[Rig.WeaponMesh]=targets[1];
                    rig[Rig.WeaponMesh+1]=targets[0];
                    Array.Copy(targets,2,rig,Rig.WeaponMesh+2,targets.Length-2);
                }
                rigs[actor]=rig;
                bool initial=actor==info.LocalActor && !current.ContainsKey(actor);
                if(nextId>=4096) return;
                // Only visual slots. Never serialize the profile, inventory controller or stash.
                var visual=player.Profile.GetVisualEquipmentState(true);
                var bytes=Outfit.Encode(visual.Info.Side,visual.Customization,new InventoryEquipmentDescriptor(visual.Equipment));
                if(bytes.Length>1024*1024) return;
                int Save(int slot)
                {
                    int id=nextId++;
                    file.Write(id); file.Write(slot); file.Write(bytes.Length); file.Write(bytes);
                    return id;
                }
                int equipped=-1;
                var ids=new Dictionary<int,int>();
                for(int i=0;i<4;i++)
                {
                    var item=player.Profile.Inventory.Equipment.GetSlot((EquipmentSlot)i)?.ContainedItem;
                    if(item==null) continue;
                    if(item.Id==hands?.Item?.Id) equipped=i;
                    if(!initial) continue;
                    foreach(var gear in info.Equipment)
                    {
                        if(gear.ModelId!=-1 || gear.Template!=item.StringTemplateId) continue;
                        gear.ModelId=ids[i]=Save(i);
                        break;
                    }
                }
                current[actor]=ids.TryGetValue(equipped,out int hit) ? hit : Save(equipped);
                if(equipped<0 && hands?.Item is { } prop)
                {
                    string key=prop.UsePrefab?.path?.ToLowerInvariant();
                    if(!GrenadeTape.Allowed(key))key=prop.Prefab?.path?.ToLowerInvariant();
                    if(GrenadeTape.Allowed(key))
                    {
                        info.HandProps[current[actor]]=key;
                        if(key.StartsWith("assets/content/weapons/usable_items/",StringComparison.Ordinal))
                        {
                            itemPlayers[actor]=player;
                            itemReaders[actor]=new AnimatorReader(true);
                        }
                        var mesh=links ? ItemMesh.Main(links.gameObject) : null;
                        if(mesh)
                        {
                            Array.Resize(ref rig,Rig.Prop+1);
                            rig[Rig.Prop]=mesh.transform;
                            rigs[actor]=rig;
                        }
                    }
                }
            }
            catch(Exception e){Plugin.Log.LogWarning("Не удалось сохранить модель "+actor, e);}
        }
        public void BindCorpse(int actor,PlayerBones bones)
        {
            var next=Rig.Bones(bones,bones.WeaponRoot?.Original);
            if(next[0] && next[6])rigs[actor]=next;
        }
        public void Fill(Frame f)
        {
            foreach(var p in f.Poses)
            {
                Fill(p);
                if(!p.Alive || !itemPlayers.TryGetValue(p.Actor,out var player) || !player)continue;
                try
                {
                    var input=new AnimatorInput(true);
                    if(!itemReaders[p.Actor].Read(player.ArmsAnimatorCommon,input))continue;
                    if(input.Layers.Length==0 || input.Layers[0].Id!=0 || input.Layers[0].State==0)continue;
                    var state=input.Layers[0];
                    if(!info.ItemAnimations.TryGetValue(p.ModelId,out var samples))
                        info.ItemAnimations[p.ModelId]=samples=new();
                    int variant=Array.IndexOf(AnimatorNames.HandIntegers,"AnimationVariant");
                    if(samples.Count<3600)
                        samples.Add(new UseSample{Time=f.Time,State=state.State,Phase=state.Phase,
                            Variant=variant>=0 ? input.Integers[variant] : 0});
                    else itemPlayers.Remove(p.Actor);
                }
                catch(Exception e)
                {
                    itemPlayers.Remove(p.Actor);
                    Plugin.Log.LogWarning("Анимация предмета EFT",e);
                }
            }
        }
        public void Fill(Pose p)
        {
            if(current.TryGetValue(p.Actor,out var model)) p.ModelId=model;
            if(!rigs.TryGetValue(p.Actor,out var bones)) return;
            if(p.Motion is { } motion)
            {
                // Only rigid anchors for the FilmMaker mount and temporary
                // prop are needed. EFT's controller will pose the skeleton.
                ItemAnchor? At(int index)
                {
                    if(index>=bones.Length || !bones[index])return null;
                    bones[index].GetPositionAndRotation(out var pos,out var rot);
                    return (pos-p.Position).sqrMagnitude is >.000001f and <16f ? new ItemAnchor(pos,rot) : null;
                }
                motion.Weapon=At(Rig.WeaponMesh);
                motion.Prop=At(Rig.Prop);
                return;
            }
            p.BonePositions=new Vector3[bones.Length]; p.BoneRotations=new Quaternion[bones.Length];
            var fingerMarker=p.Position+Vector3.up;
            for(int k=0;k<bones.Length;k++)
            {
                var bone=bones[k];
                if(!bone) {p.BonePositions[k]=p.Position; p.BoneRotations[k]=Quaternion.identity;continue;}
                if(k>=Rig.Fingers && k<Rig.WeaponMesh)
                {
                    // Relative finger rotations keep a stationary grip compressible.
                    p.BonePositions[k]=fingerMarker;
                    p.BoneRotations[k]=bone.localRotation;
                }
                else bone.GetPositionAndRotation(out p.BonePositions[k],out p.BoneRotations[k]);
            }
        }
        public void Dispose()=>file.Dispose();
    }

    internal sealed class ModelIndex : IDisposable
    {
        readonly Dictionary<int,long> offsets=new Dictionary<int,long>();
        readonly BinaryReader reader;
        readonly Dictionary<int,string> handProps;
        readonly Dictionary<string,ThrowWeapTemplate> grenades=new(StringComparer.OrdinalIgnoreCase);
        public ModelIndex(string dir,RaidInfo info=null)
        {
            handProps=info?.HandProps;
            reader=new BinaryReader(File.OpenRead(Path.Combine(dir,"models.rr")));
            try
            {
                var file=reader.BaseStream;
                if(reader.ReadInt32()!=Codec.Magic) throw new InvalidDataException(Language.Pick("Версия моделей не поддерживается.", "Unsupported model version."));
                while(file.Position<file.Length)
                {
                    int id=Codec.Count(reader.ReadInt32(),4100);
                    offsets.Add(id,file.Position);
                    reader.ReadInt32();
                    int size=Codec.Count(reader.ReadInt32(),1024*1024);
                    file.Position+=size;
                    if(file.Position>file.Length) throw new EndOfStreamException();
                }
            }
            catch{Dispose();throw;}
            // Resolve the catalog while loading the replay, before the first throw.
            if(handProps?.Count>0)
            {
                try { IndexGrenades(); }
                catch(Exception e){Plugin.Log.LogWarning("Каталог гранат EFT",e);}
            }
        }
        void IndexGrenades()
        {
            var catalog=Comfort.Common.Singleton<ItemFactory>.Instance.ItemTemplates;
            foreach(var pair in catalog)
            {
                var template=pair.Value?.TryCast<ThrowWeapTemplate>();
                if(template==null)continue;
                string path=template.Prefab?.path;
                if(!string.IsNullOrEmpty(path))grenades.TryAdd(path,template);
                string use=template.UsePrefab?.path;
                if(!string.IsNullOrEmpty(use))grenades.TryAdd(use,template);
            }
        }
        internal ThrowWeap Grenade(int model)
        {
            if(handProps==null || !handProps.TryGetValue(model,out string path) || !GrenadeTape.Allowed(path))return null;
            try
            {
                // This visual item lives only in the detached model. A replay
                // stores a bundle name, never a reference to the real inventory.
                if(grenades.TryGetValue(path,out var template))
                    return new ThrowWeap(Guid.NewGuid().ToString("N")[..24],template);
            }
            catch(Exception e){Plugin.Log.LogWarning("Предмет для анимации гранаты",e);}
            return null;
        }
        readonly Dictionary<int,(int slot,string look)> looks=new();
        // Different snapshot IDs (including a changed stack or a fresh item ID)
        // need not mean different meshes. Include mounted parts and their slots.
        static string Appearance(PlayerVisualRepresentationDescriptor visual)
        {
            var value=new System.Text.StringBuilder();
            value.Append((int)visual.Info.Side);
            foreach(var pair in visual.Customization)
                value.Append('|').Append((int)pair.Key).Append('=').Append(pair.Value.ToString());
            void Visit(ItemDescriptor item,int depth)
            {
                if(item==null)return;
                if(depth>32 || value.Length>1024*1024)throw new InvalidDataException();
                value.Append('(').Append(item.TemplateId.ToString());
                if(item.Slots!=null)foreach(var child in item.Slots)
                {
                    value.Append(':').Append(child.SlotNumber);
                    Visit(child.ContainedItem,depth+1);
                }
                value.Append(')');
            }
            if(visual.Equipment.Items==null)throw new InvalidDataException("Нет дерева снаряжения");
            Visit(visual.Equipment.Items,0);
            return value.ToString();
        }
        public (int slot,string look) Look(int id)
        {
            if(!looks.TryGetValue(id,out var entry))
            {
                var visual=Descriptor(id,out var slot);
                looks[id]=entry=(slot,Appearance(visual));
            }
            return entry;
        }
        public PlayerVisualRepresentation Read(int id,out int hands)
        {
            var visual=Descriptor(id,out hands);
            var result=new PlayerVisualRepresentation(visual);
            if(hands>=0 && result.Equipment.GetSlot((EquipmentSlot)hands)?.ContainedItem==null)hands=-1;
            return result;
        }

        public PlayerVisualRepresentationDescriptor Descriptor(int id,out int hands)
        {
            reader.BaseStream.Position=offsets[id];
            hands=reader.ReadInt32();
            if(hands < -1 || hands>3) throw new InvalidDataException(Language.Pick("Некорректный слот.", "Invalid slot."));
            var bytes=reader.ReadBytes(Codec.Count(reader.ReadInt32(),1024*1024));
            var visual=Outfit.Decode(bytes);
            ReplayEquipment.FilterUnavailable(visual.Equipment);
            return visual;
        }
        public void Dispose()=>reader.Dispose();
    }

    internal sealed partial class Preview : IDisposable
    {
        // Only affect this loader's own detached visual. No active inventory is ever supplied.
        static readonly Dictionary<PlayerVisualRepresentation,Item> selection=new();
        public static void Install(Harmony harmony)
        {
            var method=AccessTools.Method(typeof(PlayerModelLoader),"GetItemInHands");
            harmony.Patch(method,postfix:new HarmonyMethod(typeof(Preview),nameof(Selected)));
            harmony.Patch(AccessTools.Method(typeof(PlayerBones),nameof(PlayerBones.ShiftWeaponRoot)),
                postfix:new HarmonyMethod(typeof(Preview),nameof(AfterShift)));
        }
        static void AfterShift(PlayerBones __instance)
        {
            var current=solving;
            if(current==null || current.applied || current.playerBones.Pointer!=__instance.Pointer)return;
            if(current.contactRoot)
                current.contact.Apply(current.contactRoot,current.targets[1],current.contactPosition,current.contactRotation);
            else current.ApplyWeapon();
            current.applied=true;
        }
        static void Selected(PlayerVisualRepresentation __0, ref Item __result)
        {
            if(__0!=null && selection.TryGetValue(__0,out var item))__result=item;
        }
        readonly Il2CppSystem.Threading.CancellationTokenSource cancellation=new();
        readonly PlayerModelLoader loader=new PlayerModelLoader();
        readonly Transform parent;
        readonly int layer;
        Transform[] bones;
        Transform body, weapon, weaponRoot;
        Transform[] targets;
        readonly List<(Transform bone,Vector3 position,Quaternion rotation)> weaponPose=new();
        void SaveWeaponPose(Transform bone)
        {
            if(bone && bone.IsChildOf(weapon))weaponPose.Add((bone,bone.localPosition,bone.localRotation));
        }
        void ResetWeaponPose()
        {
            foreach(var part in weaponPose)
                if(part.bone)
                {
                    part.bone.localPosition=part.position;
                    part.bone.localRotation=part.rotation;
                }
        }
        MenuPlayerPoser nativePoser;
        PlayerBones playerBones;
        [ThreadStatic] static Preview solving;
        bool applied,reported;
        readonly List<(Transform bone,Vector3 position)> armChain=new();
        static bool Arm(int i)=>i is >=8 and <=12 or >=19 and <=23;
        void BindArms()
        {
            for(int side=0;side<2;side++)
            {
                int start=side==0 ? 8 : 19;
                if(nativePoser && nativePoser.Limbs!=null && nativePoser.Limbs.Length>side && nativePoser.Limbs[side])
                {
                    var solver=nativePoser.Limbs[side].solver;
                    if(solver?.bone1?.transform && solver.bone2?.transform && solver.bone3?.transform)
                    {
                        bones[start]=solver.bone1.transform;
                        bones[start+1]=solver.bone2.transform;
                        bones[start+4]=solver.bone3.transform;
                    }
                }
                for(int i=start;i<=start+4;i++)
                    if(bones[i])armChain.Add((bones[i],bones[i].localPosition));
            }
            restore.Add(RestoreArmLengths);
        }
        void RestoreArmLengths()
        {
            foreach(var part in armChain)
                if(part.bone)part.bone.localPosition=part.position;
        }
        Pose from,to;
        float blend;
        bool firearm,throwable,gripWarning;
        internal bool HasGrenade=>throwable && !stowed && !switchFailed && !itemFailed;
        Transform head;
        Renderer[] renderers;
        LODGroup[] actorLods;
        bool keepVisible;
        readonly List<Renderer> headRenderers=new List<Renderer>();
        readonly Dictionary<Renderer,Material[]> originalMaterials=new Dictionary<Renderer,Material[]>();
        readonly List<Action> restore=new List<Action>();
        bool closed, finished, hiddenHead;
        public bool Ready { get;private set; }
        public bool Failed { get;private set; }
        public int Id {get;private set;}
        public bool IsLoading=>!finished;
        public Transform Weapon=>weapon;
        public bool Armed=>!stowed && !switchFailed && firearm;

        internal ShotAudio Audio {get;private set;}=new();
        PlayerVisualRepresentation outfit;
        int heldSlot=-1;
        bool switchFailed;
        readonly bool hitView;
        public Preview(ModelIndex index, int id, Transform parent,int layer,bool inspect,bool portrait=false,bool hitView=false,
            ModelLoadGate loads=null)
        {
            Id=id; this.layer=layer; this.parent=parent;
            this.hitView=hitView;
            _=Load(index,inspect,portrait,loads);
        }
        async Task Load(ModelIndex index,bool inspect,bool portrait,ModelLoadGate loads)
        {
            PlayerVisualRepresentation visual=null;
            try
            {
                visual=index.Read(Id,out var slot);
                var selected=slot>=0 ? visual.Equipment.GetSlot((EquipmentSlot)slot)?.ContainedItem :
                    inspect || portrait || hitView ? null : index.Grenade(Id);
                selection.Add(visual,selected);
                await GameThread.Wait(loader.Load(visual,null,.02f,ThirdPersonCustomizationFilter.Default,null,cancellation.Token,
                    Vector3.zero,parent,layer,portrait,null,false,true));
                if(closed || !parent) return;
                var poser=loader.ModelPlayerPoser;
                if(!poser || !loader.PlayerBody) throw new InvalidDataException(Language.Pick("Не загружена фигура.", "Character model failed to load."));
                body=loader.PlayerBody.transform;
                origin=new ReplayOrigin(body);
                // Portraits keep the original menu controller.
                if (portrait)
                {
                    var item=slot<0 ? null : visual.Equipment.GetSlot((EquipmentSlot)slot)?.ContainedItem;
                    PreparePortrait(poser,item);
                    Ready=true;
                    return;
                }
                outfit=visual;
                await BindModel(slot,inspect);
                if(closed || !parent)return;
                Ready=true;
            }
            catch(Exception e)
            {
                Failed=true;
                if(!closed) Plugin.Log.LogWarning("Модель "+Id, e);
            }
            finally
            {
                try
                {
                    if(visual!=null) selection.Remove(visual);
                    finished=true;
                    if(closed || Failed) Release();
                }
                finally { loads?.Finish(Time.frameCount); }
            }
        }
        bool twoHanded,portraitSolverFailed;
        Transform adjusted;
        Vector3 originalPosition;
        Quaternion originalRotation;
        void PreparePortrait(MenuPlayerPoser poser,Item item)
        {
            if(poser.BottomShadow)poser.BottomShadow.SetActive(false);
            body.localRotation=Quaternion.Euler(0,170,0);
            foreach(var source in body.GetComponentsInChildren<AudioSource>(true))
                if(!source.mute){source.mute=true;restore.Add(()=>{if(source)source.mute=false;});}
            var prefab=loader._weaponPrefab;
            if(!prefab || !prefab.Hierarchy)return;
            nativePoser=poser;
            twoHanded=item?.TryCast<Weapon>() is { } gun && gun.WeapClass!="pistol";
            playerBones=poser.PBones;
            weapon=prefab.transform;
            targets=Rig.WeaponBones(prefab.Hierarchy);
            weaponRoot=prefab.Hierarchy.GetTransformOutOfRangeSafe(ECharacterWeaponBones.Weapon_root);
            // The archive camera is disabled between explicit renders. Neither the
            // weapon nor the body animator may be culled in the menu's main camera.
            foreach(var anim in body.GetComponentsInChildren<Animator>(true))
            {
                var mode=anim.cullingMode;
                bool enabled=anim.enabled;
                restore.Add(()=>{if(anim){anim.cullingMode=mode; anim.enabled=enabled;}});
                anim.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                if(GameThread.Same(anim,poser.PlayerAnimatorController) || anim.transform.IsChildOf(weapon))anim.enabled=true;
            }
            bool active=poser.enabled;
            restore.Add(()=>{if(poser)poser.enabled=active;});
            poser.enabled=false;
            if(poser._initialized && poser._weaponAnimator!=null)
            {
                poser.SetWeaponPatrol(false);
                poser.ForceWeaponIdleState();
            }
        }

        public void PortraitFrame()
        {
            if(!nativePoser || !playerBones)return;
            // Run the menu's own grip solver exactly once, immediately before
            // camera.Render, independent of Unity's LateUpdate script order.
            if(!portraitSolverFailed && nativePoser._initialized && nativePoser._weaponAnimator!=null)
            {
                try { nativePoser.LateUpdate(); }
                catch(Exception e)
                {
                    portraitSolverFailed=true;
                    Plugin.Log.LogWarning("Поза портрета", e);
                }
            }
        }

        public void AlignPortrait()
        {
            if(!nativePoser || !playerBones || targets==null)return;
            var right=playerBones.RightPalm;
            var left=playerBones.LeftPalm;
            var grip=targets[5] ? targets[5] : targets[7];
            var support=targets[4] ? targets[4] : targets[6];
            if(!right || !grip || !weapon)return;
            var pivot=targets[1] && grip.IsChildOf(targets[1]) ? targets[1] :
                weaponRoot && grip.IsChildOf(weaponRoot) ? weaponRoot : weapon;
            if(!grip.IsChildOf(pivot) || right.IsChildOf(pivot))return;
            var offset=right.position-grip.position;
            // A detached menu rig can have zero IK weight. Correct the whole
            // assembly, never the hands or individual weapon parts.
            bool useLeft=twoHanded && left && support && support.IsChildOf(pivot) &&
                (support.position-grip.position).sqrMagnitude>.01f &&
                (left.position-right.position).sqrMagnitude>.0025f;
            if(offset.sqrMagnitude>.0016f || (useLeft && (support.position-left.position).sqrMagnitude>.0064f))
            {
                originalPosition=pivot.localPosition;
                originalRotation=pivot.localRotation;
                adjusted=pivot;
                var rotation=useLeft ? Quaternion.FromToRotation(support.position-grip.position,left.position-right.position) :
                    right.rotation*Quaternion.Inverse(grip.rotation);
                pivot.SetPositionAndRotation(right.position+rotation*(pivot.position-grip.position),rotation*pivot.rotation);
            }
            if(!reported)
            {
                reported=true;
                string other=useLeft ? $" • левая {Vector3.Distance(left.position,support.position)*100:F1} см" : "";
                Plugin.Log.LogInfo($"Портрет • модель {Id} • правая до {offset.magnitude*100:F1} см, после {Vector3.Distance(right.position,grip.position)*100:F1} см"+other);
            }
        }
        public void RestorePortrait()
        {
            if(!adjusted)return;
            adjusted.localPosition=originalPosition;
            adjusted.localRotation=originalRotation;
            adjusted=null;
        }

        // Rebind only the mounted item. The detached body and its retained gear
        // bundles stay alive, including while a temporary prop is in the hands.
        Task BindModel(int slot,bool inspect)
        {
            Task audio=Task.CompletedTask;
            heldSlot=slot;
            var poser=loader.ModelPlayerPoser;
            var shadow=poser.BottomShadow;
            if(shadow && shadow.activeSelf)
            {
                shadow.SetActive(false);
                restore.Add(()=>{if(shadow)shadow.SetActive(true);});
            }
            bool enabled=poser.enabled;
            restore.Add(()=>{if(poser) poser.enabled=enabled;});
            poser.enabled=false;
            foreach(var animator in body.GetComponentsInChildren<Animator>(true))
                if(animator.enabled){animator.enabled=false;restore.Add(()=>{if(animator) animator.enabled=true;});}
            var prefab=loader._weaponPrefab;
            if(prefab)weapon=prefab.transform;
            if(!inspect && prefab && prefab.TryCast<GrenadePrefab>() is { } grenade)
            {
                throwable=true;
                BindThrowingParts(grenade);
            }
            if(!inspect && prefab && slot>=0)
            {
                var held=outfit.Equipment.GetSlot((EquipmentSlot)slot)?.ContainedItem;
                var gun=held?.TryCast<Weapon>();
                firearm=gun!=null;
                boltRate=0;
                if(firearm)
                {
                    try { if(!gun.BoltAction)boltRate=gun.FireRate; }
                    catch(Exception e){Plugin.Log.LogWarning("Темп анимации EFT",e);}
                }

                if(!hitView)audio=Audio.Load(prefab,held);
            }
            if(inspect && !weapon) throw new InvalidDataException(Language.Pick("Нет модели оружия.", "Missing weapon model."));
            var pb=poser.PBones;
            head=pb.Head?.Original;
            if(!inspect && weapon)
            {
                loader.PlayerBody.PointOfView.Value=EPointOfView.ThirdPerson;
                loader.PlayerBody.UpdatePlayerRenders(EPointOfView.ThirdPerson,outfit.Info.Side);
                var links=prefab.Hierarchy;
                targets=Rig.WeaponBones(links);
                if(!links && firearm)Plugin.Log.LogWarning("Нет TransformLinks EFT • модель "+Id);
                if(links)
                {
                    weaponRoot=links.GetTransformOutOfRangeSafe(ECharacterWeaponBones.Weapon_root);
                    // ChangeWeapon has already mapped the grip for the assembled item.
                    SaveWeaponPose(weaponRoot);
                    foreach(var target in targets)SaveWeaponPose(target);
                    restore.Add(ResetWeaponPose);
                    playerBones=pb;
                    nativePoser=poser;
                    if((firearm || throwable) && (!targets[0] || !targets[1] || !poser._initialized ||
                        poser.Limbs==null || poser.Limbs.Length<2 || poser._weaponAnimator==null))
                    {
                        gripWarning=true;
                        Plugin.Log.LogWarning("Нет полного набора IK EFT • модель "+Id);
                    }
                }
            }
            bones=Rig.Bones(pb,weapon);
            bones[Rig.Weapon]=null;
            if(!inspect)BindArms();
            if(!bones[0] || !bones[6])throw new InvalidDataException(Language.Pick("Скелет EFT не подходит для записи.", "Incompatible EFT skeleton."));
            if(!head)head=bones[6];

            renderers=body.GetComponentsInChildren<Renderer>(true);
            foreach(var renderer in renderers)
            {
                if(renderer.TryCast<SkinnedMeshRenderer>() is { } mesh && !mesh.updateWhenOffscreen)
                {
                    mesh.updateWhenOffscreen=true;
                    restore.Add(()=>{if(mesh)mesh.updateWhenOffscreen=false;});
                }
                bool oldOff=renderer.forceRenderingOff;
                int oldLayer=renderer.gameObject.layer;
                restore.Add(()=>{if(renderer){renderer.forceRenderingOff=oldOff;renderer.gameObject.layer=oldLayer;}});
                renderer.gameObject.layer=layer;
                if(inspect && !renderer.transform.IsChildOf(weapon)) renderer.forceRenderingOff=true;
                else if(!inspect && (!weapon || !renderer.transform.IsChildOf(weapon)) &&
                    (renderer.transform.IsChildOf(head) ||
                    (renderer.TryCast<SkinnedMeshRenderer>() is { } skin && !Array.Exists<Transform>(skin.bones,
                        bone=>bone && (bone.name.EndsWith("Forearm1") || bone.name.EndsWith("Palm")))) ||
                    (renderer.TryCast<SkinnedMeshRenderer>() is { } sk && sk.rootBone && sk.rootBone.IsChildOf(head)) ||
                    (renderer.bounds.size.y<.52f && Vector3.Distance(renderer.bounds.center,head.position)<.2f)))
                    headRenderers.Add(renderer);
            }
            foreach(var source in body.GetComponentsInChildren<AudioSource>(true))
                if(!source.mute){source.mute=true;restore.Add(()=>{if(source) source.mute=false;});}
            return audio;
        }

        void ClearBindings()
        {
            StopAnimation();
            bodyFailed=itemFailed=reloadReported=false;
            Tactical(null,null);
            ClearMuzzle();
            for(int i=restore.Count-1;i>=0;i--)restore[i]();
            restore.Clear();
            armChain.Clear();
            headRenderers.Clear();
            weaponPose.Clear();
            actorLods=null;
            weapon=weaponRoot=null;
            targets=null;
            nativePoser=null;
            playerBones=null;
            hiddenHead=gripWarning=firearm=throwable=reported=false;
            throwingParts.Clear();
        }

        bool stowed;
        public bool Switch(ModelIndex index,int id)
        {
            if(!Ready || closed || switchFailed)return false;
            if(id==Id)return true;
            try
            {
                var next=index.Look(id);
                if(index.Look(Id).look!=next.look)return false;
                int slot=next.slot;
                var item=slot<0 ? index.Grenade(id) : outfit.Equipment.GetSlot((EquipmentSlot)slot)?.ContainedItem;
                if(item==null)slot=-1;
                var state=loader.PlayerBody._itemInHands;
                if(item==null || (slot>=0 && slot==heldSlot))
                {
                    bool hide=slot<0;
                    if(weapon && stowed!=hide)
                    {
                        StopAnimation();
                        if(state!=null)state.Value=item;
                        weapon.gameObject.SetActive(!hide);
                        stowed=hide;
                    }
                    Id=id;
                    return true;
                }
                var old=loader._weaponPrefab;
                if(stowed && weapon)weapon.gameObject.SetActive(true);
                stowed=false;
                ClearBindings();
                Audio.Dispose();
                Audio=new ShotAudio();
                if(state!=null)state.Value=item;
                try { loader.CreateWeapon(.02f,false,item,layer); }
                finally
                {
                    if(old && !GameThread.Same(old,loader._weaponPrefab))
                        EFT.AssetsManager.AssetPoolObject.ReturnToPool(old.gameObject,true);
                }
                _=BindModel(slot,false);
                if(!weapon)throw new InvalidOperationException("Нет предмета в руках");
                Id=id;
                return true;
            }
            catch(Exception e)
            {
                switchFailed=true;
                Plugin.Log.LogWarning("Смена предмета", e);
                return false;
            }
        }

        public void Tactical(Material side,Material rifle,bool longRange=false)
        {
            // Keep the replay actor visible past its last LOD, including thermal view.
            if(keepVisible!=longRange)
            {
                actorLods ??= body.GetComponentsInChildren<LODGroup>(true);
                foreach(var group in actorLods)
                    if(group && group.enabled && group.lodCount>0)group.ForceLOD(longRange ? 0 : -1);
                keepVisible=longRange;
            }
            if(!side)
            {
                if(originalMaterials.Count==0)return;
                foreach(var pair in originalMaterials)if(pair.Key)pair.Key.sharedMaterials=pair.Value;
                originalMaterials.Clear();
            }
            else if(originalMaterials.Count==0 && renderers!=null)
            {
                foreach(var r in renderers)
                {
                    if(!r || r.name=="MuzzleJetCombinedMesh" || !(r.TryCast<SkinnedMeshRenderer>() || r.TryCast<MeshRenderer>()))continue;
                    var original=r.sharedMaterials;
                    var mats=new Material[original.Length];
                    var simple=weapon && r.transform.IsChildOf(weapon) ? rifle : side;
                    for(int j=0;j<mats.Length;j++)mats[j]=simple;
                    originalMaterials[r]=original;
                    r.sharedMaterials=mats;
                }
            }
        }
        void SetRoot(Pose a,Pose b,float t,bool firstPerson)
        {
            if(!body.gameObject.activeSelf) body.gameObject.SetActive(true);
            if(firstPerson!=hiddenHead)
            {
                hiddenHead=firstPerson;
                foreach(var r in headRenderers) if(r) r.forceRenderingOff=firstPerson;
            }
            origin.Place(Vector3.Lerp(a.Position,b.Position,t),Quaternion.Slerp(a.Rotation,b.Rotation,t));
        }
        public void Place(Pose a,Pose b,float t,bool firstPerson)
        {
            if(!Ready || !body) return;
            SetRoot(a,b,t,firstPerson);
            if(a.ModelId!=b.ModelId || t==0)b=a;
            RestoreArmLengths();
            int n=Math.Min(bones.Length,Math.Min(a.BonePositions.Length,b.BonePositions.Length));
            for(int i=0;i<n;i++)
            {
                if(!bones[i]) continue;
                if((a.BonePositions[i]-a.Position).sqrMagnitude<.000001f ||
                   (a.BonePositions[i]-a.Position).sqrMagnitude>16f) continue;
                if(i>=Rig.Fingers)
                {
                    bones[i].localRotation=Quaternion.Slerp(a.BoneRotations[i],b.BoneRotations[i],t);
                    continue;
                }
                // A captured first-person hand can be outside the reach of the
                // third-person skeleton. Always keep the menu rig's bone lengths.
                if(Arm(i))
                {
                    bones[i].rotation=Quaternion.Slerp(a.BoneRotations[i],b.BoneRotations[i],t);
                    continue;
                }
                var pos=Vector3.Lerp(a.BonePositions[i],b.BonePositions[i],t);
                if((pos-body.position).sqrMagnitude>16f) continue;
                bones[i].SetPositionAndRotation(pos,Quaternion.Slerp(a.BoneRotations[i],b.BoneRotations[i],t));
            }
            if(targets==null || n<=Rig.Weapon || stowed || a.ModelId!=Id || switchFailed)return;
            from=a;to=b;blend=t;
            try
            {
                if(!firearm || gripWarning || !a.Alive || !b.Alive || a.HandsBusy || b.HandsBusy ||
                    !Valid(Rig.WeaponMesh))
                {
                    ApplyWeapon();
                    return;
                }
                // Run the same menu model IK once, after the recorded torso pose.
                // Its ShiftWeaponRoot must finish before the solver reads the targets.
                applied=false;
                solving=this;
                try { nativePoser.LateUpdate(); }
                finally { solving=null; RestoreArmLengths(); }
                if(!applied)throw new InvalidOperationException("EFT не вызвал ShiftWeaponRoot");
                if(!reported)
                {
                    reported=true;
                    ReportHands(a.BonePositions.Length);
                }
            }
            catch(Exception e)
            {
                if(!gripWarning)Plugin.Log.LogWarning("IK EFT • модель "+Id, e);
                gripWarning=true;
                ApplyWeapon();
            }
            finally {from=to=null;}
        }

        void ReportHands(int count)
        {
            try
            {
                string Error(int side)
                {
                    var solver=nativePoser.Limbs[side].solver;
                    if(solver.IKPositionWeight<=0)return "IK отключена";
                    var gap=Vector3.Distance(solver.bone3.transform.position,solver.IKPosition);
                    float forearm=Vector3.Distance(solver.bone2.transform.position,solver.bone3.transform.position);
                    return $"{gap*100:F1} см (вес {solver.IKPositionWeight:F2}, предплечье {forearm*100:F1} см)";
                }
                Plugin.Log.LogInfo($"IK EFT • модель {Id} • костей {count} • левая {Error(0)} • правая {Error(1)}");
            }
            catch(Exception e){Plugin.Log.LogWarning("Замер IK", e);}
        }

        bool Valid(int index)
        {
            static bool Has(Pose p,int i)
            {
                if(i>=p.BonePositions.Length)return false;
                float d=(p.BonePositions[i]-p.Position).sqrMagnitude;
                return d>.000001f && d<=16f;
            }
            return Has(from,index) && Has(to,index);
        }
        void RestoreBone(Transform bone,int index)
        {
            if(bone && Valid(index))
                bone.SetPositionAndRotation(Vector3.Lerp(from.BonePositions[index],to.BonePositions[index],blend),
                    Quaternion.Slerp(from.BoneRotations[index],to.BoneRotations[index],blend));
        }
        void ApplyWeapon()
        {
            if(Valid(Rig.WeaponMesh+1) || !Valid(Rig.WeaponMesh))RestoreBone(weaponRoot,Rig.Weapon);
            var anim=targets[0];
            var mesh=targets[1];
            if(Valid(Rig.WeaponMesh+1))
            {
                RestoreBone(anim,Rig.WeaponMesh+1);
                RestoreBone(mesh,Rig.WeaponMesh);
                for(int i=2;i<targets.Length;i++)RestoreBone(targets[i],Rig.WeaponMesh+i);
            }
            else if(mesh && Valid(Rig.WeaponMesh))
            {
                ResetWeaponPose();
                // Older tapes contain only the final mesh. Move its animated
                // ancestor as a unit so the sibling IK targets follow the mesh.
                var assembly=weaponRoot && mesh.IsChildOf(weaponRoot) ? weaponRoot : anim;
                if(!assembly || !mesh.IsChildOf(assembly))
                {
                    RestoreBone(mesh,Rig.WeaponMesh);
                    return;
                }
                var rot=Quaternion.Slerp(from.BoneRotations[Rig.WeaponMesh],to.BoneRotations[Rig.WeaponMesh],blend);
                var pos=Vector3.Lerp(from.BonePositions[Rig.WeaponMesh],to.BonePositions[Rig.WeaponMesh],blend);
                var delta=rot*Quaternion.Inverse(mesh.rotation);
                assembly.SetPositionAndRotation(pos+delta*(assembly.position-mesh.position),delta*assembly.rotation);
            }
        }
        // Recordings without ragdoll samples contain only the last live stance.
        // Settle it onto the recorded floor, always starting from Place, even after a seek.
        public void Settle(Vector3 origin,Quaternion look,float age)
        {
            if(!body || bones==null || !bones[0] || !bones[6])return;
            var facing=Vector3.ProjectOnPlane(look*Vector3.forward,Vector3.up);
            if(facing.sqrMagnitude<.01f)facing=Vector3.forward;
            var axis=Vector3.Cross(Vector3.up,facing.normalized);
            var spine=bones[6].position-bones[0].position;
            var tilt=Vector3.SignedAngle(Vector3.ProjectOnPlane(spine,axis),-facing.normalized,axis);
            float t=Mathf.Clamp01(age/.76f);
            float fall=t*t*(3-2*t);
            var hip=bones[0].position;
            var q=Quaternion.AngleAxis(tilt*fall,axis);
            body.SetPositionAndRotation(hip+q*(body.position-hip),q*body.rotation);
            float low=bones[0].position.y-.13f;
            for(int j=1;j<Rig.Weapon;j++) if(bones[j])
                low=Math.Min(low,bones[j].position.y-(j==6?.11f:.055f));
            body.position+=Vector3.up*(origin.y-low)*fall - facing.normalized*(.48f*fall);
        }
        public void Hide() { if(body && body.gameObject.activeSelf) body.gameObject.SetActive(false); }
        public Bounds InspectionBounds()
        {
            var bounds=new Bounds(weapon.position,Vector3.one*.05f);
            bool empty=true;
            foreach(var r in renderers)
            {
                if(!r || r.forceRenderingOff || !r.enabled || !r.gameObject.activeInHierarchy ||
                   r.TryCast<ParticleSystemRenderer>() || r.TryCast<LineRenderer>() || r.bounds.size.magnitude>4) continue;
                if(empty){bounds=r.bounds;empty=false;}else bounds.Encapsulate(r.bounds);
            }
            return bounds;
        }
        bool released;
        void Release()
        {
            if(released)return;
            released=true;
            try
            {
                if(stowed && weapon)weapon.gameObject.SetActive(true);
                try { ClearBindings(); }
                finally { loader.Clear(); }
            }
            catch(Exception e){Plugin.Log.LogWarning("Model release", e);}
            finally{try{Audio.Dispose();}finally{cancellation.Dispose();}}
        }
        public void Dispose()
        {
            if(closed)return;
            closed=true;
            if(finished) Release();
            else cancellation.Cancel();
        }
    }
}




