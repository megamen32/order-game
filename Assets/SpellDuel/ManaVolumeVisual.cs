using UnityEngine;

namespace SpellDuel
{
    // One closed, clipped visual volume, not a physical fluid. Every frame reuses the same
    // vertex/index storage; its upper cap follows the recorded mana response.
    internal sealed class ManaVolumeVisual
    {
        private const int Sides = 32;
        internal const float FillY = -.0275f;
        internal const float Slope = .035f * 10f / .445f;
        private const float Inset = .014f;
        private readonly Vector3[] vertices, normals;
        private readonly Vector2[] uv;
        private readonly float[] heights, radii;
        private readonly float[] meridianX=new float[Sides],meridianZ=new float[Sides];
        private readonly Vector3[] sideNormals;
        private readonly int sideCount, capStart, bottomStart;
        internal readonly Mesh Mesh;
        private Vector2 lastTilt = new(float.NaN, float.NaN);

        internal ManaVolumeVisual()
        {
            var profile = RoundGeometry.VialProfile;
            heights = new float[profile.Length];
            radii = new float[profile.Length];
            for (int i = 0; i < profile.Length; i++)
            {
                heights[i] = profile[i].x * ArenaSimulation.VialSize.y;
                radii[i] = profile[i].y * ArenaSimulation.VialSize.x - Inset;
            }
            heights[0] += .006f;
            sideNormals=new Vector3[profile.Length*Sides];
            for(int i=0;i<Sides;i++)
            {
                float angle=2f*Mathf.PI*i/Sides;
                meridianX[i]=Mathf.Cos(angle);
                meridianZ[i]=Mathf.Sin(angle);
                for(int ring=0;ring<profile.Length;ring++)
                {
                    int next=Mathf.Min(ring+1,profile.Length-1);
                    float slopeY=(radii[next]-radii[ring])/Mathf.Max(.001f,heights[next]-heights[ring]);
                    sideNormals[ring*Sides+i]=new Vector3(meridianX[i],-slopeY,meridianZ[i]).normalized;
                }
            }
            sideCount = profile.Length * Sides;
            capStart = sideCount;
            bottomStart = capStart + Sides + 1;
            vertices = new Vector3[bottomStart + Sides + 1];
            normals = new Vector3[vertices.Length];
            uv = new Vector2[vertices.Length];
            var triangles = new int[(profile.Length - 1) * Sides * 6 + Sides * 6];
            int t = 0;
            for (int ring = 0; ring < profile.Length - 1; ring++)
            for (int i = 0; i < Sides; i++)
            {
                int a = ring * Sides + i, b = ring * Sides + (i + 1) % Sides;
                int c = a + Sides, d = b + Sides;
                triangles[t++] = a; triangles[t++] = c; triangles[t++] = d;
                triangles[t++] = a; triangles[t++] = d; triangles[t++] = b;
            }
            for (int i = 0; i < Sides; i++)
            {
                int next = (i + 1) % Sides;
                triangles[t++] = capStart; triangles[t++] = capStart + 1 + next; triangles[t++] = capStart + 1 + i;
                triangles[t++] = bottomStart; triangles[t++] = bottomStart + 1 + i; triangles[t++] = bottomStart + 1 + next;
                uv[capStart + 1 + i] = new Vector2(1f, 1f);
                uv[bottomStart + 1 + i] = new Vector2(0f, 1f);
            }
            uv[capStart] = new Vector2(1f, 0f);
            Mesh = new Mesh { name = "Clipped mana volume" };
            Mesh.MarkDynamic();
            SetTilt(Vector2.zero);
            Mesh.uv = uv;
            Mesh.triangles = triangles;
            Mesh.bounds = new Bounds(Vector3.zero, new Vector3(.58f, .68f, .58f));
        }

        internal void SetTilt(Vector2 tilt)
        {
            if (lastTilt == tilt) return;
            lastTilt = tilt;
            Vector2 slope = tilt * Slope;
            Vector3 surfaceNormal = new Vector3(-slope.x, 1, -slope.y).normalized;
            vertices[capStart] = Vector3.up * FillY;
            normals[capStart] = surfaceNormal;
            vertices[bottomStart] = Vector3.up * heights[0];
            normals[bottomStart] = Vector3.down;
            for (int i = 0; i < Sides; i++)
            {
                float x = meridianX[i], z = meridianZ[i];
                float rise = slope.x * x + slope.y * z;
                // A vertical meridian intersects the plane once. Interpolate through the
                // actual adjacent profile rings so the cap cannot extend beyond the glass.
                int upper = 1;
                while (upper < heights.Length - 1 && heights[upper] <= FillY + rise * radii[upper]) upper++;
                int lower = upper - 1;
                float d0 = heights[lower] - FillY - rise * radii[lower];
                float d1 = heights[upper] - FillY - rise * radii[upper];
                float f = Mathf.Clamp01(-d0 / Mathf.Max(.000001f, d1 - d0));
                float radius = Mathf.Lerp(radii[lower], radii[upper], f);
                float height = FillY + rise * radius;
                var top = new Vector3(x * radius, height, z * radius);
                for (int ring = 0; ring < heights.Length; ring++)
                {
                    int k = ring * Sides + i;
                    vertices[k] = ring >= upper ? top :
                        new Vector3(x * radii[ring], heights[ring], z * radii[ring]);
                    normals[k]=sideNormals[Mathf.Min(ring,lower)*Sides+i];
                }
                vertices[capStart + 1 + i] = top;
                normals[capStart + 1 + i] = surfaceNormal;
                vertices[bottomStart + 1 + i] = new Vector3(x * radii[0], heights[0], z * radii[0]);
                normals[bottomStart + 1 + i] = Vector3.down;
            }
            Mesh.SetVertices(vertices);
            Mesh.SetNormals(normals);
        }

        internal bool VerifyTilt(Vector2 tilt)
        {
            SetTilt(tilt);
            float maxRadius = 0;
            foreach (float radius in radii) maxRadius = Mathf.Max(maxRadius, radius);
            for (int i = 0; i < vertices.Length; i++)
            {
                var p = vertices[i];
                float plane = FillY + Slope * Vector2.Dot(tilt, new Vector2(p.x, p.z));
                if (p.y > plane + .0001f || p.y < heights[0] - .0001f) return false;
                int upper = 1;
                while (upper < heights.Length - 1 && heights[upper] < p.y) upper++;
                int lower = upper - 1;
                float r = Mathf.Lerp(radii[lower], radii[upper],
                    Mathf.InverseLerp(heights[lower], heights[upper], p.y));
                if (new Vector2(p.x, p.z).magnitude > r + .001f ||
                    new Vector2(p.x, p.z).magnitude > maxRadius + .001f) return false;
                if (i >= capStart && i < bottomStart && Mathf.Abs(p.y - plane) > .0001f) return false;
            }
            return true;
        }
    }
}
