// Editor-only regression test. Tests the same ReplayOrigin.cs as the DLL.
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityOriginCheck
{
    public static void Run()
    {
        string root=File.ReadAllText("content.path").Trim();
        AssetBundle Bundle(string path)
        {
            var file=Path.Combine(root,path+".bundle");
            return AssetBundle.LoadFromFile(file) ?? throw new IOException(file);
        }
        foreach(string variant in new[]{"","simple_","spirit_"})
            Bundle("characters/animations/"+variant+"character_animations");
        var prefab=Bundle("commonprefabs/menuplayer").LoadAllAssets<GameObject>()
            .First(g=>g.GetComponent<Animator>());
        foreach(string name in new[]{"playeranimcontroller","basebotanimcontroller"})
        {
            var controller=Bundle("characters/controllers/animationcontrollers/"+name)
                .LoadAllAssets<RuntimeAnimatorController>().First(c=>c.name.ToLowerInvariant()==name);
            Check(prefab,controller);
        }
        // The MP-155 override controller inherits the MP-153 reload sequence.
        foreach(string name in new[]{"additional_hands/client_assets","animations/simple_animations",
                "animations/spirit_animations","mr133/client_assets","mr133/weapon_izhmeh_mr133_12g_container",
                "mr153/client_assets","mr153/weapon_izhmeh_mr153_12g_container","mp155/client_assets",
                "weapon_root_anim_fix"})
            Bundle("weapons/"+name);
        CheckReload(Bundle("weapons/mp155/weapon_kalashnikov_mp155_12g_container"));
        CheckEffects(Bundle("../systems/effects/particlesystems/effects"));
        Debug.Log("PASS ReplayOrigin in Unity");
    }

    static void CheckEffects(AssetBundle bundle)
    {
        var root=bundle.LoadAllAssets<GameObject>().First(g=>g.name=="Effects");
        // EFT's IL2CPP components are not executable in the Unity Editor.
        // Check their actual render targets instead of substituting an emitter.
        foreach(string name in new[]{"Drop Wood","Drop Concrete","Effect Spark","Effect Puff Big","Drop blood","Drop Glass"})
        {
            var t=root.transform.Find(name);
            if(!t || !t.GetComponent<ParticleSystem>() || !t.GetComponent<Renderer>().sharedMaterial)
                throw new Exception("Missing EFT emitter: "+name);
        }
        var sparks=root.GetComponentsInChildren<MeshRenderer>(true).First(r=>r.name=="SimpleSparksRenderer");
        if(!sparks.sharedMaterial)throw new Exception("Missing spark material");
        Debug.Log("ReplayOrigin native EFT hit particle assets and sparks");
    }

    // Measure authored targets only. The client supplies the EFT limb solver.
    static void CheckReload(AssetBundle items)
    {
        const string name="weapon_kalashnikov_mp155_12g";
        var controller=items.LoadAllAssets<RuntimeAnimatorController>().First(c=>c.name==name);
        var item=Object.Instantiate(items.LoadAllAssets<GameObject>().First(g=>g.name==name+"_model.generated"));
        try
        {
            var links=item.GetComponentsInChildren<Transform>(true);
            var container=items.LoadAllAssets<GameObject>().First(g=>g.name==name+"_container");
            var jet=container.transform.Find("MuzzleJetCombinedMesh");
            if(!jet.GetComponent<MeshFilter>() || !jet.GetComponent<MeshRenderer>())
                throw new Exception("Missing MP-155 muzzle mesh");
            Debug.Log("ReplayOrigin MP-155 native muzzle mesh "+jet.parent.name);
            var marker=links.First(t=>t.name=="weapon_L_IK_marker");
            var foregrip=links.First(t=>t.name=="weapon_L_hand_marker");
            float Peak(string clipName)
            {
                var clip=controller.animationClips.First(c=>c.name==clipName);
                float peak=0;
                for(int i=0;i<60;i++)
                {
                    clip.SampleAnimation(item,clip.length*i/60f);
                    peak=Math.Max(peak,Vector3.Distance(marker.position,foregrip.position));
                }
                return peak;
            }
            float idle=Peak("mr153_idle_armed");
            float reload=Peak("mr153_reload_loop");
            if(idle>.03f || reload<.15f)throw new Exception($"MP-155 markers idle={idle} reload={reload}");
            Debug.Log($"ReplayOrigin MP-155 left marker idle={idle:F3}m reload={reload:F3}m");
            var mesh=links.First(t=>t.name=="weapon");
            var assembly=links.First(t=>t.name=="Weapon_root_anim" || t.name=="weapon_root_anim");
            if(!marker.IsChildOf(assembly) || !mesh.IsChildOf(assembly))assembly=item.transform;
            var previous=mesh.position;
            var orientation=mesh.rotation;
            var palm=mesh.InverseTransformPoint(marker.position);
            var goal=previous+new Vector3(.14f,-.2f,.02f);
            var tilt=Quaternion.Euler(33,16,-7)*orientation;
            var contact=new RaidReplay.WeaponContact();
            for(int i=0;i<30;i++)
            {
                contact.Apply(assembly,mesh,goal,tilt);
                if(Vector3.Distance(mesh.position,goal)>.0005f || Quaternion.Angle(mesh.rotation,tilt)>.1f ||
                    Vector3.Distance(mesh.InverseTransformPoint(marker.position),palm)>.0005f)
                    throw new Exception("Wall contact missed the recorded pose or separated the IK marker");
                contact.Restore();
                if(Vector3.Distance(mesh.position,previous)>.0005f || Quaternion.Angle(mesh.rotation,orientation)>.1f)
                    throw new Exception("Wall offset leaked into the next evaluation");
            }
            Debug.Log($"ReplayOrigin MP-155 wall contact and recovery, IK marker, 30 evaluations, root={assembly.name}");
        }
        finally { Object.DestroyImmediate(item); }
    }

    static void Check(GameObject prefab,RuntimeAnimatorController controller)
    {
        var actor=Object.Instantiate(prefab);
        try
        {
            actor.SetActive(true);
            var root=actor.transform;
            var joint=root.Find("Root_Joint");
            var pelvis=joint.Find("Base HumanPelvis");
            var origin=new RaidReplay.ReplayOrigin(root);
            var animator=actor.GetComponent<Animator>();
            animator.enabled=false;
            animator.fireEvents=false;
            animator.applyRootMotion=true;
            animator.runtimeAnimatorController=controller;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            animator.enabled=true;
            float peak=0,tilt=0,error=0,step=0;
            for(int i=0;i<240;i++)
            {
                if(i==120)animator.Rebind();
                float t=(i%120)/30f;
                var p=new Vector3(23+t,1,-17+t);
                var heading=Quaternion.Euler(0,32+15*t,0);
                origin.Place(p,heading);
                animator.SetBool("ThirdPerson",true);
                int weapon=animator.GetLayerIndex("Weapon");
                if(weapon>0)animator.SetLayerWeight(weapon,1);
                animator.SetBool("Sprint",i%120>=60);
                animator.SetBool("IsGrounded",true);
                animator.SetBool("Inert",true);
                animator.SetFloat("Level",1);
                animator.SetFloat("Speed",.85f);
                animator.SetFloat("Direct",1);
                animator.SetFloat("Direct_Y",1);
                animator.SetFloat("Direct_X",i<120?0:.5f);
                animator.SetFloat("TransitionMultiplier",1);
                animator.speed=1;
                animator.Update(i%30==0?0:1f/30);
                animator.speed=0;
                peak=Math.Max(peak,joint.localPosition.magnitude);
                tilt=Math.Max(tilt,Quaternion.Angle(Quaternion.identity,joint.localRotation));
                var pose=pelvis.localPosition;
                var rotation=pelvis.localRotation;
                origin.Place(p,heading);
                error=Math.Max(error,Vector3.Distance(joint.position,p));
                step=Math.Max(step,Vector3.ProjectOnPlane(pelvis.position-p,Vector3.up).magnitude);
                if(error>.0001f || Quaternion.Angle(joint.rotation,heading)>.1f ||
                    pelvis.localPosition!=pose || Quaternion.Angle(rotation,pelvis.localRotation)>.1f)
                    throw new Exception(controller.name+" lost the tape origin or changed the pose at "+i);
            }
            if(peak<.25f)throw new Exception(controller.name+" test never exercised root motion");
            Debug.Log($"ReplayOrigin {controller.name} raw={peak:F3}m turn={tilt:F1}deg residual={error:F5}m pelvis={step:F3}m");
        }
        finally { Object.DestroyImmediate(actor); }
    }
}
