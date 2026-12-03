using System.Collections.Generic;
using UnityEngine;

namespace Lumen
{
    /// <summary>
    /// 절차적으로 합성한 사운드: 유리 공명, 미세한 기계음, 얇은 신스 패드.
    /// 수신기 활성화는 색(번호)마다 다른 음정, 동시 조건 충족은 화음.
    /// 시간 조작은 음향으로도 구분: 기록=상승, 정지=정적(하강), 재생=두 음.
    /// </summary>
    public class LumenAudio : MonoBehaviour
    {
        const int SR = 44100;
        AudioSource sfx, amb, lit, hold, ui;
        float musicVol = 0.7f, sfxVol = 0.8f;
        float litTarget, holdTarget, holdPitch = 1f;
        const float AmbBase = 0.2f, LitBase = 0.22f, HoldBase = 0.16f;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        static readonly float[] Penta = { 523.25f, 659.25f, 783.99f, 880.00f, 1046.5f, 1174.7f };
        int ambVariant = -1;

        void Awake()
        {
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            amb = gameObject.AddComponent<AudioSource>();
            amb.loop = true;
            amb.volume = AmbBase;
            amb.playOnAwake = false;
            // 수신기가 켜질수록 커지는 반짝임 층 (적응형 음악)
            lit = gameObject.AddComponent<AudioSource>();
            lit.loop = true;
            lit.volume = 0f;
            lit.playOnAwake = false;
            // 동시 점등 유지 중: 점점 높아지는 음
            hold = gameObject.AddComponent<AudioSource>();
            hold.loop = true;
            hold.volume = 0f;
            hold.playOnAwake = false;
            hold.clip = Get("holdloop", HoldLoop);
            ui = gameObject.AddComponent<AudioSource>();
            ui.playOnAwake = false;
            // 꿈속처럼 넓게 퍼지는 잔향 (같은 오브젝트의 모든 소리에 적용)
            var verb = gameObject.AddComponent<AudioReverbFilter>();
            verb.reverbPreset = AudioReverbPreset.Concerthall;
        }

        public void SetAmbience(int variant)
        {
            variant = Mathf.Clamp(variant, 0, Chords.Length - 1);
            if (variant == ambVariant) return;
            ambVariant = variant;
            amb.clip = Get("amb" + variant, () => Pad(variant));
            amb.Play();
            lit.clip = Get("lit" + variant, () => Shimmer(variant));
            lit.Play();
        }

        public void SetVolumes(float music, float effects)
        {
            musicVol = music;
            sfxVol = effects;
            sfx.volume = effects;
            ui.volume = effects;
        }

        /// <summary>켜진 수신기 비율 (0..1) → 반짝임 층의 크기.</summary>
        public void SetLit(float fraction) => litTarget = Mathf.Clamp01(fraction);

        /// <summary>동시 점등 유지 진행도 → 점점 높아지는 음.</summary>
        public void SetHold(float progress, bool active)
        {
            holdTarget = active ? 1f : 0f;
            if (active) holdPitch = 0.75f + 0.6f * progress;
            if (active && !hold.isPlaying) hold.Play();
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            amb.volume = AmbBase * musicVol;
            lit.volume = Mathf.MoveTowards(lit.volume, LitBase * litTarget * musicVol, dt * 0.25f);
            hold.volume = Mathf.MoveTowards(hold.volume, HoldBase * holdTarget * sfxVol, dt * (holdTarget > 0 ? 0.6f : 1.5f));
            hold.pitch = Mathf.Lerp(hold.pitch, holdPitch, 1f - Mathf.Exp(-6f * dt));
            if (hold.volume <= 0.0001f && holdTarget == 0f && hold.isPlaying) hold.Stop();
        }

