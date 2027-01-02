using System.Collections.Generic;
using EFT;
using EFT.CameraControl;
using EFT.InventoryLogic;
using UnityEngine;

namespace RaidReplay
{
    internal sealed partial class RaidCapture
    {
        private sealed class Rig
        {
            public int Index;
            public Player Player;
            public Player.AbstractHandsController Hands;
            public Item Held;
            public bool UsingConsumable;
            public bool Dead;
            private Transform leftCalf, rightCalf, leftFoot, rightFoot;
            private readonly List<Item> worn = new List<Item>(48);
            private float nextCheck;
            private bool actionWarning;
            private bool motionWarning;
            public readonly ItemCommands Commands=new();
            readonly AnimatorReader bodyReader=new(false), handsReader=new(true);
            Vector3 lastPosition;
            float lastTime=-1;
            bool inputWarning;
            bool overlapWarning;

            public bool EquipmentChanged(Player player, float now, bool refresh)
            {
                if (!refresh && now < nextCheck) return false;
                // Stagger the first poll of bots that spawned together.
                nextCheck = now + (worn.Count == 0 ? .5f + Index % 13 / 26f : 1f);
                var equipment = player.Profile.Inventory?.Equipment;
                if (equipment == null) return false;
                int n = 0;
                bool changed = false;
                for (int i = 0; i < 4; i++)
                    CheckSlot(equipment.GetSlot((EquipmentSlot)i), ref n, ref changed, 0);
                foreach (var slot in InventoryEquipment.AllVisualSlotNames)
                    CheckSlot(equipment.GetSlot(slot), ref n, ref changed, 0);
                if (worn.Count > n)
                {
                    worn.RemoveRange(n, worn.Count - n);
                    changed = true;
                }
                return changed;
            }

            // A mounted device or sight can change without replacing the helmet
            // or gun. Ignore grids (bag contents) and individual cartridges.
            private void CheckSlot(Slot slot, ref int index, ref bool changed, int depth)
            {
                var item = slot?.ContainedItem;
                if (item?.TryCast<Ammo>() != null) item = null;
                if (index >= worn.Count) { worn.Add(item); changed = true; }
                else if (!GameThread.Same(worn[index], item)) { worn[index] = item; changed = true; }
                index++;
                if (depth >= 12 || item?.TryCast<CompoundItem>() is not { } parent || parent.Slots == null) return;
                foreach (var child in parent.Slots) CheckSlot(child, ref index, ref changed, depth + 1);
            }

            public void Bind(Player player)
            {
                Commands.Clear();
                Player = player;
                bodyReader.Reset();
                handsReader.Reset();
                lastTime=-1;
                leftCalf=rightCalf=leftFoot=rightFoot=null;
                var b = player.PlayerBones;
                // The exact calf and foot are not exposed by PlayerBones. Cache
                // the matching leg transforms once, outside the sampling loop.
                var pelvis = b.Pelvis?.Original;
                if (!pelvis) return;
                foreach (var t in pelvis.GetComponentsInChildren<Transform>(true))
                {
                    switch (t.name)
                    {
                        case "Base HumanLCalf": case "HumanLCalf": leftCalf = t; break;
                        case "Base HumanRCalf": case "HumanRCalf": rightCalf = t; break;
                        case "Base HumanLFoot": case "HumanLFoot": leftFoot = t; break;
                        case "Base HumanRFoot": case "HumanRFoot": rightFoot = t; break;
                    }
                    if (leftCalf && rightCalf && leftFoot && rightFoot) break;
                }
            }

            private static Vector3 Point(BifacialTransform t, Vector3 fallback)
            {
                if (t == null || (!t.Original && !t.UseImitation)) return fallback;
                var p = t.position;
                return (p - fallback).sqrMagnitude <= 9f ? p : fallback;
            }

            private static Vector3 Point(Transform t, Vector3 fallback)
            {
                if (!t) return fallback;
                Vector3 p = t.position;
                // A culled bot can use an imitated skeleton while its render
                // bones are still at the last visible position.
                return (p - fallback).sqrMagnitude <= 2.25f ? p : fallback;
            }

