using System.Collections.Generic;
using UnityEngine;

namespace Lumen
{
    /// <summary>모듈형 백색 실험실 아트 — 머티리얼과 프리미티브 생성 도우미.</summary>
    public static class Art
    {
        // 팔레트: 우주에 떠 있는 실험실 — 검정과 깊은 남색 배경, 차가운 백색 구조물 + 청록(현재)/주황(과거) 빛
        public static readonly Color Background = new Color(0.004f, 0.008f, 0.025f);
        public static readonly Color SkyTop = new Color(0.004f, 0.006f, 0.02f);
        public static readonly Color SkyMid = new Color(0.01f, 0.025f, 0.07f);
        public static readonly Color SkyBottom = new Color(0.02f, 0.06f, 0.16f);
        public static readonly Color Haze = new Color(0.45f, 0.65f, 1.00f);
        public static readonly Color FloorA = new Color(0.64f, 0.69f, 0.80f);
        public static readonly Color FloorB = new Color(0.59f, 0.64f, 0.76f);
        public static readonly Color WallCol = new Color(0.82f, 0.86f, 0.95f);
        public static readonly Color Slate = new Color(0.26f, 0.32f, 0.46f);
        public static readonly Color DarkMetal = new Color(0.12f, 0.15f, 0.24f);
        public static readonly Color LiveBeam = new Color(0.15f, 0.90f, 1.00f);
        public static readonly Color GhostBeam = new Color(1.00f, 0.58f, 0.15f);
        public static readonly Color PreviewBeam = new Color(1f, 1f, 1f, 0.45f);
        public static readonly Color Warm = new Color(1.00f, 0.62f, 0.25f);
        public static readonly Color Rec = new Color(1.00f, 0.25f, 0.30f);
        public static readonly Color Dilation = new Color(0.62f, 0.48f, 1.00f);   // 중력 우물·느려진 시간
        public static readonly Color WhiteHole = new Color(1.00f, 0.90f, 0.70f);  // 화이트홀: 따뜻한 흰빛
        public static readonly Color WhiteGold = new Color(1.00f, 0.72f, 0.30f);  // 화이트홀 고리·불꽃 (바닥과 대비)
        public static readonly Color Signal = new Color(0.60f, 1.00f, 0.78f);     // 관측 신호
        public static readonly Color Exotic = new Color(1.00f, 0.32f, 0.78f);     // 이색 물질 (음의 질량)

        static Shader litShader, lineShader;
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        static Texture2D dashTex, dotTex, softDot, softLine;
        static Shader additiveShader;
        static bool additiveChecked;

        static Shader Lit
        {
            get
            {
                if (litShader == null)
                {
                    litShader = Shader.Find("Universal Render Pipeline/Lit");
                    if (litShader == null) litShader = Shader.Find("Standard");
                }
                return litShader;
            }
        }

        static Shader LineShader
        {
            get
            {
                if (lineShader == null) lineShader = Shader.Find("Sprites/Default");
                return lineShader;
            }
        }

        public static Material Mat(Color c, float metallic = 0f, float smooth = 0.4f, Color? emission = null, string key = null)
        {
            key ??= $"{c}{metallic}{smooth}{emission}";
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = NewMat(c, metallic, smooth, emission);
            cache[key] = m;
            return m;
        }

        /// <summary>공유하지 않는 개별 머티리얼 (발광 상태가 바뀌는 장치용).</summary>
        public static Material NewMat(Color c, float metallic = 0f, float smooth = 0.4f, Color? emission = null)
        {
            var m = new Material(Lit);
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Glossiness", smooth);
            SetEmission(m, emission ?? Color.black);
            return m;
        }

        public static void SetEmission(Material m, Color e)
        {
            if (m == null) return;
            if (e.maxColorComponent > 0.001f)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            m.SetColor("_EmissionColor", e);
        }

        public static Material LineMat(bool dashed, bool dotted = false)
        {
            string key = dashed ? "line_dash" : dotted ? "line_dot" : "line_solid";
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(LineShader);
            if (dashed) m.mainTexture = DashTexture();
            if (dotted) m.mainTexture = DotTexture();
            cache[key] = m;
            return m;
        }

