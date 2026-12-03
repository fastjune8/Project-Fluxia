using System.Collections.Generic;
using UnityEngine;

namespace Lumen
{
    /// <summary>한 방의 그리드 모델 + 시각 표현. 장치 규칙은 Tracer, 진행 규칙은 LumenGame이 담당.</summary>
    public class Room : MonoBehaviour, ILightGrid
    {
        public LevelData data;
        Cell[,] cells;
        Device[,] devAt;
        readonly List<Device> devices = new List<Device>();
        public readonly List<Device> receivers = new List<Device>();
        public readonly List<Device> masses = new List<Device>();
        public readonly List<Vector2Int> pads = new List<Vector2Int>();
        readonly List<Material> padMats = new List<Material>();
        public bool HasObservers { get; private set; }
        public Vector2Int playerStart;
        public bool doorOpen;
        public SpacetimeGrid spacetime;   // 질량체가 있는 방에만 생긴다

        readonly List<Transform> doorViews = new List<Transform>();
        public readonly List<Vector2Int> DoorCells = new List<Vector2Int>();
        /// <summary>접근성: 떠다니는·흔들리는 장식 움직임을 줄인다.</summary>
        public static bool ReduceMotion;
        readonly List<Material> exitMats = new List<Material>();
        readonly List<Vector2Int> exits = new List<Vector2Int>();

        public int Width { get; private set; }
        public int Height { get; private set; }
        public IReadOnlyList<Device> Devices => devices;
        public Vector3 Center => new Vector3((Width - 1) * 0.5f, 0f, (Height - 1) * 0.5f);

        public static Vector3 ToWorld(Vector2 p, float y = 0f) => new Vector3(p.x, y, p.y);

        public Cell CellAt(Vector2Int p)
        {
            if (p.x < 0 || p.y < 0 || p.x >= Width || p.y >= Height) return Cell.Void;
            return cells[p.x, p.y];
        }

        public Device DeviceAt(Vector2Int p)
        {
            if (p.x < 0 || p.y < 0 || p.x >= Width || p.y >= Height) return null;
            return devAt[p.x, p.y];
        }

        public bool IsExit(Vector2Int p) => CellAt(p) == Cell.Exit;
        public bool IsPad(Vector2Int p) => CellAt(p) == Cell.Pad;

        /// <summary>질량체를 옮길 수 있는 칸: 장치 없는 평범한 바닥.</summary>
        public bool CanHoldMass(Vector2Int p) => CellAt(p) == Cell.Floor && DeviceAt(p) == null;

        public void MoveDevice(Device d, Vector2Int to)
        {
            if (devAt[d.pos.x, d.pos.y] == d) devAt[d.pos.x, d.pos.y] = null;
            d.pos = to;
            devAt[to.x, to.y] = d;
        }

        public bool IsWalkable(Vector2Int p)
        {
            var c = CellAt(p);
            if (c == Cell.Wall || c == Cell.Void) return false;
            if (c == Cell.Door && !doorOpen) return false;
            return DeviceAt(p) == null;
        }

        public bool IsWalkableWorld(Vector3 w, float r)
        {
            return IsWalkable(Grid(w.x - r, w.z - r)) && IsWalkable(Grid(w.x + r, w.z - r)) &&
                   IsWalkable(Grid(w.x - r, w.z + r)) && IsWalkable(Grid(w.x + r, w.z + r));
        }

        public static Vector2Int Grid(float x, float z) => new Vector2Int(Mathf.RoundToInt(x), Mathf.RoundToInt(z));

        // --------------------------------------------------------------
        // 되돌리기용 스냅샷
        // --------------------------------------------------------------
        public int[] Snapshot()
        {
            var s = new int[devices.Count * 4];
            for (int i = 0; i < devices.Count; i++)
            {
                s[i * 4] = devices[i].orient;
                s[i * 4 + 1] = devices[i].on ? 1 : 0;
                s[i * 4 + 2] = devices[i].pos.x;
                s[i * 4 + 3] = devices[i].pos.y;
            }
            return s;
        }

        public void Restore(int[] s)
        {
            // 먼저 옮겨진 장치를 모두 비운 뒤 다시 놓는다 (서로 자리를 바꾼 경우 대비)
            for (int i = 0; i < devices.Count && i * 4 + 3 < s.Length; i++)
            {
                var d = devices[i];
                var p = new Vector2Int(s[i * 4 + 2], s[i * 4 + 3]);
                if (p != d.pos && devAt[d.pos.x, d.pos.y] == d) devAt[d.pos.x, d.pos.y] = null;
            }
            for (int i = 0; i < devices.Count && i * 4 + 3 < s.Length; i++)
            {
                var d = devices[i];
                if (d.orient != s[i * 4] && (d.kind == DeviceKind.Mirror || d.kind == DeviceKind.Splitter))
                {
                    int delta = s[i * 4] - d.orient; // 가장 짧은 방향으로 되돌리는 애니메이션
                    if (delta > 2) delta -= 4;
                    if (delta < -2) delta += 4;
                    d.visAngle += delta * 45f;
                }
                d.orient = s[i * 4];
                d.on = s[i * 4 + 1] == 1;
                d.pos = new Vector2Int(s[i * 4 + 2], s[i * 4 + 3]);
                devAt[d.pos.x, d.pos.y] = d;
            }
        }

