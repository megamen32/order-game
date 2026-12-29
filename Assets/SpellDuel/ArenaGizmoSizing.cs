using UnityEngine;

namespace SpellDuel
{
    // Visual geometry only. World parameters, drag displacement and saved
    // values are independent of these projected handle sizes.
    internal static class ArenaGizmoSizing
    {
        internal const float MinHandlePixels = 44f;
        internal const float HeadPixels = 14f, ShaftPixels = 4f, RingStrokePixels = 2.5f, MarkerPixels = 18f;

        internal static float RequiredLengthPixels(Camera camera)
        {
            if (camera == null) return MinHandlePixels;
            var rect = camera.pixelRect;
            return Mathf.Max(MinHandlePixels, Mathf.Min(70f, Mathf.Min(rect.width, rect.height) * .06f));
        }

        internal static bool Project(Camera camera, Vector3 point, out Vector3 screen, bool inViewport = false)
        {
            screen = default;
            if (camera == null || camera.pixelRect.width <= 0 || camera.pixelRect.height <= 0) return false;
            screen = camera.WorldToScreenPoint(point);
            return float.IsFinite(screen.x) && float.IsFinite(screen.y) && float.IsFinite(screen.z) &&
                screen.z > camera.nearClipPlane && screen.z < camera.farClipPlane &&
                (!inViewport || camera.pixelRect.Contains(screen));
        }

        // ScreenToWorldPoint at the actual depth incorporates camera FOV,
        // projection, viewport and aspect ratio without a global zoom guess.
        internal static float WorldUnitsForPixels(Camera camera, Vector3 point, float pixels)
        {
            if (pixels <= 0 || !Project(camera, point, out var screen)) return 0f;
            var right = camera.ScreenToWorldPoint(screen + Vector3.right * pixels);
            var up = camera.ScreenToWorldPoint(screen + Vector3.up * pixels);
            float units = Mathf.Max(Vector3.Distance(point, right), Vector3.Distance(point, up));
            return float.IsFinite(units) ? units : 0f;
        }

        private static float ProjectedLength(Camera camera, Vector3 origin, Vector3 direction, float length)
        {
            if (!Project(camera, origin, out var start) ||
                !Project(camera, origin + direction * length, out var end)) return -1f;
            return Vector2.Distance(start, end);
        }

        internal static float AxisLength(Camera camera, Vector3 origin, Vector3 axis, float baseline)
        {
            if (baseline <= 0 || !Project(camera, origin, out _, true) || axis.sqrMagnitude < 1e-8f) return 0f;
            axis.Normalize();
            float initialPixels = ProjectedLength(camera, origin, axis, baseline);
            if (initialPixels < 0f) return 0f;
            float targetPixels = RequiredLengthPixels(camera);
            if (initialPixels >= targetPixels) return baseline;
            // An almost view-parallel axis cannot be made readable by making
            // it metres long. Keep original geometry and a readable head.
            float worldPerPixel = WorldUnitsForPixels(camera, origin, 1f);
            if (worldPerPixel <= 0 || initialPixels * worldPerPixel / baseline < .15f) return baseline;

            float limit = Mathf.Max(baseline, Mathf.Min(8f, baseline * 6f));
            float low = baseline, high = baseline;
            // Find a valid projected upper bound; never grow through the near
            // or far plane, even under perspective projection.
            while (high < limit)
            {
                float candidate = Mathf.Min(limit, high * 1.5f);
                if (candidate <= high) break;
                float pixels = ProjectedLength(camera, origin, axis, candidate);
                if (pixels < 0f)
                {
                    float valid = high, invalid = candidate;
                    for (int i = 0; i < 10; i++)
                    {
                        float mid = (valid + invalid) * .5f;
                        if (ProjectedLength(camera, origin, axis, mid) < 0f) invalid = mid;
                        else valid = mid;
                    }
                    high = valid;
                    break;
                }
                high = candidate;
                if (pixels >= targetPixels) break;
            }
            if (ProjectedLength(camera, origin, axis, high) < targetPixels) return high;
            for (int i = 0; i < 12; i++)
            {
                float mid = (low + high) * .5f;
                if (ProjectedLength(camera, origin, axis, mid) >= targetPixels) high = mid;
                else low = mid;
            }
            return high;
        }

