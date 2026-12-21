using Unity.Mathematics;

namespace SpellDuel
{
    internal static class RoundGeometry
    {
        private const int Rings = 5, Sides = 12;
        // Local coordinates for the positive-X half of a unit-diameter sphere.
        public static float3[] Hemisphere()
        {
            var points = new float3[1 + Rings * Sides];
            points[0] = new float3(.5f, 0, 0);
            for (int r = 1; r <= Rings; r++)
            {
                float polar = math.PI * .5f * r / Rings;
                float x = r == Rings ? 0 : math.cos(polar) * .5f;
                float radius = math.sin(polar) * .5f;
                for (int j = 0; j < Sides; j++)
                {
                    float angle = 2f * math.PI * j / Sides;
                    points[Index(r, j)] = new float3(x, math.cos(angle) * radius, math.sin(angle) * radius);
                }
            }
            return points;
        }

        public static int[] HemisphereFaces(float3[] points)
        {
            var faces = new System.Collections.Generic.List<int>();
            for (int j = 0; j < Sides; j++)
            {
                var next = (j + 1) % Sides;
                Add(0, Index(1, j), Index(1, next), false);
                for (int r = 1; r < Rings; r++)
                {
                    Add(Index(r, j), Index(r + 1, j), Index(r, next), false);
                    Add(Index(r, next), Index(r + 1, j), Index(r + 1, next), false);
                }
                Add(points.Length, Index(Rings, j), Index(Rings, next), true);
            }
            return faces.ToArray();

            void Add(int a, int b, int c, bool cut)
            {
                var x = cut ? float3.zero : points[a];
                var y = points[b];
                var z = points[c];
                var outward = cut ? new float3(-1, 0, 0) : x + y + z;
                if (math.dot(math.cross(y - x, z - x), outward) < 0) (b, c) = (c, b);
                faces.Add(a); faces.Add(b); faces.Add(c);
            }
        }

        private static int Index(int ring, int column) => 1 + (ring - 1) * Sides + column;
    }
}
