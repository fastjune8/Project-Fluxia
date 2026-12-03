using System.Collections.Generic;
using UnityEngine;

namespace Lumen
{
    /// <summary>
    /// 시공간 격자: 질량체가 있는 방의 바닥에 깔리는 빛나는 그물.
    /// 질량체 쪽으로 격자가 끌려 들어가고(화이트홀은 밀어내고), 그 근처를 지나는 빛이 휘는 이유를 눈으로 보여 준다.
    /// 질량체를 옮기면 격자가 함께 미끄러지고, 그 자리에서 잔물결(중력파)이 퍼진다.
    /// </summary>
    public class SpacetimeGrid : MonoBehaviour
    {
        Room room;
        Mesh mesh;
        readonly List<(Vector2 a, Vector2 b)> runs = new List<(Vector2, Vector2)>();
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Color> cols = new List<Color>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<int> idx = new List<int>();

        struct Wave { public Vector2 c; public float t0, amp; }
        readonly List<Wave> ripples = new List<Wave>();

        // 질량체의 현재 (미끄러지는 중인) 위치와 세기
        readonly List<(Vector2 c, float s, Color tint)> wells = new List<(Vector2, float, Color)>();

        const float Step = 0.18f;      // 선을 나누는 간격 (휘어 보이도록 촘촘하게)
        const float HalfWidth = 0.026f;
        const float Y = 0.02f;
        const float Sigma2 = 3.0f;     // 2σ² — 우물의 넓이 (영향은 이웃 칸까지)

        static readonly Color Base = new Color(0.30f, 0.50f, 1.00f);

        public static SpacetimeGrid Create(Room r)
        {
            var go = new GameObject("Spacetime");
            go.transform.SetParent(r.transform, false);
            var g = go.AddComponent<SpacetimeGrid>();
            g.Init(r);
            return g;
        }

        static bool Fabric(Cell c) => c != Cell.Wall && c != Cell.Void;