        /// <summary>회전 거울/분할 거울을 45° 돌린다. step=+1 반시계, -1 시계.</summary>
        public void Rotate(Device d, int step)
        {
            d.orient = ((d.orient + step) % 4 + 4) % 4;
            d.visAngle += step * 45f;
        }

        // --------------------------------------------------------------
        // 생성
        // --------------------------------------------------------------
        public void Build(LevelData d)
        {
            data = d;
            Height = d.grid.Count;
            Width = 0;
            foreach (var row in d.grid) Width = Mathf.Max(Width, row.Length);
            cells = new Cell[Width, Height];
            devAt = new Device[Width, Height];

            for (int r = 0; r < Height; r++)
            {
                string row = d.grid[r];
                for (int c = 0; c < Width; c++)
                {
                    char ch = c < row.Length ? row[c] : ' ';
                    var p = new Vector2Int(c, Height - 1 - r);
                    cells[p.x, p.y] = ch switch
                    {
                        '#' => Cell.Wall,
                        ' ' => Cell.Void,
                        'D' => Cell.Door,
                        'E' => Cell.Exit,
                        'O' => Cell.Pad,
                        _ => Cell.Floor,
                    };
                    if (ch == 'P') playerStart = p;
                    if (ch == 'O') pads.Add(p);
                    if (ch == 'E') exits.Add(p);
                    var dev = MakeDevice(ch, p, d);
                    if (dev != null)
                    {
                        dev.id = devices.Count;
                        devices.Add(dev);
                        devAt[p.x, p.y] = dev;
                        if (dev.kind == DeviceKind.Receiver)
                        {
                            dev.receiverIndex = receivers.Count;
                            receivers.Add(dev);
                            if (dev.observed) HasObservers = true;
                        }
                        if (dev.kind == DeviceKind.Mass) masses.Add(dev);
                    }
                }
            }
            BuildVisuals();
        }

        static Device MakeDevice(char ch, Vector2Int p, LevelData d)
        {
            Device New(DeviceKind k, int o = 0, bool rot = false) =>
                new Device { kind = k, pos = p, orient = o, rotatable = rot, visAngle = o * 45f };

            switch (ch)
            {
                case '>': return Src(0);
                case '^': return Src(2);
                case '<': return Src(4);
                case 'v': return Src(6);
                case '-': return New(DeviceKind.Mirror, 0, true);
                case '/': return New(DeviceKind.Mirror, 1, true);
                case '|': return New(DeviceKind.Mirror, 2, true);
                case '\\': return New(DeviceKind.Mirror, 3, true);
                case 'F': return New(DeviceKind.Mirror, 1);
                case 'G': return New(DeviceKind.Mirror, 3);
                case 'h': return New(DeviceKind.Splitter, 0, true);
                case 'j': return New(DeviceKind.Splitter, 1, true);
                case 'i': return New(DeviceKind.Splitter, 2, true);
                case 'k': return New(DeviceKind.Splitter, 3, true);
                case 'r': { var x = New(DeviceKind.Receiver); x.threshold = 0.5f; return x; }
                case 'R': { var x = New(DeviceKind.Receiver); x.threshold = 1.0f; return x; }
                case 'o': { var x = New(DeviceKind.Receiver); x.threshold = 0.5f; x.observed = true; return x; }
                case 'M': { var x = New(DeviceKind.Mass, 0, true); x.gravity = Device.BlackHole; return x; }
                case 'b': { var x = New(DeviceKind.Mass); x.gravity = Device.BlackHole; return x; }
                case 'm': { var x = New(DeviceKind.Mass); x.gravity = Device.Star; return x; }
                case 'W': { var x = New(DeviceKind.Mass, 0, true); x.gravity = Device.WhiteHole; return x; }
                case 'w': { var x = New(DeviceKind.Mass); x.gravity = Device.WhiteHole; return x; }
                case 'X': { var x = New(DeviceKind.Mass, 0, true); x.gravity = Device.Exotic; return x; }
                case 'S': { var x = New(DeviceKind.Mass, 0, true); x.gravity = Device.Star; return x; }
                case '}': { var x = Src(0); x.fan = true; return x; }
                case 'A': { var x = Src(2); x.fan = true; return x; }
                case '{': { var x = Src(4); x.fan = true; return x; }
                case 'Y': { var x = Src(6); x.fan = true; return x; }
                case 'x': { var x = New(DeviceKind.Mass); x.gravity = Device.Exotic; return x; }
                case '%': return New(DeviceKind.Grate);
                case 'T': return New(DeviceKind.RecordPanel);
                case '@': return New(DeviceKind.Turntable);
            }
            return null;

            Device Src(int dir)
            {
                var s = New(DeviceKind.Source, dir, !d.sourceFixed);   // rotatable = 켜고 끌 수 있음
                s.on = !d.sourceOff || d.sourceFixed;
                return s;
            }
        }

