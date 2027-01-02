using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    internal sealed class UseSample
    {
        public float Time, Phase;
        public int State, Variant;
    }

    internal sealed class RaidInfo
    {
        public int Version = 1;
        public string Id = Guid.NewGuid().ToString("N");
        [System.Text.Json.Serialization.JsonIgnore] public bool Favorite;
        [System.Text.Json.Serialization.JsonIgnore] public bool HasFilm;
        public string Map = "", MapKey = "", Result = "ДЕЗЕРТИР";
        public DateTime Ended = DateTime.Now;
        public int Hz = 30, LocalActor;
        public float Duration;
        public float Weight = -1;
        public string Health, Hydration, Energy;
        public List<Actor> Actors = new List<Actor>();
        public List<Gear> Equipment = new List<Gear>();
        public byte[] EquipmentSnapshot;
        public List<Kill> Kills = new List<Kill>();
        // Only temporary items (no equipment slot). Older archives omit these.
        public Dictionary<int,string> HandProps = new();
        public Dictionary<int,List<UseSample>> ItemAnimations = new();
        internal bool UseItemPose(Pose p) =>
            p is {Alive:true,Motion:null,Imitation:false} &&
            HandProps!=null && HandProps.TryGetValue(p.ModelId,out var path) && path!=null &&
            (path.StartsWith("assets/content/weapons/usable_items/",StringComparison.Ordinal) ||
             path.StartsWith("assets/content/items/meds/",StringComparison.Ordinal) ||
             path.StartsWith("assets/content/items/food/",StringComparison.Ordinal)) &&
            p.Anchor(0,out _) && p.Anchor(6,out _) && p.Anchor(12,out _) && p.Anchor(23,out _);
        // A missing hand or a lost mesh anchor is a cut for both tracks.
        internal Pose ItemEnd(Pose p,Pose next)=>
            next.ModelId==p.ModelId && next.Actor==p.Actor && UseItemPose(next) &&
            p.ItemPoint>=0 && next.ItemPoint==p.ItemPoint ? next : p;
        [System.Text.Json.Serialization.JsonIgnore] public readonly GrenadeTape Grenades = new();
        [System.Text.Json.Serialization.JsonIgnore] public HitTape Hits;
        [System.Text.Json.Serialization.JsonIgnore] public List<Shot> Shots = new List<Shot>();
    }

    internal sealed class Actor
    {
        public string Name = "", Side = "";
        public int Level;
        public CharacterRig Rig;
    }

    internal sealed class Gear
    {
        public string Slot = "", Name = "", Template = "", Details = "";
        public int Width, Height, Grid = -1, X, Y, Special = -1;
        public bool Rotated;
        public List<GearGrid> Grids;
        public int Count = 1, ModelId = -1;
        public List<Gear> Children = new List<Gear>();
    }

    internal sealed class GearGrid
    {
        public int Width, Height;
    }

    internal sealed class Kill
    {
        public string Name = "", Side = "", BodyPart = "", Weapon = "", Ammo = "";
        public string WeaponId, AmmoId;
        public int Level;
        public float Distance, Time;
    }

    internal enum ImpactKind : byte { Legacy, Miss, Dust, Concrete, Metal, Wood, Glass, Water, Body }

    internal sealed class Shot
    {
        [System.Text.Json.Serialization.JsonIgnore] internal float NextShotDelay;
        public int Actor = -1;
        public float Time;
        public Vector3[] Points;
        public bool Secondary;
        public ImpactKind Surface;
        public int MaterialId=-1;
        public float ImpactTime;
        public Vector3 Impact,Normal;
    }

    internal sealed class Frame
    {
        public float Time;
        public List<Pose> Poses = new List<Pose>();
    }

    internal sealed class Pose
    {
        public int Actor;
        public bool Alive, HandsBusy;
        public float Stance = -1;
        public bool Prone, Sprint, Imitation;
        public MotionFrame Motion;
        public float Fov = 60f;
        public Vector3 Position, Eye;
        public Quaternion Rotation, Look;
        public Vector3[] Joints;
        public int ModelId = -1;
        public Vector3[] BonePositions;
        public Quaternion[] BoneRotations;
        internal int ItemPoint => Anchor(FilmRig.Prop,out _) ? FilmRig.Prop :
            Anchor(FilmRig.Mesh,out _) ? FilmRig.Mesh : Anchor(FilmRig.Root,out _) ? FilmRig.Root : -1;
        internal bool Contact(Pose next,float t,out ItemAnchor start,out ItemAnchor end)
        {
            start=end=default;
            if(!Alive || Motion is not {Imitation:false} input)return false;
            bool same=next is {Alive:true,Motion.Imitation:false} && next.Actor==Actor && next.ModelId==ModelId;
            bool from=input.Blocked && (t<1 || !same);
            bool to=same && t>0 && next.Motion.Blocked;
            if((!from && !to) || !Anchor(FilmRig.Mesh,out start))return false;
            if(same && next.Anchor(FilmRig.Mesh,out end))return true;
            end=start;
            return from;
        }
        internal static Vector3 HoldItem(Vector3 center,Vector3 left,Vector3 right)
        {
            static System.Numerics.Vector3 V(Vector3 p)=>new(p.x,p.y,p.z);
            var l=V(left);
            var r=V(right);
            var c=V(center);
            var palm=(c-l).LengthSquared()<(c-r).LengthSquared() ? l : r;
            float distance=(c-palm).Length();
            if(distance<=.09f)return center;
            var point=distance>.5f ? (l+r)*.5f : palm+(c-palm)*(.09f/distance);
            return new Vector3{x=point.X,y=point.Y,z=point.Z};
        }

        public bool Anchor(int index,out ItemAnchor value)
        {
            value=default;
            if (Motion!=null)
            {
                var anchor=index==FilmRig.Mesh ? Motion.Weapon : index==FilmRig.Prop ? Motion.Prop : null;
                if (!anchor.HasValue) return false;
                value=anchor.Value;
            }
            else
            {
                if (BonePositions==null || BoneRotations==null || index<0 ||
                    index>=BonePositions.Length || index>=BoneRotations.Length) return false;
                value=new ItemAnchor(BonePositions[index],BoneRotations[index]);
            }
            var p=value.Position;
            float x=p.x-Position.x, y=p.y-Position.y, z=p.z-Position.z;
            var q=value.Rotation;
            return x*x+y*y+z*z is >.000001f and <16 && q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w is >.99f and <1.01f;
        }
    }
}