        static Texture2D DashTexture()
        {
            if (dashTex != null) return dashTex;
            dashTex = new Texture2D(16, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            for (int x = 0; x < 16; x++)
                for (int y = 0; y < 4; y++)
                    dashTex.SetPixel(x, y, x < 9 ? Color.white : new Color(1, 1, 1, 0));
            dashTex.Apply();
            return dashTex;
        }

        static Texture2D DotTexture()
        {
            if (dotTex != null) return dotTex;
            dotTex = new Texture2D(16, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            for (int x = 0; x < 16; x++)
                for (int y = 0; y < 4; y++)
                    dotTex.SetPixel(x, y, x < 4 ? Color.white : new Color(1, 1, 1, 0));
            dotTex.Apply();
            return dotTex;
        }

        // ---- 몽환 효과용: 가산 혼합 발광 머티리얼 -------------------------
        /// <summary>
        /// HDR 색으로 더해지는 빛 (블룸이 잡힌다). URP Particles/Unlit을 가산 모드로 설정하고,
        /// 없으면 Sprites/Default로 대체한다.
        /// </summary>
        public static Material Additive(string key, Texture2D tex, Color hdr)
        {
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            if (!additiveChecked)
            {
                additiveChecked = true;
                additiveShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            }
            if (additiveShader != null)
            {
                m = new Material(additiveShader);
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 2f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", hdr);
            }
            else
            {
                m = new Material(LineShader) { mainTexture = tex };
                m.color = new Color(hdr.r, hdr.g, hdr.b, 0.5f);
            }
            cache[key] = m;
            return m;
        }

        public static Material SpriteMat(Texture2D tex, string key, Color c)
        {
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(LineShader) { mainTexture = tex, color = c };
            cache[key] = m;
            return m;
        }

        /// <summary>가운데가 밝고 가장자리로 사라지는 원형 점 (빛가루, 별, 후광).</summary>
        public static Texture2D SoftDot()
        {
            if (softDot != null) return softDot;
            const int N = 64;
            softDot = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < N; x++)
            for (int y = 0; y < N; y++)
            {
                float dx = (x + 0.5f) / N * 2 - 1, dy = (y + 0.5f) / N * 2 - 1;
                float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                float a = Mathf.Pow(1f - d, 2.2f);
                softDot.SetPixel(x, y, new Color(a, a, a, a));
            }
            softDot.Apply();
            return softDot;
        }

        static Texture2D polarizerTex;

        /// <summary>편광 필터 렌즈: 둥근 유리 안의 평행한 줄무늬 (편광축).</summary>
        public static Texture2D PolarizerTexture()
        {
            if (polarizerTex != null) return polarizerTex;
            const int N = 64;
            polarizerTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < N; x++)
            for (int y = 0; y < N; y++)
            {
                float dx = (x + 0.5f) / N * 2 - 1, dy = (y + 0.5f) / N * 2 - 1;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float inside = Mathf.Clamp01((1f - r) * 24f);
                float stripe = Mathf.Abs(Mathf.Sin((x + 0.5f) / N * Mathf.PI * 7f)) > 0.75f ? 1f : 0.35f;
                float a = inside * (0.35f + 0.5f * stripe);
                polarizerTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            polarizerTex.Apply();
            return polarizerTex;
        }

        /// <summary>폭 방향으로만 부드럽게 사라지는 선 (광선 후광).</summary>
        public static Texture2D SoftLine()
        {
            if (softLine != null) return softLine;
            const int N = 32;
            softLine = new Texture2D(4, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < N; y++)
            {
                float v = Mathf.Abs((y + 0.5f) / N * 2 - 1);
                float a = Mathf.Pow(1f - v, 2f);
                for (int x = 0; x < 4; x++) softLine.SetPixel(x, y, new Color(a, a, a, a));
            }
            softLine.Apply();
            return softLine;
        }

        public static GameObject Prim(PrimitiveType t, Transform parent, Vector3 localPos, Vector3 scale, Material mat, string name = null, bool collider = false)
        {
            var go = GameObject.CreatePrimitive(t);
            if (!collider) Object.Destroy(go.GetComponent<Collider>());
            if (name != null) go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        public static LineRenderer NewLine(Transform parent, string name, Material mat, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = mat;
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.widthMultiplier = width;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.alignment = LineAlignment.View;
            return lr;
        }
    }
}
