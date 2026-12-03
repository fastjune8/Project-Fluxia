using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Lumen
{
    /// <summary>
    /// 플레이어 설정: 오디오 · 화면 · 조작(키 재설정) · 접근성.
    /// persistentDataPath/settings.json 에 저장한다. 값이 바뀌면 Apply()로 즉시 반영된다.
    /// </summary>
    [Serializable]
    public class LumenSettings
    {
        // ---- 오디오 ----
        public float masterVolume = 0.8f;
        public float musicVolume = 0.7f;
        public float sfxVolume = 0.8f;

        // ---- 화면 ----
        public bool fullscreen = true;
        public int resolutionW, resolutionH;   // 0 = 현재 화면 그대로
        public bool vsync = true;
        public float uiScale = 1f;             // 0.8 ~ 1.5

        // ---- 접근성 ----
        public bool reduceMotion;              // 카메라 숨결·타이틀 회전·화면 흔들림·떠다니는 움직임 줄이기
        public bool screenShake = true;
        public bool filmEffects = true;        // 필름 그레인 · 색수차
        public float beamWidth = 1f;           // 빛줄기 굵기 배율 (1 ~ 2)
        public bool hintPrompts = true;        // 오래 멈춰 있으면 힌트 안내 표시
        public bool invertCameraRotate;
        public float resetHoldTime = 0.8f;     // 방 초기화까지 길게 누르는 시간 (0.5 ~ 2)
        public bool showNumbers;               // 수신기 세기·신호 시차를 숫자로도 표시

        // ---- 키 재설정 ----
        public List<Binding> bindings = new List<Binding>();

        [Serializable]
        public class Binding
        {
            public string action;
            public string key;
        }

        // ------------------------------------------------------------------
        public static LumenSettings Current { get; private set; }
        public static event Action Changed;

        static string PathFile => Path.Combine(Application.persistentDataPath, "settings.json");

        public static LumenSettings Load()
        {
            LumenSettings s = null;
            try
            {
                if (File.Exists(PathFile)) s = JsonUtility.FromJson<LumenSettings>(File.ReadAllText(PathFile));
            }
            catch (Exception e) { Debug.LogWarning("[LUMEN] 설정을 읽지 못했습니다: " + e.Message); }
            s ??= new LumenSettings();
            s.bindings ??= new List<Binding>();
            s.Clamp();
            Current = s;
            LumenInput.LoadBindings(s);
            return s;
        }

        void Clamp()
        {
            masterVolume = Mathf.Clamp01(masterVolume);
            musicVolume = Mathf.Clamp01(musicVolume);
            sfxVolume = Mathf.Clamp01(sfxVolume);
            uiScale = Mathf.Clamp(uiScale <= 0f ? 1f : uiScale, 0.8f, 1.5f);
            beamWidth = Mathf.Clamp(beamWidth <= 0f ? 1f : beamWidth, 1f, 2f);
            resetHoldTime = Mathf.Clamp(resetHoldTime <= 0f ? 0.8f : resetHoldTime, 0.5f, 2f);
        }

        public void Save()
        {
            Clamp();
            LumenInput.StoreBindings(this);
            try
            {
                string tmp = PathFile + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(this, true));
                if (File.Exists(PathFile)) File.Delete(PathFile);
                File.Move(tmp, PathFile);
            }
            catch (Exception e) { Debug.LogWarning("[LUMEN] 설정 저장 실패: " + e.Message); }
        }

        /// <summary>오디오·화면처럼 엔진에 바로 걸리는 값을 반영하고, 나머지 구성 요소에 알린다.</summary>
        public void Apply(bool display)
        {
            Clamp();
            AudioListener.volume = masterVolume;
            QualitySettings.vSyncCount = vsync ? 1 : 0;
            Application.targetFrameRate = vsync ? -1 : 60;
            if (display) ApplyDisplay();
            BeamView.WidthScale = beamWidth;
            Changed?.Invoke();
        }

        public void ApplyDisplay()
        {
#if !UNITY_EDITOR
            var mode = fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (resolutionW > 0 && resolutionH > 0) Screen.SetResolution(resolutionW, resolutionH, mode);
            else Screen.fullScreenMode = mode;
#endif
        }

        /// <summary>선택 가능한 해상도 목록 (같은 크기는 한 번만).</summary>
        public static List<Vector2Int> Resolutions()
        {
            var list = new List<Vector2Int>();
            foreach (var r in Screen.resolutions)
            {
                var v = new Vector2Int(r.width, r.height);
                if (!list.Contains(v)) list.Add(v);
            }
            if (list.Count == 0) list.Add(new Vector2Int(Screen.width, Screen.height));
            return list;
        }

        public Vector2Int CurrentResolution =>
            resolutionW > 0 && resolutionH > 0 ? new Vector2Int(resolutionW, resolutionH) : new Vector2Int(Screen.width, Screen.height);
    }

    /// <summary>
    /// 입력 계층: 키보드(재설정 가능) + 게임패드(고정 배치). 게임 로직과 메뉴는 여기에만 묻는다.
    /// 마지막으로 쓴 장치를 기억해서 화면의 조작 안내를 그 장치에 맞춰 보여준다.
    /// </summary>
    public static class LumenInput
    {
        public enum Act { Up, Down, Left, Right, Interact, RotateBack, Track, Undo, Hint, CamLeft, CamRight, Pause }

        public static readonly Act[] Rebindable =
            { Act.Up, Act.Down, Act.Left, Act.Right, Act.Interact, Act.RotateBack, Act.Track, Act.Undo, Act.Hint, Act.CamLeft, Act.CamRight };

        static readonly Dictionary<Act, Key> Defaults = new Dictionary<Act, Key>
        {
            { Act.Up, Key.W }, { Act.Down, Key.S }, { Act.Left, Key.A }, { Act.Right, Key.D },
            { Act.Interact, Key.E }, { Act.RotateBack, Key.Q }, { Act.Track, Key.Tab }, { Act.Undo, Key.R },
            { Act.Hint, Key.H }, { Act.CamLeft, Key.Z }, { Act.CamRight, Key.C }, { Act.Pause, Key.Escape },
        };

        static readonly Dictionary<Act, Key> keys = new Dictionary<Act, Key>(Defaults);

        public static bool UsingGamepad { get; private set; }

        public static string ActName(Act a) => a switch
        {
            Act.Up => "위로 이동",
            Act.Down => "아래로 이동",
            Act.Left => "왼쪽으로 이동",
            Act.Right => "오른쪽으로 이동",
            Act.Interact => "상호작용 · 반시계 회전 · 밀기",
            Act.RotateBack => "시계 회전 · 당기기",
            Act.Track => "시간 트랙 재생/정지",
            Act.Undo => "되돌리기 (길게: 방 초기화)",
            Act.Hint => "힌트",
            Act.CamLeft => "카메라 왼쪽 회전",
            Act.CamRight => "카메라 오른쪽 회전",
            _ => "메뉴",
        };

        public static Key KeyOf(Act a) => keys[a];

        public static void SetKey(Act a, Key k)
        {
            // 다른 동작이 같은 키를 쓰고 있으면 서로 맞바꾼다 (키가 사라지는 일이 없도록)
            foreach (var other in Rebindable)
                if (other != a && keys[other] == k) keys[other] = keys[a];
            keys[a] = k;
        }

        public static void ResetDefaults()
        {
            foreach (var kv in Defaults) keys[kv.Key] = kv.Value;
        }

        public static void LoadBindings(LumenSettings s)
        {
            ResetDefaults();
            foreach (var b in s.bindings)
                if (Enum.TryParse(b.action, out Act a) && Enum.TryParse(b.key, out Key k) && k != Key.None && k != Key.Escape)
                    keys[a] = k;
        }

        public static void StoreBindings(LumenSettings s)
        {
            s.bindings.Clear();
            foreach (var a in Rebindable) s.bindings.Add(new LumenSettings.Binding { action = a.ToString(), key = keys[a].ToString() });
        }

        // ---- 장치 추적 (매 프레임 한 번) ----
        public static void Tick()
        {
            var gp = Gamepad.current;
            if (gp != null)
            {
                if (gp.leftStick.ReadValue().sqrMagnitude > 0.1f || gp.rightStick.ReadValue().sqrMagnitude > 0.1f || AnyGamepadButton(gp))
                    UsingGamepad = true;
            }
            var kb = Keyboard.current;
            if (kb != null && kb.anyKey.wasPressedThisFrame) UsingGamepad = false;
            var ms = Mouse.current;
            if (ms != null && (ms.leftButton.wasPressedThisFrame || ms.delta.ReadValue().sqrMagnitude > 4f)) UsingGamepad = false;
            menuRepeat -= Time.unscaledDeltaTime;
        }

        static bool AnyGamepadButton(Gamepad gp) =>
            gp.buttonSouth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame || gp.buttonWest.wasPressedThisFrame ||
            gp.buttonNorth.wasPressedThisFrame || gp.startButton.wasPressedThisFrame || gp.selectButton.wasPressedThisFrame ||
            gp.leftShoulder.wasPressedThisFrame || gp.rightShoulder.wasPressedThisFrame || gp.dpad.ReadValue().sqrMagnitude > 0.1f ||
            gp.leftTrigger.wasPressedThisFrame || gp.rightTrigger.wasPressedThisFrame;

        static bool KeyDown(Key k) { var kb = Keyboard.current; return kb != null && k != Key.None && kb[k].wasPressedThisFrame; }
        static bool KeyHeld(Key k) { var kb = Keyboard.current; return kb != null && k != Key.None && kb[k].isPressed; }

        // ---- 게임 플레이 ----
        public static Vector2 Move()
        {
            Vector2 mv = Vector2.zero;
            if (KeyHeld(keys[Act.Up]) || KeyHeld(Key.UpArrow)) mv.y += 1;
            if (KeyHeld(keys[Act.Down]) || KeyHeld(Key.DownArrow)) mv.y -= 1;
            if (KeyHeld(keys[Act.Right]) || KeyHeld(Key.RightArrow)) mv.x += 1;
            if (KeyHeld(keys[Act.Left]) || KeyHeld(Key.LeftArrow)) mv.x -= 1;
            var gp = Gamepad.current;
            if (gp != null)
            {
                var st = gp.leftStick.ReadValue();
                if (st.sqrMagnitude > 0.04f) mv = st;
                var dp = gp.dpad.ReadValue();
                if (dp.sqrMagnitude > 0.1f) mv = dp;
            }
            return mv;
        }

        public static bool Down(Act a)
        {
            if (KeyDown(keys[a])) return true;
            var gp = Gamepad.current;
            switch (a)
            {
                case Act.Interact: return KeyDown(Key.Space) || (gp != null && (gp.buttonSouth.wasPressedThisFrame || gp.rightTrigger.wasPressedThisFrame));
                case Act.RotateBack: return gp != null && (gp.buttonWest.wasPressedThisFrame || gp.leftTrigger.wasPressedThisFrame);
                case Act.Track: return gp != null && gp.rightShoulder.wasPressedThisFrame;
                case Act.Hint: return gp != null && gp.buttonNorth.wasPressedThisFrame;
                case Act.Pause: return gp != null && gp.startButton.wasPressedThisFrame;
                case Act.CamLeft: return gp != null && gp.leftShoulder.wasPressedThisFrame;
                default: return false;
            }
        }

        public static bool Held(Act a)
        {
            if (KeyHeld(keys[a])) return true;
            var gp = Gamepad.current;
            return a == Act.Undo && gp != null && gp.selectButton.isPressed;
        }

        /// <summary>카메라: 오른쪽 스틱 (회전 = 좌우 튕기기, 확대 = 위아래).</summary>
        public static Vector2 CameraStick() => Gamepad.current != null ? Gamepad.current.rightStick.ReadValue() : Vector2.zero;

        // ---- 메뉴 ----
        static float menuRepeat;

        /// <summary>메뉴 이동: 방향키/WASD/D패드/스틱. 길게 누르면 반복.</summary>
        public static Vector2Int MenuNav()
        {
            Vector2Int d = Vector2Int.zero;
            if (KeyDown(Key.UpArrow) || KeyDown(keys[Act.Up])) d.y = -1;
            else if (KeyDown(Key.DownArrow) || KeyDown(keys[Act.Down])) d.y = 1;
            else if (KeyDown(Key.LeftArrow) || KeyDown(keys[Act.Left])) d.x = -1;
            else if (KeyDown(Key.RightArrow) || KeyDown(keys[Act.Right])) d.x = 1;
            if (d != Vector2Int.zero) { menuRepeat = 0.35f; return d; }

            var gp = Gamepad.current;
            Vector2 v = Vector2.zero;
            if (gp != null)
            {
                v = gp.leftStick.ReadValue();
                var dp = gp.dpad.ReadValue();
                if (dp.sqrMagnitude > 0.1f) v = dp;
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.upArrowKey.isPressed) v.y = 1; else if (kb.downArrowKey.isPressed) v.y = -1;
                if (kb.leftArrowKey.isPressed) v.x = -1; else if (kb.rightArrowKey.isPressed) v.x = 1;
            }
            if (v.sqrMagnitude < 0.36f) { menuRepeat = 0f; return Vector2Int.zero; }
            if (menuRepeat > 0f) return Vector2Int.zero;
            menuRepeat = 0.14f;
            if (Mathf.Abs(v.y) >= Mathf.Abs(v.x)) d.y = v.y > 0 ? -1 : 1;
            else d.x = v.x > 0 ? 1 : -1;
            return d;
        }

        public static bool MenuConfirm()
        {
            var gp = Gamepad.current;
            return KeyDown(Key.Enter) || KeyDown(Key.NumpadEnter) || KeyDown(Key.Space) || KeyDown(keys[Act.Interact])
                || (gp != null && gp.buttonSouth.wasPressedThisFrame);
        }

        public static bool MenuBack()
        {
            var gp = Gamepad.current;
            return KeyDown(Key.Escape) || KeyDown(Key.Backspace) || (gp != null && gp.buttonEast.wasPressedThisFrame);
        }

        /// <summary>메뉴 탭 전환: Q/E 또는 LB/RB.</summary>
        public static int MenuTab()
        {
            var gp = Gamepad.current;
            if (KeyDown(Key.PageUp) || (gp != null && gp.leftShoulder.wasPressedThisFrame)) return -1;
            if (KeyDown(Key.PageDown) || (gp != null && gp.rightShoulder.wasPressedThisFrame)) return 1;
            return 0;
        }

        /// <summary>키 재설정 대기 중: 이번 프레임에 눌린 키 (없으면 None).</summary>
        public static Key AnyKeyDown()
        {
            var kb = Keyboard.current;
            if (kb == null || !kb.anyKey.wasPressedThisFrame) return Key.None;
            foreach (var k in kb.allKeys)
                if (k.wasPressedThisFrame) return k.keyCode;
            return Key.None;
        }

        // ---- 화면 안내: 장치에 맞는 버튼 이름 ----
        public static string Prompt(Act a)
        {
            if (UsingGamepad)
                return a switch
                {
                    Act.Interact => "A",
                    Act.RotateBack => "X",
                    Act.Track => "RB",
                    Act.Undo => "Back",
                    Act.Hint => "Y",
                    Act.Pause => "Start",
                    Act.CamLeft => "LB",
                    Act.CamRight => "R스틱",
                    Act.Up or Act.Down or Act.Left or Act.Right => "L스틱",
                    _ => "?",
                };
            if (a == Act.Up || a == Act.Down || a == Act.Left || a == Act.Right)
                return $"{KeyLabel(keys[Act.Up])}{KeyLabel(keys[Act.Left])}{KeyLabel(keys[Act.Down])}{KeyLabel(keys[Act.Right])}";
            return KeyLabel(keys[a]);
        }

        public static string KeyLabel(Key k) => k switch
        {
            Key.Escape => "Esc",
            Key.Tab => "Tab",
            Key.Space => "Space",
            Key.Enter => "Enter",
            Key.LeftShift => "LShift",
            Key.RightShift => "RShift",
            Key.LeftCtrl => "LCtrl",
            Key.RightCtrl => "RCtrl",
            Key.LeftAlt => "LAlt",
            Key.RightAlt => "RAlt",
            Key.UpArrow => "↑",
            Key.DownArrow => "↓",
            Key.LeftArrow => "←",
            Key.RightArrow => "→",
            Key.Backquote => "`",
            Key.Semicolon => ";",
            Key.Quote => "'",
            Key.Comma => ",",
            Key.Period => ".",
            Key.Slash => "/",
            Key.Backslash => "\\",
            Key.LeftBracket => "[",
            Key.RightBracket => "]",
            Key.Minus => "-",
            Key.Equals => "=",
            >= Key.Digit1 and <= Key.Digit0 => k == Key.Digit0 ? "0" : ((int)(k - Key.Digit1) + 1).ToString(),
            _ => k.ToString(),
        };

        public static string ConfirmPrompt => UsingGamepad ? "A" : "Enter";
        public static string BackPrompt => UsingGamepad ? "B" : "Esc";
    }
}
