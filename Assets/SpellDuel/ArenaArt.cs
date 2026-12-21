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
        private static readonly Color Stone = new(.105f, .153f, .23f);
        private static readonly Color Alloy = new(.29f, .33f, .42f);
        private static readonly Color DarkAlloy = new(.075f, .10f, .16f);

        private void BuildArenaArt()
        {
            Visual("Distant floor", ArenaSimulation.LowerFloorCenter, ArenaSimulation.LowerFloorSize,
                new Color(.025f, .044f, .081f), shader: "OrderBackdrop");
            var deck = Visual("Obsidian deck", ArenaSimulation.FloorCenter, ArenaSimulation.FloorSize, Stone);
            deck.GetComponent<MeshFilter>().sharedMesh = Keep(ChamferedPlatform());
            var mat = deck.GetComponent<MeshRenderer>().sharedMaterial;
            mat.SetFloat("_Deck", 1);
            mat.SetFloat("_Metal", .26f);

            Ornament("Lower bevel", new float3(0, -.53f, .6f), new float3(10.75f, .17f, 5.76f), DarkAlloy, .32f);
            for (int face = -1; face <= 1; face += 2)
            {
                Ornament("Long deck edge", new float3(0, -.16f, .6f + face * 3.013f),
                    new float3(9.8f, .048f, .041f), Alloy, .76f);
                Ornament("End deck edge", new float3(face * 5.508f, -.16f, .6f),
                    new float3(.046f, .048f, 4.94f), Alloy, .76f);
                for (int i = -4; i <= 4; i++)
                {
                    float x = i * 1.16f;
                    var color = i < 0 ? Blue : i > 0 ? Gold : new Color(.47f, .58f, .76f);
                    Ornament("Edge indicator", new float3(x, -.092f, .6f + face * 3.018f),
                        new float3(i == 0 ? .30f : .14f, .031f, .05f), color, .1f, .72f);
                }
            }

            var center = new float3(0, .008f, .18f);
            Ring("Duel seal outer", center, 1.04f, .027f, new Color(.31f, .41f, .58f), .13f, full: false);
            Ring("Duel seal inner", center, .73f, .020f, new Color(.29f, .38f, .54f), .11f);
            Ornament("Seal diamond", center + new float3(0, .002f, 0), new float3(.23f, .012f, .23f), Alloy, .42f)
                .transform.localRotation = Quaternion.Euler(0, 45, 0);
            for (int side = -1; side <= 1; side += 2)
            {
                var tint = side < 0 ? Blue : Gold;
                float x = side * 4f;
                Ring("Pedestal outer mark", new float3(x, .015f, 0), .78f, .042f, tint, .34f, full: false);
                Ring("Pedestal inner mark", new float3(x, .014f, 0), .61f, .022f, tint, .16f);
                for (int i = 0; i < 4; i++)
                {
                    float z = .89f + i * .27f;
                    Ornament("Station index", new float3(x, .012f, z), new float3(.026f, .011f, .13f),
                        tint * (i == 0 ? .85f : .39f), .10f, .17f);
                }
                BuildManaStation(side, tint);
            }
        }

        private void BuildManaStation(int side, Color tint)
        {
            int index = side < 0 ? 0 : 1;
            var pedestal = ArenaSimulation.Pedestal(side);
            var pos = SpellModel.Vial(side);
            var root = Ornament("Raised pedestal", pedestal, ArenaSimulation.PedestalSize, DarkAlloy, .68f);
            root.GetComponent<MeshFilter>().sharedMesh = Keep(ChamferedPlatform());
            Ornament("Pedestal foot", pedestal + new float3(0, -.61f, 0), new float3(.69f, .10f, .69f), Alloy, .75f);
            Ornament("Pedestal crown", pos + new float3(0, -.38f, 0), new float3(.65f, .07f, .65f), Alloy, .78f);
            for (int face = -1; face <= 1; face += 2)
            {
                Ornament("Inset mana seam", pedestal + new float3(0, -.01f, face * .242f),
                    new float3(.044f, .89f, .015f), tint, .25f, .8f);
                Ornament("Inset mana seam", pedestal + new float3(face * .242f, -.01f, 0),
                    new float3(.015f, .89f, .044f), tint, .25f, .8f);
            }

            var vial = new GameObject(side < 0 ? "Glacial mana vial" : "Amber mana vial");
            vial.transform.SetParent(transform);
            vial.transform.position = Point(pos);
            vials[index] = vial;
            var shell = Visual("Shaped glass", pos, ArenaSimulation.VialSize,
                new Color(tint.r, tint.g, tint.b, .24f), shader: "OrderGlass");
            shell.GetComponent<MeshFilter>().sharedMesh = Keep(VialShell());
            shell.transform.SetParent(vial.transform);
            var stopper = Ornament("Brushed-metal cap", pos + new float3(0, .335f, 0), new float3(.216f, .105f, .216f),
                Alloy, .92f, shape: PrimitiveType.Cylinder);
            stopper.transform.SetParent(vial.transform);
            var band = Ornament("Vial base ring", pos + new float3(0, -.299f, 0), new float3(.35f, .052f, .35f),
                Alloy, .82f, shape: PrimitiveType.Cylinder);
            band.transform.SetParent(vial.transform);
            var stopperLight = Ring("Cap accent", pos + new float3(0, .39f, 0), .102f, .012f, tint, .50f);
            stopperLight.transform.SetParent(vial.transform);
            var meniscus = Visual("Liquid surface", pos + new float3(0, -.045f, 0), new float3(.445f, .035f, .445f),
                new Color(tint.r, tint.g, tint.b, .94f), PrimitiveType.Cylinder, "OrderMana");
            meniscus.transform.SetParent(vial.transform);
            mana[index] = meniscus.GetComponent<MeshRenderer>().sharedMaterial;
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
