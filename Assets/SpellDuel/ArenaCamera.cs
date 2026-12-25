using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private static readonly Vector3 ArenaPivot = new(0, .45f, .48f);
        private Vector3 arenaPivot=ArenaPivot;
        private const float MinPitch = 4f, MaxPitch = 83f;
        private const float MinZoom = 1.65f, MaxZoom = 8.5f;
        private const float DegreesAcross = 190f;
        private const float PerspectiveFov = 38f;
        private Camera orbitCamera;
        private float yaw, pitch, zoom, homeYaw, homePitch, homeZoom, orbitRadius;
        private int orbitFinger = -1, pinchFinger = -1;
        private float pinchSpacing;
        private Vector2 pinchCenter;
        private bool cameraMultiTouch;
        private bool mouseOrbit, touchWasActive;
        private Vector2 lastMouse;

        private void PrepareArenaCamera(Camera camera)
        {
            orbitCamera = camera;
            Vector3 offset = camera.transform.position - arenaPivot;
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
            cameraMultiTouch=false;
            if (touchWasActive)
            {
                touchWasActive = false;
                mouseOrbit = false;
                return;
            }

            if(Application.isFocused&&!MenuIsOpen&&!DraggingCard&&!gizmoDragging&&!scalarDragging&&
                !onlineAiInviteOpen&&!functionTextFocused&&!parameterTextFocused&&!presetTextFocused&&!replaySpeedTextFocused&&!linkPickMode&&!replayScrubbing&&!gizmoPointerOwned&&scrollDragLane<0&&cardLayoutGesture==0&&!inspectorDragging&&string.IsNullOrEmpty(Input.compositionString))
            {
                var input=new Vector2((Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0),
                    (Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0));
                if(input.sqrMagnitude>0)PanCamera(input,Time.unscaledDeltaTime);
                int turn=(Input.GetKey(KeyCode.E)?1:0)-(Input.GetKey(KeyCode.Q)?1:0);
                if(turn!=0&&!mouseOrbit)
                {yaw+=KeyboardYawDelta(turn,Time.unscaledDeltaTime);ApplyOrbit();}
            }
            Vector2 point = Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                mouseOrbit = CanStartCameraGesture(point);
                lastMouse = point;
            }
            if (mouseOrbit && Input.GetMouseButton(0) && !bodyClickPending)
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
                    pinchCenter=(first.position+t.position)*.5f;
                    cameraMultiTouch=true;bodyClickPending=false;
                }
            }

            if (!FindActiveTouch(orbitFinger, out var primary)) return;
            if (FindActiveTouch(pinchFinger, out var secondary))
            {
                float spacing = Mathf.Max(1f, Vector2.Distance(primary.position, secondary.position));
                var center=(primary.position+secondary.position)*.5f;
                var delta=TouchGroundPanDelta(center-pinchCenter,yaw,zoom,orbitCamera.pixelRect.height);
                TranslateCamera(delta);
                SetZoom(zoom * pinchSpacing / spacing);
                pinchSpacing = spacing;pinchCenter=center;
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
            if (DraggingCard || gizmoDragging || gizmoPointerOwned || parameterTextFocused || TryGizmoHit(point, out _, out _) ||
                !orbitCamera.pixelRect.Contains(point)) return false;
            float scale = Mathf.Min(Screen.width / 1120f, Screen.height / 730f);
            if (scale <= 0) return false;
            var guiPoint = new Vector2(point.x, Screen.height - point.y) / scale;
            float width = Screen.width / scale, height = Screen.height / scale;
            float left = HudHorizontalMargin(width);
            float wide = width - 2 * left;
            if((cardLayoutGesture!=0||inspectorDragging)||OverCardUI(guiPoint,width,left,wide,height)||
                OverHistoryControls(guiPoint,left)||CameraControlsRect(left,wide).Contains(guiPoint)||FlatToggleRect(left,wide).Contains(guiPoint)||
                OverReplaySpeed(guiPoint,left,wide,height)||OverAimControls(guiPoint,left))return false;
            return true; // Tabletop cards are decorative and never capture camera gestures.
        }

        internal static float KeyboardYawDelta(int direction,float dt)=>
            Mathf.Clamp(direction,-1,1)*65f*Mathf.Clamp(dt,0,.05f);

        internal static Vector3 GroundPanDelta(Vector2 input,float yawDegrees,float size,float dt)
        {
            input=Vector2.ClampMagnitude(input,1);
            float a=yawDegrees*Mathf.Deg2Rad;
            var forward=new Vector3(-Mathf.Sin(a),0,-Mathf.Cos(a));
            var right=Vector3.Cross(Vector3.up,forward);
            return (right*input.x+forward*input.y)*Mathf.Max(.5f,size)*.95f*Mathf.Clamp(dt,0,.05f);
        }

        internal static Vector3 TouchGroundPanDelta(Vector2 pixels,float yawDegrees,float size,float viewportHeight)
        {
            float a=yawDegrees*Mathf.Deg2Rad;
            var forward=new Vector3(-Mathf.Sin(a),0,-Mathf.Cos(a));
            var right=Vector3.Cross(Vector3.up,forward);
            // Grab the scene: move the camera opposite the two-finger motion.
            return -(right*pixels.x+forward*pixels.y)*2f*Mathf.Max(.5f,size)/Mathf.Max(1f,viewportHeight);
        }

        private void PanCamera(Vector2 input,float dt)=>TranslateCamera(GroundPanDelta(input,yaw,zoom,dt));
        private void TranslateCamera(Vector3 delta)
        {
            arenaPivot+=delta;
            var room=ArenaSimulation.LowerFloorSize;
            arenaPivot.x=Mathf.Clamp(arenaPivot.x,-room.x*.5f+1,room.x*.5f-1);
            arenaPivot.z=Mathf.Clamp(arenaPivot.z,ArenaSimulation.LowerFloorCenter.z-room.z*.5f+1,
                ArenaSimulation.LowerFloorCenter.z+room.z*.5f-1);
            ApplyOrbit();
        }

        internal bool VerifyCameraPan(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            bool original=camera.orthographic;
            bool valid=true;
            var originalTrace=shadow;
            for(int mode=0;mode<2;mode++)
            {
                if(camera.orthographic!=(mode==0))ToggleProjection();
                ResetOrbit();
                Vector3 prior=camera.transform.position,priorPivot=arenaPivot;
                Quaternion rotation=camera.transform.rotation;float size=zoom;
                Vector3 delta=GroundPanDelta(new Vector2(1,1),yaw,zoom,.05f);
                PanCamera(new Vector2(1,1),.05f);
                valid&=Vector3.Distance(arenaPivot-priorPivot,delta)<.001f&&
                    Vector3.Distance(camera.transform.position-prior,delta)<.002f&&
                    Quaternion.Angle(rotation,camera.transform.rotation)<.05f&&
                    Mathf.Approximately(size,zoom)&&ReferenceEquals(shadow,originalTrace);
                ResetOrbit();
                valid&=Vector3.Distance(arenaPivot,ArenaPivot)<.001f;
            }
            if(camera.orthographic!=original)ToggleProjection();
            return valid;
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
            arenaPivot=ArenaPivot;
            ApplyOrbit();
        }

        private void ApplyOrbit()
        {
            float a = yaw * Mathf.Deg2Rad, b = pitch * Mathf.Deg2Rad;
            float horizontal = Mathf.Cos(b);
            var offset = new Vector3(Mathf.Sin(a) * horizontal, Mathf.Sin(b), Mathf.Cos(a) * horizontal);
            float distance = orbitCamera.orthographic ? orbitRadius : PerspectiveDistance(zoom);
            orbitCamera.transform.position = arenaPivot + offset * distance;
            orbitCamera.transform.LookAt(arenaPivot);
            orbitCamera.orthographicSize = zoom;
            orbitCamera.fieldOfView = PerspectiveFov;
        }

        internal static float PerspectiveDistance(float size) =>
            size / Mathf.Tan(PerspectiveFov * .5f * Mathf.Deg2Rad);

        private void ToggleProjection()
        {
            if (orbitCamera == null) return;
            orbitCamera.orthographic = !orbitCamera.orthographic;
            ApplyOrbit();
        }

        // Projection does not alter the recorded match; only camera-space size and rays.
        internal bool VerifyProjectionSwitch(Camera camera, bool leavePerspective = false)
        {
            if (orbitCamera == null) PrepareArenaCamera(camera);
            bool original = camera.orthographic;
            if (!camera.orthographic) ToggleProjection();
            float size = zoom;
            Vector3 direction = (camera.transform.position - arenaPivot).normalized;
            var shadowBefore = shadow;
            var point = arenaPivot + camera.transform.up;
            float orthoView = camera.WorldToViewportPoint(point).y;
            ToggleProjection();
            bool valid = !camera.orthographic && Mathf.Approximately(camera.fieldOfView, PerspectiveFov) &&
                Mathf.Abs(Vector3.Distance(camera.transform.position, arenaPivot) - PerspectiveDistance(size)) < .001f &&
                Vector3.Distance(direction, (camera.transform.position - arenaPivot).normalized) < .001f &&
                Mathf.Abs(camera.WorldToViewportPoint(point).y - orthoView) < .001f;
            var table = new Vector3(.3f, TableCardY, .5f);
            var view = camera.WorldToViewportPoint(table);
            var ray = camera.ViewportPointToRay(view);
            var plane = new Plane(Vector3.up, table);
            valid &= plane.Raycast(ray, out float distance) && Vector3.Distance(ray.GetPoint(distance), table) < .002f;
            SetZoom(size * .8f);
            valid &= Mathf.Abs(Vector3.Distance(camera.transform.position, arenaPivot) - PerspectiveDistance(zoom)) < .001f;
            SetZoom(size);
            ToggleProjection();
            valid &= camera.orthographic && Mathf.Abs(camera.orthographicSize - size) < .001f &&
                Vector3.Distance(direction, (camera.transform.position - arenaPivot).normalized) < .001f &&
                ReferenceEquals(shadowBefore, shadow);
            if (leavePerspective || !original) ToggleProjection();
            return valid;
        }

        internal static Rect CameraControlsRect(float left, float wide) => new(left + wide - 198, 29, 198, 32);

        internal static Rect CameraControlButton(float left, float wide, int index)
        {
            var r = CameraControlsRect(left, wide);
            switch (index)
            {
                case 0: return new Rect(r.x, r.y, 32, r.height);
                case 1: return new Rect(r.x + 36, r.y, 32, r.height);
                case 2: return new Rect(r.x + 72, r.y, 32, r.height);
                case 3: return new Rect(r.x + 108, r.y, 54, r.height);
                default: return new Rect(r.xMax - 32, r.y, 32, r.height);
            }
        }

        private bool CompactCameraButton(Rect r, string label, string tip, Color fill, Color ink, bool enabled = true)
        {
            RequestHudTooltip(r, tip);
            return Button(r, label, fill, ink, enabled);
        }

        private void DrawCameraControls(float left, float wide)
        {
            if (CompactCameraButton(CameraControlButton(left, wide, 0), "−", "Отдалить", Tile, Letter)) SetZoom(zoom * 1.17f);
            if (CompactCameraButton(CameraControlButton(left, wide, 1), "+", "Приблизить", Tile, Letter)) SetZoom(zoom / 1.17f);
            if (CompactCameraButton(CameraControlButton(left, wide, 2), "↺", "Сбросить вид и сдвиг · WASD", Tile, Muted)) ResetOrbit();
            bool ortho = orbitCamera == null || orbitCamera.orthographic;
            if (CompactCameraButton(CameraControlButton(left, wide, 3), ortho ? "ОРТО" : "ПЕРСП",
                ortho ? "Переключить на перспективу" : "Переключить на ортографию",
                ortho ? Tile : new Color(.40f,.28f,.13f), ortho ? Letter : Gold)) ToggleProjection();
            var visibility = FlatToggleRect(left, wide);
            RequestHudTooltip(visibility, showFlatCards ? "Скрыть раскладку" : "Показать раскладку");
            Color eye = showFlatCards ? Gold : Muted;
            Panel(visibility, showFlatCards ? new Color(.26f,.19f,.10f) : Tile, eye * .55f);
            if (Event.current.type == EventType.Repaint) DrawEye(visibility.center, eye, !showFlatCards);
            if (!DraggingCard && GUI.Button(visibility, GUIContent.none, GUIStyle.none)) showFlatCards = !showFlatCards;
        }

        private static void DrawEye(Vector2 center, Color color, bool crossed)
        {
            var a = center + new Vector2(-9, 0);
            var b = center + new Vector2(-4, -4);
            var c = center + new Vector2(4, -4);
            var d = center + new Vector2(9, 0);
            var e = center + new Vector2(4, 4);
            var f = center + new Vector2(-4, 4);
            EyeLine(a, b, color); EyeLine(b, c, color); EyeLine(c, d, color);
            EyeLine(d, e, color); EyeLine(e, f, color); EyeLine(f, a, color);
            Fill(new Rect(center.x - 2, center.y - 2, 4, 4), color);
            if (crossed) EyeLine(center + new Vector2(-9, 7), center + new Vector2(9, -7), color);
        }

        private static void EyeLine(Vector2 a, Vector2 b, Color color)
        {
            var saved = GUI.matrix;
            Vector2 delta = b - a;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - .8f, delta.magnitude, 1.6f), color);
            GUI.matrix = saved;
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
            bool projection = VerifyProjectionSwitch(camera);
            return moved && limits && projection && ReferenceEquals(sameTrace, shadow) &&
                   bottomArea > .8f && Vector3.Distance(initial, camera.transform.position) < .001f &&
                   Mathf.Approximately(initialSize, camera.orthographicSize) &&
                   !CanStartCameraGesture(new Vector2(Screen.width * .5f, 24));
        }
    }
}
