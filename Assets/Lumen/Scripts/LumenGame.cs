using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Lumen
{
    /// <summary>
    /// LUMEN 게임 진행: 방 로딩, 입력, 퍼즐 판정(동시 점등 + 유지 시간), 빛 트랙, 되돌리기, 힌트, 저장, 측정.
    /// 어떤 씬에서든 Play를 누르면 자동으로 부팅된다.
    /// </summary>
    public class LumenGame : MonoBehaviour
    {
        public static LumenGame I;

        public enum Mode { Title, Playing, Paused, Transition, Ending }

        // ---- 상태 (HUD가 읽는다) ----
        public Mode mode = Mode.Title;
        public List<LevelData> levels = new List<LevelData>();
        public int roomIndex;
        public SaveData save;
        public Room room;
        public readonly TimeTrack track = new TimeTrack();
        public TraceResult live, preview, ghost;
        public Device focus;
        // 실험 재현 연출: 월드 위치에 띄울 이름표 (HUD가 그린다)
        public readonly List<(Vector3 pos, string text, Color col)> revealLabels = new List<(Vector3, string, Color)>();
        // 마이컬슨-몰리: 실험대를 돌린 횟수, 방향별 측정 완료 여부
        public int turnCount;
        public readonly bool[] measured = new bool[2];
        bool turning;
        public bool Turning => turning;
        public float holdTimer;
        public bool solved;
        public int hintStage;        // 0 = 없음, 1 = 방향 힌트 + 연결선, 2 = 구체적 힌트
        public bool hintPrompt;      // 오래 멈춰 있을 때 "힌트를 볼 수 있다"는 안내
        public float fade = 1f;
        public float flash;          // 방을 풀었을 때 화면이 잠깐 밝아짐
        public float chapterCardTime;
        public string chapterCardTitle, chapterCardLine;
        public int pausedFrame = -1; // 일시정지한 프레임 (같은 Esc로 메뉴가 바로 닫히지 않게)
        public LumenSettings settings;

        /// <summary>점등·문 열림 순간 퍼지는 빛 고리.</summary>
        public struct Pulse { public Vector3 pos; public float t0, dur, maxR, width; public Color col; }
        public readonly List<Pulse> pulses = new List<Pulse>();
        public string toast;
        public float toastTime;
        public float titleCardTime;
        public float resetHold;      // R 길게 누르기 진행도 (0..1)

        // ---- 상대성 ----
        public const float SimTolerance = 0.05f;
        public bool onPad;           // 관측대 위에 서 있는가
        public Vector2Int padCell;
        public bool simultaneous;    // 점등된 관측 수신기의 신호가 동시에 도착하는가
        public float simSpread;      // 가장 먼 신호와 가장 가까운 신호의 거리 차 (칸)
        public int observedLit;

        // ---- 측정 ----
        public float roomTime;
        public int restarts;
        bool trackUsed, hintUsed;
        float idleTimer;
        public float totalTime;

        // ---- 구성 요소 ----
        PlayerAvatar player;
        Dreamscape dream;
        IsoCamera iso;
        BeamView beams;
        LumenAudio sfx;
        Transform world;
        readonly Stack<int[]> undo = new Stack<int[]>();
        string lastSig = "";
        float rDownTime = -1f;
        bool resetFired;
        float stickCooldown;
        string lastChapter;

        public bool HasSave => save != null && save.Exists;

        /// <summary>방 선택 가능 여부: 첫 방, 들어가 본 방, 푼 방, 또는 바로 앞 방을 푼 방.</summary>
        public bool IsUnlocked(int i)
        {
            if (i < 0 || i >= levels.Count) return false;
            if (i == 0 || save.IsUnlocked(levels[i].id)) return true;
            return save.IsCleared(levels[i - 1].id);
        }

        public bool IsCleared(int i) => i >= 0 && i < levels.Count && save.IsCleared(levels[i].id);

        void WriteSave()
        {
            save.totalTime = totalTime;
            save.Write();
        }

        void OnApplicationQuit() { if (save != null) WriteSave(); }
        void OnDestroy() { LumenSettings.Changed -= OnSettingsChanged; }

        void OnSettingsChanged()
        {
            var s = settings;
            iso.reduceMotion = s.reduceMotion;
            iso.invertRotate = s.invertCameraRotate;
            Room.ReduceMotion = s.reduceMotion;
            dream.SetFilmEffects(s.filmEffects);
            dream.reduceMotion = s.reduceMotion;
            sfx.SetVolumes(s.musicVolume, s.sfxVolume);
        }

        public LumenAudio Sfx => sfx;

        // ---- 챕터 소개 ----
        public static int ChapterNumber(string chapter)
        {
            int n = 0, i = 0;
            while (i < chapter.Length && char.IsDigit(chapter[i])) n = n * 10 + (chapter[i++] - '0');
            return n;
        }

        static readonly string[] ChapterLines =
        {
            "빛은 곧게 나아간다. 거울은 그 길을 바꾼다.",
            "하나의 빛은 둘로 나뉠 수 있다. 나뉜 빛은 그만큼 약해진다.",
            "지나간 빛도 기록해 두면 다시 쓸 수 있다.",
            "나뉜 빛, 약해진 빛, 기억된 빛을 한데 엮는다.",
            "질량은 시공간을 휘고, 빛은 그 굽은 길을 따른다.",
            "'동시'는 어디에 서서 보느냐에 따라 달라진다.",
            "블랙홀로 들어간 빛은 어디로 나오는가.",
        };

        public static string ChapterLine(string chapter)
        {
            int n = ChapterNumber(chapter);
            return n >= 0 && n < ChapterLines.Length ? ChapterLines[n] : "";
        }

        public void AddPulse(Vector3 pos, Color col, float maxR = 1.6f, float dur = 0.7f, float width = 0.06f)
        {
            pulses.Add(new Pulse { pos = pos, col = col, maxR = maxR, dur = dur, width = width, t0 = Time.time });
        }
        void OnApplicationPause(bool paused) { if (paused && save != null) WriteSave(); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<LumenGame>() != null) return;
            new GameObject("LUMEN").AddComponent<LumenGame>();
        }

        void Awake()
        {
            I = this;
            Application.targetFrameRate = 60;

            // 카메라: 씬의 메인 카메라를 재사용 (URP 설정 유지)
            var cam = Camera.main;
            if (cam == null)
            {
                cam = new GameObject("Main Camera").AddComponent<Camera>();
                cam.tag = "MainCamera";
                cam.gameObject.AddComponent<AudioListener>();
            }
            var camData = cam.GetUniversalAdditionalCameraData();
            if (camData != null) camData.renderPostProcessing = true;
            iso = cam.gameObject.GetComponent<IsoCamera>();
            if (iso == null) iso = cam.gameObject.AddComponent<IsoCamera>();
            iso.Setup(cam);

            // 조명: 환경광은 억제, 빛 자체가 주된 색원
            Light sun = null;
            foreach (var l in FindObjectsByType<Light>())
                if (l.type == LightType.Directional) { sun = l; break; }
            if (sun == null)
            {
                sun = new GameObject("Directional Light").AddComponent<Light>();
                sun.type = LightType.Directional;
            }
            sun.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            sun.intensity = 1.1f;
            sun.color = new Color(0.97f, 0.97f, 1f);
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.55f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.6f, 0.7f);
            RenderSettings.ambientEquatorColor = new Color(0.4f, 0.44f, 0.5f);
            RenderSettings.ambientGroundColor = new Color(0.2f, 0.22f, 0.26f);
            RenderSettings.fog = false;

            world = new GameObject("World").transform;
            world.SetParent(transform, false);
            beams = new GameObject("Beams").AddComponent<BeamView>();
            beams.transform.SetParent(transform, false);
            player = PlayerAvatar.Create(world);
            player.gameObject.SetActive(false);
            sfx = gameObject.AddComponent<LumenAudio>();
            gameObject.AddComponent<LumenHUD>();
            dream = Dreamscape.Create(transform, cam);   // 몽환 레이어 (조명·안개·후처리 포함)

            settings = LumenSettings.Load();
            LumenSettings.Changed += OnSettingsChanged;
            settings.Apply(true);

            levels = LevelLoader.Load();
            save = SaveData.Load(levels);
            roomIndex = Mathf.Max(0, levels.FindIndex(l => l.id == save.current));
            totalTime = save.totalTime;
            sfx.SetAmbience(0);

            // 타이틀 배경용으로 첫 방(또는 저장된 방)을 미리 깔아 둔다
            if (levels.Count > 0) LoadRoom(roomIndex, false, showCard: false);
            mode = Mode.Title;
        }

        // ==============================================================
        // 방 관리
        // ==============================================================
        void LoadRoom(int index, bool isRestart, bool showCard = true)
        {
            if (room != null) Destroy(room.gameObject);
            roomIndex = index;
            var go = new GameObject("Room " + index);
            go.transform.SetParent(world, false);
            room = go.AddComponent<Room>();
            room.Build(levels[index]);

            player.gameObject.SetActive(true);
            player.Place(Room.ToWorld(room.playerStart));
            iso.Frame(room, true);

            track.Clear();
            undo.Clear();
            holdTimer = 0f;
            solved = false;
            idleTimer = 0f;
            turnCount = 0;
            measured[0] = measured[1] = false;
            turning = false;
            hintStage = 0;
            hintPrompt = false;
            pulses.Clear();
            ghost = null;
            focus = null;
            lastSig = "";
            if (!isRestart)
            {
                roomTime = 0f;
                restarts = 0;
                trackUsed = hintUsed = false;
            }
            Recompute();
            sfx.SetAmbience(ChapterNumber(levels[index].chapter));

            // 타이틀 배경으로 미리 깔 때(showCard=false, 첫 로드)는 세이브를 건드리지 않는다
            if (mode != Mode.Title)
            {
                save.current = levels[index].id;
                save.Unlock(levels[index].id);
                WriteSave();
            }

            dream.SetChapter(ChapterNumber(levels[index].chapter));
            if (showCard)
            {
                titleCardTime = 3.2f;
                // 새 챕터에 들어서면 챕터 카드를 먼저 보여 준다
                if (!isRestart && levels[index].chapter != lastChapter)
                {
                    chapterCardTime = 3.4f;
                    chapterCardTitle = levels[index].chapter;
                    chapterCardLine = ChapterLine(levels[index].chapter);
                    titleCardTime = 3.2f + 3.4f;
                }
            }
            if (showCard) lastChapter = levels[index].chapter;
        }

        void Recompute()
        {
            live = Tracer.Trace(room, false);
            foreach (var m in room.masses) m.liveIntensity = 0f;
            foreach (var ab in live.absorbs)
            {
                var md = room.Devices[ab.massId];
                md.liveIntensity = Mathf.Max(md.liveIntensity, ab.intensity);
            }
            foreach (var em in live.emits)
            {
                var md = room.Devices[em.massId];
                md.liveIntensity = Mathf.Max(md.liveIntensity, em.intensity);
            }
            bool anyOff = false;
            foreach (var d in room.Devices) if (d.kind == DeviceKind.Source && !d.on) anyOff = true;
            preview = anyOff ? Tracer.Trace(room, true) : null;

            string sig = live.Signature();
            if (sig != lastSig)
            {
                lastSig = sig;
                track.Capture(live);   // 기록 중이면 이벤트로 저장
                idleTimer = 0f;        // 유의미한 상태 변화
            }
        }

        // ==============================================================
        // 메뉴 동작 (HUD에서 호출)
        // ==============================================================
        public void StartGame(bool fromBeginning)
        {
            if (fromBeginning)
            {
                save.ResetProgressPointer();
                totalTime = 0f;
                WriteSave();
                StartCoroutine(GoTo(0));
            }
            else StartCoroutine(GoTo(roomIndex));
        }

        public void Resume() { if (mode == Mode.Paused) mode = Mode.Playing; }

        /// <summary>타이틀 화면으로 (지금 방은 배경으로 남는다).</summary>
        public void ToTitle()
        {
            WriteSave();
            mode = Mode.Title;
            fade = 1f;
        }

        public void SaveSettings() => settings.Save();

        public void RestartRoom()
        {
            restarts++;
            sfx.RoomReset();
            LoadRoom(roomIndex, true, showCard: false);
            mode = Mode.Playing;
            Toast("방을 초기화했습니다");
        }

        public void SelectRoom(int i)
        {
            if (!IsUnlocked(i)) return;
            StartCoroutine(GoTo(i));
        }

        /// <summary>챕터 목록: (표시 이름, 첫 방 번호). levels.txt의 chapter 값으로 묶는다.</summary>
        public List<(string label, int first)> Chapters()
        {
            var list = new List<(string, int)>();
            for (int i = 0; i < levels.Count; i++)
                if (i == 0 || levels[i].chapter != levels[i - 1].chapter) list.Add((levels[i].chapter, i));
            return list;
        }

        public int ChapterOf(int roomIdx)
        {
            var ch = Chapters();
            int c = 0;
            for (int i = 0; i < ch.Count; i++) if (ch[i].first <= roomIdx) c = i;
            return c;
        }

        /// <summary>챕터 건너뛰기: 잠금과 상관없이 해당 챕터 첫 방으로 이동하고, 그 앞 방들을 모두 해금한다.</summary>
        public void JumpToChapter(int chapterIdx)
        {
            var ch = Chapters();
            if (chapterIdx < 0 || chapterIdx >= ch.Count || mode == Mode.Transition) return;
            int first = ch[chapterIdx].first;
            for (int i = 0; i <= first; i++) save.Unlock(levels[i].id);
            WriteSave();
            StartCoroutine(GoTo(first));
        }

        public void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        IEnumerator GoTo(int index)
        {
            mode = Mode.Transition;
            while (fade < 1f) { fade = Mathf.MoveTowards(fade, 1f, Time.unscaledDeltaTime * 3f); yield return null; }
            LoadRoom(index, false);
            yield return null;
            mode = Mode.Playing;
            while (fade > 0f) { fade = Mathf.MoveTowards(fade, 0f, Time.unscaledDeltaTime * 2f); yield return null; }
        }

        IEnumerator CompleteRoom()
        {
            mode = Mode.Transition;
            sfx.NextRoom();
            flash = 0.5f;
            save.MarkCleared(levels[roomIndex].id);
            WriteSave();
            while (fade < 1f) { fade = Mathf.MoveTowards(fade, 1f, Time.unscaledDeltaTime * 2.2f); yield return null; }
            if (roomIndex + 1 >= levels.Count)
            {
                mode = Mode.Ending;
                save.ResetProgressPointer();
                WriteSave();
                while (fade > 0f) { fade = Mathf.MoveTowards(fade, 0f, Time.unscaledDeltaTime * 1.5f); yield return null; }
                yield break;
            }
            LoadRoom(roomIndex + 1, false);
            yield return null;
            mode = Mode.Playing;
            while (fade > 0f) { fade = Mathf.MoveTowards(fade, 0f, Time.unscaledDeltaTime * 2f); yield return null; }
        }

        public void Toast(string msg, float time = 2.2f)
        {
            toast = msg;
            toastTime = time;
        }

        // ==============================================================
        // 루프
        // ==============================================================
        void Update()
        {
            float dt = Time.deltaTime;
            LumenInput.Tick();
            toastTime -= dt;
            titleCardTime -= dt;
            chapterCardTime -= dt;
            flash = Mathf.MoveTowards(flash, 0f, dt * 1.6f);
            for (int i = pulses.Count - 1; i >= 0; i--)
                if (Time.time - pulses[i].t0 > pulses[i].dur) pulses.RemoveAt(i);

            // 메뉴(타이틀·일시정지·엔딩)의 입력은 HUD가 맡는다
            if (mode == Mode.Title) fade = Mathf.MoveTowards(fade, 0.35f, dt);
            else if (mode == Mode.Playing) PlayingUpdate(dt);
            if (mode != Mode.Playing) sfx.SetHold(0f, false);

            if (room != null)
            {
                if (mode != Mode.Playing && mode != Mode.Paused && !turning) player.Move(Vector3.zero, room, dt);
                Evaluate(mode == Mode.Playing ? dt : 0f);
                room.UpdateVisuals(track, padCell, onPad && simultaneous);
                DrawBeams();
                dream.Tick(room, player.transform.position, live, ghost, mode == Mode.Title);
                iso.titleDrift = mode == Mode.Title || mode == Mode.Ending;
                iso.Tick(dt, player.transform.position);
            }
        }

        public void Pause()
        {
            if (mode != Mode.Playing) return;
            mode = Mode.Paused;
            pausedFrame = Time.frameCount;
            sfx.UiOpen();
        }

        void PlayingUpdate(float dt)
        {
            roomTime += dt;
            totalTime += dt;

            if (LumenInput.Down(LumenInput.Act.Pause))
            {
                Pause();
                return;
            }

            // ---- 이동 ----
            player.Move(iso.Planar(LumenInput.Move()), room, dt);

            // ---- 포커스 ----
            focus = FindFocus();

            // ---- 상호작용 / 회전 ----
            if (LumenInput.Down(LumenInput.Act.Interact)) Interact(focus, +1);
            else if (LumenInput.Down(LumenInput.Act.RotateBack)) Interact(focus, -1);

            // ---- 시간 트랙 ----
            if (LumenInput.Down(LumenInput.Act.Track)) ToggleTrack();

            // ---- 되돌리기 (짧게: 마지막 안정 상태 / 길게: 방 초기화) ----
            float resetTime = settings.resetHoldTime;
            if (LumenInput.Held(LumenInput.Act.Undo))
            {
                if (rDownTime < 0f) { rDownTime = 0f; resetFired = false; }
                rDownTime += dt;
                resetHold = Mathf.Clamp01((rDownTime - 0.15f) / (resetTime - 0.15f));
                if (rDownTime >= resetTime && !resetFired)
                {
                    resetFired = true;
                    RestartRoom();
                }
            }
            else
            {
                if (rDownTime >= 0f && rDownTime < 0.35f && !resetFired) Undo();
                rDownTime = -1f;
                resetHold = 0f;
            }

            // ---- 카메라 ----
            if (LumenInput.Down(LumenInput.Act.CamLeft)) iso.RotateQuarter(-1);
            if (LumenInput.Down(LumenInput.Act.CamRight)) iso.RotateQuarter(+1);
            var ms = Mouse.current;
            if (ms != null)
            {
                float wheel = ms.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f) iso.Zoom(Mathf.Sign(wheel) * 0.1f);
                if (ms.middleButton.wasPressedThisFrame) iso.RotateQuarter(+1);
            }
            stickCooldown -= dt;
            var rs = LumenInput.CameraStick();
            if (stickCooldown <= 0f && Mathf.Abs(rs.x) > 0.7f) { iso.RotateQuarter(rs.x > 0 ? 1 : -1); stickCooldown = 0.35f; }
            if (Mathf.Abs(rs.y) > 0.3f) iso.Zoom(rs.y * dt * 1.2f);

            // ---- 힌트: 누를 때마다 방향 힌트 → 구체적 힌트 → 닫기 ----
            if (LumenInput.Down(LumenInput.Act.Hint) && !solved) CycleHint();
            idleTimer += dt;
            hintPrompt = settings.hintPrompts && !solved && hintStage == 0 && idleTimer > 75f;

            // ---- 출구 ----
            if (solved && room.IsExit(Room.Grid(player.transform.position.x, player.transform.position.z)))
                StartCoroutine(CompleteRoom());
        }

        /// <summary>힌트 단계 넘기기: 방향 힌트 → 구체적 힌트 → 닫기.</summary>
        public void CycleHint()
        {
            if (solved || room == null) return;
            hintStage = (hintStage + 1) % 3;
            if (hintStage == 1 && string.IsNullOrEmpty(room.data.nudge)) hintStage = 2;
            if (hintStage == 2 && string.IsNullOrEmpty(room.data.hint)) hintStage = 0;
            idleTimer = 0f;
            if (hintStage > 0)
            {
                hintUsed = true;
                save.MarkHint(room.data.id);
                sfx.HintShow();
            }
            else sfx.UiBack();
        }

        Device FindFocus()
        {
            Device best = null;
            float bestScore = float.MaxValue;
            var pp = player.transform.position;
            foreach (var d in room.Devices)
            {
                if (!d.Interactable) continue;
                var to = new Vector3(d.pos.x - pp.x, 0, d.pos.y - pp.z);
                float dist = to.magnitude;
                if (dist > 1.65f) continue;
                float score = dist - 0.45f * Vector3.Dot(player.Facing, to.normalized);
                if (score < bestScore) { bestScore = score; best = d; }
            }
            return best;
        }

        void Interact(Device d, int step)
        {
            if (d == null) return;
            switch (d.kind)
            {
                case DeviceKind.Source:
                    if (step < 0) return;
                    PushUndo();
                    if (room.data.sourceFixed) { sfx.Denied(); Toast("이 방의 광원은 끌 수 없습니다"); return; }
                    d.on = !d.on;
                    if (d.on) sfx.SourceOn(); else sfx.SourceOff();
                    d.punch = 1f;
                    break;
                case DeviceKind.Mirror:
                case DeviceKind.Splitter:
                    if (!d.rotatable) { sfx.Denied(); Toast("고정 거울은 돌릴 수 없습니다"); return; }
                    PushUndo();
                    room.Rotate(d, step);
                    sfx.Rotate();
                    d.punch = 1f;
                    break;
                case DeviceKind.Mass:
                    if (!d.rotatable) { sfx.Denied(); Toast(d.gravity == Device.Star ? "별은 움직일 수 없습니다" : $"고정된 {d.DisplayName}입니다"); return; }
                    if (!MoveMass(d, step)) { sfx.Denied(); Toast(step > 0 ? "그쪽으로는 밀 수 없습니다" : "당길 공간이 없습니다"); return; }
                    sfx.MassMove(d.gravity);
                    AddPulse(new Vector3(d.pos.x, 0.06f, d.pos.y), d.gravity == Device.WhiteHole ? Art.WhiteHole : d.gravity == Device.Exotic ? Art.Exotic : Art.Dilation, 1.1f, 0.45f, 0.05f);
                    if (room.spacetime != null) room.spacetime.Ripple(d.pos, d.gravity == Device.BlackHole ? 1.3f : 1f);
                    break;
                case DeviceKind.Turntable:
                    if (step < 0) return;
                    if (solved) { sfx.Denied(); Toast("측정을 모두 마쳤습니다"); return; }
                    StartCoroutine(RotateApparatus());
                    break;
                case DeviceKind.RecordPanel:
                    if (step < 0) return;
                    if (track.state == TimeTrack.State.Recording)
                    {
                        track.StopRecord();
                        sfx.RecordStop();
                        Toast(track.HasTrack ? $"기록 완료 · {track.length:0.0}초 — Tab으로 재생" : "기록이 너무 짧습니다");
                    }
                    else
                    {
                        track.BeginRecord(live);
                        trackUsed = true;
                        sfx.RecordStart();
                        Toast("기록 중… 거울을 돌려도 함께 기록됩니다 (최대 5초, E로 종료)", 3f);
                    }
                    idleTimer = 0f;
                    break;
            }
            Recompute();
        }

        /// <summary>중력체를 E = 밀기, Q = 당기기. 플레이어와 질량체를 잇는 주축 방향으로 한 칸.</summary>
        bool MoveMass(Device d, int step)
        {
            var pp = player.transform.position;
            float dx = d.pos.x - pp.x, dz = d.pos.y - pp.z;
            var dir = Mathf.Abs(dx) >= Mathf.Abs(dz) ? new Vector2Int(dx > 0 ? 1 : -1, 0) : new Vector2Int(0, dz > 0 ? 1 : -1);
            var target = step > 0 ? d.pos + dir : d.pos - dir;
            if (!room.CanHoldMass(target)) return false;
            Vector3? newPlayer = null;
            if (PlayerOverlaps(pp, target))
            {
                if (step > 0) return false;
                var back = target - dir;            // 당기면 플레이어가 한 칸 물러난다
                if (!room.IsWalkable(back)) return false;
                newPlayer = Room.ToWorld(back);
            }
            PushUndo();
            room.MoveDevice(d, target);
            if (newPlayer.HasValue) player.transform.position = newPlayer.Value;
            return true;
        }

        static bool PlayerOverlaps(Vector3 pp, Vector2Int cell)
        {
            float r = PlayerAvatar.Radius;
            return Mathf.Abs(pp.x - cell.x) < 0.5f + r && Mathf.Abs(pp.z - cell.y) < 0.5f + r;
        }

        /// <summary>되돌리기 후 질량체와 겹치면 가장 가까운 빈 칸으로 비켜선다.</summary>
        void EnsurePlayerFree()
        {
            var pp = player.transform.position;
            if (room.IsWalkableWorld(pp, PlayerAvatar.Radius)) return;
            var c = Room.Grid(pp.x, pp.z);
            for (int rr = 0; rr <= 3; rr++)
            for (int x = -rr; x <= rr; x++)
            for (int y = -rr; y <= rr; y++)
            {
                var p = c + new Vector2Int(x, y);
                if (room.IsWalkable(p)) { player.transform.position = Room.ToWorld(p); return; }
            }
        }

        void ToggleTrack()
        {
            idleTimer = 0f;
            switch (track.state)
            {
                case TimeTrack.State.Empty:
                    sfx.Denied();
                    Toast(HasRecordPanel() ? "기록된 빛 트랙이 없습니다 — 기록 패널에서 E" : "이 방에는 기록 패널이 없습니다");
                    break;
                case TimeTrack.State.Recording:
                    track.StopRecord();
                    sfx.RecordStop();
                    Toast($"기록 완료 · {track.length:0.0}초");
                    break;
                case TimeTrack.State.Recorded:
                    track.Play();
                    sfx.PlayTrack();
                    break;
                case TimeTrack.State.Playing:
                    track.Stop();
                    sfx.StopTrack();
                    break;
            }
        }

        bool HasRecordPanel()
        {
            foreach (var d in room.Devices) if (d.kind == DeviceKind.RecordPanel) return true;
            return false;
        }

        void PushUndo()
        {
            undo.Push(room.Snapshot());
            if (undo.Count > 64)
            {
                var arr = undo.ToArray();
                undo.Clear();
                for (int i = 31; i >= 0; i--) undo.Push(arr[i]);
            }
        }

        void Undo()
        {
            if (undo.Count == 0) { Toast("되돌릴 동작이 없습니다 (길게 누르면 방 초기화)"); return; }
            room.Restore(undo.Pop());
            EnsurePlayerFree();
            sfx.Undo();
            Recompute();
        }

        // ==============================================================
        // 퍼즐 판정: 모든 수신기가 '동시에' 조건 세기 이상으로 hold초 유지
        // ==============================================================
        void Evaluate(float dt)
        {
            var before = track.state;
            if (track.Tick(dt))
            {
                if (before == TimeTrack.State.Recording)
                {
                    sfx.RecordStop();
                    Toast($"기록 완료 · {track.length:0.0}초 — Tab으로 재생");
                }
                else sfx.StopTrack();
            }
            ghost = track.Current;

            bool allLit = room.receivers.Count > 0;
            foreach (var r in room.receivers)
            {
                r.liveIntensity = live.Hit(r.id);
                r.ghostIntensity = ghost != null ? ghost.Hit(r.id) : 0f;
                bool raw = Mathf.Max(r.liveIntensity, r.ghostIntensity) >= r.threshold - 0.001f;
                bool now = raw;
                if (now && !r.lit)
                {
                    bool fromPast = r.ghostIntensity > r.liveIntensity;
                    sfx.ReceiverOn(r.receiverIndex, fromPast);
                    AddPulse(new Vector3(r.pos.x, 0.08f, r.pos.y), fromPast ? Art.GhostBeam : Art.LiveBeam, 1.4f, 0.65f, 0.06f);
                }
                else if (!now && r.lit && dt > 0f) sfx.ReceiverOff();
                r.lit = now;
                if (!now && !r.observed) allLit = false;
            }

            // 동시성: 점등된 관측 수신기들의 신호가 관측대에 같은 순간 도착해야 한다 (= 거리가 같다)
            var pp = player.transform.position;
            padCell = Room.Grid(pp.x, pp.z);
            onPad = room.IsPad(padCell);
            observedLit = 0;
            simSpread = 0f;
            simultaneous = true;
            if (room.HasObservers)
            {
                float mn = float.MaxValue, mx = 0f;
                foreach (var r in room.receivers)
                {
                    if (!r.observed || !r.lit) continue;
                    observedLit++;
                    float dist = Vector2.Distance(r.pos, padCell);
                    mn = Mathf.Min(mn, dist); mx = Mathf.Max(mx, dist);
                }
                simSpread = observedLit > 0 ? mx - mn : 0f;
                simultaneous = observedLit >= Mathf.Max(2, room.data.minObserved) && simSpread <= SimTolerance;
                if (!(onPad && simultaneous)) allLit = false;
                if (dt > 0f) TickSignalArrivals();
            }

            int litCount = 0;
            foreach (var r in room.receivers) if (r.lit) litCount++;
            sfx.SetLit(room.receivers.Count > 0 ? litCount / (float)room.receivers.Count : 0f);

            if (solved) { sfx.SetHold(0f, false); return; }
            if (allLit) holdTimer += dt;
            else holdTimer = 0f;
            sfx.SetHold(Mathf.Clamp01(holdTimer / Mathf.Max(room.data.hold, 0.01f)), allLit && mode == Mode.Playing);

            if (allLit && holdTimer >= room.data.hold && room.data.reveal == "turntable")
            {
                // 마이컬슨-몰리: 실험대의 두 방향 모두에서 동시 도착을 확인해야 끝난다
                int o = turnCount % 2;
                if (!measured[o])
                {
                    measured[o] = true;
                    flash = 0.2f;
                    sfx.ReceiverOn(0, false);
                    var pc = new Vector3(padCell.x, 0.08f, padCell.y);
                    AddPulse(pc, Art.Signal, 2.0f, 1.0f, 0.08f);
                    if (!(measured[0] && measured[1]))
                        Toast(o == 0 ? "측정 1: 두 팔의 빛이 동시에 도착 — 이제 실험대를 90° 돌려 다시 재 보세요"
                                     : "측정 1: 두 팔의 빛이 동시에 도착 — 처음 방향으로 돌려 다시 재 보세요", 4.5f);
                }
                if (!(measured[0] && measured[1])) { holdTimer = room.data.hold; return; }
            }

            if (allLit && holdTimer >= room.data.hold)
            {
                solved = true;
                hintStage = 0;
                hintPrompt = false;
                room.OpenDoor();
                sfx.DoorOpen();
                flash = 0.35f;
                if (settings.screenShake && !settings.reduceMotion) iso.Shake(0.12f);
                foreach (var r in room.receivers) AddPulse(new Vector3(r.pos.x, 0.08f, r.pos.y), Art.LiveBeam, 2.6f, 1.1f, 0.08f);
                foreach (var dp in room.DoorCells) AddPulse(new Vector3(dp.x, 0.08f, dp.y), Color.white, 2.2f, 1.2f, 0.08f);
                if (!string.IsNullOrEmpty(room.data.revealText)) Toast(room.data.revealText, 7f);
                else Toast("문이 열렸습니다 — 빛나는 출구로", 3f);
                LogMetrics();
            }
        }

        void DrawBeams()
        {
            beams.Begin();
            revealLabels.Clear();
            if (turning) { beams.End(); return; }   // 실험대가 도는 동안: 빛은 다시 맞춘 뒤에 그린다
            if (mode != Mode.Title)
            {
                DrawReveal();
                beams.DrawLive(live);
                if (preview != null) beams.DrawPreview(preview);
                if (ghost != null) beams.DrawGhost(ghost);
                else if (track.state == TimeTrack.State.Recorded) beams.DrawGhost(track.Last, 0.22f);

                if (focus != null && mode == Mode.Playing) beams.DrawFocus(new Vector3(focus.pos.x, 0, focus.pos.y));
                if (room.HasObservers) DrawSignals();
                DrawGauges();

                if (mode == Mode.Playing && hintStage >= 1 && !solved) DrawHintLink();
                DrawPulses();
            }
            else beams.DrawLive(live);
            beams.End();
        }

        /// <summary>
        /// 관측 신호: 점등된 관측 수신기가 같은 순간 (방 기준 동기화) 신호 고리를 내보낸다.
        /// 고리는 일정한 속도로 퍼지므로, 거리가 같은 자리에서만 동시에 도착한다.
        /// </summary>
        void DrawSignals()
        {
            const float period = SignalPeriod, speed = SignalSpeed;
            float t = Time.time;
            float maxR = Mathf.Max(room.Width, room.Height) * 1.2f;
            var pp = player.transform.position;
            foreach (var r in room.receivers)
            {
                if (!r.observed || !r.lit) continue;
                var c = new Vector3(r.pos.x, 0.08f, r.pos.y);
                float distToPlayer = Vector2.Distance(r.pos, padCell);
                for (int k = 0; k < 4; k++)
                {
                    float age = Mathf.Repeat(t, period) + k * period;
                    float rad = age * speed;
                    if (rad > maxR) continue;
                    float a = Mathf.Clamp01(1f - rad / maxR) * 0.8f;
                    // 플레이어에게 도달하는 순간 밝게 번쩍
                    float hit = Mathf.Clamp01(1f - Mathf.Abs(rad - distToPlayer) * 2.5f);
                    beams.DrawRing(c, rad, new Color(Art.Signal.r, Art.Signal.g, Art.Signal.b, a * (0.45f + 0.55f * hit)), 0.03f + 0.03f * hit);
                }
            }
            // 관측대 위: 도착 시차 표시 고리
            if (onPad && observedLit >= 1)
            {
                var c = new Vector3(padCell.x, 0.1f, padCell.y);
                Color col = simultaneous ? Art.Signal : new Color(1f, 0.55f, 0.5f, 0.8f);
                beams.DrawRing(c, 0.42f + 0.03f * Mathf.Sin(t * 5f), col, 0.05f);
            }
        }

        // ==============================================================
        // 실험 재현 연출
        // ==============================================================
        void DrawReveal()
        {
            switch (room.data.reveal)
            {
                case "eclipse": RevealEclipse(); break;
                case "gps": RevealGps(); break;
                case "turntable": RevealEther(); break;
            }
        }

        static Vector3 W(Vector2 p, float y) => new Vector3(p.x, y, p.y);

        /// <summary>
        /// 일식 (1919 에딩턴): 망원경에 닿은 별빛을 거꾸로 곧게 늘이면 '보이는 별의 자리'가 나온다.
        /// 빛이 태양 곁에서 휘었으므로, 보이는 자리는 실제 자리에서 벗어나 있다.
        /// </summary>
        void RevealEclipse()
        {
            Device src = null, scope = null;
            foreach (var d in room.Devices)
            {
                if (d.kind == DeviceKind.Source && src == null) src = d;
                if (d.kind == DeviceKind.Receiver && scope == null) scope = d;
            }
            if (src == null || scope == null) return;
            const float y = 0.55f;
            revealLabels.Add((W(src.pos, 1.15f), "실제 별의 자리", new Color(1f, 0.75f, 0.45f)));
            if (!scope.lit) return;

            // 망원경으로 들어온 마지막 빛줄기의 방향
            Vector2 dir = Vector2.zero;
            foreach (var s in live.segs)
                if ((s.b - (Vector2)scope.pos).sqrMagnitude < 0.01f && (s.b - s.a).sqrMagnitude > 0.01f) { dir = (s.b - s.a).normalized; break; }
            if (dir == Vector2.zero) return;
            float L = Vector2.Distance(src.pos, scope.pos);
            Vector2 seen = (Vector2)scope.pos - dir * L;
            float t = Time.time;
            // 보이는 방향(점선)과 실제 방향(희미한 주황 점선)
            beams.DrawLine(W(scope.pos, y), W(seen, y), new Color(1f, 1f, 1f, 0.75f), 0.05f, true);
            beams.DrawLine(W(scope.pos, y), W(src.pos, y), new Color(1f, 0.6f, 0.3f, 0.35f), 0.035f, true);
            // 보이는 별: 맥동하는 고리 두 겹
            beams.DrawRing(W(seen, y), 0.22f + 0.05f * Mathf.Sin(t * 4f), new Color(1f, 1f, 1f, 0.9f), 0.05f);
            beams.DrawRing(W(seen, y), 0.42f, new Color(1f, 0.9f, 0.7f, 0.35f), 0.03f);
            revealLabels.Add((W(seen, 1.0f), "보이는 별의 자리", Color.white));
        }

        /// <summary>
        /// GPS: 관측대 위에서, 세 위성에서 같은 순간 출발한 신호가 가장 가까운 위성의 신호가 닿는 순간까지 퍼진 원을 그린다.
        /// 거리가 모두 같으면 세 원이 내 자리 한 점에서 만난다 — 위치가 정해진다.
        /// </summary>
        void RevealGps()
        {
            if (!onPad || observedLit < 2) return;
            float rmin = float.MaxValue;
            foreach (var r in room.receivers)
                if (r.observed && r.lit) rmin = Mathf.Min(rmin, Vector2.Distance(r.pos, padCell));
            bool ok = simultaneous && observedLit >= Mathf.Max(2, room.data.minObserved);
            foreach (var r in room.receivers)
            {
                if (!r.observed || !r.lit) continue;
                Color c = ok ? new Color(Art.Signal.r, Art.Signal.g, Art.Signal.b, 0.75f) : new Color(1f, 1f, 1f, 0.25f);
                beams.DrawRing(W(r.pos, 0.09f), rmin, c, ok ? 0.05f : 0.03f);
            }
            if (ok)
            {
                // 위치 핀
                var p = W(padCell, 0.1f);
                beams.DrawLine(p, p + Vector3.up * 1.4f, Art.Signal, 0.05f);
                beams.DrawRing(p + Vector3.up * 1.4f, 0.14f, Art.Signal, 0.06f);
                revealLabels.Add((p + Vector3.up * 1.75f, "위치 확정", Art.Signal));
            }
        }

        /// <summary>마이컬슨-몰리: 방에 고정된 '에테르 바람'(가설)이 동쪽으로 분다. 실험대를 돌려도 바람은 그대로다.</summary>
        void RevealEther()
        {
            float t = Time.time;
            float w = room.Width + 2f, h = room.Height;
            for (int i = 0; i < 16; i++)
            {
                float z = Mathf.Repeat(i * 0.618f * h, h) - 0.5f;
                float x = Mathf.Repeat(t * 1.6f + i * 3.7f, w) - 1.5f;
                float a = 0.22f * Mathf.Sin(Mathf.Clamp01((x + 1.5f) / w) * Mathf.PI);
                var c = new Color(0.8f, 0.9f, 1f, a);
                var head = new Vector3(x + 0.7f, 1.2f, z);
                beams.DrawLine(new Vector3(x, 1.2f, z), head, c, 0.03f);
                // 화살촉: 바람이 부는 방향을 보여 준다
                beams.DrawLine(head, head + new Vector3(-0.2f, 0f, 0.14f), c, 0.03f);
                beams.DrawLine(head, head + new Vector3(-0.2f, 0f, -0.14f), c, 0.03f);
            }
            revealLabels.Add((new Vector3(-1.2f, 1.3f, (room.Height - 1) * 0.5f), "에테르 바람 (가설)", new Color(0.8f, 0.9f, 1f)));
        }

        /// <summary>마이컬슨-몰리: 방 전체(실험대)를 반시계 90° 돌린다. 에테르 바람과 카메라는 그대로.</summary>
        IEnumerator RotateApparatus()
        {
            var prevMode = mode;
            mode = Mode.Transition;
            turning = true;
            focus = null;
            sfx.MassMove(Device.BlackHole);
            var rt = room.transform;
            float H = room.Height;
            var pivot = new Vector3((H - 1) * 0.5f, 0f, (H - 1) * 0.5f);
            Vector3 p0 = player.transform.position;
            float t = 0f;
            const float dur = 1.2f;
            while (t < dur)
            {
                t += Time.deltaTime;
                var q = Quaternion.Euler(0f, -90f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur)), 0f);
                rt.localRotation = q;
                rt.localPosition = pivot - q * pivot;
                player.transform.position = pivot + q * (p0 - pivot);
                yield return null;
            }

            // 지금 상태 그대로 돌린 방을 새로 만든다 (광원 켜짐 상태도 옮긴다)
            var onState = new Dictionary<Vector2Int, bool>();
            foreach (var d in room.Devices) if (d.kind == DeviceKind.Source) onState[room.RotatedPos(d.pos)] = d.on;
            var data = room.RotatedCCW();
            Destroy(room.gameObject);
            var go = new GameObject("Room " + roomIndex);
            go.transform.SetParent(world, false);
            room = go.AddComponent<Room>();
            room.Build(data);
            foreach (var d in room.Devices) if (d.kind == DeviceKind.Source && onState.TryGetValue(d.pos, out bool on)) d.on = on;
            player.Place(pivot + Quaternion.Euler(0f, -90f, 0f) * (p0 - pivot));
            iso.Frame(room, false);
            track.Clear();
            undo.Clear();
            holdTimer = 0f;
            pulses.Clear();
            ghost = null;
            lastSig = "";
            turnCount++;
            Recompute();
            turning = false;
            mode = prevMode == Mode.Transition ? Mode.Playing : prevMode;
            Toast(turnCount % 2 == 1 ? "실험대를 90° 돌렸습니다 — 에테르 바람에 대해 두 팔의 방향이 바뀌었습니다" : "실험대를 처음 방향으로 돌렸습니다", 3f);
        }

        const float SignalPeriod = 2.2f, SignalSpeed = 3.2f;
        float lastSignalT;

        /// <summary>
        /// 관측 신호가 관측대에 닿는 순간을 발판마다 번쩍임으로 보여 준다.
        /// 여러 신호가 한꺼번에 닿는 발판(= 거리가 같은 자리)은 크게 번쩍인다 → 서야 할 곳이 눈에 보인다.
        /// </summary>
        void TickSignalArrivals()
        {
            float now = Time.time, prev = lastSignalT;
            lastSignalT = now;
            if (prev <= 0f || now - prev > 0.25f) return;
            int need = Mathf.Max(2, room.data.minObserved);
            var lit = new List<float>();
            foreach (var pad in room.pads)
            {
                lit.Clear();
                foreach (var r in room.receivers)
                    if (r.observed && r.lit) lit.Add(Vector2.Distance(r.pos, pad));
                for (int i = 0; i < lit.Count; i++)
                {
                    float a0 = Mathf.Repeat(prev - lit[i] / SignalSpeed, SignalPeriod);
                    float a1 = Mathf.Repeat(now - lit[i] / SignalSpeed, SignalPeriod);
                    if (a1 >= a0) continue;                        // 이번 프레임에 도착하지 않았다
                    // 같은 순간에 닿는 신호 무리 (가장 앞 번호만 대표로 그린다)
                    int group = 0; bool first = true;
                    for (int j = 0; j < lit.Count; j++)
                    {
                        if (Mathf.Abs(lit[j] - lit[i]) > SimTolerance + 0.01f) continue;
                        group++;
                        if (j < i) first = false;
                    }
                    if (!first) continue;
                    var c = new Vector3(pad.x, 0.07f, pad.y);
                    if (group >= need && group == lit.Count)
                    {
                        AddPulse(c, Color.Lerp(Art.Signal, Color.white, 0.5f), 1.5f, 0.8f, 0.09f);
                        AddPulse(c, Art.Signal, 0.9f, 0.5f, 0.06f);
                    }
                    else if (group >= 2) AddPulse(c, Art.Signal, 0.9f, 0.55f, 0.05f);
                    else AddPulse(c, new Color(Art.Signal.r, Art.Signal.g, Art.Signal.b, 0.6f), 0.55f, 0.4f, 0.03f);
                }
            }
        }

        /// <summary>
        /// 수신기 세기 눈금: 결정을 두르는 네 칸 고리. 한 칸 = 온전한 빛의 1/4.
        /// 필요한 칸은 테두리로, 들어온 빛은 빛의 색으로 채워진다.
        /// </summary>
        void DrawGauges()
        {
            float pulse = 0.45f + 0.2f * Mathf.Sin(Time.time * 3f);
            foreach (var r in room.receivers)
            {
                float I = Mathf.Max(r.liveIntensity, r.ghostIntensity);
                Color col = r.ghostIntensity > r.liveIntensity ? Art.GhostBeam : Art.LiveBeam;
                int need = Mathf.Clamp(Mathf.RoundToInt(r.threshold * 4f), 1, 4);
                int have = Mathf.Clamp(Mathf.FloorToInt(I * 4f + 0.01f), 0, 4);
                var c = new Vector3(r.pos.x, 0.64f, r.pos.y);
                for (int i = 0; i < 4; i++)
                {
                    float a0 = 135f - i * 90f - 10f, a1 = a0 - 70f;
                    Color k;
                    if (i < have) k = new Color(col.r, col.g, col.b, i < need ? 1f : 0.6f);
                    else if (i < need) k = new Color(1f, 1f, 1f, r.lit ? 0.5f : pulse);
                    else k = new Color(1f, 1f, 1f, 0.1f);
                    beams.DrawArc(c, 0.4f, a0, a1, k, i < need || i < have ? 0.065f : 0.035f);
                }
            }
        }

        void DrawPulses()
        {
            float now = Time.time;
            foreach (var p in pulses)
            {
                float u = Mathf.Clamp01((now - p.t0) / p.dur);
                float e = 1f - (1f - u) * (1f - u);          // 빠르게 퍼졌다가 느려진다
                var c = p.col;
                c.a = (1f - u) * 0.9f;
                beams.DrawRing(p.pos, 0.2f + e * p.maxR, c, p.width * (1f - 0.6f * u));
            }
        }

        /// <summary>힌트 1단계: 꺼진 목표 수신기와 가장 가까운 조작 가능 장치를 약하게 잇는다.</summary>
        void DrawHintLink()
        {
            Device target = null;
            foreach (var r in room.receivers) if (!r.lit) { target = r; break; }
            if (target == null) return;
            Device near = null;
            float best = float.MaxValue;
            foreach (var d in room.Devices)
            {
                if (!d.Interactable || d.kind == DeviceKind.RecordPanel) continue;
                float dd = (d.pos - target.pos).sqrMagnitude;
                if (dd < best) { best = dd; near = d; }
            }
            if (near != null)
                beams.DrawHint(new Vector3(target.pos.x, 0, target.pos.y), new Vector3(near.pos.x, 0, near.pos.y));
        }

        // ==============================================================
        // 측정 (방별 재시작 횟수, 체류 시간, 힌트 노출, 트랙 사용 여부)
        // ==============================================================
        [System.Serializable]
        class MetricRow
        {
            public int room;
            public string name;
            public float seconds;
            public int restarts;
            public bool hintShown;
            public bool trackUsed;
            public string at;
        }

        void LogMetrics()
        {
            try
            {
                var row = new MetricRow
                {
                    room = roomIndex,
                    name = room.data.name,
                    seconds = Mathf.Round(roomTime * 10f) / 10f,
                    restarts = restarts,
                    hintShown = hintUsed,
                    trackUsed = trackUsed,
                    at = System.DateTime.Now.ToString("s"),
                };
                File.AppendAllText(Path.Combine(Application.persistentDataPath, "lumen_metrics.jsonl"), JsonUtility.ToJson(row) + "\n");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[LUMEN] metrics write failed: " + e.Message);
            }
        }

        public Vector3 WorldOf(Device d, float y) => new Vector3(d.pos.x, y, d.pos.y);
        public Vector3 PlayerPos => player.transform.position;
        public Camera Cam => iso.cam;
    }
}