        void BuildVisuals()
        {
            var t = transform;
            // 바닥 아래 어두운 판 → 타일 사이 홈이 그리드선처럼 보인다
            Art.Prim(PrimitiveType.Cube, t, new Vector3(Center.x, -0.35f, Center.z), new Vector3(Width + 0.2f, 0.2f, Height + 0.2f),
                Art.Mat(new Color(0.06f, 0.09f, 0.18f), 0f, 0.3f, new Color(0.02f, 0.04f, 0.10f)), "Underlay");

            // 매끈한 바닥: 광선과 빛 웅덩이가 은은하게 비친다
            var floorA = Art.Mat(Art.FloorA, 0.1f, 0.86f);
            var floorB = Art.Mat(Art.FloorB, 0.1f, 0.86f);
            var wall = Art.Mat(Art.WallCol, 0f, 0.45f);
            var wallTop = Art.Mat(new Color(0.62f, 0.72f, 0.95f), 0.2f, 0.7f, new Color(0.05f, 0.10f, 0.24f));
            bool fabric = masses.Count > 0;

            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
            {
                var c = cells[x, y];
                var w = new Vector3(x, 0, y);
                switch (c)
                {
                    case Cell.Floor:
                    case Cell.Exit:
                    case Cell.Door:
                    case Cell.Pad:
                        // 질량체가 있는 방: 타일 사이 홈 없이 한 장의 바닥으로 깔고, 칸 구분은 시공간 격자가 맡는다
                        // (그래야 휜 격자와 곧은 홈이 겹쳐 보이지 않는다)
                        if (fabric)
                            Art.Prim(PrimitiveType.Cube, t, w + new Vector3(0, -0.1f, 0), new Vector3(1.002f, 0.2f, 1.002f), floorA, "Floor");
                        else
                            Art.Prim(PrimitiveType.Cube, t, w + new Vector3(0, -0.1f, 0), new Vector3(0.95f, 0.2f, 0.95f),
                                (x + y) % 2 == 0 ? floorA : floorB, "Floor");
                        break;
                    case Cell.Wall:
                        bool edge = IsOuter(x, y);
                        float h = edge ? 0.7f : 0.9f;
                        Art.Prim(PrimitiveType.Cube, t, w + new Vector3(0, h * 0.5f - 0.2f, 0), new Vector3(1f, h, 1f), wall, "Wall");
                        Art.Prim(PrimitiveType.Cube, t, w + new Vector3(0, h - 0.2f + 0.01f, 0), new Vector3(0.86f, 0.02f, 0.86f), wallTop, "WallTop");
                        break;
                }
                if (c == Cell.Exit)
                {
                    var m = Art.NewMat(new Color(0.55f, 0.75f, 0.85f), 0f, 0.8f, Color.black);
                    exitMats.Add(m);
                    Art.Prim(PrimitiveType.Cylinder, t, w + new Vector3(0, 0.01f, 0), new Vector3(0.7f, 0.01f, 0.7f), m, "ExitPad");
                }
                if (c == Cell.Pad)
                {
                    // 관측대: 동심원 무늬의 발판
                    var pm = Art.NewMat(new Color(0.75f, 0.82f, 0.95f), 0.3f, 0.85f, Color.black);
                    padMats.Add(pm);
                    Art.Prim(PrimitiveType.Cylinder, t, w + new Vector3(0, 0.005f, 0), new Vector3(0.84f, 0.01f, 0.84f), Art.Mat(Art.Slate, 0.4f, 0.7f), "PadRim");
                    Art.Prim(PrimitiveType.Cylinder, t, w + new Vector3(0, 0.012f, 0), new Vector3(0.7f, 0.01f, 0.7f), pm, "PadRing");
                    Art.Prim(PrimitiveType.Cylinder, t, w + new Vector3(0, 0.019f, 0), new Vector3(0.52f, 0.01f, 0.52f), Art.Mat(Art.Slate, 0.4f, 0.7f), "PadIn");
                    Art.Prim(PrimitiveType.Cylinder, t, w + new Vector3(0, 0.026f, 0), new Vector3(0.16f, 0.01f, 0.16f), pm, "PadEye");
                }
                if (c == Cell.Door)
                {
                    var door = new GameObject("Door").transform;
                    door.SetParent(t, false);
                    door.localPosition = w;
                    Art.Prim(PrimitiveType.Cube, door, new Vector3(0, 0.45f, 0), new Vector3(0.96f, 1.1f, 0.96f), Art.Mat(Art.Slate, 0.3f, 0.6f), "DoorBody");
                    Art.Prim(PrimitiveType.Cube, door, new Vector3(0, 0.45f, 0), new Vector3(1.0f, 0.06f, 1.0f),
                        Art.Mat(Art.LiveBeam, 0f, 0.5f, Art.LiveBeam * 1.5f, "door_strip"), "DoorStrip");
                    doorViews.Add(door);
                    DoorCells.Add(new Vector2Int(x, y));
                }
            }

            foreach (var d in devices) BuildDevice(d);
            if (masses.Count > 0) spacetime = SpacetimeGrid.Create(this);
        }

        bool IsOuter(int x, int y)
        {
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                var c = CellAt(new Vector2Int(x + dx, y + dy));
                if (c == Cell.Void) return true;
            }
            return x == 0 || y == 0 || x == Width - 1 || y == Height - 1;
        }

