using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        static readonly (int w,int h)[] formats={(1280,720),(1920,1080),(2560,1440),(3840,2160),(1080,1920),(1080,1080)};
        static readonly int[] frameRates={24,30,60};

        void DrawFilmPanel()
        {
            if(filmPanel==FilmPanel.Welcome)
            {
                float left=(W-590)/2,top=(H-244)/2;
                Box(new Rect(left,top,590,244),Surface.Modal);
                Fill(new Rect(left,top,590,3),Gold);
                Label(left+28,top+18,534,36,"FilmMaker",25,Gold,true);
                Label(left+28,top+59,534,32,Tr("Экспериментальная функция","Experimental feature"),21,White,true);
                Label(left+28,top+96,534,72,Tr(
                    "FilmMaker ещё в разработке. Возможны ошибки и недочёты. Мы будем постепенно улучшать редактор.",
                    "FilmMaker is still in development. You may encounter bugs or unfinished features. We’ll keep improving the editor."),
                    18,Sand,false,TextAnchor.UpperLeft,true);
                if(KeyButton(new Rect(left+374,top+178,188,42),Tr("Понятно","Got it"),active:true,shortcut:"Enter"))
                    filmPanel=FilmPanel.Edit;
                return;
            }
            float height=export!=null ? 318 : filmPanel switch {
                FilmPanel.Output=>618,FilmPanel.Help=>650,FilmPanel.Leave=>260,_=>342};
            float x=(W-748)/2,y=(H-height)/2;
            Box(new Rect(x,y,748,height),Surface.Modal);
            Fill(new Rect(x,y,748,3),Gold);
            x+=30;
            y+=22;
            string title=export!=null ? Tr("Рендер видео","Rendering") : filmPanel switch{
                FilmPanel.Help=>Tr("Управление камерой и монтаж","Camera and editing"),
                FilmPanel.Leave=>Tr("Сохранить изменения?","Save your changes?"),
                FilmPanel.Output=>Tr("Экспорт","Export"),
                _=>resultFile==null ? Tr("Экспорт остановлен","Export stopped"):Tr("Готово","Export complete")};
            Label(x,y,500,39,title,26,White,true);
            Label(x+500,y,188,39,"FilmMaker",20,Gold,true,TextAnchor.MiddleRight);
            Fill(new Rect(x,y+54,688,1),Line);
            if(export!=null)
            {
                float progress=(float)export.Written/film.TotalFrames;
                Label(x,y+68,540,40,export.Written==film.TotalFrames ? Tr("Завершение файла…","Finalizing file…") :
                    $"{film.Width} × {film.Height}     /     {film.Fps} FPS     /     {export.Written}"+Tr(" из "," of ")+film.TotalFrames,19,White);
                Label(x+540,y+68,148,40,progress.ToString("P1"),22,Gold,true,TextAnchor.MiddleRight);
                Fill(new Rect(x,y+120,688,8),Line);
                Fill(new Rect(x,y+120,688*progress,8),Gold);
                Label(x,y+145,688,56,Tr("Прошло   ","Elapsed   ")+Clock(Time.unscaledTime-exportStart)+"     /     "+
                    (pending>0?Tr("Загрузка моделей…","Loading models…"):Tr("Не закрывайте игру до окончания экспорта.","Keep the game open until export finishes.")),17,Muted);
                if(KeyButton(new Rect(x+460,y+224,228,43),Tr("Отменить","Cancel"),shortcut:"Esc"))FinishExport(true);
                return;
            }
            if(filmPanel==FilmPanel.Output){FilmOutputPanel(x,y);return;}
            if(filmPanel==FilmPanel.Help){FilmHelpPanel(x,y);return;}
            if(filmPanel==FilmPanel.Leave)
            {
                Label(x,y+66,688,64,edited?Tr("Текущий ракурс ещё не записан. Сохранить его как ключ перед выходом?",
                    "This view has no key yet. Save it before leaving?"):
                    Tr("Не удалось записать проект. Повторить сохранение?","Project save failed. Try again?"),19,White,false,TextAnchor.MiddleLeft,true);
                if(KeyButton(new Rect(x,y+160,184,43),Tr("Назад","Back")))filmPanel=FilmPanel.Edit;
                if(KeyButton(new Rect(x+216,y+160,216,43),Tr("Не сохранять","Discard changes")))Leave();
                if(KeyButton(new Rect(x+448,y+160,240,43),Tr("Сохранить и выйти","Save and leave"),active:true))
                {
                    if(edited)SaveKey();
                    if(saved || SaveFilm())Leave();
                }
                return;
            }
            Label(x,y+66,688,110,result,18,resultFile!=null?White:Gold,false,TextAnchor.MiddleLeft,true);
            if(resultFile!=null)
            {
                Label(x,y+186,688,35,@"BepInEx\RaidReplay\Films",18,Sand);
                if(KeyButton(new Rect(x,y+245,250,42),Tr("Открыть папку","Open folder"),Glyph.Archive))ShowFilmFolder();
            }
            else if(KeyButton(new Rect(x,y+245,250,42),Tr("Настройки экспорта","Export settings")))filmPanel=FilmPanel.Output;
            if(KeyButton(new Rect(x+454,y+245,234,42),Tr("К монтажу","Back to edit"),active:true))filmPanel=FilmPanel.Edit;
        }

        void FilmOutputPanel(float x,float y)
        {
            Label(x,y+65,688,35,FilmTime(film.In)+"   —   "+FilmTime(film.Out)+"     /     "+film.Speed.ToString("0.##")+"×     /     "+
                FilmTime((film.Out-film.In)/film.Speed)+"    ·    "+film.TotalFrames+Tr(" кадр."," frames"),18,Sand);
            Label(x,y+119,194,41,Tr("Формат","Format"),18,White);
            void Change(Action apply){Checkpoint();apply();SaveFilm();}
            if(KeyButton(new Rect(x+197,y+119,241,41),"MP4     /     H.264",active:!film.Png) && film.Png)Change(()=>film.Png=false);
            if(KeyButton(new Rect(x+446,y+119,242,41),Tr("Кадры PNG","PNG sequence"),active:film.Png) && !film.Png)Change(()=>film.Png=true);
            Label(x,y+177,190,41,Tr("Кадров в секунду","Frame rate"),18,White);
            for(int i=0;i<frameRates.Length;i++)
            {
                int fps=frameRates[i];
                if(KeyButton(new Rect(x+197+i*166,y+177,158,41),fps+" FPS",active:film.Fps==fps) && film.Fps!=fps)
                    Change(()=>film.Fps=fps);
            }
            Label(x,y+235,190,41,Tr("Разрешение","Resolution"),18,White);
            for(int i=0;i<formats.Length;i++)
            {
                var (w,h)=formats[i];
                bool current=w==film.Width && h==film.Height;
                if(KeyButton(new Rect(x+197+i%3*166,y+235+i/3*48,158,41),w+" × "+h,active:current) && !current)
                    Change(()=>{film.Width=w;film.Height=h;});
            }
            Label(x,y+344,190,41,Tr("Звук рейда","Raid audio"),18,White);
            if(KeyButton(new Rect(x+197,y+344,241,41),film.Png?"WAV   /   48 kHz":"AAC   /   48 kHz",Glyph.Sound,withAudio))withAudio=true;
            if(KeyButton(new Rect(x+446,y+344,242,41),Tr("Без звука","Silent"),Glyph.Silent,!withAudio))withAudio=false;
            string note=film.Png?Tr("Кадры без потерь. Для длинного фрагмента потребуется много места.","Lossless frames. Long clips can take considerable disk space."):
                Tr("Для MP4 нужен ffmpeg.exe рядом с модом или в PATH.","MP4 requires ffmpeg.exe next to the mod or in PATH.");
            if(edited || film.Keys.Count==0)note+=" "+Tr("Текущий ракурс будет записан как ключ.","Current view will be saved as a key.");
            Label(x,y+399,688,68,note,17,Muted,false,TextAnchor.MiddleLeft,true);
            Label(x,y+469,688,32,@"BepInEx\RaidReplay\Films",17,Sand);
            if(KeyButton(new Rect(x,y+522,212,44),Tr("Назад","Back"),Glyph.Back,shortcut:"Esc"))filmPanel=FilmPanel.Edit;
            if(KeyButton(new Rect(x+393,y+522,295,44),Tr("Начать экспорт","Start export"),Glyph.Camera,true,film.TotalFrames>0))
                StartExport();
        }

        void FilmHelpPanel(float x,float y)
        {
            float at=y+73;
            void Row(string key,string ru,string en)
            {
                Label(x,at,186,39,key,17,Gold,true);
                Label(x+190,at,498,39,Tr(ru,en),17,White);
                at+=40;
            }
            Row("K   /   Delete","Записать или обновить ключ   /   удалить","Add or update key   /   delete");
            Row($"{settings.Camera.MoveLabel}   /   {settings.Camera.HeightLabel}","Движение на паузе   /   вниз и вверх","Move while paused   /   down and up");
            Row(Tr("ПКМ   /   Колесо","RMB   /   Wheel"),"Повернуть камеру   /   поле зрения","Look around   /   field of view");
            Row("Shift   /   Alt","Быстрый или точный полёт","Fast or precise movement");
            Row("Tab","План сверху. Перетащите ключ для правки пути","Top view. Drag a key to edit the path");
            Row(Tr("Лента времени","Timeline"),"Колесо меняет масштаб. Тяните ромб, чтобы сдвинуть ключ","Scroll to zoom. Drag a diamond to retime a key");
            Row("I   /   O","Отметить начало и конец ролика","Set In and Out");
            Row(Tr("Пробел   /   ,   .","Space   /   ,   ."),"Пуск или пауза   /   шаг на кадр","Play or pause   /   step a frame");
            Row(Tr("Влево   /   Вправо","Left   /   Right"),"Предыдущий или следующий ключ","Previous or next key");
            Row("Ctrl Z   /   Ctrl Y","Отменить   /   вернуть изменение","Undo   /   redo");
            Row("H   /   M","Скрыть интерфейс   /   звук просмотра","Clean preview   /   preview audio");
            Row("OBS   /   Esc","Чистый показ от начала ролика   /   выход","Clean playback from In   /   exit");
            if(KeyButton(new Rect(x,y+555,252,43),Plugin.Log.ReportLabel,Glyph.Archive,enabled:Plugin.Log.ReportAvailable))
                ShowReport();
            if(KeyButton(new Rect(x+466,y+555,222,43),Tr("К монтажу","Back to edit"),active:true,shortcut:"F1"))filmPanel=FilmPanel.Edit;
        }
    }
}
