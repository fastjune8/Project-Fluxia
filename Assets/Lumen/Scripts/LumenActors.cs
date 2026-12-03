using UnityEngine;

namespace Lumen
{
    /// <summary>작고 중립적인 실루엣의 연구원. 그리드 충돌로 이동한다.</summary>
    public class PlayerAvatar : MonoBehaviour
    {
        public const float Radius = 0.28f;
        public float speed = 3.6f;
        Transform body;
        Vector3 facing = Vector3.forward;
        float bob;

        public Vector3 Facing => facing;

        public static PlayerAvatar Create(Transform parent)
        {
            var go = new GameObject("Player");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<PlayerAvatar>();
            p.body = new GameObject("Body").transform;
            p.body.SetParent(go.transform, false);
            var white = Art.Mat(new Color(0.97f, 0.97f, 0.99f), 0f, 0.6f);
            Art.Prim(PrimitiveType.Capsule, p.body, new Vector3(0, 0.38f, 0), new Vector3(0.42f, 0.3f, 0.42f), white, "Torso");
            Art.Prim(PrimitiveType.Sphere, p.body, new Vector3(0, 0.82f, 0), Vector3.one * 0.3f, white, "Head");
            Art.Prim(PrimitiveType.Cube, p.body, new Vector3(0, 0.84f, 0.12f), new Vector3(0.2f, 0.07f, 0.1f),
                Art.Mat(new Color(0.1f, 0.15f, 0.2f), 0.5f, 0.9f, Art.LiveBeam * 0.6f, "visor"), "Visor");
            return p;
        }

        public void Place(Vector3 pos)
        {
            transform.position = pos;
            facing = Vector3.forward;
        }

        public void Move(Vector3 wish, Room room, float dt)
        {
            if (wish.sqrMagnitude > 1f) wish.Normalize();
            Vector3 delta = wish * speed * dt;
            var pos = transform.position;
            // 축별로 따로 움직여 벽을 따라 미끄러진다
            var tryX = pos + new Vector3(delta.x, 0, 0);
            if (room.IsWalkableWorld(tryX, Radius)) pos = tryX;
            var tryZ = pos + new Vector3(0, 0, delta.z);
            if (room.IsWalkableWorld(tryZ, Radius)) pos = tryZ;
            transform.position = pos;

            if (wish.sqrMagnitude > 0.01f)
            {
                facing = Vector3.Slerp(facing, wish.normalized, 1f - Mathf.Exp(-14f * dt));
                bob += dt * 12f;
            }
            else bob = Mathf.MoveTowards(bob, Mathf.Round(bob / Mathf.PI) * Mathf.PI, dt * 6f);

            if (facing.sqrMagnitude > 0.001f) body.rotation = Quaternion.LookRotation(facing);
            body.localPosition = new Vector3(0, Mathf.Abs(Mathf.Sin(bob)) * 0.05f, 0);
        }
    }

    /// <summary>고정 아이소메트릭 카메라: 90° 스냅 회전 + 확대/축소. 퍼즐 정답은 카메라에 의존하지 않는다.</summary>
    public class IsoCamera : MonoBehaviour
    {
        public Camera cam;
        public int quarter;            // 0..3
        float yaw = 45f;
        float zoom = 1f;
        Vector3 focus;
        float baseSize = 6f;
        public float Yaw => yaw;
        public bool titleDrift;
        public bool reduceMotion;      // 접근성: 카메라 숨결·타이틀 회전·흔들림 끔
        public bool invertRotate;
        float shake;

        /// <summary>짧은 화면 흔들림 (문이 열릴 때 등).</summary>
        public void Shake(float amount) { if (!reduceMotion) shake = Mathf.Max(shake, amount); }

        public void Setup(Camera c)
        {
            cam = c;
            cam.orthographic = true;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Art.Background;
        }

        public void Frame(Room room, bool snap)
        {
            focus = room.Center;
            float span = Mathf.Max(room.Width, room.Height);
            float aspect = Mathf.Max(cam.aspect, 0.5f);
            baseSize = Mathf.Max(span * 0.52f, span * 0.75f / aspect) + 0.6f;
            if (snap)
            {
                yaw = 45f + quarter * 90f;
                focusLerp = focus;
                cam.orthographicSize = baseSize * zoom;
                Apply();
            }
        }

        public void RotateQuarter(int dir) => quarter = (quarter + (invertRotate ? -dir : dir) + 4) % 4;

        public void Zoom(float delta) => zoom = Mathf.Clamp(zoom - delta, 0.55f, 1.4f);

        public void Tick(float dt, Vector3 playerPos)
        {
            shake = Mathf.MoveTowards(shake, 0f, dt * 0.6f);
            if (titleDrift && !reduceMotion) yaw = Mathf.Repeat(yaw + dt * 6f, 360f);   // 타이틀: 천천히 맴돈다
            else
            {
                float targetYaw = 45f + quarter * 90f;
                yaw = Mathf.LerpAngle(yaw, targetYaw, 1f - Mathf.Exp(-10f * dt));
            }
            // 확대 시 플레이어 쪽으로 약간 이동
            Vector3 target = Vector3.Lerp(focus, playerPos, Mathf.InverseLerp(1f, 0.55f, zoom) * 0.8f);
            focusLerp = Vector3.Lerp(focusLerp, target, 1f - Mathf.Exp(-6f * dt));
            Apply();
        }

        Vector3 focusLerp;

        void Apply()
        {
            if (focusLerp == Vector3.zero) focusLerp = focus;
            var rot = Quaternion.Euler(35f, yaw, 0f);
            cam.transform.rotation = rot;
            // 꿈결 같은 아주 느린 호흡
            float tt = Time.time;
            var breathe = reduceMotion ? Vector3.zero
                : new Vector3(Mathf.Sin(tt * 0.31f) * 0.07f, Mathf.Sin(tt * 0.23f) * 0.05f, Mathf.Cos(tt * 0.27f) * 0.07f);
            if (shake > 0f)
                breathe += new Vector3(Mathf.PerlinNoise(tt * 40f, 0f) - 0.5f, Mathf.PerlinNoise(0f, tt * 40f) - 0.5f, Mathf.PerlinNoise(tt * 40f, 7f) - 0.5f) * shake * 2f;
            cam.transform.position = focusLerp + breathe + new Vector3(0, 0.3f, 0) - rot * Vector3.forward * 40f;
            cam.orthographicSize = Mathf.Lerp(cam.orthographicSize <= 0 ? baseSize : cam.orthographicSize, baseSize * zoom, 0.25f);
        }

        /// <summary>카메라 기준 이동 방향 (월드 XZ).</summary>
        public Vector3 Planar(Vector2 input)
        {
            var f = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            var r = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            return f * input.y + r * input.x;
        }
    }
}