        internal static float RingRadius(Camera camera, Vector3 origin, Vector3 u, Vector3 v, float baseline)
        {
            if (!Project(camera, origin, out var screen, true)) return 0f;
            // Edge-on rings have one collapsed dimension. Size the visible
            // radial extent, not the impossible minimum over every azimuth.
            Vector3 best = u;
            float longest = -1f;
            void Consider(Vector3 direction)
            {
                float length = ProjectedLength(camera, origin, direction, baseline);
                if (length > longest) { longest = length; best = direction; }
            }
            Consider(u); Consider(-u); Consider(v); Consider(-v);
            if (longest < 0f) return 0f;
            float radius = AxisLength(camera, origin, best, baseline);
            var forward = camera.transform.forward;
            float depthFactor = Mathf.Sqrt(Mathf.Pow(Vector3.Dot(u, forward), 2f) + Mathf.Pow(Vector3.Dot(v, forward), 2f));
            if (depthFactor > 1e-5f)
            {
                float depthRoom = Mathf.Min(screen.z - camera.nearClipPlane, camera.farClipPlane - screen.z);
                radius = Mathf.Min(radius, depthRoom * .98f / depthFactor);
            }
            return Mathf.Max(0f, radius);
        }

        internal static float Diameter(Camera camera, Vector3 point, float baseline, float pixels, float limit)
        {
            if (!Project(camera, point, out _)) return baseline;
            return Mathf.Max(baseline, Mathf.Min(Mathf.Max(baseline, limit), WorldUnitsForPixels(camera, point, pixels)));
        }

        internal static float WaveDiameter(Camera camera, Vector3 point, float baseline) =>
            Diameter(camera, point, baseline, MarkerPixels, Mathf.Min(2.4f, baseline * 8f));

        // Disposable Camera and render textures, no player scene, saved state
        // or actual rendered frames. Editor smoke calls this on the merged build.
        internal static bool VerifyProjectionSamples()
        {
            var obj = new GameObject("Synthetic gizmo projection");
            var camera = obj.AddComponent<Camera>(); camera.enabled = false;
            RenderTexture texture = null;
            try
            {
                camera.nearClipPlane = .1f; camera.farClipPlane = 100f;
                foreach (var size in new[] { new Vector2Int(640, 360), new Vector2Int(1280, 720) })
                {
                    if (texture != null) { camera.targetTexture = null; Object.DestroyImmediate(texture); }
                    texture = new RenderTexture(size.x, size.y, 16);
                    camera.targetTexture = texture; camera.rect = new Rect(0, 0, 1, 1);
                    foreach (bool orthographic in new[] { true, false })
                    foreach (float distance in new[] { 8f, 30f })
                    {
                        camera.orthographic = orthographic;
                        camera.orthographicSize = distance < 10 ? 1.65f : 8.5f;
                        camera.fieldOfView = 60f;
                        camera.transform.position = new Vector3(9, 7, -12).normalized * distance;
                        camera.transform.LookAt(Vector3.zero);
                        if (!Project(camera, Vector3.zero, out _, true)) return false;
                        foreach (var axis in new[] { Vector3.right, Vector3.up, Vector3.forward })
                        {
                            float baseline = 1.8f;
                            float initial = ProjectedLength(camera, Vector3.zero, axis, baseline);
                            float length = AxisLength(camera, Vector3.zero, axis, baseline);
                            if (length < baseline || length > 8f ||
                                ProjectedLength(camera, Vector3.zero, axis, length) + .5f < RequiredLengthPixels(camera)) return false;
                            if (initial >= RequiredLengthPixels(camera) && length != baseline) return false;
                        }
                        float radius = RingRadius(camera, Vector3.zero, Vector3.right, Vector3.up, 2.304f);
                        float maximum = 0f;
                        for (int i = 0; i < 32; i++)
                        {
                            float a = i * Mathf.PI * 2f / 32f;
                            maximum = Mathf.Max(maximum, ProjectedLength(camera, Vector3.zero,
                                Vector3.right * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a), radius));
                        }
                        if (maximum + .5f < RequiredLengthPixels(camera)) return false;
                        float marker = WaveDiameter(camera, Vector3.zero, .24f);
                        if (ProjectedLength(camera, Vector3.zero, camera.transform.right, marker) + .5f < MarkerPixels) return false;
                        var behind = camera.transform.position - camera.transform.forward;
                        var offscreen = camera.ViewportToWorldPoint(new Vector3(1.4f, 1.4f, 5f));
                        if (AxisLength(camera, behind, Vector3.right, 1f) != 0f ||
                            AxisLength(camera, offscreen, Vector3.right, 1f) != 0f) return false;
                        float degenerate = AxisLength(camera, Vector3.zero, camera.transform.forward, 1f);
                        if (degenerate > 1.01f) return false;
                    }
                }
                return true;
            }
            finally
            {
                camera.targetTexture = null;
                if (texture != null) Object.DestroyImmediate(texture);
                Object.DestroyImmediate(obj);
            }
        }
    }
}