        void Init(Room r)
        {
            room = r;
            // 칸 경계선을 따라 선을 깐다. 양옆 중 한 칸이라도 바닥이면 그 구간을 잇는다.
            for (int i = 0; i <= r.Width; i++) AddRuns(true, i, r.Height);
            for (int j = 0; j <= r.Height; j++) AddRuns(false, j, r.Width);

            mesh = new Mesh { name = "SpacetimeGrid", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = gameObject.AddComponent<MeshRenderer>();
            var mat = Art.Additive("spacetime_grid", Art.SoftLine(), Color.white);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Rebuild();
        }

        void AddRuns(bool vertical, int line, int length)
        {
            float coord = line - 0.5f;
            int start = -1;
            for (int k = 0; k <= length; k++)
            {
                bool on = false;
                if (k < length)
                {
                    var c0 = vertical ? new Vector2Int(line - 1, k) : new Vector2Int(k, line - 1);
                    var c1 = vertical ? new Vector2Int(line, k) : new Vector2Int(k, line);
                    on = Fabric(room.CellAt(c0)) || Fabric(room.CellAt(c1));
                }
                if (on && start < 0) start = k;
                if (!on && start >= 0)
                {
                    float a = start - 0.5f, b = k - 0.5f;
                    runs.Add(vertical ? (new Vector2(coord, a), new Vector2(coord, b)) : (new Vector2(a, coord), new Vector2(b, coord)));
                    start = -1;
                }
            }
        }

        /// <summary>질량체를 옮긴 자리에서 퍼지는 시공간의 잔물결.</summary>
        public void Ripple(Vector2 c, float amp = 1f)
        {
            if (Room.ReduceMotion) return;
            ripples.Add(new Wave { c = c, t0 = Time.time, amp = amp });
        }

        void LateUpdate()
        {
            if (room == null) return;
            for (int i = ripples.Count - 1; i >= 0; i--)
                if (Time.time - ripples[i].t0 > 2.5f) ripples.RemoveAt(i);
            Rebuild();
        }

        Vector2 Warp(Vector2 p, out float warp, out Color tint)
        {
            Vector2 off = Vector2.zero;
            warp = 0f;
            tint = Base;
            float best = 0f;
            foreach (var w in wells)
            {
                Vector2 r = p - w.c;
                float g = Mathf.Exp(-r.sqrMagnitude / Sigma2);
                off -= r * (w.s * g);
                float k = Mathf.Abs(w.s) * g;
                warp += k;
                if (k > best) { best = k; tint = w.tint; }
            }
            float now = Time.time;
            foreach (var rp in ripples)
            {
                float age = now - rp.t0;
                Vector2 r = p - rp.c;
                float d = r.magnitude;
                if (d < 0.001f) continue;
                float front = age * 4.5f;
                float band = Mathf.Exp(-(d - front) * (d - front) / 0.18f) * rp.amp * Mathf.Exp(-age * 1.4f);
                off += r / d * (band * 0.16f * Mathf.Sin((d - front) * 7f));
                warp += band * 0.6f;
            }
            return p + off;
        }

        void Rebuild()
        {
            wells.Clear();
            foreach (var m in room.masses)
            {
                Vector2 c = m.view != null ? new Vector2(m.view.transform.localPosition.x, m.view.transform.localPosition.z) : (Vector2)m.pos;
                // 별·블랙홀·화이트홀은 끌어당기고, 음의 질량인 이색 물질만 밀어낸다
                float s = m.gravity == Device.BlackHole ? 0.48f : m.gravity == Device.Exotic ? -0.32f : 0.34f;
                Color tint = m.gravity == Device.WhiteHole ? Art.WhiteGold : m.gravity == Device.Exotic ? Art.Exotic : Art.Dilation;
                wells.Add((c, s, tint));
            }

            verts.Clear(); cols.Clear(); uvs.Clear(); idx.Clear();
            foreach (var (a, b) in runs)
            {
                float len = Vector2.Distance(a, b);
                int n = Mathf.Max(1, Mathf.CeilToInt(len / Step));
                int first = verts.Count;
                Vector2 prev = Warp(a, out _, out _);
                for (int k = 0; k <= n; k++)
                {
                    Vector2 p = Warp(Vector2.Lerp(a, b, k / (float)n), out float warp, out Color tint);
                    Vector2 nextP = k < n ? Warp(Vector2.Lerp(a, b, (k + 1) / (float)n), out _, out _) : p;
                    Vector2 t = (k < n ? nextP - p : p - prev);
                    if (t.sqrMagnitude < 1e-8f) t = b - a;
                    t.Normalize();
                    Vector2 nrm = new Vector2(-t.y, t.x) * (HalfWidth * (1f + Mathf.Min(warp, 1f) * 0.8f));
                    prev = p;

                    // 평평한 곳은 은은하게, 휜 곳일수록 밝고 질량체 색으로 물든다
                    float k01 = Mathf.Clamp01(warp * 2.0f);
                    Color c = Color.Lerp(Base, tint, Mathf.Sqrt(k01)) * (0.38f + 1.0f * k01);
                    c.a = 1f;

                    verts.Add(new Vector3(p.x + nrm.x, Y, p.y + nrm.y));
                    verts.Add(new Vector3(p.x - nrm.x, Y, p.y - nrm.y));
                    cols.Add(c); cols.Add(c);
                    uvs.Add(new Vector2(k, 0f)); uvs.Add(new Vector2(k, 1f));
                    if (k > 0)
                    {
                        int i0 = first + (k - 1) * 2;
                        idx.Add(i0); idx.Add(i0 + 2); idx.Add(i0 + 1);
                        idx.Add(i0 + 1); idx.Add(i0 + 2); idx.Add(i0 + 3);
                    }
                }
            }
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(idx, 0, false);
            mesh.bounds = new Bounds(new Vector3((room.Width - 1) * 0.5f, 0f, (room.Height - 1) * 0.5f), new Vector3(room.Width + 4, 1f, room.Height + 4));
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
        }
    }
}
