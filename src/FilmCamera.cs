using System;
using UnityEngine;
using static RaidReplay.ReplayUI;
using Vec = System.Numerics.Vector3;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        // Drafts and stored keys use the same local axes. Resolve all neighbouring
        // keys against the current tape pose, including when seeking backwards.
        FilmKey draft, shotCamera;
        bool edited, lostMount;
        int subject;
        static Vector3 UnityPoint(Vec p) => new(p.X,p.Y,p.Z);
        static Vec Point3(Vector3 p) => new(p.x,p.y,p.z);
        static Quaternion RotationOf(FilmKey k) => Quaternion.Euler(k.Pitch,k.Yaw,k.Roll);
        static float Signed(float degrees) => Mathf.DeltaAngle(0,degrees);

        static void SetAngles(FilmKey k, Quaternion rotation)
        {
            var e=rotation.eulerAngles;
            k.Yaw=Signed(e.y);
            k.Pitch=Signed(e.x);
            k.Roll=Signed(e.z);
        }

        bool Anchor(FilmMount mount,int actor,out Vector3 pivot,out Quaternion basis,FilmKey key=null)
        {
            pivot=Vector3.zero;
            basis=Quaternion.identity;
            if(mount==FilmMount.Free)return true;
            if(actor<0 || actor>=tracks.Length)return false;
            var tr=tracks[actor];
            if(mount==FilmMount.Weapon && key!=null && key.WeaponFrame!=default &&
               tr.A?.Alive==true && tr.Model?.Id==tr.A.ModelId && tr.Model.WeaponMount(out pivot,out var rotation))
            {
                var axes=key.WeaponFrame;
                basis=rotation*new Quaternion(axes.X,axes.Y,axes.Z,axes.W);
                return true;
            }
            if(!FilmRig.Resolve(mount,tr.A,tr.B,tr.Blend,key?.WeaponFrame??default,out var point,out var q))return false;
            pivot=UnityPoint(point);
            basis=new Quaternion(q.X,q.Y,q.Z,q.W);
            return true;
        }

        FilmKey ResolveFilm(FilmKey key)
        {
            if(key.Mount==FilmMount.Free)return key;
            var result=key.Clone();
            if(Anchor(key.Mount,key.Actor,out var pivot,out var basis,key))
            {
                result.Position=Point3(pivot+basis*UnityPoint(key.Position));
                SetAngles(result,basis*RotationOf(key));
            }
            else
            {
                result.Position=key.FallbackPosition;
                result.Yaw=key.FallbackYaw;
                result.Pitch=key.FallbackPitch;
                result.Roll=key.FallbackRoll;
            }
            return result;
        }

        // Capture the world pose once. Never depend on which direction the user
        // scrubbed to resolve a mounted shot outside its actor's recorded life.
        static void RememberWorld(FilmKey key,FilmKey worldPose)
        {
            key.FallbackPosition=worldPose.Position;
            key.FallbackYaw=worldPose.Yaw;
            key.FallbackPitch=worldPose.Pitch;
            key.FallbackRoll=worldPose.Roll;
        }
        FilmKey LocalCamera(FilmKey worldPose,FilmMount mount,int actor)
        {
            var k=worldPose.Clone();
            if(mount!=FilmMount.Free && Anchor(mount,actor,out var pivot,out var basis,k))
            {
                k.Mount=mount;
                k.Actor=actor;
                var inv=Quaternion.Inverse(basis);
                k.Position=Point3(inv*(UnityPoint(k.Position)-pivot));
                SetAngles(k,inv*RotationOf(k));
            }
            else { k.Mount=FilmMount.Free;k.Actor=-1;k.WeaponFrame=default; }
            RememberWorld(k,worldPose);
            return k;
        }

        FilmKey Preset(FilmMount mount,int actor)
        {
            var key=new FilmKey{Mount=mount,Actor=actor,Time=time};
            switch(mount)
            {
                case FilmMount.Body:
                    key.Position=new Vec(.55f,.82f,-2.8f);
                    key.Pitch=13;key.Yaw=-8;
                    break;
                case FilmMount.Weapon:
                    var target=tracks[actor];
                    key.WeaponFrame=FilmRig.Calibrate(target.A,target.B,target.Blend);
                    key.Position=new Vec(.15f,.09f,-.2f);
                    key.Yaw=-8;key.Pitch=4;key.Fov=74;
                    break;
                case FilmMount.Eyes:
                    var tr=tracks[actor];
                    key.Fov=Mathf.Clamp(Mathf.Lerp(tr.A.Fov,tr.B.Fov,tr.Blend),10,120);
                    break;
            }
            RememberWorld(key,ResolveFilm(key));
            return key;
        }

        void FilmPose()
        {
            if(draft==null && film.Keys.Count==0)
            {
                if(visible.Count==0)throw new InvalidOperationException(Language.Pick("Нет бойцов в кадре.","No actors in this frame."));
                subject=visible.Contains(info.LocalActor) ? info.LocalActor : visible[0];
                draft=Preset(FilmMount.Body,subject);
            }
            shotCamera=draft!=null ? ResolveFilm(draft) : film.Sample(time,ResolveFilm);
            var key=draft ?? shotCamera;
            lostMount=!Anchor(key.Mount,key.Actor,out _,out _,key);
            if(!edited && !lostMount && key.Actor>=0)subject=key.Actor;
            attached=!lostMount && key.Mount==FilmMount.Eyes && (tracks[key.Actor].Eye-UnityPoint(shotCamera.Position)).sqrMagnitude<.09f
                ? key.Actor : -1;
            Lens.SetPositionAndRotation(UnityPoint(shotCamera.Position),RotationOf(shotCamera));
            Cam.fieldOfView=shotCamera.Fov;
        }
        FilmKey BeginCameraEdit()
        {
            paused=true;
            edited=true;
            if(draft!=null)return draft;
            int at=film.Find(time);
            draft=at>=0 && !lostMount ? film.Keys[at].Clone() :
                LocalCamera(shotCamera,shotCamera.Mount,shotCamera.Actor);
            return draft;
        }

        void SetMount(FilmMount mount)
        {
            if(!Anchor(mount,subject,out _,out _))return;
            var old=BeginCameraEdit();
            draft=mount==FilmMount.Free ? LocalCamera(ResolveFilm(old),mount,-1) : Preset(mount,subject);
            draft.Curve=old.Curve;
        }

        void MoveFilmCamera()
        {
            if(!paused || filmDrag!=FilmDrag.None || plan)return;
            var p=Input.mousePosition;
            var area=FilmPicture();
            bool inside=area.Contains(new Vector2(p.x/Scale,H-p.y/Scale));
            var delta=Vector3.zero;
            if((inside || flying) && Input.GetMouseButton(1))
            {
                if(flying)delta=p-lastMouse;
                flying=true;
            }
            else flying=false;
            lastMouse=p;
            var key=settings.Camera.Direction(Input.GetKey);
            var dir=new Vector3(key.x,key.y,key.z);
            float wheel=inside ? Input.mouseScrollDelta.y : 0;
            if(delta.sqrMagnitude==0 && dir.sqrMagnitude==0 && wheel==0)return;
            var k=BeginCameraEdit();
            k.Yaw=Signed(k.Yaw+delta.x*.17f);
            k.Pitch=Mathf.Clamp(k.Pitch-delta.y*.17f,-89.9f,89.9f);
            k.Fov=Mathf.Clamp(k.Fov-2*wheel,10,120);
            float step=(Input.GetKey(KeyCode.LeftShift)?18:Input.GetKey(KeyCode.LeftAlt)?.45f:4)*Math.Min(.08f,Time.unscaledDeltaTime);
            var rot=RotationOf(k);
            k.Position+=Point3((rot*Vector3.forward*dir.z+rot*Vector3.right*dir.x+Vector3.up*dir.y).normalized*step);
        }

        void ChooseSubject(int actor)
        {
            subject=actor;
            if((draft ?? shotCamera).Mount!=FilmMount.Free)SetMount((draft ?? shotCamera).Mount);
        }
        void StepSubject(int direction)
        {
            if(visible.Count==0)return;
            int index=visible.IndexOf(subject);
            if(index<0)index=direction>0 ? -1 : 0;
            ChooseSubject(visible[(index+direction+visible.Count)%visible.Count]);
        }

        Vector2 ProjectFilm(Vector3 p,Rect area)
        {
            var v=Cam.WorldToViewportPoint(p);
            return v.z<=Cam.nearClipPlane ? new Vector2(-1e5f,-1e5f) :
                new Vector2(area.x+area.width*v.x,area.yMax-area.height*v.y);
        }
        int PickFilmActor(Rect area)
        {
            int best=-1;
            float min=1;
            foreach(int id in visible)
            {
                var a=ProjectFilm(tracks[id].Position,area);
                var b=ProjectFilm(tracks[id].Eye,area);
                if(a.x<=-1e5f || b.x<=-1e5f)continue;
                var d=b-a;
                var pt=a+d*Mathf.Clamp01(Vector2.Dot(pointer-a,d)/Mathf.Max(1,d.sqrMagnitude));
                float score=Vector2.Distance(pointer,pt)/Mathf.Max(12,d.magnitude*.19f);
                if(score<min){min=score;best=id;}
            }
            return best;
        }
    }
}