            private static Vector3 Point(Transform[] pair, int hand, Vector3 fallback) =>
                pair != null && pair.Length > hand ? Point(pair[hand], fallback) : fallback;

            // A capture with no clock is an exact hit/death snapshot. It must
            // never disturb the controller history of the regular samples.
            public Pose Read(Player player, bool local, float time=-1)
            {
                var b = player.PlayerBones;
                Vector3 origin = player.Position;
                Quaternion rotation = b.BodyTransform.rotation;
                Vector3 forward = rotation * Vector3.forward;
                Vector3 right = rotation * Vector3.right;
                Vector3 look = player.MovementContext == null ? forward : player.LookDirection;
                if (look.sqrMagnitude < 0.0001f) look = forward;
                var j = new Vector3[18];
                j[0] = Point(b.Head, origin + Vector3.up * 1.65f);
                j[3] = Point(b.Pelvis, origin + Vector3.up * .94f);
                j[2] = Point(b.Ribcage, Vector3.Lerp(j[3], j[0], .6f));
                j[1] = Point(b.Neck, Vector3.Lerp(j[2], j[0], .55f));
                j[16] = Point(b.WeaponRoot, j[2] + look * .22f);
                j[17] = Point(b.Fireport, j[16] + look * .5f);
                bool controls = time>=0 && !Dead;
                // Food, drinks and medicine are rendered as props. Save the
                // corresponding hand and finger pose on the very same tick.
                if(!controls || UsingConsumable)
                {
                j[4] = Point(b.Upperarms, 0, j[1] - right * .19f);
                j[6] = Point(b.LeftPalm, j[16] + look * .22f);
                j[5] = Point(b.Forearms, 0, (j[4] + j[6]) * .5f - Vector3.up * .15f);
                j[7] = Point(b.Upperarms, 1, j[1] + right * .19f);
                j[9] = Point(b.RightPalm, j[16]);
                j[8] = Point(b.Forearms, 1, (j[7] + j[9]) * .5f - Vector3.up * .15f);
                j[10] = Point(b.LeftThigh1, j[3] - right * .1f);
                j[13] = Point(b.RightThigh1, j[3] + right * .1f);
                j[12] = Point(leftFoot, origin - right * .11f + Vector3.up * .08f);
                j[15] = Point(rightFoot, origin + right * .11f + Vector3.up * .08f);
                j[11] = Point(leftCalf, Point(b.LeftThigh2, (j[10] + j[12]) * .5f));
                j[14] = Point(rightCalf, Point(b.RightThigh2, (j[13] + j[15]) * .5f));
                }

                var pose = new Pose
                {
                    Actor = Index, Alive = !Dead, Position = origin, Rotation = rotation, Joints = j,
                    Eye = j[0] + look * .1f + Vector3.up * .055f,
                    Look = look.sqrMagnitude > .0001f ? Quaternion.LookRotation(look) : rotation
                };
                // These come from movement state even when EFT stops evaluating the mesh.
                if (!Dead && !motionWarning)
                {
                    try
                    {
                        pose.Prone = player.IsInPronePose;
                        pose.Sprint = player.IsSprintEnabled;
                        pose.Imitation = b.Pelvis?.UseImitation == true;
                        pose.Stance = Mathf.Clamp01(player.PoseLevel);
                    }
                    catch (System.Exception e)
                    {
                        motionWarning = true;
                        Plugin.Log.LogWarning("Состояние движения • " + Index, e);
                    }
                }
                if(!Dead && !actionWarning)
                {
                    try
                    {
                        pose.HandsBusy=UsingConsumable;
                        var hands=player.HandsController?.TryCast<Player.FirearmController>();
                        if(hands!=null) pose.HandsBusy=hands.IsInReloadOperation() || hands.IsInInteraction();
                    }
                    catch(System.Exception e)
                    {
                        actionWarning=true;
                        Plugin.Log.LogWarning("Состояние рук • "+Index, e);
                    }
                }
                if (local)
                {
                    var camera = CameraManager.Instance?.Camera;
                    if (camera)
                    {
                        var t = camera.transform;
                        t.GetPositionAndRotation(out pose.Eye, out pose.Look);
                        pose.Fov = camera.fieldOfView;
                    }
                }
                if (controls && (!UsingConsumable || pose.Imitation))
                {
                    try { pose.Motion=ReadControls(player,pose,time); }
                    catch(System.Exception e)
                    {
                        if(!inputWarning)Plugin.Log.LogWarning("Запись исходной позы вместо параметров движения",e);
                        inputWarning=true;
                        return Read(player,local);
                    }
                    lastPosition=origin;
                    lastTime=time;
                }
                return pose;
            }

