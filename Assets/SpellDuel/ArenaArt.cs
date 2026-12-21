using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    // Visual stage only. All rendered decoration has no collision bodies.
    internal sealed partial class DuelPrototype
    {
        private readonly List<Mesh> artMeshes = new();
        private Mesh blockMesh;
        private Mesh BeveledBlock() => blockMesh ??= Keep(ChamferedPlatform());
        private static readonly Color Stone = new(.49f, .43f, .34f);
        private static readonly Color Alloy = new(.53f, .34f, .16f);
        private static readonly Color DarkAlloy = new(.21f, .13f, .085f);
        private static readonly Color Oak = new(.45f, .25f, .13f);
        private static readonly Color Brass = new(.64f, .47f, .24f);

        private void BuildArenaArt()
        {
            Visual("Old flagstone floor", ArenaSimulation.LowerFloorCenter, ArenaSimulation.LowerFloorSize,
                new Color(.22f, .177f, .127f), shader: "OrderBackdrop");
            var deck = Visual("Heavy oak duelling table", ArenaSimulation.FloorCenter, ArenaSimulation.FloorSize, Oak);
            deck.GetComponent<MeshFilter>().sharedMesh = Keep(ChamferedPlatform());
            MaterialOf(deck).SetFloat("_Deck", 1);

            float tableLength = ArenaSimulation.FloorSize.x, halfLength = tableLength * .5f;
            Ornament("Carved table skirt", new float3(0, -.54f, .6f),
                new float3(tableLength - .27f, .18f, 5.76f), DarkAlloy, .05f);
            for (int face = -1; face <= 1; face += 2)
            {
                Ornament("Burnished long edge", new float3(0, -.22f, .6f + face * 3.005f),
                    new float3(tableLength - 1.2f, .056f, .028f), DarkAlloy, .06f);
                Ornament("Burnished end edge", new float3(face * (halfLength + .002f), -.22f, .6f),
                    new float3(.035f, .05f, 4.94f), DarkAlloy, .06f);
                for (int i = -3; i <= 3; i += 2)
                    Ornament("Hammered brass stud", new float3(i * (tableLength / 8f), -.22f, .6f + face * 3.025f),
                        new float3(.072f, .072f, .039f), Brass, .33f, shape: PrimitiveType.Sphere);
                for (int side = -1; side <= 1; side += 2)
                    Ornament("Squared oak foot", new float3(side * (halfLength - .85f), -.70f, .6f + face * 2.34f),
                        new float3(.48f, .34f, .48f), DarkAlloy, .05f);
            }

            // Shallow, dark-brass inlay is drawn onto the wood, not light emitted from it.
            var center = new float3(0, .009f, .15f);
            var inlay = new Color(.52f, .366f, .19f);
            Ring("Inlaid compass outer", center, .91f, .026f, inlay, 0, full: false);
            Ring("Inlaid compass inner", center, .71f, .017f, inlay, 0);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                var point = center + new float3(Mathf.Sin(a) * .80f, .002f, Mathf.Cos(a) * .80f);
                Ornament("Compass notch", point, new float3(.028f, .012f, i % 2 == 0 ? .22f : .115f),
                    Brass, .26f).transform.rotation = Quaternion.Euler(0, i * 45, 0);
            }
            Ornament("Compass center", center + new float3(0, .002f, 0), new float3(.13f, .012f, .13f),
                inlay, .26f).transform.rotation = Quaternion.Euler(0, 45, 0);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 4f;
                Ring("Brass station inlay", new float3(x, .012f, 0), .69f, .023f, inlay, 0);
                BuildManaStation(side, side < 0 ? Blue : Gold);
                BuildCandles(side);
            }
        }

        private void BuildCandles(int side)
        {
            var basePos = new float3(side * (ArenaSimulation.FloorSize.x * .5f - .54f), 0, 2.85f);
            Ornament("Brass candlestick tray", basePos + new float3(0, .036f, 0),
                new float3(.64f, .072f, .36f), Alloy, .30f, shape: PrimitiveType.Cylinder);
            for (int i = 0; i < 2; i++)
            {
                float h = i == 0 ? .38f : .25f;
                var at = basePos + new float3(i == 0 ? -.14f : .16f, .07f, i == 0 ? .015f : -.055f);
                Ornament("Beeswax candle", at + new float3(0, h * .5f, 0),
                    new float3(.112f, h, .112f), new Color(.84f, .69f, .43f), .02f,
                    shape: PrimitiveType.Cylinder);
                Ornament("Candle flame", at + new float3(0, h + .037f, 0),
                    new float3(.064f, .14f, .064f), new Color(1f, .62f, .22f), 0, .68f,
                    PrimitiveType.Sphere);
            }
        }

        private static UnityEngine.Material MaterialOf(GameObject model) =>
            model.GetComponent<MeshRenderer>().sharedMaterial;

        private void BuildManaStation(int side, Color tint)
        {
            int index = side < 0 ? 0 : 1;
            var pedestal = ArenaSimulation.Pedestal(side);
            var pos = SpellModel.Vial(side);
            var root = Ornament("Carved limestone pedestal", pedestal, ArenaSimulation.PedestalSize, Stone, .11f);
            root.GetComponent<MeshFilter>().sharedMesh = Keep(ChamferedPlatform());
            MaterialOf(root).SetFloat("_Stone", 1);
            var foot = Ornament("Limestone plinth", pedestal + new float3(0, -.61f, 0),
                new float3(.69f, .12f, .69f), Stone * .74f, .06f);
            MaterialOf(foot).SetFloat("_Stone", 1);
            var crown = Ornament("Limestone capital", pos + new float3(0, -.38f, 0),
                new float3(.65f, .11f, .65f), Stone * 1.14f, .08f);
            MaterialOf(crown).SetFloat("_Stone", 1);
            for (int y = -1; y <= 1; y += 2)
                Ornament("Pedestal moulding", pedestal + new float3(0, y * .48f, 0),
                    new float3(.53f, .042f, .53f), Stone * .81f, .09f);
            for (int face = -1; face <= 1; face += 2)
                Ornament("Carved lozenge", pedestal + new float3(0, .015f, face * .245f),
                    new float3(.15f, .15f, .015f), Brass, .31f)
                    .transform.localRotation = Quaternion.Euler(0, 0, 45);

            var vial = new GameObject(side < 0 ? "Glacial mana vial" : "Amber mana vial");
            vial.transform.SetParent(transform);
            vial.transform.position = Point(pos);
            vials[index] = vial;
            var shell = Visual("Shaped glass", pos, ArenaSimulation.VialSize,
                new Color(.83f, .74f, .59f, .17f), shader: "OrderGlass");
            shell.GetComponent<MeshFilter>().sharedMesh = Keep(VialShell());
            shell.transform.SetParent(vial.transform);
            var stopper = Ornament("Cork stopper", pos + new float3(0, .335f, 0), new float3(.216f, .105f, .216f),
                new Color(.47f, .289f, .14f), .06f, shape: PrimitiveType.Cylinder);
            stopper.transform.SetParent(vial.transform);
            var band = Ornament("Vial base ring", pos + new float3(0, -.299f, 0), new float3(.35f, .052f, .35f),
                Alloy, .82f, shape: PrimitiveType.Cylinder);
            band.transform.SetParent(vial.transform);
            var stopperLight = Ring("Brass cap trim", pos + new float3(0, .39f, 0), .102f, .012f, Brass, 0);
            stopperLight.transform.SetParent(vial.transform);
            var meniscus = Visual("Liquid surface", pos + new float3(0, -.045f, 0), new float3(.445f, .035f, .445f),
                new Color(tint.r, tint.g, tint.b, .94f), PrimitiveType.Cylinder, "OrderMana");
            meniscus.transform.SetParent(vial.transform);
            mana[index] = meniscus.GetComponent<MeshRenderer>().sharedMaterial;
            vialFragments[index] = BuildVialFragments(tint);
        }

        private GameObject BuildVialFragments(Color tint)
        {
            var obj = Ornament("Resting glass fragments", new float3(0), new float3(1),
                Color.Lerp(new Color(.83f,.77f,.62f), tint, .28f), .37f);
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            for (int i = 0; i < 13; i++)
            {
                float angle = i * 2.399963f;
                float r = .11f + i * .039f;
                var at = new Vector3(Mathf.Cos(angle) * r, .011f, Mathf.Sin(angle) * r);
                var direction = new Vector3(Mathf.Cos(angle + .54f), 0, Mathf.Sin(angle + .54f));
                var edge = new Vector3(-direction.z,0,direction.x) * (.048f + (i % 3) * .014f);
                var peak = at + direction * (.082f + (i % 5) * .019f) + Vector3.up * (.022f + (i % 4) * .021f);
                Face(vertices, indices, at + edge, at - edge, peak, peak, Vector3.up);
                Face(vertices, indices, at - edge, at + direction * .028f, peak, peak, -edge);
            }
            obj.GetComponent<MeshFilter>().sharedMesh = Keep(MeshFrom("Scattered broken glass", vertices, indices));
            obj.SetActive(false);
            return obj;
        }

        private GameObject Ornament(string label, float3 at, float3 bounds, Color color, float metal,
            float glow = 0, PrimitiveType shape = PrimitiveType.Cube)
        {
            var obj = Visual(label, at, bounds, color, shape);
            var material = obj.GetComponent<MeshRenderer>().sharedMaterial;
            material.SetFloat("_Metal", metal);
            material.SetFloat("_Glow", glow);
            return obj;
        }

        private GameObject Ring(string label, float3 at, float radius, float width, Color color, float glow, bool full = true)
        {
            var obj = Ornament(label, at, new float3(1), color, .4f, glow);
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            const int count = 72;
            for (int i = 0; i < count; i++)
            {
                if (!full && i % 18 is >= 13 and <= 16) continue;
                Vector3 a = new(Mathf.Cos(i * Mathf.PI * 2 / count), 0, Mathf.Sin(i * Mathf.PI * 2 / count));
                Vector3 b = new(Mathf.Cos((i + 1) * Mathf.PI * 2 / count), 0, Mathf.Sin((i + 1) * Mathf.PI * 2 / count));
                Face(vertices, indices, a * radius, a * (radius - width), b * (radius - width), b * radius, Vector3.up);
            }
            obj.GetComponent<MeshFilter>().sharedMesh = Keep(MeshFrom(label, vertices, indices));
            return obj;
        }

        private Mesh Keep(Mesh mesh) { artMeshes.Add(mesh); return mesh; }

        private static Mesh ChamferedPlatform()
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var heights = new[] { -.5f, -.34f, .31f, .5f };
            var edges = new[] { .465f, .5f, .5f, .482f };
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) & 7;
                for (int h = 0; h < heights.Length - 1; h++)
                {
                    Vector3 a = Corner(i, heights[h], edges[h]), b = Corner(next, heights[h], edges[h]);
                    Vector3 c = Corner(next, heights[h + 1], edges[h + 1]), d = Corner(i, heights[h + 1], edges[h + 1]);
                    Face(vertices, indices, a, b, c, d, new Vector3(a.x + b.x, 0, a.z + b.z));
                }
                Vector3 e = Corner(i, .5f, .482f), f = Corner(next, .5f, .482f);
                Face(vertices, indices, e, f, new Vector3(0, .5f, 0), new Vector3(0, .5f, 0), Vector3.up);
                Vector3 g = Corner(i, -.5f, .465f), k = Corner(next, -.5f, .465f);
                Face(vertices, indices, g, k, new Vector3(0, -.5f, 0), new Vector3(0, -.5f, 0), Vector3.down);
            }
            return MeshFrom("Chamfered stone", vertices, indices);

            static Vector3 Corner(int i, float y, float extent)
            {
                float cut = extent * .844f;
                return i switch
                {
                    0 => new(-cut, y, -extent), 1 => new(cut, y, -extent),
                    2 => new(extent, y, -cut), 3 => new(extent, y, cut),
                    4 => new(cut, y, extent), 5 => new(-cut, y, extent),
                    6 => new(-extent, y, cut), _ => new(-extent, y, -cut)
                };
            }
        }

        private static Mesh VialShell()
        {
            const int sides = 40;
            float[] y = { -.5f, -.485f, -.40f, -.28f, .15f, .29f, .365f, .47f, .5f };
            float[] r = { .20f, .34f, .44f, .47f, .47f, .43f, .29f, .19f, .19f };
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            for (int ring = 0; ring < y.Length; ring++)
            for (int i = 0; i < sides; i++)
            {
                float a = 2 * Mathf.PI * i / sides;
                vertices.Add(new Vector3(Mathf.Cos(a) * r[ring], y[ring], Mathf.Sin(a) * r[ring]));
            }
            for (int ring = 0; ring < y.Length - 1; ring++)
            for (int i = 0; i < sides; i++)
            {
                int a = ring * sides + i, b = ring * sides + (i + 1) % sides;
                int c = a + sides, d = b + sides;
                indices.Add(a); indices.Add(c); indices.Add(d);
                indices.Add(a); indices.Add(d); indices.Add(b);
            }
            return MeshFrom("Lathed glass", vertices, indices);
        }

        private static void Face(List<Vector3> vertices, List<int> indices,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) >= 0;
            indices.Add(i); indices.Add(i + (forward ? 1 : 2)); indices.Add(i + (forward ? 2 : 1));
            if (c == d) return;
            indices.Add(i); indices.Add(i + (forward ? 2 : 3)); indices.Add(i + (forward ? 3 : 2));
        }

        private static Mesh MeshFrom(string name, List<Vector3> vertices, List<int> indices)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
