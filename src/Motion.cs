using System;
using UnityEngine;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace RaidReplay
{
    // Unknown is reserved for old archives. Paths are never taken from disk metadata.
    internal enum CharacterRig : byte { Unknown, Player, Bot, Tagilla, Boar, Classic }

    internal static class CharacterControllers
    {
        internal static CharacterRig Select(string name,bool bot)
        {
            if(name!=null)
            {
                if(name.StartsWith("TagillaBotAnimController",StringComparison.OrdinalIgnoreCase))return CharacterRig.Tagilla;
                if(name.StartsWith("BoarBotAnimController",StringComparison.OrdinalIgnoreCase))return CharacterRig.Boar;
                if(name.StartsWith("BaseBotAnimController",StringComparison.OrdinalIgnoreCase))return CharacterRig.Bot;
                if(name.StartsWith("PlayerAnimController",StringComparison.OrdinalIgnoreCase))return CharacterRig.Player;
                if(name.StartsWith("Player_anim_controller",StringComparison.OrdinalIgnoreCase))return CharacterRig.Classic;
            }
            return bot ? CharacterRig.Bot : CharacterRig.Player;
        }
        internal static string Name(CharacterRig rig)=>rig switch
        {
            CharacterRig.Bot=>"BaseBotAnimController", CharacterRig.Boar=>"BoarBotAnimController",
            CharacterRig.Tagilla=>"TagillaBotAnimController", CharacterRig.Classic=>"Player_anim_controller",
            _=>"PlayerAnimController"
        };
        internal static string Asset(CharacterRig rig)=>"assets/content/characters/controllers/"+
            (rig==CharacterRig.Classic?"":"animationcontrollers/")+Name(rig).ToLowerInvariant();
    }

    // Stable storage IDs, independent of the order of the parameters and layers
    // in the player's, bot's and held item's controllers. Append only.
    internal enum Axis
    {
        Direct_X, Direct_Y, Speed, SprintSpeed, Level, Aim_angle, DeltaRotation, Tilt,
        Direct, RotateSpeed, SprintInertia, InertFloat, SidestepFloat, BlindFireFloat,
        WeaponTypeFloat, ReloadFloat, FallingDownFloat, WeapSizeModifier, ThirdPersonFloat,
        WeaponOverlapFloat, SpeedDraw, SpeedFix, SpeedReload, SwingSpeed, SidebackSpeed,
        TransitionMultiplier, BlindFire, VaultingHeight, VaultingLength, AbsoluteForwardVelocity,
        OverObstacleHeight, Vaulting_speed, LeftHandItemIdFloat, RemoveLeftHandSpeed,
        LeftStanceFloat, Count
    }

    [Flags]
    internal enum Switch : uint
    {
        Inert=1, Sprint=2, Prone=4, ProneReload=8, IsGrounded=16, IsJumping=32,
        FallingDown=64, Landing=128, isAiming=256, LeftStance=512, IsVaulting=1024,
        DoVault=2048, DoClimb=4096, Kick=8192, KickSucceed=16384, Loot=32768,
        Pickup=65536, Interact=1<<17, Approached=1<<18, Stationary=1<<19,
        IsInteraction=1<<20, Inventory=1<<21, InventoryOperation=1<<22, Stairs=1<<23,
        ProneBipodsOn=1<<24, UseLeftHand=1<<25, ThirdPerson=1<<26, BtrItemUse=1<<27,
        BoarWeaponPkm=1<<28, ForceLeftStanceInOneFrame=1<<29
    }

    internal static class AnimatorNames
    {
        internal static readonly string[] Integers = { "WeaponType","Step","WeaponOverlap","FirstAction",
            "StationaryType","InteractionIndex","LeftHandItemIdInt" };
        internal static readonly string[] Layers = { "Base Layer","Weapon","UtilityOperation","Sync_SprintHands",
            "Sprint_ReloadHandsTrans","Additive_Aiming","Additive_PelvisOffsetOnLeaning",
            "Additive_FullBody","Additive_ISaim","Additive_BodyTurningOnMove","LS","Additive_FP_Offsets",
            "Btr","InteractionsLayer","Bipods","Intro_anim","PelvisPadLimiter",
            "TagillaSyncLayerForRegularOperations","TagillaOverride","BoarOrverride","Cultist","BoarOverride" };
        // EFT 48982 uses different parameter types and different layer orders
        // across held items. Preserve even the spellings used by a single rig.
        internal static readonly string[] HandLayers = { "Hands","Selector","Hammer","Malfunction",
            "Catch","Stock","Belt","Ammo","Release","Cylinder","Leveling","Sight","LeftHand","Levering","Slector","Door" };
        internal static readonly string[] HandFloats = { "SpeedDraw","SpeedReload","SpeedFix","GripWeight",
            "ShoulderReach","LeftHandProgress","AmmoInMag","AmmoInChamber","FireMode","WeaponLevel",
            "RelTypeOld","RelTypeNew","GestureIndex","RadioCommand","IdleVar","LauncherID","ThirdPerson",
            "UnderMod","CharacterID","StockAnimationIndex","Deflected","SwingSpeed","ShellsInWeapon",
            "IdlePosition","UniqueAnimationModIdFloat","Aim_angle","AmmoInShell","CamoraIndex",
            "CamoraIndexWithShellForRemove","CamoraIndexForLoadAmmo","CamoraFireIndex","DoubleActionFireModeFloat",
            "AmmoCountForRemove","CamoraIndexForRemoveAmmo","ChamberIndex","SightingRange","ChamberIndexWithShell",
            "IsAimingFloat","EmptyLinksCount","MagInWeaponFloat","PrevIsAimingFloatState","UseTimeMultiplier" };
        internal static readonly string[] HandIntegers = { "LActionIndex","MalfType","Malfunction","PlayerState",
            "FireVar","ThirdAction","UniqueAnimationModId","GrenadeFire","GrenadeAltFire","AnimationVariant",
            "ActionIndex","UniqueLauncherID","UniqueHandguardID","UniqueAuxiliaryID","UniqueStockID","Random" };
        internal static readonly string[] HandBools = { "Active","Armed","Idle","Fire","AltFire","QuickFire",
            "BoltCatch","MagInWeapon","CanReload","Inventory","LoadOne","Grip","MagSwap","UseLeftHand",
            "Patrol","Rechamber","MalfunctionRepair","FastHide","LauncherReady","Discharge","ModSet",
            "DelAmmoChamber","ShellEject","AddAmmoInChamber","OnBoltCatch","OffBoltCatch","DelAmmoFromMag",
            "MagOut","MagIn","MisfireSlideUnknown","StockFolded","Arm","Disarm","SetFiremode0","SetFiremode1",
            "Hvat","Jam","Misfire","AddAmmoInMag","MagFull","Bipod","BoltActionReload","IsExternalMag",
            "NextLimb","IncompatibleAmmo","MisfireOff","RollCylinder","DoubleActionFireMode",
            "DischargeWaitForObserver","MasteringReloadAborted","ResetLeftHand","Sprint","FiremodeSprint",
            "RollToZeroCamora" };
        // Stable bit positions in the action track. Only send commands declared
        // as triggers by the equipped item's own controller.
        internal static readonly string[] HandTriggers = {
            "Reload","ReloadFast","CheckAmmo","CheckChamber","Look","FiremodeSwitch",
            "FiremodeCheck","MagInFromInv","MagOutFromInv","MagSwapEnd","FiringBullet",
            "ModSwitch","StockSwitch","HandReady","Gesture","IdleTime","Radio","GoMele",
            "Butterfingers","HammerArmed","AimingIn","AimingOut"
        };
        internal static readonly int FlagCount=Enum.GetValues<Switch>().Length;
        internal static readonly int HandView=Array.IndexOf(HandFloats,"ThirdPerson");
        internal static readonly int WeaponLayer=Array.IndexOf(Layers,"Weapon");
        internal static readonly int Overlap=Array.IndexOf(Integers,"WeaponOverlap");
    }

    // Command tracks use only the layer weights. Keep the clocks for
    // older recordings and controllers without trigger notifications.
    internal readonly record struct LayerSample(byte Id, int State, float Phase, float Weight,
        int Next=0, float NextPhase=0, float Mix=0)
    {
        internal LayerSample Blend(LayerSample b,float t)
        {
            if (t>=1) return b;
            if (t<=0 || Id!=b.Id) return this;
            float Lerp(float a,float z) => a+(z-a)*t;
            float Time(float a,float z) => z>=a && z-a<=1 ? Lerp(a,z) :
                a is >.7f and <=1 && z is >=0 and <.3f ? Lerp(a,z+1)%1 : a;
            float weight=Lerp(Weight,b.Weight);
            if (Next!=0 && Next==b.State && State!=b.State)
                return this with {Weight=weight,NextPhase=Time(NextPhase,b.Phase),Mix=Lerp(Mix,1)};
            if (State!=b.State) return this with {Weight=weight};
            bool same=Next!=0 && Next==b.Next;
            return this with {Phase=Time(Phase,b.Phase), Weight=weight,
                NextPhase=same ? Time(NextPhase,b.NextPhase) : NextPhase, Mix=same ? Lerp(Mix,b.Mix) : Mix};
        }
    }

    internal sealed class AnimatorInput
    {
        internal readonly float[] Values;
        internal readonly int[] Integers;
        internal ulong Flags;
        internal float Rate=1;
        internal LayerSample[] Layers=Array.Empty<LayerSample>();
        internal AnimatorInput(bool hands)
        {
            Values=new float[hands ? AnimatorNames.HandFloats.Length : (int)Axis.Count];
            Integers=new int[hands ? AnimatorNames.HandIntegers.Length : AnimatorNames.Integers.Length];
        }
        internal LayerSample Sample(int i,AnimatorInput next,float fraction)
        {
            var a=Layers[i];
            if (next==null || fraction<=0) return a;
            if (i<next.Layers.Length && next.Layers[i].Id==a.Id) return a.Blend(next.Layers[i],fraction);
            foreach (var b in next.Layers) if (b.Id==a.Id) return a.Blend(b,fraction);
            return a;
        }
    }

    internal readonly record struct MotionSample(float Time, MotionFrame Motion);

    internal readonly record struct ItemAnchor(Vector3 Position,Quaternion Rotation);

    internal sealed class MotionFrame
    {
        public readonly AnimatorInput Body=new(false);
        public AnimatorInput Hands;
        public bool Bot, Imitation;
        public bool Commands, HandsIdle;
        public uint Triggers, Resets;
        public ItemAnchor? Weapon, Prop;
        public float this[Axis a] { get=>Body.Values[(int)a]; set=>Body.Values[(int)a]=value; }
        public bool Has(Switch f)=>(Body.Flags&(uint)f)!=0;
        internal bool Blocked=>Body.Integers[AnimatorNames.Overlap]>0 || this[Axis.WeaponOverlapFloat]>0;
        internal static float ContactDegrees(float pressure,float dip)
        {
            if(!(pressure>0) || !(Math.Abs(dip)<70f))return 0;
            return Math.Clamp(pressure*70f-dip,0f,65f);
        }
        internal void RecordOverlap(bool blocked,float strength)
        {
            // The procedural offset may be present even when the body Animator
            // has not set either overlap parameter (in particular in first person).
            if(!blocked && !(strength>0 && float.IsFinite(strength)))return;
            Body.Integers[AnimatorNames.Overlap]=1;
            if(strength>0 && float.IsFinite(strength))
                this[Axis.WeaponOverlapFloat]=Math.Min(strength,1f);
        }
        public void Set(Switch f,bool enabled) => Body.Flags=enabled ? Body.Flags|(ulong)f : Body.Flags&~(ulong)f;

        public MotionFrame()
        {
            this[Axis.Level]=this[Axis.TransitionMultiplier]=this[Axis.SidebackSpeed]=1;
            this[Axis.SpeedDraw]=this[Axis.SpeedReload]=this[Axis.VaultingLength]=this[Axis.Vaulting_speed]=1;
            this[Axis.RemoveLeftHandSpeed]=1;
            Set(Switch.IsGrounded,true);
            Set(Switch.BoarWeaponPkm,true);
        }
    }

    // Controller time is derived exclusively from the tape, never Unity's frame
    // rate. A scrub or discontinuity must not advance through intervening events.
    internal readonly record struct AnimationStep(bool Seek,int Count,float Delta)
    {
        internal static AnimationStep Between(float previous,float now,bool discontinuity)
        {
            float dt=now-previous;
            if (discontinuity || !float.IsFinite(dt) || dt<0 || dt>.25f) return new(true,0,0);
            if (dt==0) return new(false,0,0);
            int count=Math.Clamp((int)MathF.Ceiling(dt*60),1,15);
            return new(false,count,dt/count);
        }
    }

    internal static class MotionSync
    {
        // The native controller normally advances without seeking. Correct a
        // missed trigger, a changed model or a large clock error, not tiny
        // variations in movement speed between two recorded samples.
        internal static bool Correct(in LayerSample recorded,int state,float phase,int next,bool seek)
        {
            if(recorded.State==0 || recorded.Weight<=0)return false;
            if(seek || !float.IsFinite(phase))return true;
            if(recorded.State!=state)return recorded.State!=next && (recorded.Next==0 || recorded.Next!=state);
            if(recorded.Next!=0 && recorded.Next!=next)return true;
            return MathF.Abs(recorded.Phase-phase)>.14f && next==0;
        }

        // Only used to enter an old recording or a culled bot in the middle
        // of a movement. Subsequent transitions belong to the controller.
        internal static string Entry(MotionFrame f)
        {
            bool moving=f.Has(Switch.Inert);
            if(f.Has(Switch.Prone))return moving?"Base Layer.Prone.Prone":"Base Layer.Prone.Prone_Idle_Aim";
            if(f.Has(Switch.IsJumping))return "Base Layer.JUMP.Jump_Move";
            if(f.Has(Switch.Sprint))return "Base Layer.StateMachine_Sprint.Sprint";
            return moving?"Base Layer.StateMachine_Move.MOVE":"Base Layer.Stand.Idle_Aim";
        }
    }

    // Recordings from 1.x/2.0 have no Animator channels. Infer only the
    // inputs of EFT's blend trees. The controller still chooses the animation.
    internal static class LegacyMotion
    {
        static V Vec(Vector3 v)=>new(v.x,v.y,v.z);
        static Q Rot(Quaternion q)=>new(q.x,q.y,q.z,q.w);
        static float Deg(float x)=>x*(180/MathF.PI);
        static float Limit(float v,float max)=>Math.Clamp(v,-max,max);
        static bool Valid(Pose p,int index,out V v)
        {
            v=default;
            if(p.BonePositions==null || index>=p.BonePositions.Length)return false;
            v=Vec(p.BonePositions[index])-Vec(p.Position);
            return v.LengthSquared() is >.000001f and <16;
        }
        internal static void Movement(MotionFrame f,V local)
        {
            float speed=MathF.Sqrt(local.X*local.X+local.Z*local.Z);
            bool moving=speed is >.12f and <=12;
            f.Set(Switch.Inert,moving);
            f[Axis.InertFloat]=moving ? 1:0;
            float magnitude=moving ? Math.Max(Math.Abs(local.X),Math.Abs(local.Z)) : 1;
            f[Axis.Direct_X]=moving ? local.X/magnitude : 0;
            f[Axis.Direct_Y]=moving ? local.Z/magnitude : 0;
            // The centre of the MOVE blend tree is indexed L/F/R/B, not in degrees.
            f[Axis.Direct]=!moving ? 0 : Math.Abs(local.X)>Math.Abs(local.Z) ?
                (local.X<0 ? 0:2) : (local.Z>=0 ? 1:3);
            f[Axis.Speed]=moving ? Math.Clamp((speed-1.6f)/1.76f,0,1) : 0;
            f[Axis.SprintSpeed]=moving ? Math.Clamp((speed-4.5f)/1.7f,0,2):0;
            f[Axis.AbsoluteForwardVelocity]=moving ? MathF.Abs(local.Z):0;
            f.Set(Switch.Sprint,moving && local.Z>0 && !f.Has(Switch.Prone) && (speed>=4.2f || f.Has(Switch.Sprint)));
        }
        internal static void Look(MotionFrame f,Quaternion rotation,Quaternion look)
        {
            var relative=V.Transform(V.UnitZ,Q.Conjugate(Rot(rotation))*Rot(look));
            f[Axis.Aim_angle]=-Deg(MathF.Asin(Limit(relative.Y,1)));
            f[Axis.DeltaRotation]=Limit(Deg(MathF.Atan2(relative.X,relative.Z)),90);
        }
        public static MotionFrame From(Pose a,Pose b,float seconds,bool bot)
        {
            var f=new MotionFrame{Bot=bot,Imitation=a.Imitation};
            var inv=Q.Conjugate(Rot(a.Rotation));
            bool hip=Valid(a,0,out var pelvis),head=Valid(a,6,out var top);
            f.Set(Switch.Prone,a.Prone || a.Stance<0 && head && top.Y<.8f);
            f.Set(Switch.Sprint,a.Sprint);
            f.Set(Switch.ProneReload,a.HandsBusy && f.Has(Switch.Prone));
            f[Axis.Level]=a.Stance>=0 ? a.Stance : hip ? Math.Clamp((pelvis.Y-.6f)/.34f,0,1) : 1;
            f[Axis.ReloadFloat]=a.HandsBusy ? 1 : 0;
            Look(f,a.Rotation,a.Look);
            if(hip && head && !f.Has(Switch.Prone))
            {
                var spine=V.Transform(top-pelvis,inv);
                f[Axis.Tilt]=Limit(spine.X*14,5);
            }
            V velocity=default;
            if (b!=null && b.Alive && seconds is >.0001f and <=.25f)
                velocity=(Vec(b.Position)-Vec(a.Position))/seconds;
            if (velocity.LengthSquared()>144) velocity=default;
            Movement(f,V.Transform(velocity,inv));
            if (!f.Has(Switch.Prone) && Valid(a,16,out var left) && Valid(a,27,out var right) &&
                Math.Min(left.Y,right.Y)>.26f && MathF.Abs(velocity.Y)>.5f)
            {
                f.Set(Switch.IsGrounded,false);
                f.Set(Switch.IsJumping,velocity.Y>0);
                f.Set(Switch.FallingDown,velocity.Y<0);
            }
            return f;
        }
    }
}
