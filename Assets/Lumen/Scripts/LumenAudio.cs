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
        AudioSource sfx, amb;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        static readonly float[] Penta = { 523.25f, 659.25f, 783.99f, 880.00f, 1046.5f, 1174.7f };
        int ambVariant = -1;

        void Awake()
        {
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            amb = gameObject.AddComponent<AudioSource>();
            amb.loop = true;
            amb.volume = 0.2f;
            amb.playOnAwake = false;
            // 꿈속처럼 넓게 퍼지는 잔향 (같은 오브젝트의 모든 소리에 적용)
            var verb = gameObject.AddComponent<AudioReverbFilter>();
            verb.reverbPreset = AudioReverbPreset.Concerthall;
        }

        public void SetAmbience(int variant)
        {
            if (variant == ambVariant) return;
            ambVariant = variant;
            amb.clip = Get("amb" + variant, () => Pad(variant));
            amb.Play();
        }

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

        /// <summary>앰비언스: 천천히 숨쉬는 얇은 패드 (8초 루프, 이음매 없이 반복)</summary>
        static float[] Pad(int variant)
        {
            const float dur = 8f;
            int n = (int)(SR * dur);
            var d = new float[n];
            float[] notes = variant == 0
                ? new[] { 110f, 164.81f, 220f, 329.63f }       // A 개방 5도: 차분한 관찰
                : new[] { 98f, 146.83f, 233.08f, 293.66f };    // G 단조 색채: 잔광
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