        void BuildDevice(Device d)
        {
            var root = new GameObject(d.DisplayName).transform;
            root.SetParent(transform, false);
            root.localPosition = new Vector3(d.pos.x, 0, d.pos.y);
            d.view = root.gameObject;

            var baseMat = Art.Mat(Art.Slate, 0.4f, 0.6f);
            var metal = Art.Mat(Art.DarkMetal, 0.7f, 0.7f);

            switch (d.kind)
            {
                case DeviceKind.Source when d.fan:
                {
                    // 천체 광원 (별·퀘이사): 떠 있는 빛의 구. 받침 고리의 세 눈금이 빛나는 세 방향을 가리킨다.
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.05f, 0), new Vector3(0.62f, 0.05f, 0.62f), Art.Mat(Art.DarkMetal, 0.4f, 0.6f), "Base");
                    var piv = new GameObject("Body").transform;
                    piv.SetParent(root, false);
                    piv.localPosition = new Vector3(0, 0.55f, 0);
                    d.glowMat = Art.NewMat(Color.white, 0f, 0.6f, Art.Warm * 3f);
                    Art.Prim(PrimitiveType.Sphere, piv, Vector3.zero, Vector3.one * 0.32f, d.glowMat, "Core");
                    var halo = Art.Prim(PrimitiveType.Quad, piv, Vector3.zero, Vector3.one * 1.5f,
                        Art.Additive("fan_halo", Art.SoftDot(), Art.Warm * 1.6f), "Halo");
                    halo.AddComponent<Billboard>();
                    var tickMat = Art.Mat(Art.Warm, 0f, 0.5f, Art.Warm * 1.5f, "fan_tick");
                    for (int k = -1; k <= 1; k++)
                    {
                        var v = Dir8.V[Dir8.Wrap(d.orient + k)];
                        var dir = new Vector3(v.x, 0, v.y).normalized;
                        var tick = Art.Prim(PrimitiveType.Cube, root, dir * 0.36f + new Vector3(0, 0.11f, 0), new Vector3(0.05f, 0.03f, 0.18f), tickMat, "Ray");
                        tick.transform.localRotation = Quaternion.LookRotation(dir);
                    }
                    break;
                }
                case DeviceKind.Source:
                {
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.1f, 0), new Vector3(0.75f, 0.1f, 0.75f), Art.Mat(Art.Warm * 0.6f, 0.2f, 0.5f), "Base");
                    var piv = new GameObject("Pivot").transform;
                    piv.SetParent(root, false);
                    var v = Dir8.V[d.orient];
                    piv.localRotation = Quaternion.LookRotation(new Vector3(v.x, 0, v.y));
                    Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.45f, -0.05f), new Vector3(0.5f, 0.5f, 0.55f), Art.Mat(Art.WallCol, 0.1f, 0.5f), "Housing");
                    d.glowMat = Art.NewMat(Art.Warm, 0f, 0.8f, Color.black);
                    var lens = Art.Prim(PrimitiveType.Cylinder, piv, new Vector3(0, 0.5f, 0.27f), new Vector3(0.26f, 0.04f, 0.26f), d.glowMat, "Lens");
                    lens.transform.localRotation = Quaternion.Euler(90, 0, 0);
                    d.pivot = piv;
                    break;
                }
                case DeviceKind.Mirror:
                case DeviceKind.Splitter:
                {
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.07f, 0), new Vector3(0.7f, 0.07f, 0.7f), d.rotatable ? baseMat : metal, "Base");
                    if (d.rotatable)
                    {
                        // 회전 가능 표시: 청록 고리
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.145f, 0), new Vector3(0.78f, 0.005f, 0.78f),
                            Art.Mat(Art.LiveBeam * 0.6f, 0f, 0.5f, Art.LiveBeam * 0.35f, "rot_ring"), "RotRing");
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.15f, 0), new Vector3(0.62f, 0.006f, 0.62f), baseMat, "RotRingIn");
                    }
                    var piv = new GameObject("Pivot").transform;
                    piv.SetParent(root, false);
                    piv.localRotation = Quaternion.Euler(0, -d.visAngle, 0);
                    d.pivot = piv;
                    var frame = Art.Mat(new Color(0.35f, 0.40f, 0.48f), 0.8f, 0.6f);
                    Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.2f, 0), new Vector3(0.12f, 0.2f, 0.12f), frame, "Stem");
                    if (d.kind == DeviceKind.Mirror)
                    {
                        Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.55f, 0), new Vector3(0.95f, 0.7f, 0.08f), frame, "Frame");
                        Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.55f, 0), new Vector3(0.88f, 0.62f, 0.1f),
                            Art.Mat(new Color(0.78f, 0.88f, 0.95f), 1f, 0.95f, new Color(0.05f, 0.08f, 0.1f), "mirror"), "Glass");
                    }
                    else
                    {
                        // 분할 거울: 살 사이 틈이 있는 반투과 패널 (모양으로 구분)
                        Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.88f, 0), new Vector3(0.95f, 0.06f, 0.08f), frame, "Top");
                        Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.22f, 0), new Vector3(0.95f, 0.06f, 0.08f), frame, "Bottom");
                        var slat = Art.Mat(new Color(0.75f, 0.95f, 0.95f), 0.9f, 0.95f, new Color(0.05f, 0.2f, 0.22f), "splitter");
                        for (int i = 0; i < 5; i++)
                            Art.Prim(PrimitiveType.Cube, piv, new Vector3(-0.38f + i * 0.19f, 0.55f, 0), new Vector3(0.1f, 0.62f, 0.06f), slat, "Slat");
                    }
                    if (!d.rotatable)
                    {
                        // 고정 거울: 자물쇠
                        Art.Prim(PrimitiveType.Cube, root, new Vector3(0, 1.0f, 0), new Vector3(0.18f, 0.15f, 0.1f), Art.Mat(Art.Warm, 0.6f, 0.6f), "Lock");
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 1.1f, 0), new Vector3(0.12f, 0.03f, 0.12f), metal, "Shackle")
                            .transform.localRotation = Quaternion.Euler(90, 0, 0);
                    }
                    break;
                }
                case DeviceKind.Receiver:
                {
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.15f, 0), new Vector3(0.6f, 0.15f, 0.6f), baseMat, "Pedestal");
                    bool strong = d.threshold > 0.75f;
                    var ringMat = Art.Mat(Art.WallCol, 0.2f, 0.6f);
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.31f, 0), new Vector3(0.82f, 0.01f, 0.82f), ringMat, "Ring");
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.315f, 0), new Vector3(0.7f, 0.01f, 0.7f), baseMat, "RingIn");
                    if (strong)
                    {
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.32f, 0), new Vector3(0.58f, 0.01f, 0.58f), ringMat, "Ring2");
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.325f, 0), new Vector3(0.48f, 0.01f, 0.48f), baseMat, "Ring2In");
                    }
                    if (d.observed)
                    {
                        // 관측 수신기: 결정 둘레를 도는 신호 고리
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.32f, 0), new Vector3(0.6f, 0.012f, 0.6f),
                            Art.Mat(Art.Signal * 0.7f, 0f, 0.5f, Art.Signal * 0.6f, "obs_ring"), "ObsRing");
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.326f, 0), new Vector3(0.5f, 0.012f, 0.5f), baseMat, "ObsRingIn");
                    }
                    var piv = new GameObject("Crystal").transform;
                    piv.SetParent(root, false);
                    piv.localPosition = new Vector3(0, 0.62f, 0);
                    d.glowMat = Art.NewMat(new Color(0.55f, 0.6f, 0.68f), 0.2f, 0.9f, Color.black);
                    var cr = Art.Prim(d.observed ? PrimitiveType.Sphere : PrimitiveType.Cube, piv, Vector3.zero, Vector3.one * (strong ? 0.36f : 0.3f), d.glowMat, "Core");
                    cr.transform.localRotation = Quaternion.Euler(45, 0, 45);
                    d.pivot = piv;
                    break;
                }
                case DeviceKind.Grate:
                {
                    // 편광 필터: 받침 위의 둥근 렌즈. 평행한 줄무늬(편광축)가 비친다.
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.04f, 0), new Vector3(0.5f, 0.04f, 0.5f), metal, "Base");
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.22f, 0), new Vector3(0.06f, 0.18f, 0.06f), metal, "Post");
                    var lens = new GameObject("Lens").transform;
                    lens.SetParent(root, false);
                    lens.localPosition = new Vector3(0, 0.58f, 0);
                    lens.gameObject.AddComponent<Billboard>();
                    var rim = Art.Prim(PrimitiveType.Cylinder, lens, Vector3.zero, new Vector3(0.66f, 0.02f, 0.66f), metal, "Rim");
                    rim.transform.localRotation = Quaternion.Euler(90, 0, 0);
                    var glass = Art.Prim(PrimitiveType.Quad, lens, new Vector3(0, 0, -0.025f), Vector3.one * 0.6f,
                        Art.SpriteMat(Art.PolarizerTexture(), "polarizer_glass", new Color(0.75f, 0.85f, 1f, 0.9f)), "Glass");
                    glass.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    break;
                }
                case DeviceKind.Mass:
                {
                    bool white = d.gravity == Device.WhiteHole, black = d.gravity == Device.BlackHole, exotic = d.gravity == Device.Exotic;
                    Color aura = white ? Art.WhiteHole : exotic ? Art.Exotic : Art.Dilation;
                    // 중력 영향권: 빛이 휘는 주변 칸을 은은하게 표시 (질량체와 함께 움직인다)
                    var well = Art.Prim(PrimitiveType.Quad, root, new Vector3(0, 0.03f, 0), new Vector3(3.1f, 3.1f, 1f),
                        Art.Additive(white ? "gravity_disc_white" : exotic ? "gravity_disc_exotic" : "gravity_disc", Art.SoftDot(), white ? Art.WhiteGold * 0.16f : exotic ? Art.Exotic * 0.3f : aura * 0.45f), "Gravity");
                    well.transform.localRotation = Quaternion.Euler(90, 0, 0);
                    well.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var piv = new GameObject("Body").transform;
                    piv.SetParent(root, false);
                    piv.localPosition = new Vector3(0, 0.55f, 0);
                    d.pivot = piv;
                    // 받침: 움직일 수 있으면 색 고리, 고정이면 금속 받침
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.05f, 0), new Vector3(0.62f, 0.05f, 0.62f), d.rotatable ? baseMat : metal, "Base");
                    if (d.rotatable)
                        Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.105f, 0), new Vector3(0.7f, 0.005f, 0.7f),
                            Art.Mat(aura * 0.6f, 0f, 0.5f, aura * 0.5f, white ? "mass_ring_base_w" : exotic ? "mass_ring_base_x" : "mass_ring_base"), "MoveRing");
                    if (black)
                    {
                        // 블랙홀: 검은 구 + 빛나는 강착 원반
                        Art.Prim(PrimitiveType.Sphere, piv, Vector3.zero, Vector3.one * 0.46f, Art.Mat(new Color(0.01f, 0.01f, 0.02f), 0.2f, 0.95f), "Core");
                        d.glowMat = Art.NewMat(Color.white, 0f, 0.5f, Art.Dilation * 2.2f);
                        var disk = Art.Prim(PrimitiveType.Cylinder, piv, Vector3.zero, new Vector3(0.86f, 0.004f, 0.86f), d.glowMat, "Disk");
                        disk.transform.localRotation = Quaternion.Euler(14, 0, 8);
                        var halo = Art.Prim(PrimitiveType.Quad, piv, Vector3.zero, Vector3.one * 1.3f,
                            Art.Additive("mass_halo", Art.SoftDot(), Art.Dilation * 1.4f), "Halo");
                        halo.AddComponent<Billboard>();
                    }
                    else if (exotic)
                    {
                        // 이색 물질: 음의 질량 — 안쪽이 비어 보이는 분홍빛 결정 두 겹이 서로 반대로 돈다
                        d.glowMat = Art.NewMat(new Color(0.08f, 0.02f, 0.06f), 0.3f, 0.95f, Art.Exotic * 1.6f);
                        var a = Art.Prim(PrimitiveType.Cube, piv, Vector3.zero, Vector3.one * 0.3f, d.glowMat, "Core");
                        a.transform.localRotation = Quaternion.Euler(45, 0, 45);
                        var shell = new GameObject("Shell").transform;
                        shell.SetParent(piv, false);
                        shell.localRotation = Quaternion.Euler(0, 45, 0);
                        var sm = Art.Mat(new Color(0.9f, 0.4f, 0.8f, 1f), 0.1f, 0.9f, Art.Exotic * 0.5f, "exotic_shell");
                        for (int k = 0; k < 4; k++)
                        {
                            float ang = k * 90f;
                            var shard = Art.Prim(PrimitiveType.Cube, shell, Quaternion.Euler(0, ang, 0) * new Vector3(0.34f, 0f, 0f), new Vector3(0.16f, 0.04f, 0.04f), sm, "Shard");
                            shard.transform.localRotation = Quaternion.Euler(0, ang, 0);
                        }
                        var halo = Art.Prim(PrimitiveType.Quad, piv, Vector3.zero, Vector3.one * 1.2f,
                            Art.Additive("exotic_halo", Art.SoftDot(), Art.Exotic * 1.0f), "Halo");
                        halo.AddComponent<Billboard>();
                    }
                    else if (white)
                    {
                        // 화이트홀: 블랙홀의 색 반전 — 흰 구 + 검은 원반
                        d.glowMat = Art.NewMat(Color.white, 0f, 0.6f, Art.WhiteHole * 1.8f);
                        Art.Prim(PrimitiveType.Sphere, piv, Vector3.zero, Vector3.one * 0.46f, d.glowMat, "Core");
                        var diskRoot = new GameObject("DiskTilt").transform;
                        diskRoot.SetParent(piv, false);
                        diskRoot.localRotation = Quaternion.Euler(14, 0, 8);
                        // 검은 원반: 아주 은은하게 빛난다
                        Art.Prim(PrimitiveType.Cylinder, diskRoot, Vector3.zero, new Vector3(0.86f, 0.004f, 0.86f),
                            Art.Mat(new Color(0.02f, 0.02f, 0.03f), 0.3f, 0.9f, Art.WhiteHole * 0.18f, "white_disk"), "Disk");
                        var halo = Art.Prim(PrimitiveType.Quad, piv, Vector3.zero, Vector3.one * 1.3f,
                            Art.Additive("white_halo", Art.SoftDot(), Art.WhiteHole * 1.2f), "Halo");
                        halo.AddComponent<Billboard>();
                    }
                    else
                    {
                        // 별: 밝은 질량 (받침 위에 떠 있는 빛 구). 이 방에서 '태양'이라 부르면 따뜻한 색.
                        bool sun = data != null && data.massName == "태양";
                        d.glowMat = Art.NewMat(new Color(0.9f, 0.94f, 1f), 0f, 0.6f, sun ? new Color(1f, 0.75f, 0.35f) * 3.4f : new Color(0.7f, 0.85f, 1f) * 3.2f);
                        Art.Prim(PrimitiveType.Sphere, piv, Vector3.zero, Vector3.one * 0.34f, d.glowMat, "Star");
                        var halo = Art.Prim(PrimitiveType.Quad, piv, Vector3.zero, Vector3.one * 1.6f,
                            Art.Additive("star_halo", Art.SoftDot(), new Color(0.6f, 0.8f, 1f) * 2.2f), "Halo");
                        halo.AddComponent<Billboard>();
                    }
                    break;
                }
                case DeviceKind.Turntable:
                {
                    // 실험대 손잡이: 낮은 받침 위의 바퀴형 손잡이
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0, 0.12f, 0), new Vector3(0.6f, 0.12f, 0.6f), Art.Mat(Art.WallCol, 0.1f, 0.5f), "Stand");
                    var piv = new GameObject("Wheel").transform;
                    piv.SetParent(root, false);
                    piv.localPosition = new Vector3(0, 0.3f, 0);
                    d.pivot = piv;
                    d.glowMat = Art.NewMat(new Color(0.3f, 0.35f, 0.45f), 0.6f, 0.7f, Art.Signal * 0.3f);
                    Art.Prim(PrimitiveType.Cylinder, piv, Vector3.zero, new Vector3(0.62f, 0.03f, 0.62f), d.glowMat, "Rim");
                    for (int k = 0; k < 3; k++)
                    {
                        var spoke = Art.Prim(PrimitiveType.Cube, piv, new Vector3(0, 0.03f, 0), new Vector3(0.58f, 0.04f, 0.06f), metal, "Spoke");
                        spoke.transform.localRotation = Quaternion.Euler(0, k * 60f, 0);
                    }
                    Art.Prim(PrimitiveType.Cylinder, piv, new Vector3(0.24f, 0.12f, 0), new Vector3(0.07f, 0.1f, 0.07f), metal, "Handle");
                    break;
                }
                case DeviceKind.RecordPanel:
                {
                    Art.Prim(PrimitiveType.Cube, root, new Vector3(0, 0.3f, 0), new Vector3(0.7f, 0.6f, 0.5f), Art.Mat(Art.WallCol, 0.1f, 0.5f), "Console");
                    d.glowMat = Art.NewMat(new Color(0.2f, 0.15f, 0.1f), 0f, 0.9f, Art.Warm * 0.4f);
                    var screen = Art.Prim(PrimitiveType.Cube, root, new Vector3(0, 0.66f, 0), new Vector3(0.6f, 0.04f, 0.42f), d.glowMat, "Screen");
                    screen.transform.localRotation = Quaternion.Euler(-25, 0, 0);
                    Art.Prim(PrimitiveType.Cylinder, root, new Vector3(0.22f, 0.62f, 0.2f), new Vector3(0.1f, 0.02f, 0.1f), Art.Mat(Art.Rec, 0f, 0.5f, Art.Rec * 0.6f, "rec_btn"), "RecButton");
                    break;
                }
            }
        }

        // --------------------------------------------------------------
        // 상태 표시
        // --------------------------------------------------------------
        public void OpenDoor() => doorOpen = true;

        // --------------------------------------------------------------
        // 실험대 회전 (마이컬슨-몰리): 지금 상태 그대로 방 전체를 반시계 90° 돌린 방 데이터
        // 그리드 (x, y) → (Height-1-y, x). 방향은 +2(90°), 거울 선 각도도 +2(90°).
        // --------------------------------------------------------------
        public LevelData RotatedCCW()
        {
            int w2 = Height, h2 = Width;
            var rows = new char[h2][];
            for (int r = 0; r < h2; r++) { rows[r] = new char[w2]; for (int c = 0; c < w2; c++) rows[r][c] = ' '; }
            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
            {
                int nx = Height - 1 - y, ny = x;
                rows[h2 - 1 - ny][nx] = CharAt(x, y);
            }
            var nd = data.CopyWithoutGrid();
            foreach (var row in rows) nd.grid.Add(new string(row));
            return nd;
        }

        /// <summary>돌린 뒤의 칸 좌표.</summary>
        public Vector2Int RotatedPos(Vector2Int p) => new Vector2Int(Height - 1 - p.y, p.x);

        char CharAt(int x, int y)
        {
            var d = devAt[x, y];
            if (d != null)
            {
                int m = (d.orient + 2) % 4;
                switch (d.kind)
                {
                    case DeviceKind.Source: return (d.fan ? "}A{Y" : ">^<v")[((d.orient + 2) % 8) / 2];
                    case DeviceKind.Mirror: return d.rotatable ? "-/|\\"[m] : (m == 1 ? 'F' : 'G');
                    case DeviceKind.Splitter: return "hjik"[m];
                    case DeviceKind.Receiver: return d.observed ? 'o' : d.threshold > 0.75f ? 'R' : 'r';
                    case DeviceKind.Grate: return '%';
                    case DeviceKind.RecordPanel: return 'T';
                    case DeviceKind.Turntable: return '@';
                    case DeviceKind.Mass:
                        switch (d.gravity)
                        {
                            case Device.Star: return d.rotatable ? 'S' : 'm';
                            case Device.BlackHole: return d.rotatable ? 'M' : 'b';
                            case Device.WhiteHole: return d.rotatable ? 'W' : 'w';
                            case Device.Exotic: return d.rotatable ? 'X' : 'x';
                            default: return 'm';
                        }
                }
            }
            switch (cells[x, y])
            {
                case Cell.Wall: return '#';
                case Cell.Void: return ' ';
                case Cell.Door: return 'D';
                case Cell.Exit: return 'E';
                case Cell.Pad: return 'O';
                default: return '.';
            }
        }

        public void UpdateVisuals(TimeTrack track, Vector2Int padLit = default, bool padOk = false)
        {
            for (int i = 0; i < pads.Count; i++)
                Art.SetEmission(padMats[i], pads[i] == padLit && padOk ? Art.Signal * (1.4f + 0.5f * Mathf.Sin(Time.time * 4f))
                    : pads[i] == padLit ? Art.Signal * 0.5f : Art.Signal * 0.12f);

            float dt = Time.deltaTime;
            float tm = Time.time;
            foreach (var d in devices)
            {
                // 조작 직후 살짝 커졌다 돌아오는 손맛
                if (d.view != null && (d.kind == DeviceKind.Mirror || d.kind == DeviceKind.Splitter || d.kind == DeviceKind.Source))
                {
                    d.punch = Mathf.MoveTowards(d.punch, 0f, dt * 4.5f);
                    float k = d.punch > 0f ? Mathf.Sin(d.punch * Mathf.PI) * 0.14f : 0f;
                    d.view.transform.localScale = new Vector3(1f + k, 1f - k * 0.5f, 1f + k);
                }
                switch (d.kind)
                {
                    case DeviceKind.Mirror:
                    case DeviceKind.Splitter:
                        if (d.pivot != null)
                        {
                            var target = Quaternion.Euler(0, -d.visAngle, 0);
                            d.pivot.localRotation = Quaternion.Slerp(d.pivot.localRotation, target, 1f - Mathf.Exp(-18f * dt));
                        }
                        break;
                    case DeviceKind.Source:
                        Art.SetEmission(d.glowMat, d.on ? Art.Warm * 3.0f : Art.Warm * 0.15f);
                        break;
                    case DeviceKind.Receiver:
                    {
                        float I = Mathf.Max(d.liveIntensity, d.ghostIntensity);
                        Color col = d.liveIntensity >= d.ghostIntensity ? Art.LiveBeam : Art.GhostBeam;
                        Color e = d.lit ? col * (2.2f + 0.6f * Mathf.Sin(tm * 6f)) : I > 0.01f ? col * 0.35f : Color.black;
                        Art.SetEmission(d.glowMat, e);
                        d.glowMat.SetColor("_BaseColor", d.lit ? Color.Lerp(col, Color.white, 0.4f) : new Color(0.55f, 0.6f, 0.68f));
                        if (d.pivot != null)
                        {
                            d.pivot.Rotate(0, (d.lit ? (ReduceMotion ? 40f : 140f) : 12f) * dt, 0, Space.World);
                            d.pivot.localPosition = new Vector3(0, 0.62f + (d.lit && !ReduceMotion ? 0.06f * Mathf.Sin(tm * 3f) : 0f), 0);
                        }
                        break;
                    }
                    case DeviceKind.Mass:
                    {
                        if (d.view != null)
                        {
                            var target = new Vector3(d.pos.x, 0, d.pos.y);
                            d.view.transform.localPosition = Vector3.Lerp(d.view.transform.localPosition, target, 1f - Mathf.Exp(-14f * dt));
                        }
                        // 빛을 삼키는(화이트홀은 내뿜는) 중이면 밝아지고 빨리 돈다
                        float eat = Mathf.Clamp01(d.liveIntensity);
                        if (d.glowMat != null)
                        {
                            Color e = d.gravity == Device.Exotic ? Art.Exotic * (1.4f + 0.5f * Mathf.Sin(tm * 2.3f))
                                    : d.gravity == Device.BlackHole ? Art.Dilation * (2.2f + 3.5f * eat * (1f + 0.25f * Mathf.Sin(tm * 9f)))
                                    : d.gravity == Device.WhiteHole ? Art.WhiteHole * (1.5f + 2.0f * eat * (1f + 0.3f * Mathf.Sin(tm * 7f)))
                                    : (data.massName == "태양" ? new Color(1f, 0.75f, 0.35f) : new Color(0.7f, 0.85f, 1f)) * (3.2f + 2.5f * eat);
                            Art.SetEmission(d.glowMat, e);
                        }
                        if (d.pivot != null)
                        {
                            float spin = d.gravity == Device.Star ? 15f + 60f * eat : 50f + 260f * eat;
                            d.pivot.Rotate(0, (d.gravity == Device.WhiteHole || d.gravity == Device.Exotic ? -spin : spin) * dt, 0, Space.World);
                            d.pivot.localPosition = new Vector3(0, 0.55f + (ReduceMotion ? 0f : 0.05f * Mathf.Sin(tm * 1.3f + d.id)), 0);
                        }
                        break;
                    }
                    case DeviceKind.RecordPanel:
                    {
                        Color e = Art.Warm * 0.4f;
                        if (track.state == TimeTrack.State.Recording) e = Art.Rec * (Mathf.PingPong(tm * 4f, 1f) > 0.5f ? 3f : 0.6f);
                        else if (track.state == TimeTrack.State.Playing) e = Art.GhostBeam * (1.6f + Mathf.Sin(tm * 8f));
                        else if (track.HasTrack) e = Art.GhostBeam * 1.2f;
                        Art.SetEmission(d.glowMat, e);
                        break;
                    }
                }
            }

            foreach (var door in doorViews)
            {
                float targetY = doorOpen ? -1.15f : 0f;
                var p = door.localPosition;
                p.y = Mathf.MoveTowards(p.y, targetY, dt * 1.6f);
                door.localPosition = p;
            }

            foreach (var m in exitMats)
                Art.SetEmission(m, doorOpen ? Art.LiveBeam * (1.2f + 0.5f * Mathf.Sin(tm * 3f)) : Color.black);
        }
    }

    /// <summary>항상 카메라를 향하는 쿼드 (후광).</summary>
    public class Billboard : MonoBehaviour
    {
        void LateUpdate()
        {
            var c = Camera.main;
            if (c != null) transform.rotation = c.transform.rotation;
        }
    }
}