            MotionFrame ReadControls(Player player,Pose p,float time)
            {
                var context=player.MovementContext;
                var f=new MotionFrame { Commands=true, Bot=player.IsAI, Imitation=p.Imitation };
                f.Set(Switch.Prone,p.Prone);
                f.Set(Switch.Sprint,p.Sprint);
                f[Axis.Level]=p.Stance>=0 ? p.Stance:1;
                LegacyMotion.Look(f,p.Rotation,p.Look);
                if(context!=null)
                {
                    f[Axis.Tilt]=context.SmoothedTilt;
                    f[Axis.BlindFireFloat]=context.BlindFire;
                    f.Set(Switch.LeftStance,context.LeftStanceEnabled);
                    f.Set(Switch.IsGrounded,context.IsGrounded);
                    var state=context.CurrentState?.Name ?? EPlayerState.None;
                    f.Set(Switch.IsJumping,state==EPlayerState.Jump);
                    f.Set(Switch.FallingDown,state==EPlayerState.FallDown);
                    f.Set(Switch.Landing,state==EPlayerState.JumpLanding);
                    f.Set(Switch.IsVaulting,state is EPlayerState.ClimbOver or EPlayerState.ClimbUp);
                }
                var gun=player.HandsController?.TryCast<Player.FirearmController>();
                if(gun!=null)f.Set(Switch.isAiming,gun.IsAiming);
                // While the render skeleton is culled the movement context
                // and trajectory remain current even if the layer clocks stop.
                bool live=(!p.Imitation || Plugin.Distant.Value) && bodyReader.Read(player.BodyAnimatorCommon,f.Body,weightsOnly:true);
                if(!live || p.Imitation)
                {
                    float dt=time-lastTime;
                    var velocity=lastTime>=0 && dt is >.0001f and <=.25f ?
                        (p.Position-lastPosition)/dt : context?.Velocity ?? Vector3.zero;
                    var local=Quaternion.Inverse(p.Rotation)*velocity;
                    f.Set(Switch.Prone,p.Prone);
                    f.Set(Switch.Sprint,p.Sprint);
                    LegacyMotion.Movement(f,new System.Numerics.Vector3(local.x,local.y,local.z));
                    LegacyMotion.Look(f,p.Rotation,p.Look);
                    if(p.Stance>=0) f[Axis.Level]=p.Stance;
                    f.Body.Layers=System.Array.Empty<LayerSample>();
                }
                if(gun!=null && !p.Imitation && !overlapWarning)
                {
                    try { f.RecordOverlap(gun.IsOverlap,gun.OverlapValue); }
                    catch(System.Exception e)
                    {
                        overlapWarning=true;
                        Plugin.Log.LogWarning("Упор оружия • "+Index,e);
                    }
                }
                if(Hands && Held!=null)
                {
                    var arms=player.ArmsAnimatorCommon;
                    var input=new AnimatorInput(true);
                    bool listen=Commands.Bind(arms);
                    if(handsReader.Read(arms,input,weightsOnly:listen))
                    {
                        f.Hands=input;
                        f.Commands=listen;
                        if(listen)Commands.Sample(f);
                    }
                }
                else Commands.Clear();
                for(int i=0;i<f.Body.Values.Length;i++)
                    if(!float.IsFinite(f.Body.Values[i]))f.Body.Values[i]=0;
                return f;
            }
        }
    }
}
