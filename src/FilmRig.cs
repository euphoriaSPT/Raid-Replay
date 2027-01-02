using System;
using System.Numerics;

namespace RaidReplay
{
    // Use value types only. Resolving a mount needs neither a live Player nor
    // a rendered model, so scrubbing and offline output have identical poses.
    internal static class FilmRig
    {
        internal const int Root=29, Mesh=60, Prop=70; // Version 1 weapon root, mesh and held item
        static Vector3 V(UnityEngine.Vector3 v)=>new(v.x,v.y,v.z);
        static Quaternion Q(UnityEngine.Quaternion q)=>new(q.x,q.y,q.z,q.w);

        public static bool Resolve(FilmMount mount,Pose a,Pose b,float t,Quaternion weaponFrame,
            out Vector3 origin,out Quaternion rotation)
        {
            origin=default;
            rotation=Quaternion.Identity;
            if(mount==FilmMount.Free)return true;
            if(a==null)return false;
            if(b==null || a.ModelId!=b.ModelId){b=a;t=0;}
            if(mount==FilmMount.Body)
            {
                var feet=Vector3.Lerp(V(a.Position),V(b.Position),t);
                origin=Vector3.Lerp(feet,Vector3.Lerp(V(a.Eye),V(b.Eye),t),.76f);
                rotation=Quaternion.Slerp(Q(a.Rotation),Q(b.Rotation),t);
                return true;
            }
            var look=Quaternion.Slerp(Q(a.Look),Q(b.Look),t);
            if(mount==FilmMount.Eyes)
            {
                origin=Vector3.Lerp(V(a.Eye),V(b.Eye),t);
                rotation=look;
                return true;
            }
            if(a.Joints is not {Length:>=18} || b.Joints is not {Length:>=18})return false;
            Vector3 Joint(int i)=>Vector3.Lerp(V(a.Joints[i]),V(b.Joints[i]),t);
            origin=Joint(16);
            if(a.Anchor(Mesh,out var left) && b.Anchor(Mesh,out var rightMesh))
            {
                origin=Vector3.Lerp(V(left.Position),V(rightMesh.Position),t);
                if(weaponFrame!=default)
                {
                    rotation=Quaternion.Normalize(Quaternion.Slerp(Q(left.Rotation),Q(rightMesh.Rotation),t)*weaponFrame);
                    return true;
                }
            }
            // Older tapes expose WeaponRoot and Fireport only.
            var forward=Joint(17)-origin;
            if(forward.LengthSquared() is <.0004f or >9)return false;
            forward=Vector3.Normalize(forward);
            var right=Vector3.Cross(Vector3.Transform(Vector3.UnitY,look),forward);
            if(right.LengthSquared()<.001f)right=Vector3.Cross(Vector3.Transform(Vector3.UnitX,look),forward);
            right=Vector3.Normalize(right);
            var up=Vector3.Cross(forward,right);
            rotation=Quaternion.CreateFromRotationMatrix(new Matrix4x4(
                right.X,right.Y,right.Z,0,up.X,up.Y,up.Z,0,
                forward.X,forward.Y,forward.Z,0,0,0,0,1));
            return true;
        }

        // Calibrate axes once at the key. A rigid camera then inherits the
        // actual rotation of the animated weapon, even during a reload.
        public static Quaternion Calibrate(Pose a,Pose b,float t)
        {
            if(a==null || !a.Anchor(Mesh,out var left))return default;
            if(b==null || a.ModelId!=b.ModelId){b=a;t=0;}
            if(!b.Anchor(Mesh,out var right) || !Resolve(FilmMount.Weapon,a,b,t,default,out _,out var view))return default;
            var mesh=Quaternion.Slerp(Q(left.Rotation),Q(right.Rotation),t);
            return Quaternion.Normalize(Quaternion.Inverse(mesh)*view);
        }
    }
}
