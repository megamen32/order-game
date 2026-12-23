using System.Collections.Generic;
using Unity.Mathematics;

namespace SpellDuel
{
    internal static class RoundGeometry
    {
        private const int Resolution = 5;
        // The same normalized, lathed profile drives the displayed glass and its collider.
        internal static readonly float2[] VialProfile =
        {
            new(-.5f,.20f), new(-.485f,.34f), new(-.40f,.44f), new(-.28f,.47f),
            new(.15f,.47f), new(.29f,.43f), new(.365f,.29f), new(.47f,.19f), new(.5f,.19f)
        };


        public static (float3[] vertices, int[] faces) SphereSection(int cutAxes, int positiveCuts, bool cap = true)
        {
            var vertices = new List<float3>();
            var faces = new List<int>();
            for (int octant = 0; octant < 8; octant++)
            {
                if ((octant & cutAxes) != (positiveCuts & cutAxes)) continue;
                var sign = new float3((octant & 1) != 0 ? 1 : -1,
                    (octant & 2) != 0 ? 1 : -1, (octant & 4) != 0 ? 1 : -1);
                var grid = new int[Resolution + 1, Resolution + 1];
                for (int i = 0; i <= Resolution; i++)
                for (int j = 0; j <= Resolution - i; j++)
                {
                    grid[i, j] = vertices.Count;
                    float3 p = new float3(i, j, Resolution - i - j);
                    vertices.Add(math.normalize(p) * sign * .5f);
                }

                for (int i = 0; i < Resolution; i++)
                for (int j = 0; j < Resolution - i; j++)
                {
                    Add(grid[i, j], grid[i + 1, j], grid[i, j + 1]);
                    if (i + j < Resolution - 1) Add(grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]);
                }
                if (!cap) continue;
                for (int axis = 0; axis < 3; axis++)
                {
                    if ((cutAxes & (1 << axis)) == 0) continue;
                    var normal = float3.zero;
                    normal[axis] = -sign[axis];
                    int center = vertices.Count;
                    vertices.Add(float3.zero);
                    for (int k = 0; k < Resolution; k++)
                    {
                        int from = axis == 0 ? grid[0, k] : axis == 1 ? grid[k, 0] : grid[k, Resolution - k];
                        int to = axis == 0 ? grid[0, k + 1] : axis == 1 ? grid[k + 1, 0] : grid[k + 1, Resolution - k - 1];
                        // Duplicate boundary vertices so the cap normal does not blend into the rounded side.
                        int edge = vertices.Count;
                        vertices.Add(vertices[from]); vertices.Add(vertices[to]);
                        Add(center, edge, edge + 1, normal);
                    }
                }
            }
            return (vertices.ToArray(), faces.ToArray());

            void Add(int a, int b, int c, float3? normal = null)
            {
                float3 x = vertices[a], y = vertices[b], z = vertices[c];
                if (math.dot(math.cross(y - x, z - x), normal ?? (x + y + z)) < 0) (b, c) = (c, b);
                faces.Add(a); faces.Add(b); faces.Add(c);
            }
        }
    }
}