        // ---- UI ----
        public void UiMove() => PlayUi("uimove", () => Glass(2637f, 0.12f), 0.18f);
        public void UiConfirm() => PlayUi("uiok", () => Arp(new[] { 1318.5f, 1975.5f }, 0.05f, 0.35f), 0.35f);
        public void UiBack() => PlayUi("uiback", () => Sweep(900f, 520f, 0.12f), 0.25f);
        public void UiOpen() => PlayUi("uiopen", () => Sweep(420f, 980f, 0.22f), 0.3f);
        public void HintShow() => Play("hint", () => Arp(new[] { 783.99f, 1174.7f }, 0.09f, 0.6f), 0.4f);

        /// <summary>질량체를 밀고 당길 때: 블랙홀은 낮게 꺼지는 소리, 화이트홀은 밝게 튀는 소리.</summary>
        public void MassMove(int gravity) => Play("mass" + gravity,
            () => gravity == Device.Exotic ? Thump(240f, 520f, 0.3f) : gravity == Device.WhiteHole ? Thump(180f, 420f, 0.35f) : Thump(110f, 48f, 0.45f), 0.55f);

        void PlayUi(string key, System.Func<float[]> make, float vol) => ui.PlayOneShot(Get(key, make), vol);

        public void Click() => Play("click", () => Tone(new[] { 1900f }, 0.05f, 0.25f, 0.002f, noise: 0.5f), 0.5f);
        public void Rotate() => Play("rotate", () => Glass(1320f, 0.25f), 0.35f);
        public void SourceOn() => Play("srcon", () => Sweep(220f, 660f, 0.45f), 0.5f);
        public void SourceOff() => Play("srcoff", () => Sweep(520f, 180f, 0.35f), 0.4f);
        public void Undo() => Play("undo", () => Sweep(900f, 500f, 0.15f), 0.35f);
        public void RoomReset() => Play("reset", () => Sweep(700f, 120f, 0.6f, 0.3f), 0.45f);
        public void RecordStart() => Play("recstart", () => Sweep(300f, 1200f, 0.5f), 0.5f);
        public void RecordStop() => Play("recstop", () => Tone(new[] { 880f, 1320f }, 0.35f, 0.4f), 0.45f);
        public void PlayTrack() => Play("play", () => Arp(new[] { 659.25f, 987.77f }, 0.12f, 0.5f), 0.5f);
        public void StopTrack() => Play("stop", () => Tone(new[] { 330f }, 0.3f, 0.4f), 0.4f);
        public void Denied() => Play("deny", () => Tone(new[] { 196f, 207.65f }, 0.18f, 0.4f, noise: 0.05f), 0.4f);

        public void ReceiverOn(int index, bool ghost)
        {
            float f = Penta[index % Penta.Length] * (ghost ? 0.5f : 1f);
            Play("recv" + index + ghost, () => Glass(f, 1.1f), 0.5f);
        }

        public void ReceiverOff() => Play("recvoff", () => Tone(new[] { 300f }, 0.12f, 0.2f), 0.25f);

        public void DoorOpen() => Play("door", () => Chord(new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 2.2f), 0.6f);
        public void NextRoom() => Play("next", () => Arp(new[] { 523.25f, 659.25f, 783.99f, 1046.5f, 1318.5f }, 0.09f, 1.2f), 0.5f);

        void Play(string key, System.Func<float[]> make, float vol)
        {
            var c = Get(key, make);
            sfx.PlayOneShot(c, vol);
        }

        AudioClip Get(string key, System.Func<float[]> make)
        {
            if (clips.TryGetValue(key, out var c)) return c;
            var data = make();
            c = AudioClip.Create(key, data.Length, 1, SR, false);
            c.SetData(data, 0);
            clips[key] = c;
            return c;
        }

