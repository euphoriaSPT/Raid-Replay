using System;
using System.IO;
using System.Linq;
using UnityEngine;

public static class ItemUnityCheck
{
    public static void Run()
    {
        string folder=Path.Combine(File.ReadAllText("content.path").Trim(),"weapons");
        AssetBundle Load(string key)=>AssetBundle.LoadFromFile(Path.Combine(folder,key+".bundle"))
            ?? throw new IOException(key);
        foreach(string key in new[]{"additional_hands/client_assets","animations/simple_animations","animations/spirit_animations"})
            Load(key);
        foreach(string item in new[]{"item_bottle/item_water_bottle","item_meds_salewa/item_meds_salewa","item_blister/item_analgin","item_syringe/item_stimulator_trimadol"})
        {
            Load("usable_items/"+Path.GetDirectoryName(item)+"/client_assets");
            bool injector=item.StartsWith("item_syringe/");
            var bundle=Load("usable_items/"+(injector ? "item_syringe/item_syringe" : item)+"_container");
            string name=Path.GetFileName(item);
            var files=bundle.GetAllAssetNames();
            var asset=bundle.LoadAssetWithSubAssets<RuntimeAnimatorController>(files.First(x=>x.EndsWith(".controller"))).First();
            var models=injector ? Load("usable_items/"+item+".generated") : bundle;
            var prefab=models.LoadAssetWithSubAssets<GameObject>(models.GetAllAssetNames().First(x=>x.EndsWith(".generated.prefab") && !x.Contains("_simple."))).First();
            if(!asset || !prefab)throw new Exception("Missing controller or rig "+item);
            var copy=new GameObject(prefab.name);
            void Copy(Transform source,Transform target)
            {
                foreach(Transform child in source)
                {
                    var bone=new GameObject(child.name).transform;
                    bone.SetParent(target,false);
                    bone.localPosition=child.localPosition;
                    bone.localRotation=child.localRotation;
                    bone.localScale=child.localScale;
                    Copy(child,bone);
                }
            }
            Copy(prefab.transform,copy.transform);
            var anim=copy.AddComponent<Animator>();
            anim.fireEvents=false;
            anim.runtimeAnimatorController=asset;
            anim.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            anim.SetFloat("ThirdPerson",1);
            anim.speed=0;
            anim.Update(0);
            var bones=copy.GetComponentsInChildren<Transform>(true);
            var left=bones.First(x=>x.name=="Base HumanLPalm");
            var right=bones.First(x=>x.name=="Base HumanRPalm");
            int hash=Animator.StringToHash("Hands.USE");
            if(!anim.HasState(0,hash))throw new Exception(name);
            Vector3 initial;
            var pivot=bones.First(x=>x.name=="Weapon_root");
            var orientation=pivot.rotation;
            var center=pivot.position;
            anim.Play(hash,0,0);
            anim.Update(0);
            initial=left.position-right.position;
            float delta=0;
            for(int i=0;i<20;i++)
            {
                anim.Play(hash,0,i/20f);
                anim.Update(0);
                var state=anim.GetCurrentAnimatorStateInfo(0);
                if(state.fullPathHash!=hash || Mathf.Abs(state.normalizedTime-i/20f)>.001f)
                    throw new Exception("Failed seek "+item);
                delta=Math.Max(delta,(left.position-right.position-initial).magnitude);
                if(i==10)Debug.Log($"ItemPose {name} {i} {left.position:F3} {right.position:F3} pivot={center:F3} rotation={orientation:F3}");
            }
            if(delta<.0001f)throw new Exception("Static palms "+name);
            Debug.Log("Hand range "+delta);
            UnityEngine.Object.DestroyImmediate(copy);
        }
        Debug.Log("PASS EFT item playback");
    }
}
