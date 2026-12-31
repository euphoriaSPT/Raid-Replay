using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Common.Attributes;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RaidReplay
{
    internal static partial class SceneIsolation
    {
        static readonly HashSet<int> indices=new HashSet<int>();
        static readonly HashSet<int> owned=new HashSet<int>();
        static Harmony scope;
        static int pending=-1;
        static IntPtr? previousStack;
        static int blockedInitializations;
        // Compare identity without keeping the game's stack alive or disposing it.
        static IntPtr GlobalStack => RenderStackInstance._instance?.Pointer ?? IntPtr.Zero;
        static readonly HashSet<string> messages=new HashSet<string>{"Awake","OnEnable","OnDisable","OnDestroy"};

        // SceneManager.sceneLoaded is too late to prevent LocationScene.Awake from
        // registering loot, triggers and interactive objects. Suppress those callbacks
        // just on the added location, including the matching destruction callbacks.
        static bool Permit(MonoBehaviour __instance)
        {
            if(scope==null || !__instance) return true;
            var go=__instance.gameObject;
            if(!go) return true;
            Scene s=go.scene;
            return !IsReplayScene(s.handle,s.buildIndex);
        }

        static bool IsReplayScene(int handle,int index) =>
            owned.Contains(handle) || (pending>=0 && index==pending);

        static bool PermitRenderInit(RenderStackController __instance)
        {
            if(Permit(__instance)) return true;
            blockedInitializations++;
            Plugin.Log.Note($"RenderStack | blocked Initialize scene={__instance.gameObject.scene.buildIndex}");
            return false;
        }

        static bool PermitEnvironmentInit(EnvironmentManagerBase __instance)
        {
            if(Permit(__instance)) return true;
            Plugin.Log.Note($"EnvironmentManager | blocked Init scene={__instance.gameObject.scene.buildIndex}");
            return false;
        }

        // Both Awake implementations share native bodies on 48982.
        // Gate their virtual calls before sceneLoaded instead.
        static MethodInfo ControllerMethod(Type type,string name)
        {
            var method=AccessTools.DeclaredMethod(type,name,Type.EmptyTypes);
            if(method==null || method.IsStatic || method.IsAbstract || method.ReturnType!=typeof(void) ||
                method.IsDefined(typeof(SharedBodyAttribute),false))
                throw new InvalidOperationException(Language.Pick("Не удалось изолировать ", "Cannot isolate ")+type.Name+"."+name);
            return method;
        }

        static HashSet<MethodBase> Collect(IEnumerable<int> planned)
        {
            var methods=new HashSet<MethodBase>();
            var visited=new HashSet<Type>();
            var selected = new HashSet<string> { typeof(LocationScene).AssemblyQualifiedName };
            foreach(int index in planned)
            {
                if(!SceneScripts.TryGetValue(index,out var scripts))
                    throw new InvalidOperationException(Language.Pick("Неизвестная сцена EFT ", "Unknown EFT scene ")+index);
                foreach(byte id in scripts) selected.Add(Components[id]);
            }
            foreach(var name in selected)
            {
                Type type=Type.GetType(name,throwOnError:true);
                while(type!=null && type!=typeof(MonoBehaviour) && typeof(MonoBehaviour).IsAssignableFrom(type) && visited.Add(type))
                {
                    if(!type.IsGenericType)
                    {
                        if(type==typeof(RenderStackController))
                        {
                            methods.Add(ControllerMethod(type,nameof(RenderStackController.Initialize)));
                            methods.Add(ControllerMethod(type,nameof(RenderStackController.Deinitialize)));
                        }
                        // Never subscribe replay trigger groups to the live player tick.
                        if(type==typeof(EFT.EnvironmentEffect.EnvironmentManager) || type==typeof(EnvironmentManagerBase))
                            methods.Add(ControllerMethod(type,nameof(EnvironmentManagerBase.Init)));
                        foreach(var m in type.GetMethods(BindingFlags.Instance|BindingFlags.DeclaredOnly|BindingFlags.Public|BindingFlags.NonPublic))
                        {
                            if(!messages.Contains(m.Name) || m.IsAbstract || m.ReturnType!=typeof(void) ||
                                m.GetParameters().Length!=0) continue;
                            // A shared native body can run for unrelated objects. A Unity null
                            // check in Permit is already too late for such a receiver.
                            if(m.IsDefined(typeof(SharedBodyAttribute),false)) continue;
                            methods.Add(m);
                        }
                    }
                    type=type.BaseType;
                }
            }
            if(!methods.Contains(AccessTools.Method(typeof(LocationScene),"Awake")))
                throw new InvalidOperationException(Language.Pick("Нельзя изолировать игровые объекты этой версии EFT.", "Cannot isolate objects in this EFT version."));
            return methods;
        }

        public static void Begin(IEnumerable<int> planned)
        {
            if(scope!=null) throw new InvalidOperationException(Language.Pick("Предыдущая локация ещё выгружается.", "The previous map is still unloading."));
            var methods=Collect(planned);
            indices.UnionWith(planned);
            scope=new Harmony("local.raidreplay.scene");
            var gate=new HarmonyMethod(typeof(SceneIsolation),nameof(Permit)){priority=Priority.First};
            try
            {
                foreach(var m in methods)
                {
                    if(m.DeclaringType==typeof(RenderStackController) && m.Name==nameof(RenderStackController.Initialize))
                    {
                        previousStack=GlobalStack;
                        scope.Patch(m,prefix:new HarmonyMethod(typeof(SceneIsolation),nameof(PermitRenderInit)){priority=Priority.First});
                    }
                    else if(m.Name==nameof(EnvironmentManagerBase.Init) && typeof(EnvironmentManagerBase).IsAssignableFrom(m.DeclaringType))
                        scope.Patch(m,prefix:new HarmonyMethod(typeof(SceneIsolation),nameof(PermitEnvironmentInit)){priority=Priority.First});
                    else scope.Patch(m,prefix:gate);
                }
                Plugin.Log.LogInfo("Защита сцен • обработчиков "+methods.Count);
            }
            catch {End(); throw;}
        }
        public static void Expect(int index)
        {
            if(!indices.Contains(index) || SceneManager.GetSceneByBuildIndex(index).isLoaded)
                throw new InvalidOperationException(Language.Pick("Сцена уже открыта игрой. Просмотр остановлен.", "Scene already open in the game. Playback stopped."));
            pending=index;
        }
        public static bool Claim(Scene scene)
        {
            if(pending<0 || scene.buildIndex!=pending) return false;
            owned.Add(scene.handle);
            pending=-1;
            return true;
        }
        public static void End()
        {
            try {scope?.UnpatchSelf();}
            finally
            {
                scope=null; pending=-1; owned.Clear(); indices.Clear();
                if(previousStack is IntPtr before)
                {
                    int blocked=blockedInitializations;
                    previousStack=null;
                    blockedInitializations=0;
                    var after=GlobalStack;
                    Plugin.Log.Note($"RenderStack | blocked={blocked} before={(before==IntPtr.Zero ? "empty":"active")} after={(after==IntPtr.Zero ? "empty":"active")} unchanged={before==after}");
                }
            }
        }
    }
}
