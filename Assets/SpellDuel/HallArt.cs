using UnityEngine;
using UnityEngine.Rendering;

namespace SpellDuel
{
    /// <summary>
    /// The hall around the table: a painted wall, a rug, a living fireplace and dust in the light.
    /// The room stays dark on purpose: the hall is only guessed behind the lit table.
    /// Only pictures; nothing here has a collider, casts light or takes part in a round.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private const float HallWallZ = 7.6f, HallWallWide = 48f, HallWallTall = 4.2f;

        private void BuildHall()
        {
            var floor = transform.Find("Old flagstone floor");
            var rug = Resources.Load<Texture2D>("OrderRug");
            if (floor != null && rug != null)
            {
                rug.wrapMode = TextureWrapMode.Clamp;
                MaterialOf(floor.gameObject).SetTexture("_Picture", rug);
                MaterialOf(floor.gameObject).SetFloat("_HasPicture", 1f);
            }
            var picture = Resources.Load<Texture2D>("OrderHallWall");
            if (picture == null) return;
            picture.wrapModeU = TextureWrapMode.Mirror;
            picture.wrapModeV = TextureWrapMode.Clamp;
            // A quad seen from one side only, so an orbiting camera looks through it from behind.
            var wall = Visual("Painted hall wall", new Unity.Mathematics.float3(0f, ArenaSimulation.GroundY + HallWallTall * .5f, HallWallZ),
                new Unity.Mathematics.float3(HallWallWide, HallWallTall, 1f), new Color(.155f, .143f, .14f), PrimitiveType.Quad, "OrderBackdrop");
            var paint = MaterialOf(wall);
            paint.SetTexture("_Picture", picture);
            paint.SetFloat("_HasPicture", 1f);
            paint.SetFloat("_Wall", 1f);
            BuildHallLife();
        }

        /// <summary>Flames, embers and dust. The shader moves them, so they cost one draw call and no script time.</summary>
        private void BuildHallLife()
        {
            var shader = Resources.Load<Shader>("OrderCombat");
            if (shader == null) return;
            combatLinear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            ClearCombatQuads();
            float ground = ArenaSimulation.GroundY, near = HallWallZ - .03f;
            for (int i = 0; i < 9; i++)
            {
                float x = -.40f + i * .10f, middle = 1f - Mathf.Abs(i - 4) / 6f, tall = .20f + .19f * middle + .05f * Seed(3, i);
                Quad(new Vector3(x, ground + .13f + tall, near), new Vector2(.115f, tall), 4, 0f, new Vector3(.7f + .5f * Seed(5, i), 0f, 0f), Glow.Flame, i * 2.7f,
                    Color.Lerp(new Color(1f, .36f, .06f, .17f), new Color(1f, .70f, .24f, .20f), Seed(7, i)), .75f);
            }
            for (int i = 0; i < 12; i++)
                Quad(new Vector3(Mathf.Lerp(-.45f, .45f, Seed(11, i)), ground + .35f, near - .10f), new Vector2(.016f, .016f), 5, 0f,
                    new Vector3(Seed(13, i), Seed(17, i), 0f), Glow.Disc, 0f, new Color(1f, .62f, .22f, .55f), .9f);
            foreach (float x in new[] { -7.88f, -1.55f, 1.55f, 7.88f })
            {
                Quad(new Vector3(x, ground + 2.235f, near), new Vector2(.05f, .115f), 4, 0f, new Vector3(.45f, 0f, 0f), Glow.Flame, x, new Color(1f, .72f, .28f, .30f), .8f);
                Quad(new Vector3(x, ground + 2.20f, near), new Vector2(.62f, .62f), 4, 0f, Vector3.zero, Glow.Disc, 0f, new Color(1f, .55f, .20f, .07f), 1f);
            }
            for (int i = 0; i < 44; i++)
            {
                float x = Mathf.Lerp(-7.6f, 7.6f, Seed(19, i));
                var tint = Color.Lerp(x < 0f ? new Color(.62f, .86f, 1f) : new Color(1f, .74f, .42f), new Color(1f, .92f, .78f), .45f);
                float size = Mathf.Lerp(.016f, .034f, Seed(23, i));
                Quad(new Vector3(x, Mathf.Lerp(.35f, 3.3f, Seed(29, i)), Mathf.Lerp(-2.1f, 5.4f, Seed(31, i))), new Vector2(size, size), 3, 0f,
                    new Vector3(Seed(37, i), 0f, 0f), Glow.Disc, 0f, Alpha(tint, .30f), .9f);
            }
            var mesh = Keep(new Mesh { name = "Hall life" });
            FillCombatMesh(mesh);
            ClearCombatQuads();
            var material = new UnityEngine.Material(shader);
            materials.Add(material);
            var holder = new GameObject("Hall life");
            holder.transform.SetParent(transform, false);
            holder.AddComponent<MeshFilter>().sharedMesh = mesh;
            var view = holder.AddComponent<MeshRenderer>();
            view.sharedMaterial = material;
            view.shadowCastingMode = ShadowCastingMode.Off;
            view.receiveShadows = false;
        }
    }
}
