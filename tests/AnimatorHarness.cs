// An isolated executable compiled against the production adapter sources.
// These doubles record commands. No game, renderer or animation is simulated.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using K=UnityEngine.AnimatorControllerParameterType;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace UnityEngine
{
    internal struct Vector3
    {
        public float x,y,z;
        public static implicit operator V(Vector3 v)=>new(v.x,v.y,v.z);
        public static implicit operator Vector3(V v)=>new(){x=v.X,y=v.Y,z=v.Z};
        public static Vector3 operator +(Vector3 a,Vector3 b)=>(V)a+(V)b;
        public static Vector3 operator -(Vector3 a,Vector3 b)=>(V)a-(V)b;
    }
    internal struct Quaternion
    {
        public float x,y,z,w;
        public static implicit operator Q(Quaternion q)=>new(q.x,q.y,q.z,q.w);
        public static implicit operator Quaternion(Q q)=>new(){x=q.X,y=q.Y,z=q.Z,w=q.W};
        public static Quaternion Inverse(Quaternion q)=>Q.Inverse(q);
        public static Quaternion operator *(Quaternion a,Quaternion b)=>(Q)a*(Q)b;
        public static Vector3 operator *(Quaternion q,Vector3 v)=>V.Transform(v,q);
    }
    internal sealed class Transform
    {
        public static implicit operator bool(Transform value)=>value!=null;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 position=>localPosition;
        public Quaternion rotation=>localRotation;
        public void SetPositionAndRotation(Vector3 p,Quaternion q){localPosition=p;localRotation=q;}
    }
    internal enum AnimatorControllerParameterType {Float=1,Int=3,Bool=4,Trigger=9}
    internal enum AnimatorCullingMode {AlwaysAnimate,CullCompletely}
    internal readonly record struct Parameter(int nameHash,K type);
    internal readonly record struct State(int fullPathHash,float normalizedTime,int shortNameHash=0);
    internal sealed class RuntimeAnimatorController
    {
        public string name;
        public string[] layers;
        public Parameter[] fields;
        public HashSet<int> states=new();
        public static implicit operator bool(RuntimeAnimatorController value)=>value!=null;
    }

    internal sealed class Animator : IAnimator
    {
        static readonly Dictionary<string,int> ids=new();
        static int next;
        public static int StringToHash(string name)
        {
            if(!ids.TryGetValue(name,out var id))ids.Add(name,id=ids.Count+1);
            return id;
        }
        public static implicit operator bool(Animator value)=>value!=null;
        public readonly AnimationSystem.UnityAnimatorWrapper wrapper=new();
        public T TryCast<T>() where T:class=>wrapper as T;
        public readonly IntPtr Pointer=new(++next);
        public AnimatorCullingMode cullingMode=AnimatorCullingMode.CullCompletely;
        public bool enabled,applyRootMotion=true,fireEvents=true;
        public bool noStates,noRate,noTransitions,noRebind,noParameters,throwOnUpdate;
        public float speed { get; set; }=1.5f;
        float IAnimator.speed=>noRate?throw new NotSupportedException():speed;
        public RuntimeAnimatorController runtimeAnimatorController;
        public int layerCount=>runtimeAnimatorController.layers.Length;
        public int parameterCount=>runtimeAnimatorController.fields.Length;
        public Parameter[] parameters=>noParameters?throw new NotSupportedException():runtimeAnimatorController.fields;
        public string GetLayerName(int i)=>runtimeAnimatorController.layers[i];
        public K GetParameterType(int i)=>runtimeAnimatorController.fields[i].type;
        public int GetParameterNameHash(int i)=>runtimeAnimatorController.fields[i].nameHash;
        public Dictionary<int,float> floats=new();
        public Dictionary<int,bool> bools=new();
        public Dictionary<int,int> ints=new();
        public float[] weights=new float[30];
        public State[] current=new State[30],future=new State[30];
        public float mix;
        public readonly List<(int hash,bool active,float time)> events=new();
        public void SetTrigger(int id)=>events.Add((id,true,elapsed));
        public void ResetTrigger(int id)=>events.Add((id,false,elapsed));
        public int plays,blends,rebinds,updates;
        public float elapsed;
        public bool InvalidState;
        public float GetFloat(int id)=>floats.GetValueOrDefault(id);
        public bool GetBool(int id)=>bools.GetValueOrDefault(id);
        public int GetInteger(int id)=>ints.GetValueOrDefault(id);
        public void SetFloat(int id,float value)=>floats[id]=value;
        public void SetBool(int id,bool value)=>bools[id]=value;
        public void SetInteger(int id,int value)=>ints[id]=value;
        public State GetCurrentAnimatorStateInfo(int layer)=>current[layer];
        public State GetNextAnimatorStateInfo(int layer)=>future[layer];
        public bool IsInTransition(int layer)=>future[layer].fullPathHash!=0;
        public float GetTransitionNormalizedTime(int layer)=>noTransitions ? throw new NotSupportedException():mix;
        public float GetLayerWeight(int layer)=>weights[layer];
        public void SetLayerWeight(int layer,float value)=>weights[layer]=value;
        public bool HasState(int layer,int id)=>noStates ? throw new NotSupportedException():runtimeAnimatorController.states.Contains(id);
        public void Rebind()
        {
            if(noRebind)throw new NotSupportedException();
            rebinds++;
            Array.Clear(current);
            Array.Clear(future);
            Array.Clear(weights);
        }
        public void Play(int id,int layer,float phase)
        {
            InvalidState|=!HasState(layer,id);
            plays++;
            current[layer]=new State(id,phase);
            future[layer]=default;
        }
        public void CrossFade(int id,float duration,int layer,float phase,float fraction)
        {
            InvalidState|=!HasState(layer,id);
            if(noTransitions)throw new NotSupportedException();
            blends++;
            future[layer]=new State(id,phase);
            mix=fraction;
        }
        public void Update(float delta)
        {
            if(throwOnUpdate)throw new InvalidOperationException("test");
            if(fireEvents || !enabled || applyRootMotion!=(GetLayerName(0)=="Base Layer") || !RaidReplay.GameLocomotion.owned.Contains(Pointer))
                throw new Exception("Unisolated update");
            if(delta>0)updates++;
            elapsed+=delta*speed;
        }
    }
}

