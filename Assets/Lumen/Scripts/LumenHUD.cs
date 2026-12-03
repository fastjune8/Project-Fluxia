using UnityEngine;

namespace Lumen
{
    /// <summary>
    /// 화면 언어: 좌측 = 목표 수신기와 조건, 우측 = 시간 트랙, 하단 = 선택 장치/조작 힌트/되돌리기.
    /// 색만으로 정보를 전달하지 않도록 아이콘·문자·패턴을 함께 쓴다.
    /// </summary>
    public class LumenHUD : MonoBehaviour
    {
        Texture2D white;
        GUIStyle title, h1, body, small, label, center, button, mono;
        float s = 1f;
        int lastH;
        bool chapterPick;   // 타이틀: 챕터 선택 펼침

        static readonly Color Panel = new Color(0.02f, 0.04f, 0.09f, 0.62f);
        static readonly Color Line = new Color(0.5f, 0.72f, 1f, 0.35f);
        static readonly Color Text = new Color(0.92f, 0.95f, 1f);
        static readonly Color Dim = new Color(0.60f, 0.70f, 0.86f);

        void Styles()
        {
            if (white == null)
            {
                white = new Texture2D(1, 1);
                white.SetPixel(0, 0, Color.white);
                white.Apply();
            }
            if (title != null && lastH == Screen.height) return;
            lastH = Screen.height;
            s = Mathf.Clamp(Screen.height / 900f, 0.75f, 2.2f);

            GUIStyle Make(int size, FontStyle fs, Color c, TextAnchor a = TextAnchor.UpperLeft)
            {
                var g = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(size * s), fontStyle = fs, alignment = a, wordWrap = true, richText = true };
                g.normal.textColor = c;
                return g;
            }
            title = Make(96, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            h1 = Make(22, FontStyle.Bold, Text);
            body = Make(16, FontStyle.Normal, Text);
            small = Make(13, FontStyle.Normal, Dim);
            label = Make(13, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            center = Make(20, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            mono = Make(14, FontStyle.Bold, Text);
            button = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(17 * s), fixedHeight = 0 };
            button.normal.textColor = Color.white;
            button.hover.textColor = Art.LiveBeam;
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

        void OnGUI()
        {
            var g = LumenGame.I;
            if (g == null) return;
            Styles();
            GUI.depth = 0;

            switch (g.mode)
            {
                case LumenGame.Mode.Title: DrawTitle(g); break;
                case LumenGame.Mode.Ending: DrawEnding(g); break;
                default:
                    if (g.room != null)
                    {
                        DrawWorldLabels(g);
                        DrawGoals(g);
                        DrawTrack(g);
                        DrawBottom(g);
                        DrawCenter(g);
                    }
                    if (g.mode == LumenGame.Mode.Paused) DrawPause(g);
                    break;
            }

            if (g.fade > 0.001f && g.mode != LumenGame.Mode.Title)
                Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(Art.Background.r, Art.Background.g, Art.Background.b, g.fade));
        }

        // ------------------------------------------------------------------
        void DrawTitle(LumenGame g)
        {
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0.01f, 0.04f, 0.35f));
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.38f;
            // 은은하게 번지는 제목 (여러 겹의 흐린 잔상)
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
            var sub = new GUIStyle(center) { fontStyle = FontStyle.Normal };
            GUI.Label(new Rect(0, cy + 66 * s, Screen.width, 36 * s), "빛 · 거울 · 시간", sub);
            var tag = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(0, cy + 100 * s, Screen.width, 28 * s), "빛은 경로를 만들고, 거울은 경로를 바꾸며, 시간은 그 경로를 다시 쓴다.", tag);

