using System;
using System.IO;
using System.Linq;
using UnityEngine;
public static class BoltCheck
{
    public static void Scan()
    {
        string folder=Path.Combine(File.ReadAllText("content.path").Trim(),"weapons");
        foreach(string key in new[]{"additional_hands/client_assets","animations/simple_animations","animations/spirit_animations","weapon_root_anim_fix"})
            AssetBundle.LoadFromFile(Path.Combine(folder,key+".bundle"));
        foreach(var dir in Directory.GetDirectories(folder))
        {
            if(!File.Exists(Path.Combine(dir,"client_assets.bundle")))continue;
            AssetBundle.LoadFromFile(Path.Combine(dir,"client_assets.bundle"));
            foreach(var file in Directory.GetFiles(dir,"weapon_*_container.bundle"))
            {
                var bundle=AssetBundle.LoadFromFile(file);
                if(!bundle)continue;
                var asset=bundle.LoadAllAssets<RuntimeAnimatorController>().FirstOrDefault(c=>c.name.StartsWith("weapon_") && !c.name.Contains(".generated"));
                if(!asset)continue;
                var names=asset.animationClips.Where(c=>c).Select(c=>c.name).Distinct().Where(x=>x.Contains("fire") && !x.Contains("dry") && !x.Contains("misfire") && !x.Contains("firemode"));
                Debug.Log("FIRESET "+asset.name+" "+string.Join(",",names));
            }
        }
    }

    public static void Run()
    {
        string folder=Path.Combine(File.ReadAllText("content.path").Trim(),"weapons");
        AssetBundle Load(string key)=>AssetBundle.LoadFromFile(Path.Combine(folder,key+".bundle"));
        foreach(string key in new[]{"additional_hands/client_assets","animations/simple_animations","animations/spirit_animations","weapon_root_anim_fix"})
            Load(key);
        foreach(string item in new[]{"ak74/weapon_izhmash_ak74_545x39","glock17/weapon_glock_glock_17_gen3_9x19","m4a1/weapon_colt_m4a1_556x45","mosin/weapon_izhmash_mosin_rifle_762x54","mr133/weapon_izhmeh_mr133_12g"})
        {
            Load(Path.GetDirectoryName(item)+"/client_assets");
            var bundle=Load(item.Replace("ak74_","ak74n_")+"_container");
            var asset=bundle.LoadAllAssets<RuntimeAnimatorController>().First(x=>x.name==Path.GetFileName(item.Replace("ak74_","ak74n_")));
            var prefab=bundle.LoadAllAssets<GameObject>().First(x=>x.name.EndsWith("_model.generated"));
            var model=UnityEngine.Object.Instantiate(prefab);
            var bones=model.GetComponentsInChildren<Transform>(true);
            var motion=new RaidReplay.BoltPlayback(model.transform,asset);
            bool moved=false;
            Debug.Log("BOLT "+item+" "+string.Join(",",bones.Where(x=>x.name.Contains("bolt") || x.name.Contains("slide")).Select(x=>x.name)));
            foreach(var clip in asset.animationClips.Distinct().Where(c=>c && (c.name.EndsWith("_fire") || c.name.EndsWith("_fire_0") || c.name.EndsWith("_fire_chambering_0"))))
            {
                float delay=clip.name.Contains("chambering") ? asset.animationClips.First(c=>c && c.name.EndsWith("_fire")).length : 0;
                motion.Apply(delay);
                var start=bones.Select(x=>x.localPosition).ToArray();
                var peak=new float[bones.Length];
                var phases=new float[121];
                for(int j=1;j<=120;j++)
                {
                    motion.Apply(delay+clip.length*j/120f);
                    phases[j]=Enumerable.Range(0,bones.Length).Where(i=>bones[i].name=="weapon_bolt" ||
                        bones[i].name=="mod_reciever" || bones[i].name=="weapon_slide").Max(i=>Vector3.Distance(start[i],bones[i].localPosition));
                    for(int i=0;i<bones.Length;i++)peak[i]=Math.Max(peak[i],Vector3.Distance(start[i],bones[i].localPosition));
                }
                int id=Enumerable.Range(0,bones.Length).Where(i=>bones[i].name=="weapon_bolt" ||
                    bones[i].name=="mod_reciever" || bones[i].name=="weapon_slide").OrderByDescending(i=>peak[i]).First();
                Debug.Log($"BOLT sample {clip.name} {bones[id].name} {peak[id]}");
                if(id<0 || peak[id]<.003f)continue;
                var part=bones[id];
                if(!clip.name.Contains("chambering"))
                {
                    foreach(int rate in new[]{600,800,1200})
                    {
                        float period=60f/rate;
                        for(int round=0;round<3;round++)
                        {
                            float interval=round==0 ? period*.95f : round==1 ? period : 0f;
                            float duration=interval>0 ? interval : period;
                            float travel=0;
                            for(int frame=0;frame<=60;frame++)
                            {
                                motion.Apply(duration*frame/60f,rate,interval);
                                travel=Math.Max(travel,Vector3.Distance(start[id],part.localPosition));
                            }
                            if(travel<peak[id]*.95f || Vector3.Distance(start[id],part.localPosition)>.002f)
                                throw new Exception($"Incomplete cycle {item} {rate} {round}");
                        }
                        Debug.Log($"BOLT burst PASS {clip.name} rpm={rate}");
                    }
                }
                Debug.Log($"BOLT phase {clip.name} peak={Array.IndexOf(phases,phases.Max())} last={Array.FindLastIndex(phases,p=>p>.002f)}");
                moved=true;
                if(Vector3.Distance(start[id],part.localPosition)>.002f)throw new Exception("Stuck bolt "+item);
                string path=part.name;
                for(var p=part.parent;p!=model.transform;p=p.parent)path=p.name+"/"+path;
                Debug.Log($"BOLT {clip.name} {clip.length} {path} peak={peak[id]} end={Vector3.Distance(start[id],part.localPosition)}");
            }
            if(!moved)throw new Exception("No bolt movement "+item);
            motion.Restore();
            motion.Dispose();
            UnityEngine.Object.DestroyImmediate(model);
        }
    }
}
