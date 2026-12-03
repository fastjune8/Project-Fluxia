using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Lumen
{
    /// <summary>
    /// 화면 언어: 좌측 = 목표 수신기와 조건, 우측 = 시간 트랙, 하단 = 선택 장치/조작 안내.
    /// 메뉴(타이틀·일시정지·챕터·설정·엔딩)는 키보드·게임패드·마우스 모두로 움직인다.
    /// 색만으로 정보를 전달하지 않도록 아이콘·문자·패턴을 함께 쓴다.
    /// </summary>
    public class LumenHUD : MonoBehaviour
    {
        // ------------------------------------------------------------------
        // 스타일
        // ------------------------------------------------------------------
        Texture2D white;
        GUIStyle title, h1, h2, body, small, label, center, mono, btnText, btnTextL;
        float s = 1f;
        int lastH;
        float lastScale;

        static readonly Color Panel = new Color(0.02f, 0.04f, 0.09f, 0.72f);
        static readonly Color PanelHi = new Color(0.06f, 0.12f, 0.22f, 0.9f);
        static readonly Color Line = new Color(0.5f, 0.72f, 1f, 0.35f);
        static readonly Color Text = new Color(0.92f, 0.95f, 1f);
        static readonly Color Dim = new Color(0.60f, 0.70f, 0.86f);
        static readonly Color Faint = new Color(0.42f, 0.48f, 0.58f);

        LumenSettings S => LumenGame.I.settings;

        void Styles()
        {
            if (white == null)
            {
                white = new Texture2D(1, 1);
                white.SetPixel(0, 0, Color.white);
                white.Apply();
            }
            float scale = LumenGame.I != null && LumenGame.I.settings != null ? LumenGame.I.settings.uiScale : 1f;
            if (title != null && lastH == Screen.height && Mathf.Approximately(lastScale, scale)) return;
            lastH = Screen.height;
            lastScale = scale;
            s = Mathf.Clamp(Screen.height / 900f, 0.75f, 2.2f) * scale;

            GUIStyle Make(int size, FontStyle fs, Color c, TextAnchor a = TextAnchor.UpperLeft)
            {
                var g = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(size * s), fontStyle = fs, alignment = a, wordWrap = true, richText = true };
                g.normal.textColor = c;
                return g;
            }
            title = Make(96, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            h1 = Make(22, FontStyle.Bold, Text);
            h2 = Make(18, FontStyle.Bold, Text);
            body = Make(16, FontStyle.Normal, Text);
            small = Make(13, FontStyle.Normal, Dim);
            label = Make(13, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            center = Make(20, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            mono = Make(14, FontStyle.Bold, Text);
            btnText = Make(17, FontStyle.Bold, Text, TextAnchor.MiddleCenter);
            btnText.wordWrap = false;
            btnTextL = Make(16, FontStyle.Normal, Text, TextAnchor.MiddleLeft);
            btnTextL.wordWrap = false;
        }

        void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }

        void PanelBox(Rect r)
        {
            Fill(r, Panel);
            Fill(new Rect(r.x, r.y, r.width, 1), Line);
        }

        void Bar(Rect r, float v, Color c, Color bg)
        {
            Fill(r, bg);
            Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), c);
        }

        // ------------------------------------------------------------------
        // 메뉴 틀: 화면 스택 + 공간 탐색 포커스
        // ------------------------------------------------------------------
        enum Screen_ { None, Title, Pause, Chapters, Settings, Ending }

        readonly List<Screen_> stack = new List<Screen_>();
        Screen_ Top => stack.Count > 0 ? stack[stack.Count - 1] : Screen_.None;
        LumenGame.Mode lastMode = (LumenGame.Mode)(-1);

        int focus;
        int itemIndex;                       // 이번 OnGUI 호출에서 등록된 항목 수
        readonly List<Rect> rectsNow = new List<Rect>(), rectsLast = new List<Rect>();
        readonly List<bool> adjNow = new List<bool>(), adjLast = new List<bool>();
        bool pendingConfirm;
        int pendingAdjust;
        Vector2 lastMouse;
        bool mouseMoved;
        float openTime;                      // 현재 화면이 열린 시각 (등장 애니메이션)

        int settingsTab;
        int chapterSel;
        int resolutionIdx = -1;
        LumenInput.Act? rebinding;
        float endingTime;

        void Open(Screen_ sc)
        {
            stack.Add(sc);
            focus = 0;
            rectsLast.Clear(); adjLast.Clear();
            openTime = Time.unscaledTime;
            if (sc == Screen_.Chapters) { chapterSel = LumenGame.I.ChapterOf(LumenGame.I.roomIndex); focus = chapterSel; }
            if (sc == Screen_.Settings) resolutionIdx = -1;
        }

        void Back()
        {
            var g = LumenGame.I;
            if (Top == Screen_.Settings) g.SaveSettings();
            if (stack.Count > 1)
            {
                stack.RemoveAt(stack.Count - 1);
                focus = 0;
                rectsLast.Clear(); adjLast.Clear();
                openTime = Time.unscaledTime;
                g.Sfx.UiBack();
            }
            else if (Top == Screen_.Pause)
            {
                g.Sfx.UiBack();
                g.Resume();
            }
        }

        void SyncRoot(LumenGame g)
        {
            if (g.mode == lastMode) return;
            lastMode = g.mode;
            stack.Clear();
            switch (g.mode)
            {
                case LumenGame.Mode.Title: Open(Screen_.Title); break;
                case LumenGame.Mode.Paused: Open(Screen_.Pause); break;
                case LumenGame.Mode.Ending: Open(Screen_.Ending); endingTime = Time.unscaledTime; break;
            }
        }

        void Update()
        {
            var g = LumenGame.I;
            if (g == null) return;
            SyncRoot(g);
            if (Top == Screen_.None) return;

            // 키 재설정 대기: 다음에 누르는 키가 그 동작의 키가 된다
            if (rebinding.HasValue)
            {
                var k = LumenInput.AnyKeyDown();
                if (k == Key.Escape) { rebinding = null; g.Sfx.UiBack(); }
                else if (k != Key.None)
                {
                    LumenInput.SetKey(rebinding.Value, k);
                    rebinding = null;
                    g.SaveSettings();
                    g.Sfx.UiConfirm();
                }
                return;
            }

            var nav = LumenInput.MenuNav();
            if (nav != Vector2Int.zero)
            {
                bool adjustable = focus < adjLast.Count && adjLast[focus];
                if (nav.x != 0 && adjustable) pendingAdjust = nav.x;
                else MoveFocus(nav, g);
            }
            if (LumenInput.MenuConfirm()) pendingConfirm = true;

            int tab = LumenInput.MenuTab();
            if (tab != 0 && Top == Screen_.Settings) { settingsTab = (settingsTab + tab + 4) % 4; focus = 0; g.Sfx.UiMove(); }
            if (tab != 0 && Top == Screen_.Chapters) { chapterSel = Mathf.Clamp(chapterSel + tab, 0, g.Chapters().Count - 1); g.Sfx.UiMove(); }

            bool sameFrameAsPause = Time.frameCount == g.pausedFrame;
            if (!sameFrameAsPause)
            {
                if (LumenInput.MenuBack()) Back();
                else if (Top == Screen_.Pause && LumenInput.Down(LumenInput.Act.Pause)) { g.Sfx.UiBack(); g.Resume(); }
            }
        }

        /// <summary>방향으로 가장 가까운 항목으로 포커스를 옮긴다 (목록·격자 모두).</summary>
        void MoveFocus(Vector2Int dir, LumenGame g)
        {
            if (rectsLast.Count == 0) return;
            if (focus >= rectsLast.Count) { focus = 0; return; }
            var from = rectsLast[focus].center;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < rectsLast.Count; i++)
            {
                if (i == focus) continue;
                var d = rectsLast[i].center - from;
                float along = dir.x != 0 ? d.x * dir.x : d.y * dir.y;
                if (along <= 1f) continue;
                float across = dir.x != 0 ? Mathf.Abs(d.y) : Mathf.Abs(d.x);
                float score = along + across * 2.2f;
                if (score < bestScore) { bestScore = score; best = i; }
            }
            if (best < 0 && dir.y != 0)   // 목록 끝에서 반대쪽으로 감기
            {
                float edge = dir.y > 0 ? float.MaxValue : float.MinValue;
                for (int i = 0; i < rectsLast.Count; i++)
                {
                    float y = rectsLast[i].center.y;
                    if (dir.y > 0 ? y < edge : y > edge) { edge = y; best = i; }
                }
            }
            if (best >= 0 && best != focus) { focus = best; g.Sfx.UiMove(); }
        }

        int Register(Rect r, bool adjustable)
        {
            int idx = itemIndex++;
            if (Event.current.type == EventType.Repaint)
            {
                rectsNow.Add(r);
                adjNow.Add(adjustable);
                if (mouseMoved && r.Contains(Event.current.mousePosition) && focus != idx) focus = idx;
            }
            return idx;
        }

        bool TakeConfirm(int idx)
        {
            if (pendingConfirm && idx == focus) { pendingConfirm = false; return true; }
            return false;
        }

        int TakeAdjust(int idx)
        {
            if (pendingAdjust != 0 && idx == focus) { int v = pendingAdjust; pendingAdjust = 0; return v; }
            return 0;
        }

        /// <summary>메뉴 버튼. 포커스되면 빛줄기 색 막대와 밝은 바탕.</summary>
        bool Button(Rect r, string text, bool enabled = true, bool leftAlign = false, string sub = null)
        {
            int idx = Register(r, false);
            bool focused = idx == focus;
            bool clicked = GUI.Button(r, GUIContent.none, GUIStyle.none) && enabled;
            if (Event.current.type == EventType.Repaint)
            {
                Fill(r, focused ? PanelHi : Panel);
                if (focused)
                {
                    Fill(new Rect(r.x, r.y, 4 * s, r.height), Art.LiveBeam);
                    Fill(new Rect(r.x, r.yMax - 1, r.width, 1), new Color(Art.LiveBeam.r, Art.LiveBeam.g, Art.LiveBeam.b, 0.6f));
                }
                var st = leftAlign ? btnTextL : btnText;
                var old = st.normal.textColor;
                st.normal.textColor = !enabled ? Faint : focused ? Color.white : Text;
                var tr = leftAlign ? new Rect(r.x + 16 * s, r.y, r.width - 24 * s, r.height) : r;
                if (sub != null)
                {
                    GUI.Label(new Rect(tr.x, tr.y, tr.width, tr.height * 0.62f), text, st);
                    var ss = new GUIStyle(small) { alignment = leftAlign ? TextAnchor.UpperLeft : TextAnchor.UpperCenter, wordWrap = false };
                    GUI.Label(new Rect(tr.x, tr.y + tr.height * 0.55f, tr.width, tr.height * 0.45f), sub, ss);
                }
                else GUI.Label(tr, text, st);
                st.normal.textColor = old;
            }
            if (TakeConfirm(idx)) clicked = enabled;
            if (clicked) LumenGame.I.Sfx.UiConfirm();
            return clicked;
        }

        /// <summary>좌우로 조절하는 값 (슬라이더). 마우스로 끌어도 된다.</summary>
        float Slider(Rect r, string name, float v, float min, float max, float step, System.Func<float, string> fmt)
        {
            int idx = Register(r, true);
            bool focused = idx == focus;
            float nv = v;
            int adj = TakeAdjust(idx);
            if (adj != 0) nv = Mathf.Clamp(Mathf.Round((v + adj * step) / step) * step, min, max);

            var bar = new Rect(r.x + r.width * 0.5f, r.y + r.height * 0.5f - 4 * s, r.width * 0.36f, 8 * s);
            var e = Event.current;
            var hit = new Rect(bar.x - 6 * s, r.y, bar.width + 12 * s, r.height);
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 && hit.Contains(e.mousePosition))
            {
                float u = Mathf.Clamp01((e.mousePosition.x - bar.x) / bar.width);
                nv = Mathf.Round((min + u * (max - min)) / step) * step;
                focus = idx;
                e.Use();
            }
            if (e.type == EventType.Repaint)
            {
                Fill(r, focused ? PanelHi : Panel);
                if (focused) Fill(new Rect(r.x, r.y, 4 * s, r.height), Art.LiveBeam);
                GUI.Label(new Rect(r.x + 16 * s, r.y, r.width * 0.5f - 16 * s, r.height), name, btnTextL);
                float u = Mathf.InverseLerp(min, max, v);
                Bar(bar, u, focused ? Art.LiveBeam : Dim, new Color(1, 1, 1, 0.12f));
                Fill(new Rect(bar.x + bar.width * u - 3 * s, bar.y - 4 * s, 6 * s, bar.height + 8 * s), Color.white);
                var vs = new GUIStyle(btnTextL) { alignment = TextAnchor.MiddleRight };
                GUI.Label(new Rect(bar.xMax, r.y, r.xMax - bar.xMax - 14 * s, r.height), fmt(v), vs);
                if (focused) GUI.Label(new Rect(bar.x - 22 * s, r.y, 18 * s, r.height), "◀", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });
            }
            if (!Mathf.Approximately(nv, v)) LumenGame.I.Sfx.UiMove();
            return nv;
        }

        /// <summary>켜기/끄기 항목.</summary>
        bool Toggle(Rect r, string name, bool v, string desc = null)
        {
            int idx = Register(r, true);
            bool focused = idx == focus;
            bool nv = v;
            if (GUI.Button(r, GUIContent.none, GUIStyle.none)) nv = !v;
            if (TakeConfirm(idx) || TakeAdjust(idx) != 0) nv = !v;
            if (Event.current.type == EventType.Repaint)
            {
                Fill(r, focused ? PanelHi : Panel);
                if (focused) Fill(new Rect(r.x, r.y, 4 * s, r.height), Art.LiveBeam);
                GUI.Label(new Rect(r.x + 16 * s, r.y, r.width * 0.62f, r.height), name, btnTextL);
                // 켜짐/꺼짐: 색 + 글자 + 스위치 위치 (색만으로 구분하지 않는다)
                var sw = new Rect(r.xMax - 92 * s, r.y + r.height * 0.5f - 11 * s, 42 * s, 22 * s);
                Fill(sw, v ? new Color(Art.LiveBeam.r, Art.LiveBeam.g, Art.LiveBeam.b, 0.55f) : new Color(1, 1, 1, 0.12f));
                Fill(new Rect(v ? sw.xMax - 20 * s : sw.x + 2 * s, sw.y + 2 * s, 18 * s, 18 * s), Color.white);
                GUI.Label(new Rect(sw.xMax + 6 * s, r.y, 44 * s, r.height), v ? "켜짐" : "꺼짐", new GUIStyle(small) { alignment = TextAnchor.MiddleLeft });
                if (desc != null && focused) DescLine = desc;
            }
            if (nv != v) LumenGame.I.Sfx.UiMove();
            return nv;
        }

        /// <summary>여러 값 중 하나 (좌우로 고른다).</summary>
        int Choice(Rect r, string name, int idxValue, IList<string> options)
        {
            int idx = Register(r, true);
            bool focused = idx == focus;
            int nv = idxValue;
            int adj = TakeAdjust(idx);
            if (GUI.Button(r, GUIContent.none, GUIStyle.none) || TakeConfirm(idx)) adj = 1;
            if (adj != 0 && options.Count > 0) nv = (idxValue + adj + options.Count) % options.Count;
            if (Event.current.type == EventType.Repaint)
            {
                Fill(r, focused ? PanelHi : Panel);
                if (focused) Fill(new Rect(r.x, r.y, 4 * s, r.height), Art.LiveBeam);
                GUI.Label(new Rect(r.x + 16 * s, r.y, r.width * 0.5f, r.height), name, btnTextL);
                string val = options.Count > 0 ? options[Mathf.Clamp(idxValue, 0, options.Count - 1)] : "-";
                GUI.Label(new Rect(r.x + r.width * 0.5f, r.y, r.width * 0.5f - 14 * s, r.height), $"◀  {val}  ▶", new GUIStyle(btnTextL) { alignment = TextAnchor.MiddleCenter });
            }
            if (nv != idxValue) LumenGame.I.Sfx.UiMove();
            return nv;
        }

        string DescLine;

        // ------------------------------------------------------------------
        void OnGUI()
        {
            var g = LumenGame.I;
            if (g == null) return;
            Styles();
            GUI.depth = 0;
            itemIndex = 0;
            if (Event.current.type == EventType.Repaint)
            {
                var mp = Event.current.mousePosition;
                mouseMoved = (mp - lastMouse).sqrMagnitude > 1f;
                lastMouse = mp;
                rectsNow.Clear(); adjNow.Clear();
                DescLine = null;
            }

            switch (g.mode)
            {
                case LumenGame.Mode.Title:
                    if (Top == Screen_.Title) DrawTitle(g);
                    break;
                case LumenGame.Mode.Ending:
                    if (Top == Screen_.Ending) DrawEnding(g);
                    break;
                default:
                    if (g.room != null && Top != Screen_.Settings && Top != Screen_.Chapters)
                    {
                        bool menu = g.mode == LumenGame.Mode.Paused;
                        DrawWorldLabels(g);
                        DrawGoals(g);
                        DrawTrack(g);
                        if (!menu) { DrawBottom(g); DrawCenter(g); }
                    }
                    if (g.mode == LumenGame.Mode.Paused && Top == Screen_.Pause) DrawPause(g);
                    break;
            }
            if (Top == Screen_.Chapters) DrawChapters(g);
            if (Top == Screen_.Settings) DrawSettings(g);
            if (Top != Screen_.None) DrawMenuFooter();

            if (g.flash > 0.001f)
                Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.85f, 0.95f, 1f, g.flash * 0.5f));
            if (g.fade > 0.001f && g.mode != LumenGame.Mode.Title)
                Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(Art.Background.r, Art.Background.g, Art.Background.b, g.fade));

            if (Event.current.type == EventType.Repaint)
            {
                rectsLast.Clear(); rectsLast.AddRange(rectsNow);
                adjLast.Clear(); adjLast.AddRange(adjNow);
                if (focus >= rectsLast.Count && rectsLast.Count > 0) focus = rectsLast.Count - 1;
                pendingConfirm = false;   // 이번 프레임에 받을 항목이 없었으면 버린다
                pendingAdjust = 0;
            }
        }

        float Appear => Mathf.Clamp01((Time.unscaledTime - openTime) / 0.25f);

        void Dim_(float a) => Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0.01f, 0.04f, a));

        void DrawMenuFooter()
        {
            string txt = rebinding.HasValue
                ? "새 키를 누르세요 · Esc 취소"
                : $"[{(LumenInput.UsingGamepad ? "L스틱/D패드" : "방향키")}] 이동 · [{LumenInput.ConfirmPrompt}] 선택 · [{LumenInput.BackPrompt}] 뒤로"
                  + (Top == Screen_.Settings ? $" · [{(LumenInput.UsingGamepad ? "LB/RB" : "PgUp/PgDn")}] 탭" : "");
            var st = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(0, Screen.height - 40 * s, Screen.width, 28 * s), txt, st);
        }

        // ------------------------------------------------------------------
        // 타이틀
        // ------------------------------------------------------------------
        void DrawTitle(LumenGame g)
        {
            Dim_(0.35f);
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.34f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 1.2f);
            var glow = new GUIStyle(title);
            for (int i = 0; i < 6; i++)
            {
                float ang = i / 6f * Mathf.PI * 2f, rr = (3f + 2f * pulse) * s;
                glow.normal.textColor = new Color(0.45f, 0.7f, 1f, 0.12f);
                GUI.Label(new Rect(Mathf.Cos(ang) * rr, cy - 70 * s + Mathf.Sin(ang) * rr, Screen.width, 120 * s), "LUMEN", glow);
            }
            GUI.Label(new Rect(0, cy - 70 * s, Screen.width, 120 * s), "LUMEN", title);
            Fill(new Rect(cx - 110 * s, cy + 52 * s, 220 * s, 3 * s), Art.LiveBeam);
            GUI.Label(new Rect(0, cy + 66 * s, Screen.width, 36 * s), "빛 · 거울 · 시간", new GUIStyle(center) { fontStyle = FontStyle.Normal });
            var tag = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(0, cy + 100 * s, Screen.width, 28 * s), "빛은 경로를 만들고, 거울은 경로를 바꾸며, 시간은 그 경로를 다시 쓴다.", tag);

            float bw = 320 * s, bh = 48 * s, gap = 10 * s, by = cy + 150 * s;
            float off = (1f - Appear) * 20 * s;
            bool cont = g.HasSave;
            if (cont)
            {
                var lv = g.levels[g.roomIndex];
                if (Button(new Rect(cx - bw / 2, by + off, bw, bh + 8 * s), "이어하기", true, false, $"{g.roomIndex + 1}. {lv.name}")) g.StartGame(false);
                by += bh + 8 * s + gap;
                if (Button(new Rect(cx - bw / 2, by + off, bw, bh), "첫 방부터")) g.StartGame(true);
            }
            else if (Button(new Rect(cx - bw / 2, by + off, bw, bh), "시작하기")) g.StartGame(true);
            by += bh + gap;
            if (Button(new Rect(cx - bw / 2, by + off, bw, bh), "챕터 선택")) Open(Screen_.Chapters);
            by += bh + gap;
            if (Button(new Rect(cx - bw / 2, by + off, bw, bh), "설정")) Open(Screen_.Settings);
            by += bh + gap;
            if (Button(new Rect(cx - bw / 2, by + off, bw, bh), "종료")) g.Quit();

            int cleared = g.save.ClearedCount(g.levels);
            if (cleared > 0)
                GUI.Label(new Rect(0, by + bh + 16 * s, Screen.width, 22 * s), $"푼 방 {cleared} / {g.levels.Count}", tag);
        }

        // ------------------------------------------------------------------
        // 일시정지
        // ------------------------------------------------------------------
        void DrawPause(LumenGame g)
        {
            Dim_(0.6f * Appear);
            float w = 380 * s, x = Screen.width / 2f - w / 2, y = Screen.height * 0.16f;
            GUI.Label(new Rect(x, y, w, 40 * s), "일시정지", new GUIStyle(h1) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(30 * s) });
            y += 46 * s;
            GUI.Label(new Rect(x, y, w, 24 * s), $"{g.room.data.chapter}  ·  {g.roomIndex + 1}. {g.room.data.name}", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });
            y += 40 * s;
            float bh = 46 * s, gap = 9 * s;
            if (Button(new Rect(x, y, w, bh), "계속하기")) { g.Resume(); }
            y += bh + gap;
            if (Button(new Rect(x, y, w, bh), "방 다시 시작")) g.RestartRoom();
            y += bh + gap;
            bool canHint = !g.solved && (!string.IsNullOrEmpty(g.room.data.nudge) || !string.IsNullOrEmpty(g.room.data.hint));
            if (Button(new Rect(x, y, w, bh), g.hintStage == 0 ? "힌트 보기" : g.hintStage == 1 ? "자세한 힌트 보기" : "힌트 닫기", canHint))
            {
                g.CycleHint();
                g.Resume();
            }
            y += bh + gap;
            if (Button(new Rect(x, y, w, bh), "챕터 · 방 선택")) Open(Screen_.Chapters);
            y += bh + gap;
            if (Button(new Rect(x, y, w, bh), "설정")) Open(Screen_.Settings);
            y += bh + gap;
            if (Button(new Rect(x, y, w, bh), "타이틀로")) g.ToTitle();
            y += bh + gap;
            if (Button(new Rect(x, y, w, bh), "게임 종료")) g.Quit();
        }

        // ------------------------------------------------------------------
        // 챕터 · 방 선택
        // ------------------------------------------------------------------
        void DrawChapters(LumenGame g)
        {
            Dim_(0.78f);
            var ch = g.Chapters();
            chapterSel = Mathf.Clamp(chapterSel, 0, ch.Count - 1);
            float W = Mathf.Min(1060 * s, Screen.width - 60 * s), x0 = Screen.width / 2f - W / 2, y0 = Screen.height * 0.1f;
            GUI.Label(new Rect(x0, y0, W, 40 * s), "챕터 · 방 선택", new GUIStyle(h1) { fontSize = Mathf.RoundToInt(28 * s) });
            y0 += 52 * s;

            // 왼쪽: 챕터 목록 (선택하면 그 챕터 첫 방부터 시작)
            float lw = 300 * s, bh = 50 * s, gap = 8 * s, y = y0;
            for (int i = 0; i < ch.Count; i++)
            {
                int first = ch[i].first, last = i + 1 < ch.Count ? ch[i + 1].first : g.levels.Count;
                int done = 0;
                for (int k = first; k < last; k++) if (g.IsCleared(k)) done++;
                var r = new Rect(x0, y, lw, bh);
                bool clicked = Button(r, ch[i].label, true, true, $"{done} / {last - first} 완료");
                if (focus == itemIndex - 1 && Event.current.type == EventType.Repaint) chapterSel = i;
                if (i == chapterSel) Fill(new Rect(r.xMax, r.y + r.height * 0.5f - 1, 14 * s, 2), Art.LiveBeam);
                if (clicked) { g.JumpToChapter(i); stack.Clear(); lastMode = (LumenGame.Mode)(-1); }
                y += bh + gap;
            }

            // 오른쪽: 선택한 챕터의 방들
            float rx = x0 + lw + 30 * s, rw = W - lw - 30 * s;
            int cf = ch[chapterSel].first, cl = chapterSel + 1 < ch.Count ? ch[chapterSel + 1].first : g.levels.Count;
            GUI.Label(new Rect(rx, y0, rw, 26 * s), ch[chapterSel].label, h2);
            GUI.Label(new Rect(rx, y0 + 26 * s, rw, 22 * s), LumenGame.ChapterLine(ch[chapterSel].label), small);
            const int cols = 2;
            float cw = (rw - gap) / cols, rh = 46 * s, ry = y0 + 60 * s;
            for (int k = cf; k < cl; k++)
            {
                int j = k - cf;
                var r = new Rect(rx + (j % cols) * (cw + gap), ry + (j / cols) * (rh + gap), cw, rh);
                bool open = g.IsUnlocked(k);
                string mark = g.IsCleared(k) ? "  · 완료" : "";
                string text = open ? $"{k + 1}. {g.levels[k].name}{mark}" : $"{k + 1}. 잠김";
                if (Button(r, text, open, true))
                {
                    stack.Clear();
                    lastMode = (LumenGame.Mode)(-1);
                    g.SelectRoom(k);
                }
            }
            GUI.Label(new Rect(rx, Screen.height - 90 * s, rw, 40 * s),
                "왼쪽 챕터를 고르면 그 챕터 첫 방부터 시작합니다 (앞의 방들은 열립니다). 오른쪽에서는 열린 방으로 바로 갈 수 있습니다.", small);
        }

        // ------------------------------------------------------------------
        // 설정
        // ------------------------------------------------------------------
        static readonly string[] TabNames = { "오디오", "화면", "조작", "접근성" };

        void DrawSettings(LumenGame g)
        {
            Dim_(0.8f);
            var st = S;
            float W = Mathf.Min(760 * s, Screen.width - 60 * s), x0 = Screen.width / 2f - W / 2, y = Screen.height * 0.08f;
            GUI.Label(new Rect(x0, y, W, 40 * s), "설정", new GUIStyle(h1) { fontSize = Mathf.RoundToInt(28 * s) });
            y += 50 * s;

            // 탭
            float tw = (W - 3 * 8 * s) / 4f;
            for (int i = 0; i < 4; i++)
            {
                var r = new Rect(x0 + i * (tw + 8 * s), y, tw, 40 * s);
                if (Button(r, TabNames[i])) { settingsTab = i; }
                if (i == settingsTab) Fill(new Rect(r.x, r.yMax + 2 * s, r.width, 3 * s), Art.LiveBeam);
            }
            y += 56 * s;

            float rh = 46 * s, gap = 7 * s;
            bool changed = false;
            Rect Row() { var r = new Rect(x0, y, W, rh); y += rh + gap; return r; }

            switch (settingsTab)
            {
                case 0:
                {
                    float v;
                    v = Slider(Row(), "전체 음량", st.masterVolume, 0f, 1f, 0.05f, Pct); if (v != st.masterVolume) { st.masterVolume = v; changed = true; }
                    v = Slider(Row(), "음악", st.musicVolume, 0f, 1f, 0.05f, Pct); if (v != st.musicVolume) { st.musicVolume = v; changed = true; }
                    v = Slider(Row(), "효과음", st.sfxVolume, 0f, 1f, 0.05f, Pct); if (v != st.sfxVolume) { st.sfxVolume = v; changed = true; }
                    GUI.Label(new Rect(x0, y + 8 * s, W, 40 * s), "음악은 방의 수신기가 켜질수록 겹이 늘어납니다.", small);
                    break;
                }
                case 1:
                {
                    bool b = Toggle(Row(), "전체 화면", st.fullscreen);
                    if (b != st.fullscreen) { st.fullscreen = b; changed = true; st.ApplyDisplay(); }
                    var res = LumenSettings.Resolutions();
                    if (resolutionIdx < 0) { resolutionIdx = res.IndexOf(st.CurrentResolution); if (resolutionIdx < 0) resolutionIdx = res.Count - 1; }
                    var names = new List<string>();
                    foreach (var rr in res) names.Add($"{rr.x} × {rr.y}");
                    int ni = Choice(Row(), "해상도", resolutionIdx, names);
                    if (ni != resolutionIdx && ni >= 0 && ni < res.Count)
                    {
                        resolutionIdx = ni;
                        st.resolutionW = res[ni].x; st.resolutionH = res[ni].y;
                        changed = true; st.ApplyDisplay();
                    }
                    b = Toggle(Row(), "수직 동기화", st.vsync); if (b != st.vsync) { st.vsync = b; changed = true; }
                    float v = Slider(Row(), "글자 · UI 크기", st.uiScale, 0.8f, 1.5f, 0.05f, Pct); if (v != st.uiScale) { st.uiScale = v; changed = true; }
                    b = Toggle(Row(), "필름 효과 (그레인 · 색수차)", st.filmEffects); if (b != st.filmEffects) { st.filmEffects = b; changed = true; }
#if UNITY_EDITOR
                    GUI.Label(new Rect(x0, y + 8 * s, W, 40 * s), "에디터에서는 전체 화면과 해상도가 적용되지 않습니다 (빌드에서 적용).", small);
#endif
                    break;
                }
                case 2:
                {
                    var small2 = new GUIStyle(small) { alignment = TextAnchor.MiddleLeft };
                    rh = 38 * s; gap = 5 * s;
                    foreach (var a in LumenInput.Rebindable)
                    {
                        var r = Row();
                        string keyName = rebinding == a ? "… 키 입력 대기" : LumenInput.KeyLabel(LumenInput.KeyOf(a));
                        if (Button(r, "", true, true)) { rebinding = a; }
                        if (Event.current.type == EventType.Repaint)
                        {
                            GUI.Label(new Rect(r.x + 16 * s, r.y, r.width * 0.6f, r.height), LumenInput.ActName(a), btnTextL);
                            GUI.Label(new Rect(r.x + r.width * 0.6f, r.y, r.width * 0.4f - 16 * s, r.height), keyName, new GUIStyle(btnTextL) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold });
                        }
                    }
                    if (Button(Row(), "기본값으로 되돌리기")) { LumenInput.ResetDefaults(); g.SaveSettings(); }
                    GUI.Label(new Rect(x0, y + 2 * s, W, 60 * s),
                        "게임패드: L스틱 이동 · A 상호작용 · X 반대 회전 · RB 시간 트랙 · Back 되돌리기 · Y 힌트 · LB/R스틱 카메라 · Start 메뉴\n방향키 이동, Space 상호작용, Esc 메뉴는 항상 함께 쓸 수 있습니다.", small2);
                    break;
                }
                case 3:
                {
                    bool b = Toggle(Row(), "움직임 줄이기", st.reduceMotion, "카메라 숨결, 타이틀 회전, 화면 흔들림, 떠다니는 장식의 움직임을 줄입니다.");
                    if (b != st.reduceMotion) { st.reduceMotion = b; changed = true; }
                    b = Toggle(Row(), "화면 흔들림", st.screenShake, "문이 열릴 때 화면이 살짝 흔들립니다.");
                    if (b != st.screenShake) { st.screenShake = b; changed = true; }
                    float v = Slider(Row(), "빛줄기 굵기", st.beamWidth, 1f, 2f, 0.1f, x => $"{x:0.0}×");
                    if (v != st.beamWidth) { st.beamWidth = v; changed = true; }
                    b = Toggle(Row(), "힌트 안내", st.hintPrompts, "한참 동안 진척이 없으면 힌트를 볼 수 있다고 알려 줍니다. 힌트 내용은 직접 열기 전에는 보이지 않습니다.");
                    if (b != st.hintPrompts) { st.hintPrompts = b; changed = true; }
                    b = Toggle(Row(), "카메라 회전 방향 반전", st.invertCameraRotate);
                    if (b != st.invertCameraRotate) { st.invertCameraRotate = b; changed = true; }
                    b = Toggle(Row(), "정확한 수치 표시", st.showNumbers, "수신기에 필요한 세기와 지금 세기, 관측 신호의 도착 시차를 숫자로도 보여 줍니다.");
                    if (b != st.showNumbers) { st.showNumbers = b; changed = true; }
                    v = Slider(Row(), "방 초기화 길게 누르기", st.resetHoldTime, 0.5f, 2f, 0.1f, x => $"{x:0.0}초");
                    if (v != st.resetHoldTime) { st.resetHoldTime = v; changed = true; }
                    if (DescLine != null) GUI.Label(new Rect(x0, y + 8 * s, W, 44 * s), DescLine, small);
                    break;
                }
            }

            if (changed) { st.Apply(false); }
        }

        static string Pct(float v) => $"{Mathf.RoundToInt(v * 100)}%";

        // ------------------------------------------------------------------
        // 엔딩
        // ------------------------------------------------------------------
        static readonly string[] EndingLines =
        {
            "빛은 곧게 나아갔고, 거울은 그 길을 바꾸었다.",
            "나뉜 빛은 약해졌지만, 기억된 빛은 다시 돌아왔다.",
            "질량은 길을 휘게 했고, 동시는 서 있는 자리에 따라 달라졌다.",
            "그리고 블랙홀로 들어간 빛은, 다른 곳에서 다시 빛났다.",
            "과거의 빛과 현재의 빛을 함께 쓰는 것 — 그것이 루멘이다.",
        };

        void DrawEnding(LumenGame g)
        {
            Dim_(0.6f);
            float t = Time.unscaledTime - endingTime;
            float y = Screen.height * 0.14f;
            GUI.Label(new Rect(0, y, Screen.width, 120 * s), "LUMEN", title);
            y += 120 * s;
            GUI.Label(new Rect(0, y, Screen.width, 40 * s), "모든 방의 빛을 되살렸습니다", center);
            y += 56 * s;

            var line = new GUIStyle(body) { alignment = TextAnchor.MiddleCenter };
            for (int i = 0; i < EndingLines.Length; i++)
            {
                float a = Mathf.Clamp01((t - 1.0f - i * 1.6f) / 1.2f);
                if (a <= 0f) break;
                var old = GUI.color;
                GUI.color = new Color(1, 1, 1, a);
                GUI.Label(new Rect(0, y, Screen.width, 28 * s), EndingLines[i], line);
                GUI.color = old;
                y += 32 * s;
            }
            y = Mathf.Max(y, Screen.height * 0.14f + 176 * s + EndingLines.Length * 32 * s) + 20 * s;

            int m = Mathf.FloorToInt(g.totalTime / 60f), sec = Mathf.FloorToInt(g.totalTime % 60f);
            int cleared = g.save.ClearedCount(g.levels);
            int noHint = 0;
            foreach (var lv in g.levels) if (g.save.IsCleared(lv.id) && !g.save.hintRooms.Contains(lv.id)) noHint++;
            var stat = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(16 * s) };
            GUI.Label(new Rect(0, y, Screen.width, 26 * s), $"플레이 시간 {m}분 {sec}초   ·   푼 방 {cleared} / {g.levels.Count}   ·   힌트 없이 푼 방 {noHint}", stat);
            y += 48 * s;

            if (t < 1.0f + EndingLines.Length * 1.6f) return;   // 글이 다 나온 뒤에 버튼
            float bw = 280 * s, bh = 46 * s, cx = Screen.width / 2f;
            if (Button(new Rect(cx - bw / 2, y, bw, bh), "첫 방부터 다시")) g.StartGame(true);
            y += bh + 9 * s;
            if (Button(new Rect(cx - bw / 2, y, bw, bh), "챕터 선택")) Open(Screen_.Chapters);
            y += bh + 9 * s;
            if (Button(new Rect(cx - bw / 2, y, bw, bh), "타이틀로")) g.ToTitle();
        }

        // ------------------------------------------------------------------
        // 좌측: 목표
        // ------------------------------------------------------------------
        void DrawGoals(LumenGame g)
        {
            var room = g.room;
            float w = 340 * s, pad = 14 * s;
            int n = room.receivers.Count;
            bool turntable = room.data.reveal == "turntable";
            float h = 150 * s + n * 30 * s + (room.HasObservers ? 52 * s : 0f) + (turntable ? 26 * s : 0f);
            var r = new Rect(18 * s, 18 * s, w, h);
            PanelBox(r);
            float x = r.x + pad, y = r.y + pad, iw = w - pad * 2;

            GUI.Label(new Rect(x, y, iw, 18 * s), $"{room.data.chapter}  ·  방 {g.roomIndex + 1}/{g.levels.Count}", small);
            y += 20 * s;
            GUI.Label(new Rect(x, y, iw, 30 * s), room.data.name, h1);
            y += 32 * s;
            GUI.Label(new Rect(x, y, iw, 40 * s), room.data.question, new GUIStyle(small) { fontStyle = FontStyle.Italic });
            y += 40 * s;

            foreach (var d in room.receivers)
            {
                bool strong = d.threshold > 0.75f;
                float I = Mathf.Max(d.liveIntensity, d.ghostIntensity);
                string icon = d.observed ? "◎" : strong ? "◈" : "◇";
                string src = d.lit ? (d.ghostIntensity > d.liveIntensity ? " <color=#FFA040>과거</color>" : " <color=#40E6FF>현재</color>") : "";
                string mark = d.lit ? "<color=#7CFFB0>●</color>" : "<color=#667080>○</color>";
                string kind = d.observed ? "관측" : strong ? "강한 수신기" : "수신기";
                string need = g.settings.showNumbers
                    ? $"   필요 {Mathf.RoundToInt(d.threshold * 100)}%" + (d.observed && g.onPad ? $" · 거리 {Vector2.Distance(d.pos, g.padCell):0.00}" : $" · 현재 {Mathf.RoundToInt(I * 100)}%")
                    : strong ? "   <color=#8a95a8>온전한 빛</color>" : "   <color=#8a95a8>절반 이상의 빛</color>";
                GUI.Label(new Rect(x, y, iw, 24 * s), $"{mark} {icon} {kind} {d.receiverIndex + 1}{need}{src}", mono);
                float bar = I / Mathf.Max(d.threshold, 0.01f);
                Bar(new Rect(x, y + 22 * s, iw, 3 * s), bar, d.lit ? new Color(0.5f, 1f, 0.7f) : Dim, new Color(1, 1, 1, 0.08f));
                y += 30 * s;
            }

            if (room.HasObservers)
            {
                string st;
                if (!g.onPad) st = "<color=#8a95a8>◎ 관측대(동심원 발판) 위에 서세요</color>";
                else if (g.observedLit < Mathf.Max(2, room.data.minObserved))
                    st = $"<color=#8a95a8>◎ 관측 수신기를 {Mathf.Max(2, room.data.minObserved)}개 이상 밝히세요 ({g.observedLit}개)</color>";
                else if (g.simultaneous) st = "<color=#9CFFC8>◎ 신호 동시 도착 — 동시성 성립</color>";
                else st = g.settings.showNumbers ? $"<color=#FF9A8A>◎ 신호 도착 시차 {g.simSpread:0.00}칸 — 동시가 아님</color>"
                                                 : "<color=#FF9A8A>◎ 신호가 서로 다른 순간에 도착합니다</color>";
                GUI.Label(new Rect(x, y, iw, 22 * s), st, body);
                y += 24 * s;
                GUI.Label(new Rect(x, y, iw, 22 * s), "신호가 한꺼번에 닿아 크게 번쩍이는 자리를 찾으세요", small);
                y += 28 * s;
            }

            if (turntable)
            {
                string m0 = g.measured[0] ? "<color=#9CFFC8>● 처음 방향</color>" : "<color=#8a95a8>○ 처음 방향</color>";
                string m1 = g.measured[1] ? "<color=#9CFFC8>● 90° 돌린 방향</color>" : "<color=#8a95a8>○ 90° 돌린 방향</color>";
                GUI.Label(new Rect(x, y, iw, 22 * s), $"측정  {m0}   {m1}", body);
                y += 26 * s;
            }

            y += 4 * s;
            float hold = room.data.hold;
            string syncLabel = n > 1 ? "동시 점등 유지" : "점등 유지";
            GUI.Label(new Rect(x, y, iw, 20 * s), g.solved ? "<color=#7CFFB0>조건 충족 — 문이 열렸습니다</color>" : $"{syncLabel}  {Mathf.Min(g.holdTimer, hold):0.0} / {hold:0.0}초", body);
            y += 24 * s;
            Bar(new Rect(x, y, iw, 6 * s), g.solved ? 1f : g.holdTimer / hold, g.solved ? new Color(0.5f, 1f, 0.7f) : Art.LiveBeam, new Color(1, 1, 1, 0.08f));
        }

        // ------------------------------------------------------------------
        // 우측: 시간 트랙
        // ------------------------------------------------------------------
        void DrawTrack(LumenGame g)
        {
            bool hasPanel = false;
            foreach (var d in g.room.Devices) if (d.kind == DeviceKind.RecordPanel) hasPanel = true;
            if (!hasPanel) return;

            var t = g.track;
            float w = 300 * s, pad = 14 * s;
            var r = new Rect(Screen.width - w - 18 * s, 18 * s, w, 128 * s);
            PanelBox(r);
            float x = r.x + pad, y = r.y + pad, iw = w - pad * 2;
            GUI.Label(new Rect(x, y, iw, 20 * s), "시간 트랙", h1);
            y += 30 * s;

            string state;
            Color c;
            string panelKey = LumenInput.Prompt(LumenInput.Act.Interact);
            switch (t.state)
            {
                case TimeTrack.State.Recording: state = "● 기록 중"; c = Art.Rec; break;
                case TimeTrack.State.Recorded: state = "■ 기록됨 — 대기"; c = Art.GhostBeam; break;
                case TimeTrack.State.Playing: state = "▶ 재생 중 (점선 = 과거의 빛)"; c = Art.GhostBeam; break;
                default: state = $"○ 비어 있음 — 기록 패널에서 [{panelKey}]"; c = Dim; break;
            }
            var st = new GUIStyle(body);
            st.normal.textColor = c;
            GUI.Label(new Rect(x, y, iw, 22 * s), state, st);
            y += 28 * s;

            var bar = new Rect(x, y, iw, 14 * s);
            Fill(bar, new Color(1, 1, 1, 0.07f));
            for (int i = 1; i < 5; i++) Fill(new Rect(bar.x + bar.width * i / 5f, bar.y, 1, bar.height), new Color(1, 1, 1, 0.15f));
            float len = t.state == TimeTrack.State.Recording ? t.time : t.length;
            float lw = bar.width * len / TimeTrack.MaxLength;
            for (float px = 0; px < lw; px += 8 * s)
                Fill(new Rect(bar.x + px, bar.y + 3 * s, Mathf.Min(5 * s, lw - px), bar.height - 6 * s), t.state == TimeTrack.State.Recording ? Art.Rec : Art.GhostBeam);
            if (t.state == TimeTrack.State.Playing)
                Fill(new Rect(bar.x + bar.width * t.time / TimeTrack.MaxLength - 1, bar.y - 3 * s, 3 * s, bar.height + 6 * s), Color.white);
            y += 20 * s;
            GUI.Label(new Rect(x, y, iw, 18 * s), $"길이 {len:0.0}s / 최대 {TimeTrack.MaxLength:0}s      [{LumenInput.Prompt(LumenInput.Act.Track)}] 재생·정지", small);
        }

        // ------------------------------------------------------------------
        // 하단: 선택 장치 + 조작
        // ------------------------------------------------------------------
        void DrawBottom(LumenGame g)
        {
            float w = Mathf.Min(800 * s, Screen.width - 40 * s), h = 78 * s;
            var r = new Rect(Screen.width / 2f - w / 2, Screen.height - h - 16 * s, w, h);
            PanelBox(r);
            float x = r.x + 16 * s, y = r.y + 10 * s, iw = w - 32 * s;

            string E = LumenInput.Prompt(LumenInput.Act.Interact), Q = LumenInput.Prompt(LumenInput.Act.RotateBack);
            var f = g.focus;
            string line;
            if (f == null) line = "<color=#8a95a8>가까운 장치 없음 — 장치에 다가가세요</color>";
            else
            {
                switch (f.kind)
                {
                    case DeviceKind.Source:
                        line = $"<b>광원</b>  {(f.on ? "점등" : "소등")}      [{E}] {(f.on ? "끄기" : "점등")}";
                        break;
                    case DeviceKind.Mirror:
                    case DeviceKind.Splitter:
                        string what = f.kind == DeviceKind.Splitter ? "분할 거울 (통과 50% + 반사 50%)" : "회전 거울";
                        line = $"<b>{what}</b>  각도 {f.orient * 45}°      [{E}] 45° 반시계   [{Q}] 45° 시계";
                        break;
                    case DeviceKind.Mass:
                        line = f.gravity == Device.WhiteHole
                            ? $"<b>화이트홀</b>  옆을 지나는 빛을 45° 끌어당김 · 블랙홀에 빠진 빛이 여기서 나옴      [{E}] 밀기   [{Q}] 당기기"
                            : f.gravity == Device.Exotic
                            ? $"<b>이색 물질</b>  음의 질량 · 옆을 지나는 빛을 45° 밀어냄      [{E}] 밀기   [{Q}] 당기기"
                            : f.gravity == Device.Star
                            ? $"<b>{(string.IsNullOrEmpty(g.room.data.massName) ? "별" : g.room.data.massName)}</b>  옆을 지나는 빛을 45° 끌어당김 · 정면의 빛은 가림      [{E}] 밀기   [{Q}] 당기기"
                            : $"<b>블랙홀</b>  옆을 지나는 빛을 45° 끌어당김 · 정면의 빛은 삼켜 화이트홀로      [{E}] 밀기   [{Q}] 당기기";
                        break;
                    case DeviceKind.Turntable:
                        line = $"<b>실험대 손잡이</b>  장치 전체를 90° 돌립니다 (에테르 바람은 그대로)      [{E}] 돌리기";
                        break;
                    case DeviceKind.RecordPanel:
                        line = g.track.state == TimeTrack.State.Recording
                            ? $"<b>기록 패널</b>  기록 중 {g.track.time:0.0}s      [{E}] 기록 종료"
                            : $"<b>기록 패널</b>  {(g.track.HasTrack ? "기록 있음" : "비어 있음")}      [{E}] {(g.track.HasTrack ? "새로 기록 (덮어쓰기)" : "기록 시작")}";
                        break;
                    default: line = f.DisplayName; break;
                }
            }
            GUI.Label(new Rect(x, y, iw, 26 * s), line, body);
            y += 32 * s;
            string move = LumenInput.Prompt(LumenInput.Act.Up);
            string camKeys = LumenInput.UsingGamepad ? "LB/R스틱" : $"{LumenInput.Prompt(LumenInput.Act.CamLeft)}/{LumenInput.Prompt(LumenInput.Act.CamRight)}";
            GUI.Label(new Rect(x, y, iw, 22 * s),
                $"[{move}] 이동 · [{LumenInput.Prompt(LumenInput.Act.Undo)}] 되돌리기 (길게: 초기화) · [{camKeys}] 카메라 · [{LumenInput.Prompt(LumenInput.Act.Hint)}] 힌트 · [{(LumenInput.UsingGamepad ? "Start" : "Esc")}] 메뉴", small);

            if (g.resetHold > 0.01f)
                Bar(new Rect(r.x, r.y - 6 * s, r.width, 4 * s), g.resetHold, Art.Rec, new Color(1, 1, 1, 0.1f));
        }

        // ------------------------------------------------------------------
        // 중앙: 챕터 카드, 방 제목 카드, 토스트, 힌트
        // ------------------------------------------------------------------
        void DrawCenter(LumenGame g)
        {
            if (g.chapterCardTime > 0f)
            {
                float a = Mathf.Clamp01(g.chapterCardTime / 0.6f) * Mathf.Clamp01((3.4f - g.chapterCardTime) / 0.5f);
                Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0.01f, 0.04f, 0.55f * a));
                var old = GUI.color;
                GUI.color = new Color(1, 1, 1, a);
                string chap = g.chapterCardTitle ?? "";
                int dot = chap.IndexOf('·');
                string num = dot > 0 ? chap.Substring(0, dot).Trim() : "";
                string name = dot > 0 ? chap.Substring(dot + 1).Trim() : chap;
                float cy = Screen.height * 0.36f;
                GUI.Label(new Rect(0, cy, Screen.width, 30 * s), $"제 {num} 장", new GUIStyle(center) { fontStyle = FontStyle.Normal, fontSize = Mathf.RoundToInt(18 * s) });
                GUI.Label(new Rect(0, cy + 30 * s, Screen.width, 80 * s), name, new GUIStyle(title) { fontSize = Mathf.RoundToInt(58 * s) });
                Fill(new Rect(Screen.width / 2f - 80 * s * a, cy + 116 * s, 160 * s * a, 2 * s), Art.LiveBeam);
                GUI.Label(new Rect(0, cy + 128 * s, Screen.width, 30 * s), g.chapterCardLine ?? "", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(17 * s) });
                GUI.color = old;
                return;
            }

            if (g.titleCardTime > 0f && g.titleCardTime <= 3.2f)
            {
                float a = Mathf.Clamp01(g.titleCardTime / 0.6f) * Mathf.Clamp01((3.2f - g.titleCardTime) / 0.4f);
                var old = GUI.color;
                GUI.color = new Color(1, 1, 1, a);
                var big = new GUIStyle(title) { fontSize = Mathf.RoundToInt(44 * s) };
                GUI.Label(new Rect(0, Screen.height * 0.2f, Screen.width, 60 * s), g.room.data.name, big);
                GUI.Label(new Rect(0, Screen.height * 0.2f + 58 * s, Screen.width, 30 * s), g.room.data.question, new GUIStyle(center) { fontStyle = FontStyle.Normal });
                GUI.color = old;
            }

            if (g.toastTime > 0f && !string.IsNullOrEmpty(g.toast))
            {
                float a = Mathf.Clamp01(g.toastTime / 0.4f);
                var size = center.CalcSize(new GUIContent(g.toast));
                var r = new Rect(Screen.width / 2f - size.x / 2 - 18 * s, Screen.height * 0.66f, size.x + 36 * s, 40 * s);
                Fill(r, new Color(Panel.r, Panel.g, Panel.b, 0.85f * a));
                var old = GUI.color;
                GUI.color = new Color(1, 1, 1, a);
                GUI.Label(r, g.toast, center);
                GUI.color = old;
            }

            string hk = LumenInput.Prompt(LumenInput.Act.Hint);
            if (g.hintStage > 0 && !g.solved)
            {
                bool detail = g.hintStage == 2;
                string text = detail ? g.room.data.hint : g.room.data.nudge;
                float w = Mathf.Min(660 * s, Screen.width - 40 * s);
                var hs = new GUIStyle(body);
                float th = hs.CalcHeight(new GUIContent(text), w - 28 * s);
                var r = new Rect(Screen.width / 2f - w / 2, Screen.height - 132 * s - th, w, th + 34 * s);
                Fill(r, new Color(0.12f, 0.1f, 0.05f, 0.88f));
                Fill(new Rect(r.x, r.y, 4 * s, r.height), Art.Warm);
                GUI.Label(new Rect(r.x + 14 * s, r.y + 6 * s, r.width - 20 * s, 20 * s),
                    detail ? $"힌트 2/2 · 구체적인 방법      [{hk}] 닫기" : $"힌트 1/2 · 방향      [{hk}] 자세히", new GUIStyle(small) { normal = { textColor = Art.Warm } });
                GUI.Label(new Rect(r.x + 14 * s, r.y + 26 * s, r.width - 28 * s, th), text, hs);
            }
            else if (g.hintPrompt)
            {
                var tag = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
                GUI.Label(new Rect(0, Screen.height - 130 * s, Screen.width, 24 * s), $"막혔다면 [{hk}]로 힌트를 볼 수 있습니다", tag);
            }
        }

        // ------------------------------------------------------------------
        // 월드 라벨: 수신기 요구 세기, 고정 거울, 포커스 장치 아이콘
        // ------------------------------------------------------------------
        void DrawWorldLabels(LumenGame g)
        {
            var cam = g.Cam;
            if (cam == null || g.Turning) return;
            foreach (var d in g.room.Devices)
            {
                string text = null;
                Color bg = new Color(0.02f, 0.05f, 0.12f, 0.7f);
                float y = 1.15f;
                if (d.kind == DeviceKind.Receiver)
                {
                    text = d.observed ? $"◎{d.receiverIndex + 1} 관측" : $"{(d.threshold > 0.75f ? "◈" : "◇")}{d.receiverIndex + 1}" + (g.settings.showNumbers ? $" {Mathf.RoundToInt(d.threshold * 100)}%" : "");
                    if (d.lit) { bg = new Color(0.12f, 0.30f, 0.40f, 0.85f); text = "● " + text; }
                }
                else if (d.kind == DeviceKind.Grate) text = "×½";
                else if (d.kind == DeviceKind.Mirror && !d.rotatable) { text = "고정"; y = 1.35f; }
                else if (d.kind == DeviceKind.Splitter) text = "½ | ½";
                else if (d.kind == DeviceKind.RecordPanel) text = "● REC";
                else if (d.kind == DeviceKind.Turntable) text = "실험대 회전";
                else if (d.kind == DeviceKind.Mass)
                {
                    string nm = d.gravity == Device.Star && !string.IsNullOrEmpty(g.room.data.massName) ? g.room.data.massName : d.DisplayName;
                    text = d.rotatable || d.gravity == Device.Star && !string.IsNullOrEmpty(g.room.data.massName) ? nm : nm + " · 고정";
                    y = 1.25f;
                }
                else if (d.kind == DeviceKind.Source && !d.on) text = "광원 · 소등";
                else if (d.kind == DeviceKind.Source && !string.IsNullOrEmpty(g.room.data.sourceName)) { text = g.room.data.sourceName; y = 1.3f; }
                if (text == null) continue;

                var sp = cam.WorldToScreenPoint(g.WorldOf(d, y));
                if (sp.z < 0) continue;
                var size = label.CalcSize(new GUIContent(text));
                var r = new Rect(sp.x - size.x / 2 - 6 * s, Screen.height - sp.y - size.y / 2, size.x + 12 * s, size.y + 2 * s);
                Fill(r, bg);
                GUI.Label(r, text, label);
            }

            foreach (var (pos, text, col) in g.revealLabels)
            {
                var sp = cam.WorldToScreenPoint(pos);
                if (sp.z < 0) continue;
                var size = label.CalcSize(new GUIContent(text));
                var r = new Rect(sp.x - size.x / 2 - 6 * s, Screen.height - sp.y - size.y / 2, size.x + 12 * s, size.y + 2 * s);
                Fill(r, new Color(0.02f, 0.05f, 0.12f, 0.75f));
                var st = new GUIStyle(label);
                st.normal.textColor = col;
                GUI.Label(r, text, st);
            }

            if (g.focus != null && g.mode == LumenGame.Mode.Playing)
            {
                var f = g.focus;
                string E = LumenInput.Prompt(LumenInput.Act.Interact), Q = LumenInput.Prompt(LumenInput.Act.RotateBack);
                string key = f.kind == DeviceKind.Mirror || f.kind == DeviceKind.Splitter || f.kind == DeviceKind.Mass ? $"{E} / {Q}" : E;
                var sp = cam.WorldToScreenPoint(g.WorldOf(f, 1.7f));
                if (sp.z > 0)
                {
                    var size = label.CalcSize(new GUIContent(key));
                    float bw = Mathf.Max(56 * s, size.x + 16 * s);
                    var r = new Rect(sp.x - bw / 2, Screen.height - sp.y - 14 * s, bw, 26 * s);
                    Fill(r, new Color(1, 1, 1, 0.92f));
                    var st = new GUIStyle(label);
                    st.normal.textColor = new Color(0.05f, 0.08f, 0.12f);
                    GUI.Label(r, key, st);
                }
            }
        }
    }
}
