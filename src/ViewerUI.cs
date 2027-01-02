using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        const float Row = 66, RailInset = 40, RosterWidth = 311, ListY = 139;
        Vector2 pointer;
        bool viewSettings;
        float W => Screen.width / Scale;
        float H => Screen.height / Scale;
        float DeckY => H - 113;
        float RailWidth => W - RailInset * 2;
        float ListHeight
        {
            get
            {
                float bottom = DeckY - 6;
                timeline.Layout(RailWidth);
                foreach (var bubble in timeline.Bubbles)
                {
                    if (bubble.Left + RailInset > 24 + RosterWidth + 8) continue;
                    bottom = Mathf.Min(bottom, BubbleRect(bubble).y - 8);
                }
                float rows = Mathf.Floor((bottom - ListY) / Row);
                return Mathf.Min(9, Mathf.Min(rows, Mathf.Max(1, alive.Count))) * Row;
            }
        }
        Rect BubbleRect(KillTimeline.Bubble b) =>
            new Rect(RailInset + b.Left, DeckY - 48 - b.Row * 43, timeline.LabelWidth, 35);

        bool OverControls(Vector3 pos)
        {
            var mouse = new Vector2(pos.x / Scale, H - pos.y / Scale);
            if (mouse.y <= 73 || mouse.y >= DeckY - 13 || (mouse.x <= 25 + RosterWidth && mouse.y <= ListY + ListHeight)) return true;
            timeline.Layout(RailWidth);
            foreach (var b in timeline.Bubbles)
                if (BubbleRect(b).Contains(mouse)) return true;
            return false;
        }

        static void Text(Rect r, string text, int size, Color tint, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false) =>
            Label(r.x, r.y, r.width, r.height, text, size, tint, bold, align);

        bool Button(Rect r, Glyph glyph, string title, bool active = false, bool enabled = true, bool modal = false, string key = null)
        {
            var ev = Event.current;
            bool hot = enabled && (!help || modal) && r.Contains(pointer);
            Control(r, glyph, title, hot, active ? Surface.Active : Surface.Card, 19, enabled, false, key);
            if (!hot || ev.type != EventType.MouseDown || ev.button != 0) return false;
            ev.Use();
            return true;
        }


        public void Draw()
        {
            // Fallback for menus with no automatic camera. Never render on Layout.
            if(Event.current.type==EventType.Repaint)renderGate?.Flush();
            // Use one root-space position for this event, before IMGUI pushes the roster clip.
            if (Event.current.type != EventType.Repaint &&
                (exitRequested || started && !screenFade.Clear)) return;
            pointer = Event.current.mousePosition / Scale;
            var matrix = GUI.matrix;
            var color = GUI.color;
            var content = GUI.contentColor;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -1100;
                GUI.matrix = Matrix4x4.identity;
                GUI.color = GUI.contentColor = Color.white;
                if (started && failure == null && leaving == null && film!=null) { DrawFilm(); return; }
                if (started && failure == null && leaving == null) world.Draw(vision);
                else Picture(new Rect(0, 0, W, H), Background, Color.white);
                if (leaving != null)
                {
                    if (showUnload)
                        Text(new Rect(15, H/2 - 30, W - 30, 60), unloadStatus, 24, Sand, TextAnchor.MiddleCenter);
                    return;
                }
                if (viewSettings)
                {
                    Fill(new Rect(0,0,W,H),new Color(0,0,0,.62f));
                    float x=(W-SettingsUI.Width)/2,y=(H-SettingsUI.Height-64)/2;
                    new SettingsUI(x,y,settings,true).Playback(ShowReport);
                    if(Button(new Rect(x+SettingsUI.Width-200,y+SettingsUI.Height+14,200,44),Glyph.Back,Language.Pick("Назад    Esc","Back    Esc"),modal:true))
                        viewSettings=false;
                    return;
                }
                if (failure != null || !started)
                {
                    Box(new Rect(W/2 - 411, H/2 - 155, 822, 310), Surface.Panel);
                    Icon(failure == null ? Glyph.Camera : Glyph.Alert, W/2 - 22, H/2 - 101, 44, failure == null ? Sand : Red);
                    Text(new Rect(W/2 - 380, H/2 - 71, 760, 51), failure != null ? Language.Pick("Не удалось открыть повтор", "Could not open replay") :
                        gear == null ? Language.Pick("Загрузка локации  /  ", "Loading map  /  ") + ArchiveUI.MapName(info.Map) : Language.Pick("Загрузка модели", "Loading model"), 26, White, TextAnchor.MiddleCenter, true);
                    string status = gear != null ? Language.Pick("Подготовка 3D-модели…", "Preparing 3D model…") : sound?.Loading == true ? Language.Pick("Загрузка звуков EFT", "Loading EFT sounds") :
                        pending > 0 ? Language.Pick("Загрузка бойцов   ", "Loading characters   ") + (visible.Count - pending) + " / " + visible.Count : map.Progress;
                    Label(W/2 - 380, H/2 - 18, 760, 74, failure ?? status, 18, Muted, false, TextAnchor.MiddleCenter, true);
                    if (failure != null && Button(new Rect(W/2 - 230, H/2 + 72, 220, 45), Glyph.None, Language.Pick("Настройки", "Settings"), modal:true))
                        viewSettings=true;
                    if (Button(new Rect(W/2 + (failure == null ? -110 : 10), H/2 + 72, 220, 45), Glyph.Archive, Language.Pick("В архив    Esc", "Archive    Esc"), modal:true)) Leave();
                    return;
                }
                if (gear != null)
                {
                    Box(new Rect(24, 11, W - 48, 62), Surface.Header);
                    Text(new Rect(45, 11, W - 310, 62), ItemText.Name(gear.Template, gear.Name, false), 23, White, TextAnchor.MiddleLeft, true);
                    if (Button(new Rect(W - 224, 21, 187, 42), Glyph.Archive, Language.Pick("В архив    Esc", "Archive    Esc"))) Leave();
                    Box(new Rect(24, H - 82, W - 48, 65), Surface.Header);
                    Text(new Rect(45, H - 82, W - 90, 65), Language.Pick("Мышь с зажатой кнопкой   —   вращать      /      Колесо   —   масштаб      /      ", "Drag to rotate      /      Scroll to zoom      /      ") + Language.Details(gear.Details), 17, White);
                    return;
                }
                if (hidden) return;
                timeline.Layout(RailWidth);
                if (tactical && !help && Event.current.type == EventType.Repaint) Tags();
                Header();
                Roster();
                Timeline();
                if (help) Instructions();
            }
            finally
            {
                ArchiveUI.DrawScreenFade(ref screenFade);
                GUI.matrix = matrix;
                GUI.color = color;
                GUI.contentColor = content;
                GUI.depth = depth;
            }
        }

        void Header()
        {
            Box(new Rect(0, 0, W, 66), Surface.Header);
            Fill(new Rect(0, 64, W, 2), Sand);
            string location = ArchiveUI.MapName(string.IsNullOrEmpty(info.MapKey) ? info.Map : info.MapKey).ToUpperInvariant();
            int size = 27;
            while (size > 16 && Width(location, size, true) > 267) size--;
            Label(24, 0, 268, 64, location, size, White, true);
            Fill(new Rect(312, 20, 1.5f, 26), Line);
            string camera = attached >= 0 ? Language.Pick("От лица   /   ", "First person   /   ") + info.Actors[attached].Name : Language.Pick("Свободная камера", "Free camera");
            Label(338, 0, W - 1120, 64, camera, 19, White);
            if (Button(new Rect(W-762, 12, 237, 41), Glyph.Layers, Language.Pick("Тактический", "Tactical"), tactical, key:"Tab")) Tactical();
            if (Button(new Rect(W-517, 12, 142, 41), Glyph.None, vision == 0 ? Language.Pick("Зрение", "Vision") : vision == 1 ? Language.Pick("ПНВ", "NVGs") : Language.Pick("Тепловизор", "Thermal"), vision != 0, key:"L")) Vision();
            if (Button(new Rect(W-368, 12, 162, 41), Glyph.None, Language.Pick("Клавиши", "Controls"), key:"F1")) help = true;
            if (Button(new Rect(W-198, 12, 173, 41), Glyph.None, Language.Pick("В АРХИВ", "ARCHIVE"), key:"Esc")) Leave();
            if (missing > 0)
            {
                var notice = new Rect(W - 442, 81, 418, 36);
                Box(notice, Surface.Bubble);
                Text(notice, Language.Pick("Недоступно моделей EFT    /    ", "Unavailable EFT models    /    ") + missing, 16, Sand, TextAnchor.MiddleCenter);
            }
            if (attached >= 0 || help) return;
            Fill(new Rect(W/2 - 2, H/2 - 2, 4, 4), White);
            if (seekDrag || pointer.y >= DeckY - 17 - 43 * timeline.Rows) return;
            float opacity = Mathf.SmoothStep(1, 0, Time.unscaledTime - hintStart - 10f);
            if (opacity <= 0) return;
            Color hintText = White;
            hintText.a = opacity;
            var hint = new Rect(W/2 - 212, DeckY - 66 - 43 * timeline.Rows, 424, 45);
            Box(hint, Surface.Bubble, opacity);
            Text(hint, Language.Pick("ПКМ     Обзор             ЛКМ     Выбрать бойца", "RMB     Look around          LMB     Select player"),
                17, hintText, TextAnchor.MiddleCenter);
        }

        void Roster()
        {
            var ev = Event.current;
            float height = ListHeight;
            var panel = new Rect(25, 85, RosterWidth, ListY-85 + height);
            Box(panel);
            Label(43, 85, RosterWidth-32, ListY-85, Language.Pick("УЧАСТНИКИ    ", "PLAYERS    ") + alive.Count, 18, White);
            if (!help && panel.Contains(pointer) && ev.type == EventType.ScrollWheel)
            {
                scroll += Mathf.Sign(ev.delta.y) * Row * 2;
                ev.Use();
            }
            float total = alive.Count * Row;
            scroll = Mathf.Clamp(scroll, 0, Math.Max(0, total - height));
            var viewport = new Rect(25, ListY, RosterWidth, height);
            GUI.BeginGroup(Pixels(viewport));
            try
            {
                for (int n = Mathf.FloorToInt(scroll / Row); n < alive.Count; n++)
                {
                    float y = n * Row - scroll;
                    if (y >= height) break;
                    int i = alive[n];
                    var who = info.Actors[i];
                    var rect = new Rect(0, y, RosterWidth, Row);
                    bool hot = !help && viewport.Contains(pointer) && rect.Contains(pointer - viewport.position);
                    bool active = selected == i;
                    Box(rect, active ? Surface.Active : hot ? Surface.Hot : Surface.Card);
                    Label(16, y+5, RosterWidth-30, 29, who.Name, 18, active ? Ink : White);
                    Label(16, y+34, 191, 23, Language.Saved(who.Side) + "     " + who.Level + Language.Pick(" ур.", " lvl"), 15, active ? Ink : Muted);
                    float distance = Vector3.Distance(Lens.position, tracks[i].Eye);
                    Label(RosterWidth-100, y+34, 82, 23, distance.ToString("0") + Language.Pick(" м", " m"), 15, active ? Ink : Muted, false, TextAnchor.MiddleRight);
                    if (hot && ev.type == EventType.MouseDown && ev.button == 0)
                    {
                        ev.Use();
                        if (selected == i) Select(i); else Approach(i);
                    }
                }
                if (total > height)
                    Fill(new Rect(RosterWidth - 5, scroll * height / total, 4, height * height / total), Muted);
            }
            finally { GUI.EndGroup(); }
        }

        void Timeline()
        {
            float y = DeckY;
            Box(new Rect(24, y, W - 48, 95), Surface.Header);
            var bar = new Rect(RailInset, y + 18, RailWidth, 7);
            float progress = Mathf.Clamp01(time / Mathf.Max(.01f, info.Duration));
            Fill(bar, new Color32(68, 72, 71, 255));
            if (progress > 0) Fill(new Rect(bar.x, bar.y, bar.width * progress, 7), Sand);
            var ev = Event.current;
            Vector2 cursor = pointer;
            var hit = new Rect(bar.x - 8, y - 9, bar.width + 16, 45);
            bool onBar = !help && hit.Contains(cursor);
            int hover = onBar && !seekDrag ? timeline.Nearest(cursor.x - bar.x, 9) : -1;
            foreach (var b in timeline.Bubbles)
            {
                Rect r = BubbleRect(b);
                bool hot = !help && !seekDrag && r.Contains(cursor);
                bool focused = selectedKill >= b.First && selectedKill <= b.Last;
                int index = focused ? selectedKill : b.First;
                if (hot) hover = index;
                bool lit = hot || (hover >= b.First && hover <= b.Last);
                if (lit) index = hover;
                bool active = lit || focused;
                Box(r, active ? Surface.Active : Surface.Bubble);
                Icon(Glyph.Skull, r.x+11, r.center.y, 19, active ? Ink : White);
                var kill = info.Kills[index];
                string title = Clock(kill.Time);
                if (b.Last > b.First) title += " ×" + (b.Last - b.First + 1);
                int font = 17;
                while (font > 11 && Width(title, font) > r.width-37) font--;
                Label(r.x+32, r.y, r.width-36, r.height, title, font, active ? Ink : White, false, TextAnchor.MiddleCenter);
                if (hot && ev.type == EventType.MouseDown && ev.button == 0)
                {
                    FocusKill(b.Next(selectedKill));
                    ev.Use();
                }
            }

            for (int i = 0; i < timeline.Points.Length; ++i)
            {
                float x = bar.x + timeline.Points[i];
                bool lit = i == hover || i == selectedKill;
                Fill(new Rect(x-2.5f, y+14, 5, 15), lit ? White : Gold);
            }
            float head = bar.x + bar.width * progress;
            Fill(new Rect(head-5, y+8, 10, 28), Ink);
            Fill(new Rect(head-3, y+8, 6, 28), White);

            float fraction = Mathf.Clamp01((cursor.x - bar.x) / bar.width);
            if (onBar || hover >= 0 || seekDrag)
            {
                string tooltip = Clock(fraction * info.Duration);
                if (hover >= 0)
                {
                    var k = info.Kills[hover];
                    tooltip = Clock(k.Time) + "    /    " + k.Name + "    /    " +
                        ItemText.Name(k.WeaponId, k.Weapon) + "    /    " + k.Distance.ToString("0.#") + Language.Pick(" м", " m");
                }
                float width = Mathf.Clamp(Width(tooltip, 16) + 40, 100, W - 64);
                var tip = new Rect(Mathf.Clamp(cursor.x - width/2, 30, W - width - 30),
                    y - 70 - timeline.Rows * 45, width, 39);
                Box(tip, Surface.Modal);
                Text(tip, tooltip, 16, White, TextAnchor.MiddleCenter);
                if (onBar && ev.type == EventType.MouseDown && ev.button == 0)
                {
                    if (hover >= 0) FocusKill(hover);
                    else { seekDrag = true; Seek(fraction * info.Duration); }
                    ev.Use();
                }
            }
            if (seekDrag)
            {
                if (ev.type == EventType.MouseDrag) { Seek(fraction * info.Duration); ev.Use(); }
                if (ev.type == EventType.MouseUp || !Input.GetMouseButton(0)) seekDrag = false;
            }

            y += 38;
            if (Button(new Rect(40, y, 147, 42), paused ? Glyph.Play : Glyph.Pause, paused ? Language.Pick("Пуск", "Play") : Language.Pick("Пауза", "Pause"), true)) TogglePause();
            if (Button(new Rect(199, y, 81, 42), Glyph.Minus, Language.Pick("5 с", "5 s"))) Seek(time - 5);
            if (Button(new Rect(292, y, 81, 42), Glyph.Plus, Language.Pick("5 с", "5 s"))) Seek(time + 5);
            bool hours = info.Duration >= 3600;
            Label(378, y, 188, 42, Clock(time) + " / " + Clock(info.Duration), hours ? 16 : 21, White, true, TextAnchor.MiddleCenter);
            if (Button(new Rect(570, y, 50, 42), Glyph.Minus, "", enabled:speed > 0)) speed--;
            Label(620, y, 79, 42, rates[speed].ToString("0.##") + "×", 18, White, false, TextAnchor.MiddleCenter);
            if (Button(new Rect(699, y, 47, 42), Glyph.Plus, "", enabled:speed + 1 < rates.Length)) speed++;
            if (Button(new Rect(758, y, 143, 42), Glyph.None, sound.Muted ? Language.Pick("Без звука", "Muted") : Language.Pick("Звук", "Sound"), sound.Muted, key:"M")) sound.Muted = !sound.Muted;
            Label(918, y, W - 1355, 42, info.Hz + Language.Pick(" Гц / ", " Hz / ") + info.Kills.Count + Language.Pick(" уб.", " kills"), 18, Muted, false, TextAnchor.MiddleRight);
            if (Button(new Rect(W-427, y, 192, 42), Glyph.None, Language.Pick("Предыдущее", "Previous"), enabled:timeline.Adjacent(time, selectedKill, false) >= 0, key:"J")) JumpKill(false);
            if (Button(new Rect(W-223, y, 183, 42), Glyph.None, Language.Pick("Следующее", "Next"), enabled:timeline.Adjacent(time, selectedKill, true) >= 0, key:"K")) JumpKill(true);
        }

        readonly System.Collections.Generic.List<Rect> tagAreas = new System.Collections.Generic.List<Rect>();

        void Tags()
        {
            tagAreas.Clear();
            float rosterBottom = ListY + ListHeight;
            float bottom = attached < 0 && Time.unscaledTime < hintStart + 11f ? DeckY - 103 - 45 * timeline.Rows : DeckY - 24 - 45 * timeline.Rows;
            foreach (int i in alive)
            {
                if (i == attached) continue;
                var vec = Cam.WorldToScreenPoint(tracks[i].Eye + Vector3.up * .29f);
                if (vec.z <= 0 || vec.x < 0 || vec.x > Screen.width || vec.y < 0 || vec.y > Screen.height) continue;
                string tag = info.Actors[i].Name;
                float width = Mathf.Min(270, Width(tag, 16, true) + 22);
                float center = vec.x / Scale;
                float top = H - vec.y / Scale - 30;
                if (center < (25 + RosterWidth) && top < rosterBottom || top < 76 || top > bottom) continue;
                float left = top < rosterBottom ? 30 + RosterWidth : 5;
                var rect = new Rect(Mathf.Clamp(center - width/2, left, W - width - 5), top, width, 30);
                // Stack nearby names without letting a distant label drift far from its actor.
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    if (rect.y < 76) break;
                    bool overlap = rect.yMax > bottom;
                    foreach (var other in tagAreas)
                        if (rect.Overlaps(other)) { overlap = true; break; }
                    if (!overlap) break;
                    rect.y -= 33;
                }
                if (rect.y < 76 || top - rect.y > 108 || rect.y < rosterBottom && rect.x < (25 + RosterWidth)) continue;
                tagAreas.Add(new Rect(rect.x - 3, rect.y - 2, width + 6, 34));
                float flash = tracks[i].Flash;
                Box(rect, Surface.Tag);
                Fill(new Rect(rect.x, rect.yMax-1.5f, rect.width, 1.5f), Sand);
                if (flash > 0) Fill(rect, new Color(1, .72f, .29f, flash));
                Text(rect, tag, 16, flash > .45f ? Color.black : world.Side(info, i).color, TextAnchor.MiddleCenter, true);
            }
        }

        void ShowReport()
        {
            Plugin.Log.Note($"User marker | map={ReplayLog.Map(info.Map)} Hz={info.Hz} muted={sound?.Muted} selected={selected} " + DiagnosticState);
            Plugin.Log.ShowReport();
        }

        void Instructions()
        {
            Fill(new Rect(0,0,W,H),new Color(0,0,0,.62f));
            var modal=new Rect(W/2-414,H/2-317,828,634);
            Box(modal, Surface.Modal);
            float x=modal.x+28,y=modal.y+18;
            Text(new Rect(x,y,660,51),Language.Pick("УПРАВЛЕНИЕ ПОВТОРОМ", "REPLAY CONTROLS"),24,Sand,TextAnchor.MiddleLeft,true);
            y+=65;
            void RowText(string key,string action)
            {
                Text(new Rect(x,y,228,34),key,17,Sand,TextAnchor.MiddleLeft,true);
                Text(new Rect(x+243,y,535,34),action,17,White);y+=35;
            }
            RowText($"{settings.Camera.MoveLabel}   /   {settings.Camera.HeightLabel}",Language.Pick("Движение   /   вниз и вверх", "Move   /   down and up"));
            RowText(Language.Pick("ПКМ   /   колесо", "RMB   /   wheel"),Language.Pick("Повернуть камеру   /   изменить угол обзора", "Rotate camera   /   change field of view"));
            RowText("Shift   /   Ctrl",Language.Pick("Быстрее   /   медленнее. Вместе — максимальная скорость", "Faster   /   slower. Hold both for maximum speed"));
            RowText(Language.Pick("ЛКМ по бойцу", "Click player"),Language.Pick("Подлететь, повторно — вид от лица, ещё раз — выйти", "Fly to player, click again for first person, again to exit"));
            RowText(Language.Pick("Стрелки вверх и вниз", "Up / down arrows"),Language.Pick("Предыдущий или следующий живой игрок", "Previous or next living player"));
            RowText("L   /   M",Language.Pick("Зрение, ПНВ, тепловизор   /   звук вкл. и выкл.", "Normal, night and thermal vision   /   toggle sound"));
            RowText("Tab",Language.Pick("Тактика, траектории выстрелов и линии взгляда", "Tactical view, shot paths and sight lines"));
            RowText(Language.Pick("Пробел   /   − +", "Space   /   − +"),Language.Pick("Пауза   /   изменить скорость", "Pause   /   change speed"));
            RowText(Language.Pick("Стрелки влево и вправо", "Left / right arrows"),Language.Pick("Перемотка на пять секунд", "Seek five seconds back or forward"));
            RowText(Language.Pick("Запятая   /   точка", "Comma   /   period"),Language.Pick("Шаг назад или вперёд на один интервал записи", "Step back or forward one recording interval"));
            RowText(Language.Pick("J   /   K   /   ЛКМ по метке", "J   /   K   /   Click marker"),Language.Pick("Перейти за две секунды до убийства", "Jump to two seconds before a kill"));
            RowText("H   /   F1   /   Esc",Language.Pick("Скрыть панели   /   справка   /   вернуться", "Hide panels   /   help   /   back"));
            Text(new Rect(x,y+5,690,39),Language.Pick("Бирюзовый — вы      •      Красный — ЧВК      •      Золотой — остальные", "Teal — you      •      Red — PMCs      •      Gold — others"),16,Muted);
            if(Button(new Rect(x,modal.yMax-70,240,44),Glyph.None,Language.Pick("Настройки", "Settings"),modal:true))viewSettings=true;
            if(Button(new Rect(modal.xMax-212,modal.yMax-70,183,44),Glyph.Close,Language.Pick("Понятно", "OK"),true,modal:true))help=false;
        }
    }
}
