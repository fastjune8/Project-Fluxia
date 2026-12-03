using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Lumen
{
    /// <summary>
    /// 몽환 레이어: 실험실이 밤하늘 한가운데 떠 있는 꿈처럼 보이게 한다.
    /// 하늘 그라데이션, 별, 떠오르는 빛가루, 방 아래 후광, 허공에 떠도는 조각,
    /// 광선이 바닥을 물들이는 빛 웅덩이, 안개와 후처리.
    /// 퍼즐 규칙과 가독성에는 영향을 주지 않는다 (장식은 모두 방 바깥/아래).
    /// </summary>
    public class Dreamscape : MonoBehaviour
    {
        Camera cam;
        Transform sky;
        ParticleSystem stars, motes;
        Transform halo, halo2;
        readonly List<Transform> fragments = new List<Transform>();
        readonly List<Vector3> fragBase = new List<Vector3>();
        readonly List<Vector3> fragSpin = new List<Vector3>();
        Transform fragRoot;
        readonly List<Light> lights = new List<Light>();
        Light playerLight;
        Room builtFor;
        public bool reduceMotion;

        // ---- 챕터별 분위기 (하늘 아래쪽 색 · 중간 색 · 방 밑 후광) ----
        Mesh skyMesh;
        Material haloMat, halo2Mat;
        ChromaticAberration chroma;
        FilmGrain grain;
        Color skyMidCur = Art.SkyMid, skyBotCur = Art.SkyBottom, haloCur = new Color(0.04f, 0.12f, 0.36f);
        Color skyMidTo = Art.SkyMid, skyBotTo = Art.SkyBottom, haloTo = new Color(0.04f, 0.12f, 0.36f);

        static readonly (Color mid, Color bot, Color halo)[] Palettes =
        {
            (new Color(0.010f, 0.025f, 0.070f), new Color(0.020f, 0.060f, 0.160f), new Color(0.04f, 0.12f, 0.36f)),   // 0 입사: 깊은 남색
            (new Color(0.006f, 0.030f, 0.050f), new Color(0.010f, 0.085f, 0.120f), new Color(0.03f, 0.18f, 0.26f)),   // 1 분기: 청록
            (new Color(0.030f, 0.016f, 0.040f), new Color(0.100f, 0.045f, 0.080f), new Color(0.22f, 0.09f, 0.10f)),   // 2 잔광: 노을빛
            (new Color(0.018f, 0.012f, 0.060f), new Color(0.055f, 0.035f, 0.150f), new Color(0.12f, 0.08f, 0.34f)),   // 3 별빛: 쪽빛
            (new Color(0.022f, 0.006f, 0.050f), new Color(0.070f, 0.020f, 0.140f), new Color(0.18f, 0.05f, 0.30f)),   // 4 중력 렌즈: 보라
            (new Color(0.004f, 0.028f, 0.026f), new Color(0.010f, 0.085f, 0.075f), new Color(0.04f, 0.22f, 0.16f)),   // 5 동시성: 초록빛
            (new Color(0.026f, 0.020f, 0.012f), new Color(0.085f, 0.065f, 0.035f), new Color(0.24f, 0.17f, 0.07f)),   // 6 웜홀: 금빛
        };

        public void SetChapter(int n)
        {
            var p = Palettes[Mathf.Clamp(n, 0, Palettes.Length - 1)];
            skyMidTo = p.mid; skyBotTo = p.bot; haloTo = p.halo;
        }

        public void SetFilmEffects(bool on)
        {
            if (chroma != null) chroma.active = on;
            if (grain != null) grain.active = on;
        }

        void TickPalette(float dt)
        {
            float k = 1f - Mathf.Exp(-1.8f * dt);
            if (((Vector4)(skyBotCur - skyBotTo)).sqrMagnitude < 1e-8f && ((Vector4)(haloCur - haloTo)).sqrMagnitude < 1e-8f) return;
            skyMidCur = Color.Lerp(skyMidCur, skyMidTo, k);
            skyBotCur = Color.Lerp(skyBotCur, skyBotTo, k);
            haloCur = Color.Lerp(haloCur, haloTo, k);
            if (skyMesh != null)
            {
                bool lin = QualitySettings.activeColorSpace == ColorSpace.Linear;
                Color top = lin ? Art.SkyTop.linear : Art.SkyTop, mid = lin ? skyMidCur.linear : skyMidCur, bot = lin ? skyBotCur.linear : skyBotCur;
                skyMesh.SetColors(new List<Color> { top, top, mid, mid, bot, bot });
            }
            SetAdditive(haloMat, haloCur);
            SetAdditive(halo2Mat, haloCur * 1.1f);
        }

        static void SetAdditive(Material m, Color c)
        {
            if (m == null) return;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            else m.color = new Color(c.r, c.g, c.b, 0.5f);
        }

        public static Dreamscape Create(Transform parent, Camera cam)
        {
            var go = new GameObject("Dreamscape");
            go.transform.SetParent(parent, false);
            var d = go.AddComponent<Dreamscape>();
            d.cam = cam;
            d.Build();
            return d;
        }

        void Build()
        {
            SetupLighting();
            SetupPostProcessing();
            BuildSky();
            stars = MakeParticles("Stars", 1400, Art.Additive("star", Art.SoftDot(), new Color(1.5f, 1.6f, 2.0f)));
            motes = MakeParticles("Motes", 160, Art.Additive("mote", Art.SoftDot(), new Color(1.1f, 1.4f, 2.2f)));
            ConfigureStars();
            ConfigureMotes();

            haloMat = Art.Additive("halo", Art.SoftDot(), new Color(0.04f, 0.12f, 0.36f));
            halo = Quad("Halo", haloMat).transform;
            halo2Mat = Art.Additive("halo2", Art.SoftDot(), new Color(0.04f, 0.16f, 0.32f));
            halo2 = Quad("HaloCore", halo2Mat).transform;

            fragRoot = new GameObject("Fragments").transform;
            fragRoot.SetParent(transform, false);

            for (int i = 0; i < 7; i++)
            {
                var l = new GameObject("BeamGlow").AddComponent<Light>();
                l.transform.SetParent(transform, false);
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.enabled = false;
                lights.Add(l);
            }
            playerLight = new GameObject("PlayerGlow").AddComponent<Light>();
            playerLight.transform.SetParent(transform, false);
            playerLight.type = LightType.Point;
            playerLight.color = new Color(0.7f, 0.82f, 1f);
            playerLight.range = 2.8f;
            playerLight.intensity = 0.9f;
            playerLight.shadows = LightShadows.None;
        }

        // ------------------------------------------------------------------
        void SetupLighting()
        {
            Light moon = null;
            foreach (var l in FindObjectsByType<Light>())
                if (l.type == LightType.Directional) { moon = l; break; }
            if (moon == null)
            {
                moon = new GameObject("Moonlight").AddComponent<Light>();
                moon.type = LightType.Directional;
            }
            moon.transform.rotation = Quaternion.Euler(52f, -40f, 0f);
            moon.color = new Color(0.66f, 0.78f, 1f);
            moon.intensity = 0.55f;
            moon.shadows = LightShadows.Soft;
            moon.shadowStrength = 0.45f;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.20f, 0.28f, 0.50f);
            RenderSettings.ambientEquatorColor = new Color(0.09f, 0.13f, 0.26f);
            RenderSettings.ambientGroundColor = new Color(0.02f, 0.03f, 0.07f);

            // 안개는 쓰지 않는다: 카메라에서 먼 하늘·성운·별까지 안개색으로 덮어 버리기 때문
            RenderSettings.fog = false;
        }

        void SetupPostProcessing()
        {
            var vol = gameObject.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 100f;
            var p = ScriptableObject.CreateInstance<VolumeProfile>();

            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(0.8f);
            bloom.intensity.Override(1.15f);
            bloom.scatter.Override(0.78f);
            bloom.tint.Override(new Color(0.82f, 0.9f, 1f));

            var tm = p.Add<Tonemapping>(true);
            tm.mode.Override(TonemappingMode.ACES);

            var ca = p.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0.35f);
            ca.saturation.Override(10f);
            ca.contrast.Override(-6f);
            ca.colorFilter.Override(new Color(0.95f, 0.97f, 1f));

            var st = p.Add<SplitToning>(true);
            st.shadows.Override(new Color(0.22f, 0.36f, 0.75f));
            st.highlights.Override(new Color(1f, 0.86f, 0.74f));
            st.balance.Override(-15f);

            var vg = p.Add<Vignette>(true);
            vg.color.Override(new Color(0f, 0.005f, 0.02f));
            vg.intensity.Override(0.42f);
            vg.smoothness.Override(0.65f);

            chroma = p.Add<ChromaticAberration>(true);
            chroma.intensity.Override(0.14f);

            grain = p.Add<FilmGrain>(true);
            grain.type.Override(FilmGrainLookup.Thin1);
            grain.intensity.Override(0.16f);

            vol.sharedProfile = p;
        }

        // ------------------------------------------------------------------
        void BuildSky()
        {
            // 카메라에 붙은 우주 배경 (위: 거의 검정 → 아래: 깊은 남색)
            var mesh = new Mesh { name = "SkyGradient" };
            float[] ys = { 0.5f, 0.1f, -0.5f };
            Color[] cs = { Art.SkyTop, Art.SkyMid, Art.SkyBottom };
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            for (int i = 0; i < ys.Length; i++)
            {
                verts.Add(new Vector3(-0.5f, ys[i], 0)); verts.Add(new Vector3(0.5f, ys[i], 0));
                // 정점 색은 자동으로 선형 변환되지 않으므로 직접 변환 (안 하면 하늘이 훨씬 밝은 파랑이 된다)
                var c = QualitySettings.activeColorSpace == ColorSpace.Linear ? cs[i].linear : cs[i];
                cols.Add(c); cols.Add(c);
            }
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetTriangles(new[] { 0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4 }, 0);
            mesh.RecalculateBounds();
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            mesh.MarkDynamic();
            skyMesh = mesh;

            var go = new GameObject("Sky");
            go.transform.SetParent(cam.transform, false);
            go.transform.localPosition = new Vector3(0, 0, 190f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Art.SpriteMat(Texture2D.whiteTexture, "sky", Color.white);
            r.sortingOrder = -100;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            sky = go.transform;

            // 멀리 번진 푸른 성운 몇 겹 (아주 희미하게)
            var neb = Art.Additive("nebula", Art.SoftDot(), new Color(0.02f, 0.06f, 0.18f));
            var nebDeep = Art.Additive("nebula_deep", Art.SoftDot(), new Color(0.01f, 0.03f, 0.12f));
            Vector3[] np = { new Vector3(-0.28f, 0.18f, -1f), new Vector3(0.3f, -0.22f, -1.1f), new Vector3(0.05f, 0.35f, -1.2f) };
            Vector3[] ns = { new Vector3(0.7f, 0.35f, 1f), new Vector3(0.85f, 0.45f, 1f), new Vector3(0.5f, 0.22f, 1f) };
            for (int i = 0; i < np.Length; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(q.GetComponent<Collider>());
                q.name = "Nebula";
                q.transform.SetParent(sky, false);
                q.transform.localPosition = np[i];
                q.transform.localScale = ns[i];
                q.transform.localRotation = Quaternion.Euler(0, 0, i * 25f - 15f);
                var qr = q.GetComponent<Renderer>();
                qr.sharedMaterial = i == 1 ? nebDeep : neb;
                qr.sortingOrder = -99;
                qr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // 하늘 그라데이션의 가장자리 색으로 배경을 채운다
            cam.backgroundColor = Art.Background;
        }

        GameObject Quad(string name, Material m)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.name = name;
            q.transform.SetParent(transform, false);
            q.transform.rotation = Quaternion.Euler(90, 0, 0);
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortingOrder = -50;
            return q;
        }

        ParticleSystem MakeParticles(string name, int max, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        void ConfigureStars()
        {
            var main = stars.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 14f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.65f, 0.8f, 1f), new Color(1f, 1f, 1f));
            main.prewarm = true;
            var em = stars.emission;
            em.rateOverTime = 100f;
            var sh = stars.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(90f, 16f, 90f);
            sh.position = new Vector3(0, -11f, 0);
            var sz = stars.sizeOverLifetime;
            sz.enabled = true;
            var curve = new AnimationCurve(new Keyframe(0, 0), new Keyframe(0.15f, 1), new Keyframe(0.3f, 0.45f), new Keyframe(0.5f, 1), new Keyframe(0.7f, 0.5f), new Keyframe(0.85f, 1), new Keyframe(1, 0));
            sz.size = new ParticleSystem.MinMaxCurve(1f, curve);
            stars.Play();
        }

        void ConfigureMotes()
        {
            var main = motes.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 9f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.11f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.5f, 0.85f, 1f), new Color(0.8f, 0.9f, 1f));
            main.prewarm = true;
            var em = motes.emission;
            em.rateOverTime = 18f;
            var sh = motes.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(12f, 0.5f, 12f);
            var vel = motes.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            vel.y = new ParticleSystem.MinMaxCurve(0.08f, 0.25f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            var noise = motes.noise;
            noise.enabled = true;
            noise.strength = 0.25f;
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.2f;
            var col = motes.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.25f), new GradientAlphaKey(0.8f, 0.7f), new GradientAlphaKey(0, 1) });
            col.color = g;
            motes.Play();
        }

        // ------------------------------------------------------------------
        /// <summary>방이 바뀌면 방 크기에 맞춰 후광·빛가루·떠도는 조각을 다시 놓는다.</summary>
        void Rebuild(Room room)
        {
            builtFor = room;
            var c = room.Center;
            float w = room.Width, h = room.Height;

            halo.position = new Vector3(c.x, -0.55f, c.z);
            halo.localScale = new Vector3(w + 9f, h + 9f, 1f);
            halo2.position = new Vector3(c.x, -0.5f, c.z);
            halo2.localScale = new Vector3(w + 3.5f, h + 3.5f, 1f);

            var sh = motes.shape;
            sh.scale = new Vector3(w + 1f, 0.4f, h + 1f);
            motes.transform.position = new Vector3(c.x, 0.1f, c.z);
            stars.transform.position = new Vector3(c.x, 0, c.z);

            foreach (Transform t in fragRoot) Destroy(t.gameObject);
            fragments.Clear(); fragBase.Clear(); fragSpin.Clear();
            var rng = new System.Random(room.data.name.GetHashCode());
            var mats = new[]
            {
                Art.Mat(new Color(0.70f, 0.78f, 0.95f), 0.2f, 0.8f, new Color(0.04f, 0.08f, 0.22f), "frag_a"),
                Art.Mat(new Color(0.60f, 0.85f, 0.95f), 0.2f, 0.8f, new Color(0.05f, 0.25f, 0.35f), "frag_b"),
                Art.Mat(new Color(0.90f, 0.92f, 1.00f), 0.2f, 0.8f, new Color(0.10f, 0.12f, 0.20f), "frag_c"),
            };
            int n = 9 + rng.Next(5);
            for (int i = 0; i < n; i++)
            {
                float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                float rad = 0.5f * Mathf.Max(w, h) + 2.5f + (float)rng.NextDouble() * 6f;
                var pos = new Vector3(c.x + Mathf.Cos(ang) * rad, -2.5f + (float)rng.NextDouble() * 3.5f, c.z + Mathf.Sin(ang) * rad);
                var type = rng.Next(3);
                GameObject go;
                float s = 0.25f + (float)rng.NextDouble() * 0.7f;
                if (type == 0) go = Art.Prim(PrimitiveType.Cube, fragRoot, pos, new Vector3(s, s, s), mats[rng.Next(3)], "Shard");
                else if (type == 1) go = Art.Prim(PrimitiveType.Cube, fragRoot, pos, new Vector3(s * 1.6f, s * 0.12f, s * 1.0f), mats[rng.Next(3)], "Slab");
                else go = Art.Prim(PrimitiveType.Sphere, fragRoot, pos, Vector3.one * s * 0.6f, mats[rng.Next(3)], "Orb");
                go.transform.rotation = Random.rotation;
                go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                fragments.Add(go.transform);
                fragBase.Add(pos);
                fragSpin.Add(new Vector3((float)rng.NextDouble() * 20f - 10f, (float)rng.NextDouble() * 30f - 15f, (float)rng.NextDouble() * 20f - 10f));
            }
        }

        public void Tick(Room room, Vector3 playerPos, TraceResult live, TraceResult ghost, bool titleMode)
        {
            if (room == null) return;
            if (room != builtFor) Rebuild(room);
            float t = Time.time, dt = Time.deltaTime;
            TickPalette(dt);

            // 하늘은 언제나 화면을 가득 채운다
            float hgt = cam.orthographicSize * 2.4f;
            sky.localScale = new Vector3(hgt * Mathf.Max(cam.aspect, 0.5f) * 1.3f, hgt, 1f);

            // 후광의 숨결
            float b = 1f + 0.04f * Mathf.Sin(t * 0.7f);
            halo.localScale = new Vector3((room.Width + 9f) * b, (room.Height + 9f) * b, 1f);

            for (int i = 0; i < fragments.Count; i++)
            {
                var f = fragments[i];
                f.Rotate(fragSpin[i] * dt * (reduceMotion ? 0.15f : 1f), Space.World);
                f.position = fragBase[i] + new Vector3(0, reduceMotion ? 0f : Mathf.Sin(t * 0.4f + i * 1.3f) * 0.25f, 0);
            }

            playerLight.transform.position = playerPos + Vector3.up * 0.9f;
            playerLight.enabled = !titleMode;

            // 빛 웅덩이: 켜진 수신기 > 켜진 광원 > 긴 광선 중간 순으로 점광원 배치
            int k = 0;
            foreach (var d in room.Devices)
            {
                if (k >= lights.Count) break;
                if (d.kind == DeviceKind.Receiver && d.lit)
                {
                    bool g = d.ghostIntensity > d.liveIntensity;
                    Place(k++, new Vector3(d.pos.x, 0.9f, d.pos.y), g ? Art.GhostBeam : Art.LiveBeam, 2.4f + 0.4f * Mathf.Sin(t * 4f + d.id), 3.2f);
                }
                else if (d.kind == DeviceKind.Source && d.on)
                    Place(k++, new Vector3(d.pos.x, 0.8f, d.pos.y), Art.Warm, 1.6f, 2.6f);
            }
            k = BeamLights(live, Art.LiveBeam, k, 1.1f);
            k = BeamLights(ghost, Art.GhostBeam, k, 0.8f);
            for (; k < lights.Count; k++) lights[k].enabled = false;
        }

        int BeamLights(TraceResult r, Color c, int k, float intensity)
        {
            if (r == null) return k;
            foreach (var s in r.segs)
            {
                if (k >= lights.Count) break;
                float len = (s.b - s.a).magnitude;
                if (len < 3f) continue;
                var mid = (s.a + s.b) * 0.5f;
                Place(k++, new Vector3(mid.x, 0.7f, mid.y), c, intensity * Mathf.Clamp01(s.intensity + 0.2f), Mathf.Min(len * 0.45f, 3.5f));
            }
            return k;
        }

        void Place(int i, Vector3 pos, Color c, float intensity, float range)
        {
            var l = lights[i];
            l.enabled = true;
            l.transform.position = pos;
            l.color = c;
            l.intensity = intensity;
            l.range = range;
        }
    }
}
