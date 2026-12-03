using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Lumen
{
    // ------------------------------------------------------------------
    // 기본 데이터 타입
    // ------------------------------------------------------------------
    public enum Cell { Void, Floor, Wall, Door, Exit, Pad }

    public enum DeviceKind { Source, Mirror, Splitter, Receiver, Grate, RecordPanel, Mass, Turntable }

    /// <summary>8방향 (45° 단위). 0=동, 2=북, 4=서, 6=남. 그리드 y+ = 북쪽.</summary>
    public static class Dir8
    {
        public static readonly Vector2Int[] V =
        {
            new Vector2Int(1, 0), new Vector2Int(1, 1), new Vector2Int(0, 1), new Vector2Int(-1, 1),
            new Vector2Int(-1, 0), new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1),
        };

        public static int Wrap(int d) => ((d % 8) + 8) % 8;

        /// <summary>선 각도 m(0..3, 45° 단위)의 거울에 방향 d로 입사한 빛의 반사 방향. 입사각 = 반사각.</summary>
        public static int Reflect(int d, int m) => Wrap(2 * m - d);

        /// <summary>빛이 거울 면과 평행(모서리 방향)이면 그대로 통과한다.</summary>
        public static bool EdgeOn(int d, int m) => d % 4 == m;
    }

    /// <summary>방 안의 장치. Device는 입력 빛을 출력 빛으로 바꾸는 순수 규칙 + 상태만 가진다.</summary>
    public class Device
    {
        public int id;
        public DeviceKind kind;
        public Vector2Int pos;
        /// <summary>광원: 방향(0..7). 거울/분할 거울: 선 각도(0..3).</summary>
        public int orient;
        public bool rotatable;
        public bool on = true;            // 광원 점등 여부
        public float threshold = 0.5f;    // 수신기 최소 세기
        public int receiverIndex;         // 수신기 번호 (음정/표시용)
        public int gravity;               // 질량체 종류: 0 별, 1 블랙홀, 2 화이트홀, 3 이색 물질
        public const int Star = 0, BlackHole = 1, WhiteHole = 2, Exotic = 3;
        /// <summary>옆을 지나는 빛을 밀어내는가 (음의 질량). 별·블랙홀·화이트홀은 모두 끌어당긴다.</summary>
        public bool Repels => gravity == Exotic;
        public bool observed;             // 관측 수신기: 신호가 관측대에 동시에 도착해야 한다
        public bool fan;                  // 천체 광원: 정면과 양옆 45°, 세 방향으로 빛난다 (별·퀘이사는 사방으로 빛나므로)

        // 런타임 상태 (표시용)
        public float liveIntensity, ghostIntensity;
        public bool lit;
        public GameObject view;
        public Transform pivot;         // 회전하는 부분 (거울 면, 수신기 결정)
        public Material glowMat;        // 상태에 따라 발광이 바뀌는 머티리얼
        public float visAngle;          // 표시 각도 (도) — 회전 애니메이션 목표
        public float punch;             // 조작 직후 살짝 튀는 연출 (1 → 0)

        public bool Interactable => (kind == DeviceKind.Source && rotatable) || kind == DeviceKind.RecordPanel || kind == DeviceKind.Turntable ||
                                    ((kind == DeviceKind.Mirror || kind == DeviceKind.Splitter || kind == DeviceKind.Mass) && rotatable);

        public string DisplayName
        {
            get
            {
                switch (kind)
                {
                    case DeviceKind.Source: return "광원";
                    case DeviceKind.Mirror: return rotatable ? "회전 거울" : "고정 거울";
                    case DeviceKind.Splitter: return "분할 거울";
                    case DeviceKind.Receiver: return observed ? "관측 수신기" : threshold > 0.75f ? "강한 수신기" : "수신기";
                    case DeviceKind.Mass: return gravity == BlackHole ? "블랙홀" : gravity == WhiteHole ? "화이트홀" : gravity == Exotic ? "이색 물질" : "별";
                    case DeviceKind.Grate: return "편광 필터";
                    case DeviceKind.RecordPanel: return "기록 패널";
                    case DeviceKind.Turntable: return "실험대 손잡이";
                }
                return "?";
            }
        }
    }

    // ------------------------------------------------------------------
    // 레벨 데이터
    // ------------------------------------------------------------------
    public class LevelData
    {
        public string name = "";
        public string id = "";        // 저장용 고유 ID (기본값 = 방 이름). 방 이름을 바꿀 때는 id: 로 옛 이름을 고정한다
        public string chapter = "";
        public string question = "";
        public string hint = "";      // 2단계 힌트: 구체적인 다음 행동
        public string nudge = "";     // 1단계 힌트: 방향만 짚어 준다
        public float hold = 1f;
        public bool sourceOff;
        public bool sourceFixed;      // 광원을 끌 수 없다 (항상 점등)
        public int minObserved = 2;   // 동시에 도착해야 하는 관측 수신기 최소 개수
        public string massName = "";  // 이 방의 별을 부르는 이름 (태양, 렌즈 은하 등)
        public string sourceName = "";// 이 방의 광원을 부르는 이름 (별, 퀘이사 등)
        public string reveal = "";    // 실험 재현 연출: eclipse, gps, turntable
        public string revealText = "";// 풀었을 때 보여 줄 실험 결과 한 줄
        public readonly List<string> grid = new List<string>();

        /// <summary>그리드만 빼고 설정을 복사한다 (실험대를 돌린 방을 새로 만들 때).</summary>
        public LevelData CopyWithoutGrid() => new LevelData
        {
            name = name, id = id, chapter = chapter, question = question, hint = hint, nudge = nudge,
            hold = hold, sourceOff = false, sourceFixed = sourceFixed, minObserved = minObserved,
            reveal = reveal, revealText = revealText, massName = massName, sourceName = sourceName,
        };
    }

    public static class LevelLoader
    {
        public static List<LevelData> Load()
        {
            var list = new List<LevelData>();
            var ta = Resources.Load<TextAsset>("Lumen/levels");
            if (ta == null)
            {
                Debug.LogError("[LUMEN] Resources/Lumen/levels.txt 를 찾을 수 없습니다.");
                return list;
            }

            LevelData cur = null;
            bool inGrid = false;
            foreach (var raw in ta.text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("@room"))
                {
                    cur = new LevelData { name = line.Substring(5).Trim() };
                    inGrid = false;
                    continue;
                }
                if (cur == null) continue;
                if (line.StartsWith("@end"))
                {
                    if (string.IsNullOrEmpty(cur.id)) cur.id = cur.name;
                    foreach (var other in list)
                        if (other.id == cur.id) Debug.LogError($"[LUMEN] 방 ID가 겹칩니다: '{cur.id}' — 저장이 섞일 수 있습니다.");
                    list.Add(cur);
                    cur = null;
                    continue;
                }
                if (inGrid) { cur.grid.Add(line); continue; }
                if (line.StartsWith("grid:")) { inGrid = true; continue; }

                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line.Substring(0, colon).Trim();
                string val = line.Substring(colon + 1).Trim();
                switch (key)
                {
                    case "id": cur.id = val; break;
                    case "chapter": cur.chapter = val; break;
                    case "question": cur.question = val; break;
                    case "hint": cur.hint = val; break;
                    case "nudge": cur.nudge = val; break;
                    case "hold": float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cur.hold); break;
                    case "source_off": cur.sourceOff = val == "1" || val == "true"; break;
                    case "observe": int.TryParse(val, out cur.minObserved); break;
                    case "source_fixed": cur.sourceFixed = val == "1" || val == "true"; break;
                    case "reveal": cur.reveal = val; break;
                    case "mass_name": cur.massName = val; break;
                    case "source_name": cur.sourceName = val; break;
                    case "reveal_text": cur.revealText = val; break;
                }
            }
            return list;
        }
    }

    // ------------------------------------------------------------------
    // 광선 경로 (결정론적 그리드 트레이서)
    // ------------------------------------------------------------------
    public struct BeamSeg
    {
        public Vector2 a, b;      // 그리드 좌표 (셀 중심 = 정수)
        public float intensity;
    }

    /// <summary>중력 렌즈로 휜 지점 (표시용: 곡선으로 그린다).</summary>
    public struct Bend
    {
        public Vector2 p, inDir, outDir;
    }

    /// <summary>질량체에 정면으로 빨려 들어간 빛 (표시용: 나선으로 그린다).</summary>
    public struct Absorb
    {
        public Vector2 c, dir;   // 질량 중심, 들어온 방향(정규화)
        public float intensity;
        public int massId;
    }

    public class TraceResult
    {
        public readonly List<Absorb> absorbs = new List<Absorb>();
        public readonly List<Absorb> emits = new List<Absorb>();   // 화이트홀에서 다시 나온 빛 (c = 화이트홀)
        public readonly List<BeamSeg> segs = new List<BeamSeg>();
        public readonly List<Bend> bends = new List<Bend>();
        public readonly Dictionary<int, float> hits = new Dictionary<int, float>(); // receiver id -> 세기

        public float Hit(int id) => hits.TryGetValue(id, out var v) ? v : 0f;

        public string Signature()
        {
            var sb = new StringBuilder();
            foreach (var s in segs) sb.Append(s.a).Append(s.b).Append(s.intensity.ToString("0.00")).Append('|');
            return sb.ToString();
        }
    }

    public interface ILightGrid
    {
        int Width { get; }
        int Height { get; }
        Cell CellAt(Vector2Int p);
        Device DeviceAt(Vector2Int p);
        IReadOnlyList<Device> Devices { get; }
    }

    public static class Tracer
    {
        const int MaxSteps = 600;
        const float MinIntensity = 0.1f;

        /// <summary>
        /// 실제 점등과 프리뷰는 같은 규칙을 쓴다. preview=true면 꺼진 광원도 경로를 계산한다.
        /// </summary>
        public static TraceResult Trace(ILightGrid g, bool preview)
        {
            var result = new TraceResult();
            var visited = new HashSet<long>();
            var stack = new Stack<(Vector2Int cell, int dir, float I, int mask)>();
            var masses = new List<Device>();
            Device white = null;
            foreach (var d in g.Devices)
                if (d.kind == DeviceKind.Mass)
                {
                    masses.Add(d);
                    if (d.gravity == Device.WhiteHole && white == null) white = d;
                }

            foreach (var src in g.Devices)
            {
                if (src.kind != DeviceKind.Source) continue;
                if (!src.on && !preview) continue;
                stack.Push((src.pos, src.orient, 1f, 0));
                if (src.fan)
                {
                    stack.Push((src.pos, Dir8.Wrap(src.orient + 1), 1f, 0));
                    stack.Push((src.pos, Dir8.Wrap(src.orient - 1), 1f, 0));
                }
            }

            int steps = 0;
            while (stack.Count > 0 && steps < MaxSteps)
            {
                var (origin, dir, I, mask) = stack.Pop();
                long key = ((long)origin.x << 40) ^ ((long)origin.y << 20) ^ dir;
                if (!visited.Add(key)) continue;

                var v = Dir8.V[dir];
                Vector2 segStart = origin;
                var cur = origin;
                while (steps++ < MaxSteps)
                {
                    var next = cur + v;
                    var cell = g.CellAt(next);
                    // 방 밖으로 나간 빛: 우주로 몇 칸 더 뻗어 나가다 사라진다
                    if (next.x < 0 || next.y < 0 || next.x >= g.Width || next.y >= g.Height)
                    {
                        AddSeg(result, segStart, (Vector2)cur + (Vector2)v * 4f, I);
                        break;
                    }
                    // 빈 칸(우주)은 빛이 그대로 지나간다. 벽과 문만 막는다.
                    if (cell == Cell.Wall || cell == Cell.Door)
                    {
                        AddSeg(result, segStart, (Vector2)cur + (Vector2)v * 0.5f, I);
                        break;
                    }

                    var dev = g.DeviceAt(next);
                    if (dev != null)
                    {
                        bool stop = false;
                        switch (dev.kind)
                        {
                            case DeviceKind.Mass:
                                {
                                    var vn = ((Vector2)v).normalized;
                                    if (dev.gravity == Device.WhiteHole || dev.gravity == Device.Exotic)
                                    {
                                        // 화이트홀에는 아무것도 들어갈 수 없다 (이색 물질도 빛을 받아들이지 않는다): 표면에서 막힌다
                                        AddSeg(result, segStart, (Vector2)next - vn * 0.45f, I);
                                    }
                                    else
                                    {
                                        // 정면으로 닿은 빛은 삼켜진다 (마지막 0.9칸은 나선으로 그린다)
                                        AddSeg(result, segStart, (Vector2)next - vn * 0.9f, I);
                                        result.absorbs.Add(new Absorb { c = next, dir = vn, intensity = I, massId = dev.id });
                                        // 웜홀: 블랙홀로 들어간 빛은 화이트홀에서 같은 방향으로 다시 나온다
                                        if (dev.gravity == Device.BlackHole && white != null)
                                        {
                                            result.emits.Add(new Absorb { c = white.pos, dir = vn, intensity = I, massId = white.id });
                                            stack.Push((white.pos, dir, I, 0));
                                        }
                                    }
                                }
                                stop = true;
                                break;

                            case DeviceKind.Source:
                            case DeviceKind.RecordPanel:
                            case DeviceKind.Turntable:
                                AddSeg(result, segStart, (Vector2)next - (Vector2)v * 0.3f, I);
                                stop = true;
                                break;

                            case DeviceKind.Receiver:
                                AddSeg(result, segStart, next, I);
                                result.hits[dev.id] = Mathf.Max(result.Hit(dev.id), I);
                                stop = true;
                                break;

                            case DeviceKind.Grate:
                                AddSeg(result, segStart, next, I);
                                segStart = next;
                                I *= 0.5f;
                                if (I < MinIntensity) stop = true;
                                break;

                            case DeviceKind.Mirror:
                            case DeviceKind.Splitter:
                                if (Dir8.EdgeOn(dir, dev.orient)) break; // 모서리 방향 → 통과
                                AddSeg(result, segStart, next, I);
                                int outDir = Dir8.Reflect(dir, dev.orient);
                                if (dev.kind == DeviceKind.Splitter)
                                {
                                    if (I * 0.5f >= MinIntensity)
                                    {
                                        stack.Push((next, dir, I * 0.5f, mask));
                                        stack.Push((next, outDir, I * 0.5f, mask));
                                    }
                                }
                                else stack.Push((next, outDir, I, mask));
                                stop = true;
                                break;
                        }
                        if (stop) break;
                    }
                    else if (masses.Count > 0)
                    {
                        // 중력 렌즈: 진행 방향의 바로 옆(수직) 칸에 질량체가 있으면 그쪽으로 45° 휜다
                        // (음의 질량인 이색 물질은 반대쪽으로 밀어낸다). 같은 질량체에는 한 번만. 둘 이상이면 상쇄된다.
                        int turn = 0, bit = 0, found = 0;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            var np = next + Dir8.V[Dir8.Wrap(dir + side * 2)];
                            for (int mi = 0; mi < masses.Count && mi < 30; mi++)
                            {
                                if (masses[mi].pos != np || ((mask >> mi) & 1) != 0) continue;
                                found++; turn = masses[mi].Repels ? -side : side; bit = 1 << mi;
                            }
                        }
                        if (found == 1)
                        {
                            AddSeg(result, segStart, next, I);
                            int nd = Dir8.Wrap(dir + turn);
                            result.bends.Add(new Bend { p = next, inDir = ((Vector2)v).normalized, outDir = ((Vector2)Dir8.V[nd]).normalized });
                            stack.Push((next, nd, I, mask | bit));
                            break;
                        }
                    }
                    cur = next;
                }
            }
            return result;
        }

        static void AddSeg(TraceResult r, Vector2 a, Vector2 b, float I)
        {
            if ((a - b).sqrMagnitude < 0.0001f) return;
            r.segs.Add(new BeamSeg { a = a, b = b, intensity = I });
        }
    }

    // ------------------------------------------------------------------
    // 시간: 빛 트랙 (기록 → 재생 / 정지)
    // ------------------------------------------------------------------
    public class TimeTrack
    {
        public enum State { Empty, Recording, Recorded, Playing }

        public const float MaxLength = 5f;

        public State state = State.Empty;
        public float length;   // 기록된 길이
        public float time;     // 기록 중/재생 중 경과 시간
        readonly List<(float t, TraceResult r)> frames = new List<(float, TraceResult)>();

        public bool HasTrack => state == State.Recorded || state == State.Playing;

        public void Clear()
        {
            frames.Clear();
            state = State.Empty;
            length = time = 0f;
        }

        public void BeginRecord(TraceResult now)
        {
            frames.Clear();
            frames.Add((0f, now));
            state = State.Recording;
            time = 0f;
            length = 0f;
        }

        /// <summary>기록 중 광선 상태가 바뀔 때마다 이벤트로 저장한다.</summary>
        public void Capture(TraceResult now)
        {
            if (state != State.Recording) return;
            frames.Add((time, now));
        }

        public void StopRecord()
        {
            if (state != State.Recording) return;
            length = Mathf.Min(time, MaxLength);
            state = length > 0.05f ? State.Recorded : State.Empty;
            time = 0f;
        }

        public void Play()
        {
            if (!HasTrack) return;
            state = State.Playing;
            time = 0f;
        }

        public void Stop()
        {
            if (state == State.Playing) { state = State.Recorded; time = 0f; }
        }

        /// <returns>이번 틱에 자동으로 상태가 끝났으면 true</returns>
        public bool Tick(float dt)
        {
            if (state == State.Recording)
            {
                time += dt;
                if (time >= MaxLength) { time = MaxLength; StopRecord(); return true; }
            }
            else if (state == State.Playing)
            {
                time += dt;
                if (time >= length) { Stop(); return true; }
            }
            return false;
        }

        /// <summary>재생 중일 때 현재 시각의 과거 광선. 아니면 null.</summary>
        public TraceResult Current
        {
            get
            {
                if (state != State.Playing || frames.Count == 0) return null;
                TraceResult r = frames[0].r;
                foreach (var f in frames)
                {
                    if (f.t <= time) r = f.r;
                    else break;
                }
                return r;
            }
        }

        /// <summary>트랙 미리보기 (HUD용): 기록된 마지막 상태.</summary>
        public TraceResult Last => frames.Count > 0 ? frames[frames.Count - 1].r : null;
    }
}