internal interface IAnimator
{
    void SetInteger(int id,int value);
    void SetBool(int id,bool value);
    void SetFloat(int id,float value);
    void SetTrigger(int id);
    void ResetTrigger(int id);
    void SetLayerWeight(int layer,float weight);
    void Update(float delta);
    T TryCast<T>() where T:class;
    int layerCount{get;}
    int parameterCount{get;}
    float speed{get;}
    string GetLayerName(int index);
    int GetParameterNameHash(int index);
    K GetParameterType(int index);
    float GetFloat(int hash);
    bool GetBool(int hash);
    int GetInteger(int hash);
    State GetCurrentAnimatorStateInfo(int layer);
    State GetNextAnimatorStateInfo(int layer);
    bool IsInTransition(int layer);
    float GetTransitionNormalizedTime(int layer);
    float GetLayerWeight(int layer);
}

namespace FastAnimatorSystem
{
    internal sealed class FastAnimatorProcessor
    {
        public Action<int,bool> OnTriggerChanged;
    }
}

namespace AnimationSystem
{
    internal sealed class UnityAnimatorWrapper
    {
        public Action<int,bool> OnTriggerChanged;
        Animator target;
        internal static UnityAnimatorWrapper Create(Animator animator)=>new(){target=animator};
        internal T Cast<T>() where T:class=>target as T;
    }
}

namespace RaidReplay
{
    internal sealed class Pose
    {
        public Vector3 Position;
        public Vector3[] BonePositions;
        public Quaternion Rotation,Look;
        public bool Prone,HandsBusy,Sprint,Alive,Imitation;
        public float Stance;
    }
    internal static class GameThread
    {
        internal static bool Same(object a,object b)=>ReferenceEquals(a,b);
    }
    internal static class GameLocomotion
    {
        internal static readonly HashSet<IntPtr> owned=new();
        internal static void Attach(Animator animator)
        {
            if(!owned.Add(animator.Pointer))throw new Exception("Duplicate animator");
        }
        internal static void Detach(IntPtr ptr)
        {
            if(!owned.Remove(ptr))throw new Exception("Foreign animator");
        }
    }
    internal static class Plugin
    {
        internal static class Log
        {
            internal static readonly List<Exception> warnings=new();
            internal static void Note(string message){}
            internal static void LogWarning(string message,Exception exception)=>warnings.Add(exception);
        }
    }
}
