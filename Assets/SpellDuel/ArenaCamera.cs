using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private static readonly Vector3 ArenaPivot = new(0, .45f, .48f);
        private const float MinPitch = 4f, MaxPitch = 83f;
        private const float MinZoom = 1.65f, MaxZoom = 8.5f;
        private const float DegreesAcross = 190f;
        private Camera orbitCamera;
        private float yaw, pitch, zoom, homeYaw, homePitch, homeZoom, orbitRadius;
        private int orbitFinger = -1, pinchFinger = -1;
        private float pinchSpacing;
        private bool mouseOrbit, touchWasActive;
        private Vector2 lastMouse;

        private void PrepareArenaCamera(Camera camera)
        {
            orbitCamera = camera;
            Vector3 offset = camera.transform.position - ArenaPivot;
            orbitRadius = offset.magnitude;
            homeYaw = yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            homePitch = pitch = Mathf.Asin(offset.y / orbitRadius) * Mathf.Rad2Deg;
            homeZoom = zoom = camera.orthographicSize;
        }

        private void UpdateArenaCamera()
        {
            if (orbitCamera == null) return;
            if (Input.touchCount > 0)
            {
                mouseOrbit = false;
                touchWasActive = true;
                UpdateTouchOrbit();
                return;
            }
            orbitFinger = pinchFinger = -1;
            if (touchWasActive)
            {
                touchWasActive = false;
                mouseOrbit = false;
                return;
            }

            Vector2 point = Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                mouseOrbit = CanStartCameraGesture(point);
                lastMouse = point;
            }
            if (mouseOrbit && Input.GetMouseButton(0))
            {
                Orbit(point - lastMouse);
                lastMouse = point;
            }
            if (!Input.GetMouseButton(0)) mouseOrbit = false;

            float wheel = Input.mouseScrollDelta.y;
            if (wheel != 0 && CanStartCameraGesture(point)) SetZoom(zoom * Mathf.Exp(-wheel * .12f));
        }

        private void UpdateTouchOrbit()
        {
            // A gesture belongs to the surface where the finger was put down.
            if (orbitFinger >= 0 && !FindActiveTouch(orbitFinger, out _))
            {
                orbitFinger = pinchFinger;
                pinchFinger = -1;
                return; // No jump on the frame where a pinch becomes an orbit.
            }
            if (pinchFinger >= 0 && !FindActiveTouch(pinchFinger, out _))
            {
                pinchFinger = -1;
                return;
            }

            for (int i = 0; i < Input.touchCount; i++)
            {
                var t = Input.GetTouch(i);
                if (t.phase != TouchPhase.Began || !CanStartCameraGesture(t.position)) continue;
                if (orbitFinger < 0) orbitFinger = t.fingerId;
                else if (t.fingerId != orbitFinger && pinchFinger < 0 &&
                         FindActiveTouch(orbitFinger, out var first))
                {
                    pinchFinger = t.fingerId;
                    pinchSpacing = Mathf.Max(1f, Vector2.Distance(first.position, t.position));
                }
            }

            if (!FindActiveTouch(orbitFinger, out var primary)) return;
            if (FindActiveTouch(pinchFinger, out var secondary))
            {
                float spacing = Mathf.Max(1f, Vector2.Distance(primary.position, secondary.position));
                SetZoom(zoom * pinchSpacing / spacing);
                pinchSpacing = spacing;
            }
            else if (primary.phase == TouchPhase.Moved)
                Orbit(primary.deltaPosition);
        }

        private static bool FindActiveTouch(int id, out Touch result)
        {
            if (id >= 0)
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var t = Input.GetTouch(i);
                    if (t.fingerId == id && t.phase is not (TouchPhase.Ended or TouchPhase.Canceled))
                    {
                        result = t;
                        return true;
                    }
                }
            result = default;
            return false;
        }

        private bool CanStartCameraGesture(Vector2 point)
        {
            if (DraggingCard || !orbitCamera.pixelRect.Contains(point)) return false;
            float scale = Mathf.Min(Screen.width / 1120f, Screen.height / 730f);
            if (scale <= 0) return false;
            var guiPoint = new Vector2(point.x, Screen.height - point.y) / scale;
            float width = Screen.width / scale, height = Screen.height / scale;
            float left = (width - Mathf.Min(1150, width - 52)) * .5f;
            float wide = width - 2 * left;
            if (guiPoint.y >= height - 157 || CameraControlsRect(left, wide).Contains(guiPoint) ||
                FlatToggleRect(left, wide).Contains(guiPoint) || OverFlatPanel(guiPoint)) return false;
            for (int side = 0; side < 2; side++)
                if (SideControls(left + side * 115, height, side).Contains(guiPoint)) return false;
            return !TryTablePoint(point, out Vector3 world) || TableRowOf(world) < 0;
        }

        private void Orbit(Vector2 pixels)
        {
            if (pixels.sqrMagnitude < .0001f) return;
            float anglePerPixel = DegreesAcross / Mathf.Max(1, Mathf.Min(Screen.width, Screen.height));
            yaw = Mathf.Repeat(yaw - pixels.x * anglePerPixel + 180f, 360f) - 180f;
            pitch = Mathf.Clamp(pitch + pixels.y * anglePerPixel, MinPitch, MaxPitch);
            ApplyOrbit();
        }

        private void SetZoom(float size)
        {
            zoom = Mathf.Clamp(size, MinZoom, MaxZoom);
            ApplyOrbit();
        }

        private void ResetOrbit()
        {
            yaw = homeYaw;
            pitch = homePitch;
            zoom = homeZoom;
            ApplyOrbit();
        }

        private void ApplyOrbit()
        {
            float a = yaw * Mathf.Deg2Rad, b = pitch * Mathf.Deg2Rad;
            float horizontal = Mathf.Cos(b);
            var offset = new Vector3(Mathf.Sin(a) * horizontal, Mathf.Sin(b), Mathf.Cos(a) * horizontal);
            orbitCamera.transform.position = ArenaPivot + offset * orbitRadius;
            orbitCamera.transform.LookAt(ArenaPivot);
            orbitCamera.orthographicSize = zoom;
        }

        private static Rect CameraControlsRect(float left, float wide) => new(left + wide - 221, 80, 221, 40);

        private void DrawCameraControls(float left, float wide)
        {
            var r = CameraControlsRect(left, wide);
            if (Button(new Rect(r.x, r.y + 5, 39, 31), "−", Tile, Letter, true)) SetZoom(zoom * 1.17f);
            if (Button(new Rect(r.x + 44, r.y + 5, 39, 31), "+", Tile, Letter, true)) SetZoom(zoom / 1.17f);
            if (Button(new Rect(r.x + 88, r.y + 5, 133, 31), "Сбросить вид", Tile, Muted, true)) ResetOrbit();
        }

        private bool VerifyArenaCamera()
        {
            var camera = orbitCamera;
            Vector3 initial = camera.transform.position;
            float initialSize = camera.orthographicSize;
            var sameTrace = shadow;
            Orbit(new Vector2(90, -80));
            bool moved = Vector3.Distance(initial, camera.transform.position) > .5f;
            SetZoom(-100f);
            bool limits = Mathf.Approximately(camera.orthographicSize, MinZoom);
            SetZoom(100f);
            limits &= Mathf.Approximately(camera.orthographicSize, MaxZoom);
            Orbit(new Vector2(0, 100000));
            limits &= Mathf.Approximately(pitch, MaxPitch);
            Orbit(new Vector2(0, -100000));
            limits &= Mathf.Approximately(pitch, MinPitch);
            ResetOrbit();

            var block = BeveledBlock();
            var vertices = block.vertices;
            var indices = block.triangles;
            float bottomArea = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var b = vertices[indices[i + 1]];
                var c = vertices[indices[i + 2]];
                if (a.y == -.5f && b.y == -.5f && c.y == -.5f)
                    bottomArea += Vector3.Dot(Vector3.Cross(b - a, c - a), Vector3.down) * .5f;
            }
            return moved && limits && ReferenceEquals(sameTrace, shadow) &&
                   bottomArea > .8f && Vector3.Distance(initial, camera.transform.position) < .001f &&
                   Mathf.Approximately(initialSize, camera.orthographicSize) &&
                   !CanStartCameraGesture(new Vector2(Screen.width * .5f, 24));
        }
    }
}