            float bw = 280 * s, bh = 46 * s, by = cy + 150 * s;
            bool cont = g.HasSave && g.roomIndex > 0;
            if (GUI.Button(new Rect(cx - bw / 2, by, bw, bh), cont ? $"이어하기 — {g.roomIndex + 1}. {g.levels[g.roomIndex].name}" : "시작하기", button))
                g.StartGame(false);
            by += bh + 10 * s;
            if (cont && GUI.Button(new Rect(cx - bw / 2, by, bw, bh), "처음부터", button)) g.StartGame(true);
            if (cont) by += bh + 10 * s;
            if (GUI.Button(new Rect(cx - bw / 2, by, bw, bh), chapterPick ? "챕터 선택 ▲" : "챕터 선택 ▼", button)) chapterPick = !chapterPick;
            by += bh + 10 * s;
            if (chapterPick)
            {
                by = DrawChapterButtons(g, cx - bw * 0.9f, by, bw * 1.8f, -1);
                by += 10 * s;
            }
            if (GUI.Button(new Rect(cx - bw / 2, by, bw, bh), "종료", button)) g.Quit();

            GUI.Label(new Rect(0, Screen.height - 60 * s, Screen.width, 30 * s),
                "Enter 시작 · WASD 이동 · E 상호작용 · Q/E 거울 회전 · Tab 시간 트랙 · R 되돌리기 · Z/C 카메라", tag);
        }

        void DrawEnding(LumenGame g)
        {
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0.01f, 0.04f, 0.6f));
            GUI.Label(new Rect(0, Screen.height * 0.28f, Screen.width, 120 * s), "LUMEN", title);
            GUI.Label(new Rect(0, Screen.height * 0.28f + 120 * s, Screen.width, 40 * s), "모든 방의 빛을 되살렸습니다", center);
            var tag = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(16 * s) };
            int m = Mathf.FloorToInt(g.totalTime / 60f), sec = Mathf.FloorToInt(g.totalTime % 60f);
            GUI.Label(new Rect(0, Screen.height * 0.28f + 170 * s, Screen.width, 60 * s),
                $"플레이 시간 {m}분 {sec}초\n과거의 빛과 현재의 빛을 함께 쓰는 것 — 그것이 루멘입니다.", tag);
            float bw = 260 * s, bh = 46 * s;
            if (GUI.Button(new Rect(Screen.width / 2f - bw / 2, Screen.height * 0.7f, bw, bh), "처음부터 다시", button)) g.StartGame(true);
            if (GUI.Button(new Rect(Screen.width / 2f - bw / 2, Screen.height * 0.7f + bh + 10 * s, bw, bh), "종료", button)) g.Quit();
        }

        void DrawPause(LumenGame g)
        {
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0.01f, 0.04f, 0.65f));
            float w = 360 * s, x = Screen.width / 2f - w / 2, y = Screen.height * 0.08f;
            GUI.Label(new Rect(x, y, w, 40 * s), "일시정지", new GUIStyle(h1) { alignment = TextAnchor.MiddleCenter });
            y += 56 * s;
            float bh = 42 * s;
            if (GUI.Button(new Rect(x, y, w, bh), "계속하기  (Esc)", button)) g.Resume();
            y += bh + 8 * s;
            if (GUI.Button(new Rect(x, y, w, bh), "방 다시 시작  (R)", button)) g.RestartRoom();
            y += bh + 8 * s;
            if (GUI.Button(new Rect(x, y, w, bh), "처음부터", button)) g.StartGame(true);
            y += bh + 8 * s;
            if (GUI.Button(new Rect(x, y, w, bh), "종료", button)) g.Quit();
            y += bh + 22 * s;

            GUI.Label(new Rect(x, y, w, 24 * s), "챕터 건너뛰기", small);
            y += 24 * s;
            y = DrawChapterButtons(g, x, y, w, g.ChapterOf(g.roomIndex));
            y += 14 * s;

            GUI.Label(new Rect(x, y, w, 24 * s), "방 선택", small);
            y += 24 * s;
            float bw = (w - 8 * s * 3) / 4f;
            for (int i = 0; i < g.levels.Count; i++)
            {
                int col = i % 4, row = i / 4;
                var r = new Rect(x + col * (bw + 8 * s), y + row * (36 * s + 6 * s), bw, 36 * s);
                GUI.enabled = g.IsUnlocked(i);
                var prevCol = GUI.color;
                if (g.IsCleared(i)) GUI.color = new Color(0.6f, 1f, 0.75f);   // 푼 방은 초록빛
                if (GUI.Button(r, (i + 1).ToString(), button)) g.SelectRoom(i);
                GUI.color = prevCol;
                GUI.enabled = true;
            }
        }

        /// <summary>챕터 버튼 (3열). current 챕터는 강조. 반환값 = 다음 y.</summary>
        float DrawChapterButtons(LumenGame g, float x, float y, float w, int current)
        {
            var ch = g.Chapters();
            const int cols = 3;
            float gap = 8 * s, bw = (w - gap * (cols - 1)) / cols, bh = 36 * s;
            var st = new GUIStyle(button) { fontSize = Mathf.RoundToInt(14 * s) };
            for (int i = 0; i < ch.Count; i++)
            {
                int col = i % cols, row = i / cols;
                var r = new Rect(x + col * (bw + gap), y + row * (bh + 6 * s), bw, bh);
                if (i == current) Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), Art.LiveBeam * new Color(1, 1, 1, 0.6f));
                if (GUI.Button(r, ch[i].label, st)) { chapterPick = false; g.JumpToChapter(i); }
            }
            int rows = (ch.Count + cols - 1) / cols;
            return y + rows * (bh + 6 * s);
        }

        // ------------------------------------------------------------------
        // 좌측: 목표
        // ------------------------------------------------------------------
        void DrawGoals(LumenGame g)
        {
            var room = g.room;
            float w = 330 * s, pad = 14 * s;
            int n = room.receivers.Count;
            float h = 150 * s + n * 30 * s + (room.HasObservers ? 52 * s : 0f);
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
                string extra = d.observed && g.onPad ? $" · 거리 {Vector2.Distance(d.pos, g.padCell):0.00}" : $" · 현재 {Mathf.RoundToInt(I * 100)}%";
                GUI.Label(new Rect(x, y, iw, 24 * s),
                    $"{mark} {icon} {kind} {d.receiverIndex + 1}   필요 {Mathf.RoundToInt(d.threshold * 100)}%{extra}{src}", mono);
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
                else st = $"<color=#FF9A8A>◎ 신호 도착 시차 {g.simSpread:0.00}칸 — 동시가 아님</color>";
                GUI.Label(new Rect(x, y, iw, 22 * s), st, body);
                y += 24 * s;
                GUI.Label(new Rect(x, y, iw, 22 * s), "관측대에서 점등된 관측 수신기까지의 거리가 모두 같아야 합니다", small);
                y += 28 * s;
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
            GUI.Label(new Rect(x, y, iw, 20 * s), "시간 트랙 1", h1);
            y += 30 * s;

            string state;
            Color c;
            switch (t.state)
            {
                case TimeTrack.State.Recording: state = "● 기록 중 (상승)"; c = Art.Rec; break;
                case TimeTrack.State.Recorded: state = "■ 기록됨 — 대기"; c = Art.GhostBeam; break;
                case TimeTrack.State.Playing: state = "▶ 재생 중 (점선 = 과거의 빛)"; c = Art.GhostBeam; break;
                default: state = "○ 비어 있음 — 기록 패널에서 E"; c = Dim; break;
            }
            var st = new GUIStyle(body);
            st.normal.textColor = c;
            GUI.Label(new Rect(x, y, iw, 22 * s), state, st);
            y += 28 * s;

            // 5초 타임라인: 기록 길이 + 재생 위치
            var bar = new Rect(x, y, iw, 14 * s);
            Fill(bar, new Color(1, 1, 1, 0.07f));
            for (int i = 1; i < 5; i++) Fill(new Rect(bar.x + bar.width * i / 5f, bar.y, 1, bar.height), new Color(1, 1, 1, 0.15f));
            float len = t.state == TimeTrack.State.Recording ? t.time : t.length;
            // 점선 패턴으로 기록 구간 표시 (색 외 패턴)
            float lw = bar.width * len / TimeTrack.MaxLength;
            for (float px = 0; px < lw; px += 8 * s)
                Fill(new Rect(bar.x + px, bar.y + 3 * s, Mathf.Min(5 * s, lw - px), bar.height - 6 * s), t.state == TimeTrack.State.Recording ? Art.Rec : Art.GhostBeam);
            if (t.state == TimeTrack.State.Playing)
                Fill(new Rect(bar.x + bar.width * t.time / TimeTrack.MaxLength - 1, bar.y - 3 * s, 3 * s, bar.height + 6 * s), Color.white);
            y += 20 * s;
            GUI.Label(new Rect(x, y, iw, 18 * s), $"길이 {len:0.0}s / 최대 {TimeTrack.MaxLength:0}s      [Tab] 재생·정지", small);
        }

        // ------------------------------------------------------------------
        // 하단: 선택 장치 + 조작
        // ------------------------------------------------------------------
        void DrawBottom(LumenGame g)
        {
            float w = Mathf.Min(760 * s, Screen.width - 40 * s), h = 78 * s;
            var r = new Rect(Screen.width / 2f - w / 2, Screen.height - h - 16 * s, w, h);
            PanelBox(r);
            float x = r.x + 16 * s, y = r.y + 10 * s, iw = w - 32 * s;

            var f = g.focus;
            string line;
            if (f == null) line = "<color=#8a95a8>가까운 장치 없음 — 장치에 다가가세요</color>";
            else
            {
                switch (f.kind)
                {
                    case DeviceKind.Source:
                        line = $"<b>광원</b>  {(f.on ? "점등" : "소등")}      [E] {(f.on ? "끄기" : "점등")}";
                        break;
                    case DeviceKind.Mirror:
                    case DeviceKind.Splitter:
                        string what = f.kind == DeviceKind.Splitter ? "분할 거울 (통과 50% + 반사 50%)" : "회전 거울";
                        line = $"<b>{what}</b>  각도 {f.orient * 45}°      [E] 45° 반시계   [Q] 45° 시계";
                        break;
                    case DeviceKind.Mass:
                        line = f.gravity == Device.WhiteHole
                            ? "<b>화이트홀</b>  옆을 지나는 빛을 45° 밀어냄 · 블랙홀에 빠진 빛이 여기서 나옴      [E] 밀기   [Q] 당기기"
                            : "<b>블랙홀</b>  옆을 지나는 빛을 45° 끌어당김 · 정면의 빛은 삼켜 화이트홀로      [E] 밀기   [Q] 당기기";
                        break;
                    case DeviceKind.RecordPanel:
                        line = g.track.state == TimeTrack.State.Recording
                            ? $"<b>기록 패널</b>  기록 중 {g.track.time:0.0}s      [E] 기록 종료"
                            : $"<b>기록 패널</b>  {(g.track.HasTrack ? "기록 있음" : "비어 있음")}      [E] {(g.track.HasTrack ? "새로 기록 (덮어쓰기)" : "기록 시작")}";
                        break;
                    default: line = f.DisplayName; break;
                }
            }
            GUI.Label(new Rect(x, y, iw, 26 * s), line, body);
            y += 32 * s;
            GUI.Label(new Rect(x, y, iw, 22 * s),
                "WASD 이동 · [R] 되돌리기 (길게: 방 초기화) · [Z]/[C] 카메라 회전 · 휠 확대 · [H] 힌트 · [Esc] 메뉴", small);

            if (g.resetHold > 0.01f)
                Bar(new Rect(r.x, r.y - 6 * s, r.width, 4 * s), g.resetHold, Art.Rec, new Color(1, 1, 1, 0.1f));
        }

        // ------------------------------------------------------------------
        // 중앙: 방 제목 카드, 토스트, 힌트
        // ------------------------------------------------------------------
        void DrawCenter(LumenGame g)
        {
            if (g.titleCardTime > 0f)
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

            if ((g.hintLevel >= 2 || g.hintForced) && !g.solved && !string.IsNullOrEmpty(g.room.data.hint))
            {
                float w = Mathf.Min(620 * s, Screen.width - 40 * s);
                var r = new Rect(Screen.width / 2f - w / 2, Screen.height - 160 * s, w, 54 * s);
                Fill(r, new Color(0.12f, 0.1f, 0.05f, 0.85f));
                Fill(new Rect(r.x, r.y, 4 * s, r.height), Art.Warm);
                GUI.Label(new Rect(r.x + 14 * s, r.y + 6 * s, r.width - 20 * s, r.height - 8 * s), "다음 행동 · " + g.room.data.hint, body);
            }
            else if (g.hintLevel == 1 && !g.solved)
            {
                var tag = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
                GUI.Label(new Rect(0, Screen.height - 130 * s, Screen.width, 24 * s), "점선이 목표 수신기와 관련 장치를 잇고 있습니다 · [H] 힌트 보기", tag);
            }
        }

        // ------------------------------------------------------------------
        // 월드 라벨: 수신기 요구 세기, 고정 거울, 포커스 장치 아이콘
        // ------------------------------------------------------------------
        void DrawWorldLabels(LumenGame g)
        {
            var cam = g.Cam;
            if (cam == null) return;
            foreach (var d in g.room.Devices)
            {
                string text = null;
                Color bg = new Color(0.02f, 0.05f, 0.12f, 0.7f);
                float y = 1.15f;
                if (d.kind == DeviceKind.Receiver)
                {
                    text = d.observed ? $"◎{d.receiverIndex + 1} 관측" : $"{(d.threshold > 0.75f ? "◈" : "◇")}{d.receiverIndex + 1} {Mathf.RoundToInt(d.threshold * 100)}%";
                    if (d.lit) bg = new Color(0.12f, 0.30f, 0.40f, 0.85f);
                }
                else if (d.kind == DeviceKind.Grate) text = "×½";
                else if (d.kind == DeviceKind.Mirror && !d.rotatable) { text = "고정"; y = 1.35f; }
                else if (d.kind == DeviceKind.Splitter) text = "½ | ½";
                else if (d.kind == DeviceKind.RecordPanel) text = "● REC";
                else if (d.kind == DeviceKind.Mass) { text = d.rotatable ? d.DisplayName : d.DisplayName + " · 고정"; y = 1.25f; }
                else if (d.kind == DeviceKind.Source && !d.on) text = "광원 · 소등";
                if (text == null) continue;

                var sp = cam.WorldToScreenPoint(g.WorldOf(d, y));
                if (sp.z < 0) continue;
                var size = label.CalcSize(new GUIContent(text));
                var r = new Rect(sp.x - size.x / 2 - 6 * s, Screen.height - sp.y - size.y / 2, size.x + 12 * s, size.y + 2 * s);
                Fill(r, bg);
                GUI.Label(r, text, label);
            }

            if (g.focus != null && g.mode == LumenGame.Mode.Playing)
            {
                var f = g.focus;
                string key = f.kind == DeviceKind.Mirror || f.kind == DeviceKind.Splitter || f.kind == DeviceKind.Mass ? "E / Q" : "E";
                var sp = cam.WorldToScreenPoint(g.WorldOf(f, 1.7f));
                if (sp.z > 0)
                {
                    var r = new Rect(sp.x - 28 * s, Screen.height - sp.y - 14 * s, 56 * s, 26 * s);
                    Fill(r, new Color(1, 1, 1, 0.92f));
                    var st = new GUIStyle(label);
                    st.normal.textColor = new Color(0.05f, 0.08f, 0.12f);
                    GUI.Label(r, key, st);
                }
            }
        }
    }
}