        // ---------------------------------------------------------- 합성기
        static float[] Tone(float[] freqs, float dur, float decay, float attack = 0.005f, float noise = 0f)
        {
            int n = (int)(SR * dur);
            var d = new float[n];
            var rng = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float env = Mathf.Min(1f, t / attack) * Mathf.Exp(-t / Mathf.Max(decay * 0.3f, 0.001f));
                float s = 0f;
                foreach (var f in freqs) s += Mathf.Sin(2 * Mathf.PI * f * t);
                s /= freqs.Length;
                s += noise * ((float)rng.NextDouble() * 2 - 1);
                d[i] = s * env * 0.8f;
            }
            return d;
        }

        /// <summary>유리 공명: 비정수배 배음 + 긴 감쇠</summary>
        static float[] Glass(float f, float dur)
        {
            int n = (int)(SR * dur);
            var d = new float[n];
            float[] ratios = { 1f, 2.756f, 5.404f };
            float[] amps = { 1f, 0.35f, 0.12f };
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float s = 0f;
                for (int k = 0; k < ratios.Length; k++)
                    s += amps[k] * Mathf.Sin(2 * Mathf.PI * f * ratios[k] * t) * Mathf.Exp(-t * (3f + k * 4f));
                d[i] = s * Mathf.Min(1f, t / 0.003f) * 0.6f;
            }
            return d;
        }

        static float[] Sweep(float f0, float f1, float dur, float noise = 0f)
        {
            int n = (int)(SR * dur);
            var d = new float[n];
            float phase = 0f;
            var rng = new System.Random(3);
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float f = Mathf.Lerp(f0, f1, u * u * (3 - 2 * u));
                phase += 2 * Mathf.PI * f / SR;
                float env = Mathf.Sin(Mathf.PI * u);
                float s = Mathf.Sin(phase) * 0.7f + Mathf.Sin(phase * 2f) * 0.15f;
                s += noise * ((float)rng.NextDouble() * 2 - 1);
                d[i] = s * env * 0.6f;
            }
            return d;
        }

        static float[] Arp(float[] freqs, float step, float tail)
        {
            int n = (int)(SR * (step * freqs.Length + tail));
            var d = new float[n];
            for (int k = 0; k < freqs.Length; k++)
            {
                var g = Glass(freqs[k], tail);
                int off = (int)(SR * step * k);
                for (int i = 0; i < g.Length && off + i < n; i++) d[off + i] += g[i] * 0.6f;
            }
            return d;
        }

        static float[] Chord(float[] freqs, float dur)
        {
            int n = (int)(SR * dur);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float env = Mathf.Min(1f, t / 0.08f) * Mathf.Exp(-t * 1.4f);
                float s = 0f;
                foreach (var f in freqs)
                    s += Mathf.Sin(2 * Mathf.PI * f * t) + 0.2f * Mathf.Sin(2 * Mathf.PI * f * 2.01f * t);
                d[i] = s / freqs.Length * env * 0.7f;
            }
            return d;
        }

        /// <summary>챕터마다 다른 화음 (배경 패드와 반짝임 층이 같은 화음을 쓴다).</summary>
        static readonly float[][] Chords =
        {
            new[] { 110f, 164.81f, 220f, 329.63f },        // 0 입사: A 개방 5도 — 차분한 관찰
            new[] { 146.83f, 220f, 293.66f, 329.63f },     // 1 분기: D add9 — 갈라짐
            new[] { 98f, 146.83f, 233.08f, 293.66f },      // 2 잔광: G 단조 — 기억
            new[] { 82.41f, 123.47f, 185f, 246.94f },      // 3 별빛: E 단9 — 먼 별
            new[] { 130.81f, 196f, 246.94f, 369.99f },     // 4 중력 렌즈: C 리디안 — 휘어짐
            new[] { 87.31f, 130.81f, 164.81f, 261.63f },   // 5 동시성: F 장7 — 정렬
            new[] { 116.54f, 174.61f, 233.08f, 311.13f },  // 6 웜홀: B♭ sus4 — 열린 문
        };

        /// <summary>질량체 소리: 짧은 음정 미끄럼 + 바람 소리.</summary>
        static float[] Thump(float f0, float f1, float dur)
        {
            int n = (int)(SR * dur);
            var d = new float[n];
            var rng = new System.Random(11);
            float phase = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n, t = i / (float)SR;
                phase += 2 * Mathf.PI * Mathf.Lerp(f0, f1, Mathf.Sqrt(u)) / SR;
                lp += (((float)rng.NextDouble() * 2 - 1) - lp) * 0.08f;   // 걸러진 바람 소리
                float env = Mathf.Min(1f, t / 0.01f) * Mathf.Exp(-t * 7f);
                d[i] = (Mathf.Sin(phase) * 0.8f + lp * 0.9f * (1f - u)) * env * 0.7f;
            }
            return d;
        }

        /// <summary>유지 중 루프: 맑은 사인에 느린 떨림 (2초, 이음매 없음).</summary>
        static float[] HoldLoop()
        {
            const float dur = 2f;
            int n = (int)(SR * dur);
            var d = new float[n];
            float f = Mathf.Round(659.25f * dur) / dur, f2 = Mathf.Round(987.77f * dur) / dur;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float trem = 0.75f + 0.25f * Mathf.Sin(2 * Mathf.PI * 6f * t);
                d[i] = (Mathf.Sin(2 * Mathf.PI * f * t) + 0.4f * Mathf.Sin(2 * Mathf.PI * f2 * t)) * trem * 0.35f;
            }
            return d;
        }

        /// <summary>반짝임 층: 화음의 높은 음들이 천천히 번갈아 울리는 아르페지오 (8초 루프).</summary>
        static float[] Shimmer(int variant)
        {
            const float dur = 8f;
            int n = (int)(SR * dur);
            var d = new float[n];
            var notes = Chords[variant];
            int steps = 16;
            float step = dur / steps;
            for (int s = 0; s < steps; s++)
            {
                float f = notes[(s * 3) % notes.Length] * (s % 2 == 0 ? 4f : 8f);
                int off = (int)(SR * step * s);
                int len = (int)(SR * 1.6f);
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float v = Mathf.Sin(2 * Mathf.PI * f * t) * Mathf.Min(1f, t / 0.02f) * Mathf.Exp(-t * 2.2f) * 0.22f;
                    d[(off + i) % n] += v;   // 끝을 넘으면 앞으로 감아 이음매 없이
                }
            }
            return d;
        }

        /// <summary>앰비언스: 천천히 숨쉬는 얇은 패드 (8초 루프, 이음매 없이 반복)</summary>
        static float[] Pad(int variant)
        {
            const float dur = 8f;
            int n = (int)(SR * dur);
            var d = new float[n];
            float[] notes = Chords[variant];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float s = 0f;
                for (int k = 0; k < notes.Length; k++)
                {
                    // 루프 길이에 맞춰 정수 주기로 맞춘 주파수 → 이음매 없음
                    float f = Mathf.Round(notes[k] * dur) / dur;
                    float lfo = 0.6f + 0.4f * Mathf.Sin(2 * Mathf.PI * (k + 1) / dur * t + k);
                    s += Mathf.Sin(2 * Mathf.PI * f * t) * lfo / (k + 1.5f);
                    // 살짝 어긋난 두 번째 음 → 천천히 일렁이는 코러스
                    float f2 = f + 1f / dur;
                    s += Mathf.Sin(2 * Mathf.PI * f2 * t + k) * lfo / (k + 1.5f) * 0.6f;
                    // 높은 옥타브의 반짝임 (아주 느리게 나타났다 사라짐)
                    float shimmer = Mathf.Max(0f, Mathf.Sin(2 * Mathf.PI * (k % 2 + 1) / dur * t + k * 2.1f));
                    s += Mathf.Sin(2 * Mathf.PI * f * 4f * t) * shimmer * shimmer * 0.05f;
                }
                d[i] = s * 0.26f;
            }
            return d;
        }
    }
}
