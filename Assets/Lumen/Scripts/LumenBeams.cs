using System.Collections.Generic;
using UnityEngine;

namespace Lumen
{
    /// <summary>
    /// 빛의 언어: 현재 = 선명한 청록 실선 + 흐르는 입자, 기록(과거) = 주황 점선 잔상,
    /// 프리뷰(꺼진 광원) = 흰 점선, 힌트 = 흐린 점 연결.
    /// 중력 렌즈로 휜 빛은 끊김 없는 하나의 선 + 원호로, 질량체에 빨려 드는 빛은 나선으로 그린다.
    /// </summary>
    public class BeamView : MonoBehaviour
    {
        const float BeamY = 0.55f;
        const float SpiralSlow = 0.3f;   // 블랙홀 나선 안에서 입자가 느려지는 배율 (연출)

        readonly List<LineRenderer> pool = new List<LineRenderer>();
        int used;
        readonly List<Transform> particles = new List<Transform>();
        int usedParticles;
        Material particleMat, ghostParticleMat;

        static readonly AnimationCurve Flat = AnimationCurve.Constant(0f, 1f, 1f);

        void Awake()
        {
            particleMat = Art.Mat(Color.white, 0f, 0.5f, Art.LiveBeam * 4f, "beam_particle");
            ghostParticleMat = Art.Mat(Color.white, 0f, 0.5f, Art.GhostBeam * 3f, "ghost_particle");
        }

        /// <summary>접근성: 빛줄기 굵기 배율 (설정에서 바꾼다).</summary>
        public static float WidthScale = 1f;

        LineRenderer Get(Material mat, float width, Color c, float tileScale = 0f)
        {
            if (used >= pool.Count)
            {
                var nl = Art.NewLine(transform, "Beam", mat, width);
                nl.numCornerVertices = 4;
                pool.Add(nl);
            }
            var lr = pool[used++];
            lr.gameObject.SetActive(true);
            lr.sharedMaterial = mat;
            lr.widthMultiplier = width * WidthScale;
            lr.widthCurve = Flat;
            lr.colorGradient = Solid(c);
            lr.alignment = LineAlignment.View;
            lr.positionCount = 2;
            lr.loop = false;
            if (tileScale > 0f)
            {
                lr.textureMode = LineTextureMode.Tile;
                lr.textureScale = new Vector2(tileScale, 1f);
            }
            else lr.textureMode = LineTextureMode.Stretch;
            return lr;
        }

