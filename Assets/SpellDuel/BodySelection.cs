using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool bodyClickPending, selectedFromFragment;
        private Vector2 bodyClickStart;
        private int bodyClickId, bodyClickFrame;
        private readonly Dictionary<Mesh, (Vector3[] Vertices, int[] Triangles)> pickingMeshes = new();

        internal static (int Side, int Slot) CreatorLaneKey(int bodyId)
        {
            int root = SpellModel.RootId(bodyId);
            return (SpellModel.IsLeftObject(root) ? 0 : 1, root / 2);
        }

        private bool TryCreatorForBody(int bodyId, out int target, out int creator)
        {
            target = creator = -1;
            if (bodyId < 0) return false;
            var key = CreatorLaneKey(bodyId);
            foreach (int candidate in sideLanes[key.Side])
            {
                if (laneSlots[candidate] != key.Slot) continue;
                int found = cards[candidate].FindIndex(card => SpellFunctions.ContainsCreator(card));
                if (found < 0) return false;
                target = candidate; creator = found;
                return true;
            }
            return false;
        }

        private bool TryBodyPointerHit(Vector2 pointer, out int body)
        {
            body = -1;
            if (cast != null || orbitCamera == null || DraggingCard || gizmoDragging || gizmoPointerOwned ||
                parameterTextFocused || !orbitCamera.pixelRect.Contains(pointer) || TryGizmoHit(pointer, out _, out _))
                return false;
            float scale = HudScale;
            if (scale <= 0) return false;
            Vector2 gui = new(pointer.x / scale, (Screen.height - pointer.y) / scale);
            float width = Screen.width / scale, height = Screen.height / scale;
            float left = HudHorizontalMargin(width), wide = width - 2 * left;
            if((cardLayoutGesture!=0||inspectorDragging)||OverCardUI(gui,width,left,wide,height)||OverAimControls(gui,left)||
                OverReplaySpeed(gui,left,wide,height)||OverHistoryControls(gui,left)||CameraControlsRect(left,wide).Contains(gui)||
                FlatToggleRect(left,wide).Contains(gui))return false;
            return TryRenderedBodyHit(orbitCamera.ScreenPointToRay(pointer), out body) &&
                TryCreatorForBody(body,out int target,out _) && CanEditLane(target);
        }

        private bool TryRenderedBodyHit(Ray ray, out int body)
        {
            body = -1;
            // Do not pick through the actual opaque table, even when an object is below it.
            var tabletop = new Bounds(Point(ArenaSimulation.FloorCenter), Point(ArenaSimulation.FloorSize));
            float best = tabletop.IntersectRay(ray, out float tableDistance) ? tableDistance : float.PositiveInfinity;
            foreach (int id in visibleBodies)
            {
                if (!cubes.TryGetValue(id, out var model) || !model.activeSelf || !TryCreatorForBody(id, out _, out _))
                    continue;
                if (TryMeshHit(ray, model, drawnShapes[id].Shape, out float hit) && hit < best)
                {
                    best = hit;
                    body = id;
                }
            }
            return body >= 0;
        }

        private bool TryMeshHit(Ray world, GameObject model, BodyShape shape, out float distance)
        {
            distance = float.PositiveInfinity;
            var mesh = model.GetComponent<MeshFilter>().sharedMesh;
            if (mesh == null) return false;
            var inverse = model.transform.worldToLocalMatrix;
            Vector3 origin = inverse.MultiplyPoint3x4(world.origin);
            Vector3 direction = inverse.MultiplyVector(world.direction);
            if (direction.sqrMagnitude < 1e-8f) return false;

            // Built-in meshes may be non-readable in a player. The sphere fallback is
            // an exact ellipsoid in normalized local coordinates; custom cut/box meshes
            // are readable and picked triangle-by-triangle.
            if (!mesh.isReadable)
            {
                if (shape == BodyShape.Sphere)
                {
                    float a = Vector3.Dot(direction, direction);
                    float b = Vector3.Dot(origin, direction);
                    float c = origin.sqrMagnitude - .25f;
                    float disc = b * b - a * c;
                    if (disc < 0) return false;
                    distance = (-b - Mathf.Sqrt(disc)) / a;
                    if (distance < 0) distance = (-b + Mathf.Sqrt(disc)) / a;
                    return distance >= 0;
                }
                var local = new Ray(origin, direction.normalized);
                if (!mesh.bounds.IntersectRay(local, out float localDistance)) return false;
                distance = localDistance / direction.magnitude;
                return true;
            }
            if (!pickingMeshes.TryGetValue(mesh, out var geometry))
            {
                geometry = (mesh.vertices, mesh.triangles);
                pickingMeshes.Add(mesh, geometry);
            }
            var vertices = geometry.Vertices; var triangles = geometry.Triangles;
            if (!mesh.bounds.IntersectRay(new Ray(origin, direction.normalized))) return false;
            for (int i = 0; i < triangles.Length; i += 3)
                if (RayTriangle(origin, direction, vertices[triangles[i]], vertices[triangles[i + 1]],
                    vertices[triangles[i + 2]], out float t) && t < distance) distance = t;
            return !float.IsPositiveInfinity(distance);
        }

        private static bool RayTriangle(Vector3 origin, Vector3 direction,
            Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0;
            Vector3 ab = b - a, ac = c - a, p = Vector3.Cross(direction, ac);
            float determinant = Vector3.Dot(ab, p);
            if (Mathf.Abs(determinant) < 1e-7f) return false;
            float inverse = 1f / determinant;
            Vector3 s = origin - a;
            float u = Vector3.Dot(s, p) * inverse;
            if (u < 0 || u > 1) return false;
            Vector3 q = Vector3.Cross(s, ab);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0 || u + v > 1) return false;
            t = Vector3.Dot(ac, q) * inverse;
            return t >= 0;
        }

        private void UpdateBodySelection()
        {
            if(Input.touchCount>1||cameraMultiTouch){bodyClickPending=false;return;}
            if(linkPickMode)
            {
                bodyClickPending=false;
                if(!Application.isFocused||!SelectedCard||cards[lane][selected].Kind!=CardKind.Link||Input.GetKeyDown(KeyCode.Escape))
                {linkPickMode=false;return;}
                if(Input.GetMouseButtonDown(0)&&TryBodyPointerHit(Input.mousePosition,out int picked))
                {
                    gizmoPointerOwned=true;
                    TryChooseLinkBody(picked);
                }
                return;
            }
            if (!Application.isFocused || replayScrubbing || pauseTimelineDragging || loopDragBound!=0 || cast != null || gizmoDragging || gizmoPointerOwned || DraggingCard)
            {
                bodyClickPending = false;
                return;
            }
            Vector2 pointer = Input.mousePosition;
            if (Input.GetMouseButtonDown(0) && TryBodyPointerHit(pointer, out int body))
            {
                bodyClickPending = true;
                bodyClickStart = pointer;
                bodyClickId = body;
                bodyClickFrame = Mathf.Max(0, renderedFrame);
            }
            if (!bodyClickPending) return;
            float threshold = Mathf.Max(5f, HudScale * 6f);
            if ((pointer - bodyClickStart).sqrMagnitude > threshold * threshold)
                bodyClickPending = false;
            else if (Input.GetMouseButtonUp(0))
            {
                bodyClickPending = false;
                if (!TryCreatorForBody(bodyClickId, out int target, out int creator) || !CanEditLane(target)) return;
                lane = target; selected = creator;
                EnsureFlatCardVisible(lane,selected);
                selectedFromFragment = bodyClickId != SpellModel.RootId(bodyClickId);
                ResetParameterEditor();
                SeekReplay(bodyClickFrame / (float)ArenaSimulation.TickRate);
            }
        }

        internal bool VerifyTransparentRows(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            if(cards[0].Count==0)cards[0].Add(new Card(CardKind.CreateCube));
            selected=-1;showFlatCards=true;
            float width=Screen.width/HudScale;
            var row=FlatRowRect(width,0);
            Vector2 blank=new(row.x+2,row.center.y),card=FlatCardRect(row,cards[0].Count,0).center;
            if(OverFlatControl(blank)||!TryFlatInsertion(blank,out _,out _)||!OverFlatControl(card))return false;
            void PlaceAt(Vector2 point)
            {
                Ray ray=camera.ScreenPointToRay(HudToScreen(point));
                Vector3 place=ray.GetPoint(3f);
                RenderFrame(new RoundTrace(new[]{new[]{new BodyState(0,new Unity.Mathematics.float3(place.x,place.y,place.z),
                    Unity.Mathematics.float3.zero,Unity.Mathematics.quaternion.identity)}},0),0,0);
            }
            PlaceAt(blank);
            if(!TryRenderedBodyHit(camera.ScreenPointToRay(HudToScreen(blank)),out int id)||id!=0||
                !TryBodyPointerHit(HudToScreen(blank),out id)||id!=0||!CanStartCameraGesture(HudToScreen(blank)))
                return false;
            PlaceAt(card);
            bool blocks=TryRenderedBodyHit(camera.ScreenPointToRay(HudToScreen(card)),out id)&&id==0&&
                !TryBodyPointerHit(HudToScreen(card),out _)&&!CanStartCameraGesture(HudToScreen(card));
            var original=CurrentReplay;
            cardPanelScale[0]=.75f;cardPanelShift[0]=new Vector2(.1f,-.15f);
            var moved=FlatRowRect(width,0);
            var newCard=FlatCardRect(moved,cards[0].Count,0).center;
            bool transformed=moved!=row&&TryFlatCard(newCard,out int target,out int index)&&target==0&&index==0&&
                TryFlatInsertion(new Vector2(moved.x+2,moved.center.y),out target,out _)&&target==0&&ReferenceEquals(original,CurrentReplay);
            cardPanelScale[0]=1;cardPanelShift[0]=Vector2.zero;
            return blocks&&transformed;
        }

        internal bool VerifyBodyPicking(Camera camera)
        {
            if (orbitCamera == null) PrepareArenaCamera(camera);
            if (!cubes.TryGetValue(0, out var model) || !cubes.TryGetValue(1, out var other)) return false;
            if (!TryCreatorForBody(1 | (2 << 22), out int fragmentLane, out int fragmentCard) ||
                fragmentLane != 1 || fragmentCard != 0) return false;
            foreach (var actor in new[] { (Id: 0, Model: model), (Id: 1, Model: other) })
            {
                var point = camera.WorldToScreenPoint(actor.Model.transform.position);
                if (!TryRenderedBodyHit(camera.ScreenPointToRay(point), out int actual) || actual != actor.Id)
                    return false;
            }
            if (TryCreatorForBody(SpellModel.VialId(-1), out _, out _)) return false;
            var original = model.transform.position;
            var otherOriginal = other.transform.position;
            var frame = new[]
            {
                new BodyState(0, new Unity.Mathematics.float3(original.x, original.y, original.z),
                    Unity.Mathematics.float3.zero, Unity.Mathematics.quaternion.identity),
                new BodyState(1, new Unity.Mathematics.float3(otherOriginal.x, otherOriginal.y, otherOriginal.z),
                    Unity.Mathematics.float3.zero, Unity.Mathematics.quaternion.identity)
            };
            var delta = new Vector3(.3f, .2f, -.1f);
            MovePreviewModels(frame, 0, delta);
            bool preview = Vector3.Distance(model.transform.position, original + delta) < .001f &&
                Vector3.Distance(other.transform.position, otherOriginal) < .001f &&
                Vector3.Distance(Point(frame[0].Position), original) < .001f;
            MovePreviewModels(frame, 0, Vector3.zero);
            return preview && Vector3.Distance(model.transform.position, original) < .001f;
        }
    }
}
