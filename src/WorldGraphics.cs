using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    internal sealed partial class WorldGraphics : IDisposable
    {
        public readonly GameObject Root;
        public readonly Camera Camera;
        public readonly int Layer=7, DetailLayer=6;
        public int Mask => (1<<Layer)|(1<<DetailLayer);
        readonly Light key, fill;
        readonly List<Material> materials=new List<Material>();
        readonly List<LineRenderer> lines=new List<LineRenderer>();
        public readonly Material Friend, Rival, Other, Rifle, Amber, Aim;
        RenderTexture target;
        readonly EftVision optics;
        static readonly Color HitBackground = new Color32(21,25,28,255);
        CommandBuffer hitFog;
        Material fogMaterial;
        bool fogChecked, hitReported;
        int lineCount;
        bool linesDisabled;

        public WorldGraphics()
        {
            if(!string.IsNullOrEmpty(LayerMask.LayerToName(Layer)) || !string.IsNullOrEmpty(LayerMask.LayerToName(DetailLayer)))
                throw new InvalidOperationException(Language.Pick("Слои просмотра заняты в этой версии EFT.", "Replay layers are in use in this EFT version."));
            Root=new GameObject("RaidReplay • просмотр");
            Root.layer=Layer;
            Object.DontDestroyOnLoad(Root);
            Camera=Child("Камера").AddComponent<Camera>();
            optics=new EftVision(Camera);
            Camera.enabled=false;
            Camera.cullingMask=1<<Layer;
            Camera.clearFlags=CameraClearFlags.SolidColor;
            Camera.nearClipPlane=.035f;
            Camera.farClipPlane=3500;
            Camera.useOcclusionCulling=false;
            Camera.allowHDR=false;
            Camera.renderingPath=RenderingPath.Forward;
            key=Sun(new Vector3(52,35,0),1.25f);
            fill=Sun(new Vector3(12,-132,0),.55f);
            Friend=Mat(new Color32(106,234,198,255),true);
            Rival=Mat(new Color32(247,141,104,255),true);
            Other=Mat(new Color32(250,203,119,255),true);
            Rifle=Mat(new Color32(68,79,85,255),true);
            Amber=Mat(new Color32(255,188,56,255));
            Aim=Mat(new Color32(131,200,234,255));
        }
        public GameObject Child(string name)
        {
            var obj=new GameObject(name){layer=Layer};
            obj.transform.SetParent(Root.transform,false);
            return obj;
        }
        Light Sun(Vector3 angles,float intensity)
        {
            var sun=Child("Свет").AddComponent<Light>();
            sun.type=LightType.Directional; sun.cullingMask=Mask;
            sun.transform.rotation=Quaternion.Euler(angles); sun.intensity=intensity;
            return sun;
        }
        internal Material Mat(Color color,bool shaded=false)
        {
            var shader=(shaded ? Shader.Find("Standard") : null) ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            var m=new Material(shader){color=color};
            if(shaded && m.HasProperty("_Glossiness"))m.SetFloat("_Glossiness",.06f);
            materials.Add(m); return m;
        }
        public bool TryVision(int mode)
        {
            try{optics.Set(mode);return true;}
            catch(Exception e)
            {
                Plugin.Log.LogWarning("Эффект оптики EFT недоступен", e);
                return false;
            }
        }
        public Material Side(RaidInfo info,int actor)
        {
            if(actor==info.LocalActor) return Friend;
            if(actor<0 || actor>=info.Actors.Count) return Amber;
            string side=info.Actors[actor].Side;
            return side=="BEAR" || side=="USEC" ? Rival : Other;
        }
        public void BeginLines()=>lineCount=0;
        public void Stroke(Vector3[] points,Material material,float width)
        {
            if(linesDisabled || lineCount>=512 || points==null || points.Length<2)return;
            try
            {
                if(lineCount>=lines.Count)
                {
                    var l=Child("След").AddComponent<LineRenderer>();
                    lines.Add(l);
                    l.useWorldSpace=true; l.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    l.receiveShadows=false; l.numCapVertices=2;
                }
                var line=lines[lineCount];
                line.sharedMaterial=material;
                line.startWidth=width; line.endWidth=width*.72f;
                // The array overload calls a missing SetPositions_Injected in EFT 48982.
                line.positionCount=points.Length;
                for(int i=0;i<points.Length;i++) line.SetPosition(i,points[i]);
                line.enabled=true;
                lineCount++;
            }
            catch(Exception ex) { DisableLines(ex); }
        }
        void DisableLines(Exception ex)
        {
            linesDisabled=true;
            Plugin.Log.LogWarning("Линии отключены до закрытия повтора", ex);
            foreach(var line in lines)
            {
                try { if(line) line.gameObject.SetActive(false); }
                catch(Exception cleanup) { Plugin.Log.LogDebug(cleanup.Message); }
            }
        }
        // The map uses deferred materials. Unity's built-in vertex fog alone
        // misses those surfaces. EFT ships the distance pass of GlobalFog.
        void PrepareDepthFog()
        {
            if (fogChecked) return;
            fogChecked = true;
            var shader = Shader.Find("Hidden/GlobalFog");
            if (!shader || !shader.isSupported)
            {
                Plugin.Log.LogWarning("Нет шейдера тумана EFT, используется обычный туман Unity");
                return;
            }
            var material = new Material(shader);
            materials.Add(material);
            if (material.passCount < 2) return;
            // Linear, camera-space depth. Pass 1 uses neither height nor radial distance.
            material.SetVector("_SceneFogMode", new Vector4((float)FogMode.Linear,0,0,0));
            material.SetVector("_DistanceParams", new Vector4(HitCells.NearClip,0,0,0));
            int temp = Shader.PropertyToID("_RaidReplayFogFrame");
            const BuiltinRenderTextureType frame = BuiltinRenderTextureType.CameraTarget;
            var buffer = new CommandBuffer { name = "RaidReplay • Туман" };
            try
            {
                buffer.GetTemporaryRT(temp,-1,-1);
                buffer.Blit(frame,temp,material,1);
                buffer.Blit(temp,frame);
                buffer.ReleaseTemporaryRT(temp);
                Camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, buffer);
                hitFog = buffer;
                fogMaterial = material;
            }
            catch { buffer.Release(); throw; }
        }

        public void RenderHit(float fogStart, float fogEnd)
        {
            try { PrepareDepthFog(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Туман по глубине кадра недоступен", ex); }
            bool fog = RenderSettings.fog;
            var color = RenderSettings.fogColor;
            var mode = RenderSettings.fogMode;
            float start = RenderSettings.fogStartDistance, end = RenderSettings.fogEndDistance;
            try
            {
                Camera.nearClipPlane = HitCells.NearClip;
                Camera.farClipPlane = fogEnd + 1;
                Camera.allowMSAA = false;
                RenderSettings.fogColor = HitBackground;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogStartDistance = fogStart;
                RenderSettings.fogEndDistance = fogEnd;
                if (hitFog != null)
                {
                    float scale = 1f / (fogEnd - fogStart);
                    fogMaterial.SetVector("_SceneFogParams",new Vector4(0,0,-scale,fogEnd*scale));
                }
                RenderSettings.fog = hitFog == null;
                Render(0,false,false,true);
                if (!hitReported)
                {
                    hitReported = true;
                    Plugin.Log.Note($"Hit camera | path={Camera.actualRenderingPath} fog={(hitFog != null ? "depth" : "Unity")} clip={Camera.nearClipPlane:F3}..{Camera.farClipPlane:F1}");
                }
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.fogMode = mode;
                RenderSettings.fogColor = color;
                RenderSettings.fogStartDistance = start;
                RenderSettings.fogEndDistance = end;
            }
        }
        void FinishLines()
        {
            if(!linesDisabled)
            {
                try { for(int i=lineCount;i<lines.Count;i++) lines[i].enabled=false; }
                catch(Exception ex) { DisableLines(ex); }
            }
        }
        public void Render(int vision,bool inspect,bool tactical,bool hit=false)
        {
            if (RaidView && tactical && stack!=null)
            {
                CloseRaidRenderer();
                Camera.ResetProjectionMatrix();
                Camera.ResetAspect();
                Camera.allowHDR=false;
                Camera.clearFlags=CameraClearFlags.SolidColor;
                Camera.nearClipPlane=.035f;
                Camera.farClipPlane=3500;
            }
            key.enabled=fill.enabled=true;
            FinishLines();
            if(target==null || target.width!=Screen.width || target.height!=Screen.height)
            {
                ClearTarget();
                target=new RenderTexture(Math.Max(Screen.width,1),Math.Max(Screen.height,1),24,RenderTextureFormat.ARGB32);
                target.name="RaidReplay • кадр"; target.Create(); Camera.targetTexture=target;
            }
            Camera.backgroundColor=hit ? HitBackground : inspect ? new Color32(33,39,41,255)
                : tactical ? new Color32(76,88,94,255) : new Color32(164,189,207,255);
            key.intensity=tactical || inspect ? 1.25f : .85f;
            fill.intensity=tactical || inspect ? .65f : .36f;
            Camera.cullingMask=tactical ? 1<<Layer : Mask;
            Camera.renderingPath=(tactical && vision!=2) || inspect ? RenderingPath.Forward : RenderingPath.DeferredShading;
            Camera.depthTextureMode=vision==2 || hitFog!=null ? DepthTextureMode.Depth : DepthTextureMode.None;
            optics.Set(vision);
            RenderCamera(vision,tactical);
        }
        void RenderCamera(int vision,bool tactical)
        {
            float oldNight=Shader.GetGlobalFloat("_NightVisionOn");
            float oldThermal=Shader.GetGlobalFloat("_ThermalVisionOn");
            float oldBias=QualitySettings.lodBias;
            try
            {
                if(tactical) QualitySettings.lodBias=Mathf.Max(oldBias,1.5f);
                Shader.SetGlobalFloat("_NightVisionOn",vision==1 ? 1f : 0f);
                Shader.SetGlobalFloat("_ThermalVisionOn",vision==2 ? 1f : 0f);
                Camera.Render();
            }
            finally
            {
                Shader.SetGlobalFloat("_NightVisionOn",oldNight);
                Shader.SetGlobalFloat("_ThermalVisionOn",oldThermal);
                if(tactical) QualitySettings.lodBias=oldBias;
            }
        }
        public void Draw(int vision)
        {
            if(!target) return;
            var old=GUI.color;
            GUI.color=Color.white;
            var area = new Rect(0,0,Screen.width,Screen.height);
            GUI.DrawTexture(area,target,ScaleMode.StretchToFill,false);
            GUI.color=old;
        }
        void ClearTarget()
        {
            if(!target)return;
            Camera.targetTexture=null; target.Release(); Object.Destroy(target);
        }
        public void Dispose()
        {
            ReleaseRaidRenderer();
            if (hitFog != null)
            {
                if (Camera) Camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects,hitFog);
                hitFog.Release();
                hitFog=null;
            }
            optics.Dispose();
            ClearTarget();
            if(Root) {Root.SetActive(false); Object.Destroy(Root);}
            foreach(var m in materials) Object.Destroy(m);
        }
    }

}