        static Gradient Solid(Color c)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                      new[] { new GradientAlphaKey(c.a, 0f), new GradientAlphaKey(c.a, 1f) });
            return g;
        }

        Transform GetParticle(Material m)
        {
            if (usedParticles >= particles.Count)
            {
                var go = Art.Prim(PrimitiveType.Sphere, transform, Vector3.zero, Vector3.one * 0.09f, m, "Photon");
                go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                particles.Add(go.transform);
            }
            var t = particles[usedParticles++];
            t.gameObject.SetActive(true);
            t.GetComponent<Renderer>().sharedMaterial = m;
            return t;
        }

        public void Begin()
        {
            used = 0;
            usedParticles = 0;
        }

        public void End()
        {
            for (int i = used; i < pool.Count; i++) pool[i].gameObject.SetActive(false);
            for (int i = usedParticles; i < particles.Count; i++) particles[i].gameObject.SetActive(false);
        }

        // ==================================================================
        // 광선 사슬: 중력 렌즈로 이어진 선분들을 하나의 매끈한 폴리라인으로 묶는다
        // ==================================================================
        class Chain
        {
            public readonly List<Vector2> pts = new List<Vector2>();   // 그리드 좌표
            public float intensity;
            public float taperFrom = -1f;    // 0..1: 이 지점부터 나선으로 가늘어진다 (빨려 듦)
            public int spiralStart = -1;     // pts 인덱스: 나선 시작
            public int emitEnd = -1;         // pts 인덱스: 화이트홀 분출 나선의 끝
            public float emitFrac = -1f;     // 0..1: 여기까지 화이트홀에서 넓어지며 나온다
            // 입자 이동용 세밀한 표본 (누적 시간 = 우물에서 느려짐 반영)
            public readonly List<Vector2> fine = new List<Vector2>();
            public readonly List<float> time = new List<float>();
            public float length, totalTime;
        }

        readonly List<Chain> chains = new List<Chain>();
        readonly Stack<Chain> chainPool = new Stack<Chain>();
        readonly List<bool> usedSeg = new List<bool>();

        static bool Near(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 0.0004f;

        Chain NewChain()
        {
            var c = chainPool.Count > 0 ? chainPool.Pop() : new Chain();
            c.pts.Clear(); c.fine.Clear(); c.time.Clear();
            c.taperFrom = -1f; c.spiralStart = -1; c.emitEnd = -1; c.emitFrac = -1f; c.length = c.totalTime = 0f;
            chains.Add(c);
            return c;
        }

        void BuildChains(TraceResult r)
        {
            foreach (var c in chains) chainPool.Push(c);
            chains.Clear();
            usedSeg.Clear();
            for (int i = 0; i < r.segs.Count; i++) usedSeg.Add(false);

            // 휜 지점에서 시작하는 선분 = 앞 선분에 이어지는 조각 → 사슬 시작점이 아니다
            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < r.segs.Count; i++)
            {
                if (usedSeg[i]) continue;
                var s0 = r.segs[i];
                if (pass == 0 && StartsAtBend(r, s0)) continue;

                var ch = NewChain();
                ch.intensity = s0.intensity;
                var segIdx = new List<int> { i };
                usedSeg[i] = true;
                int cur = i;
                while (true)
                {
                    var s = r.segs[cur];
                    Vector2 dir = (s.b - s.a).normalized;
                    int nextIdx = -1;
                    foreach (var bd in r.bends)
                    {
                        if (!Near(bd.p, s.b) || !Near(bd.inDir, dir)) continue;
                        for (int j = 0; j < r.segs.Count; j++)
                        {
                            if (usedSeg[j]) continue;
                            var sj = r.segs[j];
                            if (Near(sj.a, bd.p) && Near((sj.b - sj.a).normalized, bd.outDir)) { nextIdx = j; break; }
                        }
                        if (nextIdx >= 0) break;
                    }
                    if (nextIdx < 0) break;
                    usedSeg[nextIdx] = true;
                    segIdx.Add(nextIdx);
                    cur = nextIdx;
                }
                BuildPoints(r, ch, segIdx);
            }
        }

        static bool StartsAtBend(TraceResult r, BeamSeg s)
        {
            Vector2 dir = (s.b - s.a).normalized;
            foreach (var bd in r.bends)
                if (Near(bd.p, s.a) && Near(bd.outDir, dir)) return true;
            return false;
        }

        void BuildPoints(TraceResult r, Chain ch, List<int> segIdx)
        {
            var pts = ch.pts;
            var first = r.segs[segIdx[0]];
            bool emitted = false;
            foreach (var em in r.emits)
            {
                Vector2 fd = (first.b - first.a).normalized;
                if (!Near(em.c, first.a) || !Near(em.dir, fd)) continue;
                // 화이트홀에서 풀려나는 빛: 중심에서 감겨 나오며 넓어진다 (블랙홀 나선의 역재생)
                float r0 = Mathf.Min(0.9f, Vector2.Distance(first.a, first.b) * (segIdx.Count > 1 ? 0.45f : 0.85f));
                var tmp = new List<Vector2> { em.c + em.dir * r0 };
                AddSpiral(tmp, em.c, -em.dir, r0);
                for (int q = tmp.Count - 1; q >= 0; q--) pts.Add(tmp[q]);
                ch.emitEnd = pts.Count - 1;
                emitted = true;
                break;
            }
            if (!emitted) pts.Add(first.a);
            for (int k = 0; k < segIdx.Count; k++)
            {
                var s = r.segs[segIdx[k]];
                if (k + 1 < segIdx.Count)
                {
                    // s.b = 휜 지점. 앞뒤 선분에 접하는 원호로 잇는다
                    var n = r.segs[segIdx[k + 1]];
                    Vector2 inDir = (s.b - s.a).normalized, outDir = (n.b - n.a).normalized;
                    float lenIn = Vector2.Distance(s.a, s.b), lenOut = Vector2.Distance(n.a, n.b);
                    // 앞 선분의 시작이 다른 원호로 이미 깎였을 수 있으니 절반만 쓴다
                    float K = Mathf.Min(0.8f, lenIn * (k == 0 && !emitted ? 0.9f : 0.48f), lenOut * 0.48f);
                    AddArc(pts, s.b, inDir, outDir, K);
                }
                else pts.Add(s.b);
            }

            // 마지막이 질량체로 빨려 드는 빛이면 나선을 덧붙인다
            Vector2 end = pts[pts.Count - 1];
            foreach (var ab in r.absorbs)
            {
                if (!Near(ab.c - ab.dir * 0.9f, end)) continue;
                float before = PolyLength(pts);
                ch.spiralStart = pts.Count - 1;
                AddSpiral(pts, ab.c, ab.dir);
                float total = PolyLength(pts);
                ch.taperFrom = total > 0.001f ? before / total : 0f;
                break;
            }
            if (ch.emitEnd > 0)
            {
                float tot = PolyLength(pts), e = 0f;
                for (int i = 1; i <= ch.emitEnd; i++) e += Vector2.Distance(pts[i - 1], pts[i]);
                ch.emitFrac = tot > 0.001f ? e / tot : 0f;
            }
            Resample(ch);
        }

        /// <summary>두 직선에 접하는 원호: 꼭짓점 p에서 K만큼 떨어진 두 접점 사이.</summary>
        static void AddArc(List<Vector2> pts, Vector2 p, Vector2 inDir, Vector2 outDir, float K)
        {
            float turn = Vector2.SignedAngle(inDir, outDir) * Mathf.Deg2Rad;   // +: 반시계
            if (Mathf.Abs(turn) < 0.01f) { pts.Add(p); return; }
            float R = K / Mathf.Tan(Mathf.Abs(turn) * 0.5f);
            Vector2 p0 = p - inDir * K;
            Vector2 nrm = turn > 0 ? new Vector2(-inDir.y, inDir.x) : new Vector2(inDir.y, -inDir.x);
            Vector2 c = p0 + nrm * R;
            Vector2 v0 = p0 - c;
            const int N = 14;
            for (int i = 0; i <= N; i++)
            {
                float a = turn * i / N;
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                pts.Add(c + new Vector2(v0.x * cs - v0.y * sn, v0.x * sn + v0.y * cs));
            }
        }

        /// <summary>블랙홀 나선: 처음엔 똑바로 떨어지다가 점점 감기며 중심으로 사라진다.</summary>
        static void AddSpiral(List<Vector2> pts, Vector2 c, Vector2 dir, float r0 = 0.9f)
        {
            Vector2 s = -dir;
            float th0 = Mathf.Atan2(s.y, s.x);
            const int N = 48;
            for (int i = 1; i <= N; i++)
            {
                float t = i / (float)N;
                float rr = r0 * Mathf.Pow(1f - t, 1.25f) + 0.02f;
                float th = th0 + 2.4f * Mathf.PI * Mathf.Pow(t, 1.7f);
                pts.Add(c + new Vector2(Mathf.Cos(th), Mathf.Sin(th)) * rr);
            }
        }

        static float PolyLength(List<Vector2> pts)
        {
            float l = 0f;
            for (int i = 1; i < pts.Count; i++) l += Vector2.Distance(pts[i - 1], pts[i]);
            return l;
        }

        /// <summary>입자 이동용: 0.12칸 간격 표본 + 누적 시간 (나선 안에서는 느려진다).</summary>
        void Resample(Chain ch)
        {
            const float step = 0.12f;
            var pts = ch.pts;
            ch.fine.Add(pts[0]);
            ch.time.Add(0f);
            float tAcc = 0f, lAcc = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                Vector2 a = pts[i - 1], b = pts[i];
                float len = Vector2.Distance(a, b);
                int n = Mathf.Max(1, Mathf.CeilToInt(len / step));
                for (int k = 1; k <= n; k++)
                {
                    Vector2 q = Vector2.Lerp(a, b, k / (float)n);
                    Vector2 mid = Vector2.Lerp(a, b, (k - 0.5f) / n);
                    float sl = len / n;
                    float speed = (ch.spiralStart >= 0 && i > ch.spiralStart) || i <= ch.emitEnd ? SpiralSlow : 1f;
                    tAcc += sl / speed;
                    lAcc += sl;
                    ch.fine.Add(q);
                    ch.time.Add(tAcc);
                }
            }
            ch.length = lAcc;
            ch.totalTime = tAcc;
        }

        static Vector2 SampleTime(Chain ch, float tm)
        {
            var tl = ch.time;
            int lo = 0, hi = tl.Count - 1;
            if (tm <= 0f) return ch.fine[0];
            if (tm >= tl[hi]) return ch.fine[hi];
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (tl[mid] < tm) lo = mid; else hi = mid;
            }
            float span = tl[hi] - tl[lo];
            return Vector2.Lerp(ch.fine[lo], ch.fine[hi], span > 1e-5f ? (tm - tl[lo]) / span : 0f);
        }

        void Apply(LineRenderer lr, Chain ch, float y)
        {
            lr.positionCount = ch.pts.Count;
            for (int i = 0; i < ch.pts.Count; i++) lr.SetPosition(i, Room.ToWorld(ch.pts[i], y));
            if (ch.taperFrom < 0f && ch.emitFrac < 0f) return;
            // 나선 구간: 블랙홀로는 가늘어지며 사라지고, 화이트홀에서는 가늘게 나와 넓어진다
            float a = lr.colorGradient.alphaKeys[0].alpha;
            var ck = lr.colorGradient.colorKeys;
            var wk = new List<Keyframe>();
            var ak = new List<GradientAlphaKey>();
            float e = ch.emitFrac >= 0f ? Mathf.Clamp(ch.emitFrac, 0.002f, 0.97f) : -1f;
            float f = ch.taperFrom >= 0f ? Mathf.Clamp(ch.taperFrom, e + 0.002f, 0.98f) : -1f;
            if (e >= 0f) { wk.Add(new Keyframe(0f, 0.05f)); wk.Add(new Keyframe(e, 1f)); ak.Add(new GradientAlphaKey(0f, 0f)); ak.Add(new GradientAlphaKey(a, e)); }
            else { wk.Add(new Keyframe(0f, 1f)); ak.Add(new GradientAlphaKey(a, 0f)); }
            if (f >= 0f) { wk.Add(new Keyframe(f, 1f)); wk.Add(new Keyframe(1f, 0.05f)); ak.Add(new GradientAlphaKey(a, f)); ak.Add(new GradientAlphaKey(0f, 1f)); }
            else { wk.Add(new Keyframe(1f, 1f)); ak.Add(new GradientAlphaKey(a, 1f)); }
            lr.widthCurve = new AnimationCurve(wk.ToArray());
            var ng = new Gradient();
            ng.SetKeys(ck, ak.ToArray());
            lr.colorGradient = ng;
        }

        void Particles(Chain ch, Material m, float speed, float spacing, float size, float y)
        {
            if (ch.totalTime <= 0.001f) return;
            int n = Mathf.Max(1, Mathf.FloorToInt(ch.length / spacing));
            float t = Time.time * speed;
            for (int i = 0; i < n; i++)
            {
                float tm = Mathf.Repeat(t + i * ch.totalTime / n, ch.totalTime);
                var p = GetParticle(m);
                var q = SampleTime(ch, tm);
                p.position = Room.ToWorld(q, y);
                // 나선 안쪽으로 갈수록 작아진다
                float shrink = ch.taperFrom >= 0f ? Mathf.Clamp01(1.2f - tm / ch.totalTime) : 1f;
                p.localScale = Vector3.one * size * Mathf.Lerp(0.3f, 1f, shrink);
            }
        }

        // ==================================================================
        public void DrawLive(TraceResult r)
        {
            if (r == null) return;
            BuildChains(r);
            var solid = Art.LineMat(false);
            var liveHalo = Art.Additive("beam_halo_live", Art.SoftLine(), Art.LiveBeam * 2.4f);
            float t = Time.time;
            foreach (var ch in chains)
            {
                float k = Mathf.Clamp01(ch.intensity);
                Vector2 a = ch.pts[0];
                // 몽환적인 후광: HDR 가산 혼합 → 블룸이 번진다. 천천히 숨쉬듯 굵기가 변한다
                float breathe = 1f + 0.12f * Mathf.Sin(t * 2.2f + a.x * 0.7f + a.y * 0.5f);
                var halo = Get(liveHalo, (0.2f + 0.16f * k) * breathe, new Color(1f, 1f, 1f, 0.55f + 0.45f * k));
                Apply(halo, ch, BeamY);
                var glow = Get(solid, 0.06f + 0.08f * k, new Color(Art.LiveBeam.r, Art.LiveBeam.g, Art.LiveBeam.b, 0.18f + 0.2f * k));
                Apply(glow, ch, BeamY);
                var core = Get(solid, 0.022f + 0.026f * k, Color.Lerp(Art.LiveBeam, Color.white, 0.35f + 0.4f * k));
                Apply(core, ch, BeamY);
                Particles(ch, particleMat, 2.6f, 0.9f, 0.035f + 0.035f * k, BeamY);
            }
        }

        public void DrawGhost(TraceResult r, float alpha = 1f)
        {
            if (r == null) return;
            BuildChains(r);
            var dash = Art.LineMat(true);
            var solid = Art.LineMat(false);
            float y = BeamY + 0.06f;
            foreach (var ch in chains)
            {
                float k = Mathf.Clamp01(ch.intensity);
                var halo = Get(Art.Additive("beam_halo_ghost", Art.SoftLine(), Art.GhostBeam * 1.8f), 0.17f + 0.11f * k,
                    new Color(alpha, alpha, alpha, 0.5f * alpha));
                Apply(halo, ch, y);
                var glow = Get(solid, 0.05f + 0.07f * k, new Color(Art.GhostBeam.r, Art.GhostBeam.g, Art.GhostBeam.b, 0.12f * alpha));
                Apply(glow, ch, y);
                var lr = Get(dash, 0.04f + 0.025f * k, new Color(Art.GhostBeam.r, Art.GhostBeam.g, Art.GhostBeam.b, alpha), 0.22f);
                Apply(lr, ch, y);
                if (alpha > 0.5f) Particles(ch, ghostParticleMat, 1.6f, 1.4f, 0.05f, y);
            }
        }

        public void DrawPreview(TraceResult r)
        {
            if (r == null) return;
            BuildChains(r);
            var dash = Art.LineMat(true);
            foreach (var ch in chains)
            {
                var lr = Get(dash, 0.035f, Art.PreviewBeam, 0.3f);
                Apply(lr, ch, BeamY);
            }
        }

        public void DrawHint(Vector3 from, Vector3 to)
        {
            var dot = Art.LineMat(false, true);
            float a = 0.35f + 0.25f * Mathf.Sin(Time.time * 3f);
            var lr = Get(dot, 0.07f, new Color(1f, 1f, 1f, a), 0.35f);
            lr.SetPosition(0, from + Vector3.up * 1.0f);
            lr.SetPosition(1, to + Vector3.up * 1.0f);
        }

        /// <summary>바닥에 눕힌 원 (관측 신호 고리).</summary>
        public void DrawRing(Vector3 center, float radius, Color c, float width)
        {
            if (radius < 0.05f) return;
            int n = Mathf.Clamp(Mathf.RoundToInt(radius * 10f), 20, 96);
            var lr = Get(Art.LineMat(false), width, c);
            lr.alignment = LineAlignment.TransformZ;
            lr.transform.rotation = Quaternion.Euler(90, 0, 0);
            lr.positionCount = n;
            lr.loop = true;
            for (int i = 0; i < n; i++)
            {
                float ang = i / (float)n * Mathf.PI * 2f;
                lr.SetPosition(i, center + new Vector3(Mathf.Cos(ang) * radius, 0, Mathf.Sin(ang) * radius));
            }
        }

        /// <summary>두 점을 잇는 선 (실험 재현 연출: 보이는 방향, 에테르 바람 등).</summary>
        public void DrawLine(Vector3 a, Vector3 b, Color c, float width, bool dotted = false)
        {
            var lr = Get(dotted ? Art.LineMat(false, true) : Art.LineMat(false), width, c, dotted ? 0.35f : 0f);
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
        }

        /// <summary>바닥에 눕힌 호 (수신기 세기 눈금). 각도는 도 단위.</summary>
        public void DrawArc(Vector3 center, float radius, float a0, float a1, Color c, float width)
        {
            int n = Mathf.Max(3, Mathf.CeilToInt(Mathf.Abs(a1 - a0) / 8f));
            var lr = Get(Art.LineMat(false), width, c);
            lr.alignment = LineAlignment.TransformZ;
            lr.transform.rotation = Quaternion.Euler(90, 0, 0);
            lr.positionCount = n + 1;
            for (int i = 0; i <= n; i++)
            {
                float ang = Mathf.Lerp(a0, a1, i / (float)n) * Mathf.Deg2Rad;
                lr.SetPosition(i, center + new Vector3(Mathf.Cos(ang) * radius, 0, Mathf.Sin(ang) * radius));
            }
        }

        /// <summary>포커스된 장치 아래의 윤곽 고리.</summary>
        public void DrawFocus(Vector3 center)
        {
            var solid = Art.LineMat(false);
            float r = 0.55f + 0.04f * Mathf.Sin(Time.time * 5f);
            const int N = 24;
            Vector3 prev = center + new Vector3(r, 0.04f, 0);
            for (int i = 1; i <= N; i++)
            {
                float ang = i / (float)N * Mathf.PI * 2f;
                Vector3 p = center + new Vector3(Mathf.Cos(ang) * r, 0.04f, Mathf.Sin(ang) * r);
                var lr = Get(solid, 0.05f, new Color(1f, 1f, 1f, 0.9f));
                lr.alignment = LineAlignment.TransformZ;
                lr.transform.rotation = Quaternion.Euler(90, 0, 0);
                lr.SetPosition(0, prev); lr.SetPosition(1, p);
                prev = p;
            }
        }
    }
}
