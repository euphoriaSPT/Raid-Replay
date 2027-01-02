using System;
using System.Collections.Generic;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        enum FilmDrag { None, Fov, Roll, Yaw, Pitch, Seek, Retime, Pan, MapPan, MapKey }
        FilmDrag filmDrag;
        float planScale=25;
        Vector2 planCenter,dragMouse,dragCenter;
        int movingKey;
        bool keyMoved;
        readonly Dictionary<FilmKey,FilmKey> pathPoses=new();
        FilmKey PathPose(FilmKey k)
        {
            if(k.Mount==FilmMount.Free)return k;
            if(!pathPoses.TryGetValue(k,out var pose))pathPoses[k]=pose=ResolveFilm(k);
            return pose;
        }

        void TogglePlan()
        {
            plan=!plan;
            paused=true;
            flying=false;
            if(plan)FramePlan();
        }
        void FramePlan()
        {
            var low=Lens.position;
            var high=low;
            foreach(var key in film.Keys)
            {
                var point=UnityPoint(ResolveFilm(key).Position);
                low=Vector3.Min(low,point);
                high=Vector3.Max(high,point);
            }
            if(visible.Contains(subject))
            {
                low=Vector3.Min(low,tracks[subject].Eye);
                high=Vector3.Max(high,tracks[subject].Eye);
            }
            planCenter=new Vector2((low.x+high.x)/2,(low.z+high.z)/2);
            planScale=Mathf.Clamp(Mathf.Min((Stage.width-110)/(high.x-low.x+4),(Stage.height-110)/(high.z-low.z+4)),.1f,72);
        }
        Vector2 PlanPoint(Vector3 p)=>Stage.center+new Vector2(p.x-planCenter.x,planCenter.y-p.z)*planScale;
        Vector2 PlanWorld(Vector2 p)=>planCenter+new Vector2(p.x-Stage.center.x,Stage.center.y-p.y)/planScale;
        Vector2 PathPoint(Vector3 p,Rect area)=>plan?PlanPoint(p):ProjectFilm(p,area);

        // Trim projected segments to the preview so a point behind the camera
        // or a large map movement can never draw through the controls.
        static void FilmLine(Rect r,Vector2 a,Vector2 b,Color tint,float width=2)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var d=b-a;
            float lo=0,hi=1;
            bool Edge(float n,float v)
            {
                if(n==0)return v>=0;
                if(n<0)lo=Mathf.Max(lo,v/n);else hi=Mathf.Min(hi,v/n);
                return lo<=hi;
            }
            if(Edge(-d.x,a.x-r.x) && Edge(d.x,r.xMax-a.x) && Edge(-d.y,a.y-r.y) && Edge(d.y,r.yMax-a.y))
                ArchiveUI.Stroke(a+lo*d,a+hi*d,width,tint);
        }

        void DrawFilmStage(Rect photo)
        {
            var r=Stage;
            float top=r.y-42;
            if(KeyButton(new Rect(r.x,top,82,34),"3D",Glyph.Camera,!plan) && plan)TogglePlan();
            if(KeyButton(new Rect(r.x+87,top,121,34),Tr("План 2D","Plan 2D"),Glyph.Map,plan) && !plan)TogglePlan();
            if(plan)
            {
                if(KeyButton(new Rect(r.x+216,top,149,34),Tr("Весь путь","Fit path")))FramePlan();
            }
            else
            {
                if(KeyButton(new Rect(r.x+216,top,134,34),Tr("Траектория","Path"),active:showPath))showPath=!showPath;
                if(KeyButton(new Rect(r.x+355,top,105,34),Tr("Сетка","Grid"),active:showGuide))showGuide=!showGuide;
            }
            Label(r.x+466,top,r.width-466,34,$"{film.Width} × {film.Height}     /     {film.Fps} FPS     /     {film.Speed:0.##}×",
                17,Sand,false,TextAnchor.MiddleRight);
            var area=plan?r:photo;
            if(plan)DrawPlan(area);
            else if(showGuide)
            {
                for(int i=1;i<=2;i++)
                {
                    Fill(new Rect(area.x+i*area.width/3,area.y,1,area.height),new Color(1,1,1,.34f));
                    Fill(new Rect(area.x,area.y+i*area.height/3,area.width,1),new Color(1,1,1,.34f));
                }
            }
            if(paused && (plan || showPath))DrawPath(area);
            if(!plan && paused && FilmClick(area))
            {
                int actor=PickFilmActor(area);
                if(actor>=0){subject=actor;SetMount(FilmMount.Body);}
            }
            Frame(area,Line);
            bool alert=lostMount || pending>0 || missing>0;
            string hint=Time.unscaledTime<noticeEnd ? notice :
                lostMount ? Tr("Нет крепления в кадре. Используется сохранённый ракурс.","Mount unavailable. Using the stored world pose.") :
                pending>0 ? Tr("Загрузка моделей…   ","Loading models…   ")+pending :
                missing>0 ? Tr("Недоступно моделей   ","Unavailable models   ")+missing :
                plan ? Tr("ЛКМ   ключ или сдвиг плана     /     Колесо   масштаб     /     Tab   3D",
                          "Drag a key or pan the plan     /     Scroll   zoom     /     Tab   3D"):
                Tr($"ПКМ   обзор     /     {settings.Camera.MoveLabel}   полёт     /     {settings.Camera.HeightLabel}   высота     /     Колесо   угол     /     ЛКМ   боец",
                   $"RMB   look     /     {settings.Camera.MoveLabel}   fly     /     {settings.Camera.HeightLabel}   height     /     Scroll   FOV     /     LMB   actor");
            Label(r.x,r.yMax+4,r.width,39,hint,16,alert || Time.unscaledTime<noticeEnd?Gold:Muted,false,TextAnchor.MiddleCenter);
        }

        void DrawPlan(Rect r)
        {
            Fill(r,new Color32(9,17,20,255));
            float step=Mathf.Pow(10,Mathf.Ceil(Mathf.Log10(35/planScale)));
            if(step*planScale>170)step/=5;else if(step*planScale>90)step/=2;
            float size=step*planScale;
            Vector2 origin=PlanPoint(Vector3.zero);
            for(float x=r.x+Mathf.Repeat(origin.x-r.x,size);x<r.xMax;x+=size)
                Fill(new Rect(x,r.y,1,r.height),FilmGrid);
            for(float y=r.y+Mathf.Repeat(origin.y-r.y,size);y<r.yMax;y+=size)
                Fill(new Rect(r.x,y,r.width,1),FilmGrid);
            var ev=Event.current;
            if(FilmHot(r) && ev.type==EventType.ScrollWheel)
            {
                var point=PlanWorld(pointer);
                planScale=Mathf.Clamp(planScale*Mathf.Pow(1.2f,-Mathf.Sign(ev.delta.y)),.08f,300);
                planCenter+=point-PlanWorld(pointer);
                ev.Use();
            }
            foreach(int id in visible)
            {
                var p=PlanPoint(tracks[id].Position);
                if(!r.Contains(p))continue;
                Color c=id==subject ? Gold : tracks[id].A.Alive ? Muted : Red;
                ArchiveUI.Circle(p,id==subject ? 11 : 7,c);
                if(id==subject || Vector2.Distance(pointer,p)<16)
                    Label(Mathf.Clamp(p.x+9,r.x+6,r.xMax-154),Mathf.Clamp(p.y-27,r.y,r.yMax-25),146,24,info.Actors[id]?.Name,15,c,true);
            }
            var eye=PlanPoint(Lens.position);
            float fov=Mathf.Atan(Mathf.Tan(Cam.fieldOfView*Mathf.Deg2Rad*.5f)*Cam.aspect);
            float yaw=Lens.eulerAngles.y*Mathf.Deg2Rad;
            Vector2 Ray(float a)=>eye+new Vector2(Mathf.Sin(a),-Mathf.Cos(a))*55;
            FilmLine(r,eye,Ray(yaw-fov),Cyan);
            FilmLine(r,eye,Ray(yaw+fov),Cyan);
            FilmLine(r,Ray(yaw-fov),Ray(yaw+fov),Cyan,1);
            if(r.Contains(eye))ArchiveUI.Circle(eye,17,Cyan,2);
            Fill(new Rect(r.x+18,r.yMax-22,size,2),Sand);
            Label(r.x+18,r.yMax-50,260,26,step.ToString("0.#")+Tr(" м   /   +Z вверх"," m   /   +Z up"),15,Sand);
        }

        void DrawPath(Rect r)
        {
            pathPoses.Clear();
            var ev=Event.current;
            int hot=-1,active=film.Find(time);
            float best=15;
            // Keep path drawing bounded for long projects. Mounted paths are
            // displayed relative to the actor's current position in the scene.
            int first=Math.Clamp((active>=0?active:film.Keys.FindIndex(k=>k.Time>=time))-96,0,Math.Max(0,film.Keys.Count-192));
            if(film.Keys.Count>0 && time>=film.Keys[^1].Time)first=Math.Max(0,film.Keys.Count-192);
            int end=Math.Min(film.Keys.Count,first+192);
            int steps=Math.Clamp(560/Math.Max(1,end-first),3,18);
            for(int i=first;i<end;i++)
            {
                var key=film.Keys[i];
                var pose=PathPose(key);
                var p=PathPoint(UnityPoint(pose.Position),r);
                if(ev.type==EventType.Repaint && i+1<end && key.Curve!=FilmCurve.Cut)
                {
                    var prev=p;
                    int n=key.Curve==FilmCurve.Linear ? 1:steps;
                    for(int j=1;j<=n;j++)
                    {
                        float t=Mathf.Lerp(key.Time,film.Keys[i+1].Time,(float)j/n);
                        var next=PathPoint(UnityPoint(film.Sample(t,PathPose).Position),r);
                        if(plan || prev.x> -1e5f && next.x> -1e5f)FilmLine(r,prev,next,Cyan);
                        prev=next;
                    }
                }
                if(!r.Contains(p))continue;
                float distance=Vector2.Distance(p,pointer);
                if(distance<best){best=distance;hot=i;}
                Color c=active==i || distance<15 ? Gold:White;
                ArchiveUI.Circle(p,17,Ink);
                ArchiveUI.Circle(p,13,c,3);
                if(p.y>r.y+28 && p.x<r.xMax-50)
                    Label(p.x+7,p.y-27,45,24,(i+1).ToString("00"),15,c,true);
            }
            if(!FilmHot(r) && filmDrag!=FilmDrag.MapPan && filmDrag!=FilmDrag.MapKey)return;
            if(hot>=0 && FilmClick(r))
            {
                movingKey=hot;
                FilmSeek(film.Keys[hot].Time);
                if(plan)
                {
                    dragMouse=pointer;
                    keyMoved=false;
                    filmDrag=FilmDrag.MapKey;
                }
            }
            else if(plan && FilmClick(r))
            {
                filmDrag=FilmDrag.MapPan;
                dragMouse=pointer;
                dragCenter=planCenter;
            }
            if(ev.type!=EventType.MouseDrag)return;
            if(filmDrag==FilmDrag.MapPan)
            {
                planCenter=dragCenter+new Vector2(dragMouse.x-pointer.x,pointer.y-dragMouse.y)/planScale;
                ev.Use();
            }
            if(filmDrag==FilmDrag.MapKey && Vector2.Distance(dragMouse,pointer)>1)
            {
                if(!keyMoved){Checkpoint();keyMoved=true;}
                var key=film.Keys[movingKey];
                var worldPose=ResolveFilm(key).Clone();
                var delta=PlanWorld(pointer)-PlanWorld(dragMouse);
                worldPose.Position+=new System.Numerics.Vector3(delta.x,0,delta.y);
                film.Keys[movingKey]=LocalCamera(worldPose,key.Mount,key.Actor);
                dragMouse=pointer;
                ev.Use();
            }
        }
    }
}
