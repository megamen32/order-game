using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// The card as a solid thing: it has two faces, a gilded edge and foil that plays with the angle.
    /// The interface paints a face into a texture, the texture goes onto a small slab, the slab onto the screen.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private const float CardThickness = .015f, CardCorner = .073f, StageEye = 3.1f, StageMargin = 1.62f;
        private static readonly int StageTint = Shader.PropertyToID("_Tint"), StageMetal = Shader.PropertyToID("_Metal"), StageEyeId = Shader.PropertyToID("_Eye"),
            StageLamp = Shader.PropertyToID("_Lamp"), StageLook = Shader.PropertyToID("_Look"), StageCard = Shader.PropertyToID("_Card"), StageSize = Shader.PropertyToID("_Stage"), StageTurn = Shader.PropertyToID("_Turn");
        private static readonly Vector3 LampAt = new Vector3(-.46f, .60f, -.66f).normalized;
        private static UnityEngine.Material stageMaterial;
        private static Mesh stageSlab, stageBackdrop;
        private static readonly Dictionary<int, RenderTexture> StagePictures = new();
        private static bool stageBroken;
        private static Vector2 pictureLook;      // shifts the layers of a card picture against each other

        private static float CardTall => CardHeight / (float)CardWidth;

        private static bool CardStageReady()
        {
            if (stageBroken) return false;
            if (stageMaterial != null && stageSlab != null) return true;
            var shader = Resources.Load<Shader>("OrderCardStage");
            if (shader == null || !shader.isSupported) { stageBroken = true; return false; }
            stageMaterial = new UnityEngine.Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            stageSlab = CardSlab();
            stageBackdrop = new Mesh
            {
                name = "Card aura", hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { new Vector3(-1, -1), new Vector3(1, -1), new Vector3(-1, 1), new Vector3(1, 1) }, triangles = new[] { 0, 2, 1, 1, 2, 3 }
            };
            return true;
        }

        /// <summary>Front, back and edge of a card with round corners; the width is 1 and the front looks to -Z.</summary>
        internal static Mesh CardSlab()
        {
            const int arc = 10;
            float x = .5f, y = CardTall * .5f, z = CardThickness * .5f;
            var rim = new List<Vector2>();
            var outward = new List<Vector2>();
            for (int corner = 0; corner < 4; corner++)
            {
                var centre = new Vector2(corner is 0 or 3 ? x - CardCorner : CardCorner - x, corner < 2 ? y - CardCorner : CardCorner - y);
                for (int i = 0; i <= arc; i++)
                {
                    float turn = (corner + i / (float)arc) * Mathf.PI * .5f;
                    var way = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
                    outward.Add(way);
                    rim.Add(centre + way * CardCorner);
                }
            }
            var at = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var faces = new[] { new List<int>(), new List<int>(), new List<int>() };
            int n = rim.Count;
            for (int face = 0; face < 2; face++)
            {
                float depth = face == 0 ? -z : z;
                int first = at.Count;
                for (int i = -1; i < n; i++)
                {
                    var p = i < 0 ? Vector2.zero : rim[i];
                    at.Add(new Vector3(p.x, p.y, depth));
                    normals.Add(new Vector3(0, 0, face == 0 ? -1f : 1f));
                    // The back is printed the other way round, so its text reads correctly after half a turn.
                    uv.Add(new Vector2(face == 0 ? p.x + .5f : .5f - p.x, p.y / CardTall + .5f));
                }
                for (int i = 0; i < n; i++) faces[face].AddRange(new[] { first, first + 1 + i, first + 1 + (i + 1) % n });
            }
            int edge = at.Count;
            for (int i = 0; i < n; i++)
            for (int k = 0; k < 2; k++)
            {
                at.Add(new Vector3(rim[i].x, rim[i].y, k == 0 ? -z : z));
                normals.Add(outward[i]);
                uv.Add(new Vector2(i / (float)n, k));
            }
            for (int i = 0; i < n; i++)
            {
                int a = edge + i * 2, b = edge + (i + 1) % n * 2;
                faces[2].AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            }
            var mesh = new Mesh { name = "Card slab", hideFlags = HideFlags.HideAndDontSave, subMeshCount = 3 };
            mesh.SetVertices(at);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            for (int i = 0; i < 3; i++) mesh.SetTriangles(faces[i], i);
            return mesh;
        }

        private static RenderTexture StagePicture(int key, int width, int height, int samples, bool mips)
        {
            if (StagePictures.TryGetValue(key, out var kept) && kept != null && kept.width == width && kept.height == height)
            {
                if (!kept.IsCreated()) kept.Create();
                return kept;
            }
            if (kept != null) { kept.Release(); Destroy(kept); }
            var made = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                name = "Card stage " + key, hideFlags = HideFlags.HideAndDontSave, antiAliasing = samples, useMipMap = mips, autoGenerateMips = false,
                wrapMode = TextureWrapMode.Clamp, filterMode = mips ? FilterMode.Trilinear : FilterMode.Bilinear, anisoLevel = mips ? 6 : 0
            };
            made.Create();
            return StagePictures[key] = made;
        }

        /// <summary>Paints one side of a card with the ordinary interface calls into a texture.</summary>
        private static RenderTexture PaintCardFace(int key, float width, float pixels, System.Action<Rect> paint)
        {
            // The interface clips to the screen, so the picture may not be larger than the window.
            float scale = Mathf.Min(pixels * 1.5f, Mathf.Min(Screen.width / width, Screen.height / (width * CardTall)));
            int wide = Mathf.Max(16, Mathf.RoundToInt(width * scale)), tall = Mathf.Max(16, Mathf.RoundToInt(width * CardTall * scale));
            var picture = StagePicture(key, wide, tall, 1, true);
            var active = RenderTexture.active;
            var matrix = GUI.matrix;
            var color = GUI.color;
            RenderTexture.active = picture;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, wide, tall, 0);
            GL.Clear(true, true, Color.black);
            GUI.matrix = Matrix4x4.Scale(new Vector3(wide / width, tall / (width * CardTall), 1f));
            GUI.color = Color.white;
            try { paint(new Rect(0, 0, width, width * CardTall)); }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = active;
                GUI.matrix = matrix;
                GUI.color = color;
            }
            picture.GenerateMips();
            return picture;
        }

        /// <summary>
        /// Draws a card turned by yaw and pitch (radians) in place of the flat one. Half a turn shows the back.
        /// The pictures are made for fullWidth, so a card that grows on its way does not need new ones.
        /// Returns false when the stage is not available, so the caller can draw the flat card.
        /// </summary>
        private static bool DrawSolidCard(int key, Rect r, float fullWidth, Card card, int side, float yaw, float pitch, float foil, float aura, System.Action<Rect> front, System.Action<Rect> back)
        {
            if (Event.current.type != EventType.Repaint || !CardStageReady()) return false;
            var turn = Matrix4x4.Rotate(Quaternion.Euler(pitch * Mathf.Rad2Deg, 0f, 0f) * Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f));
            var home = turn.transpose;
            Vector3 eye = home.MultiplyVector(new Vector3(0, 0, -StageEye)), lamp = home.MultiplyVector(LampAt);
            bool showFront = eye.z < 0f;
            float facing = showFront ? 1f : -1f;
            pictureLook = new Vector2(Mathf.Clamp(eye.x / StageEye, -.5f, .5f), Mathf.Clamp(eye.y / StageEye, -.5f, .5f)) * (showFront ? 1f : 0f);
            RenderTexture face;
            try { face = PaintCardFace(key * 4 + (showFront ? 0 : 1), fullWidth, HudScale, showFront ? front : back); }
            finally { pictureLook = Vector2.zero; }

            float room = r.width * CardTall * StageMargin;
            var place = new Rect(r.center.x - room * .5f, r.center.y - room * .5f, room, room);
            int pixels = Mathf.Clamp(Mathf.RoundToInt(fullWidth * CardTall * StageMargin * HudScale), 32, 2048);
            var stage = StagePicture(key * 4 + 2, pixels, pixels, 4, false);

            var tint = CardNotes.Tint(CardNotes.Of(card.Kind).Family);
            var metal = side == 0 ? new Color(.52f, .68f, .86f) : side == 1 ? new Color(.95f, .64f, .26f) : new Color(.86f, .64f, .34f);
            float flip = SystemInfo.graphicsUVStartsAtTop ? -1f : 1f;
            stageMaterial.SetTexture("_MainTex", face);
            stageMaterial.SetColor(StageTint, tint);
            stageMaterial.SetColor(StageMetal, metal);
            stageMaterial.SetVector(StageEyeId, eye);
            stageMaterial.SetVector(StageLamp, lamp);
            stageMaterial.SetVector(StageCard, new Vector4(.5f, CardTall * .5f, CardThickness * .5f, CardCorner));
            // The front face lies half a thickness nearer than the axis; the scale keeps it exactly as large as the flat card.
            float near = (StageEye - CardThickness * .5f) / StageEye;
            float size = 2f * near / (CardTall * StageMargin);
            stageMaterial.SetVector(StageSize, new Vector4(size, size * flip, StageEye, aura));
            stageMaterial.SetMatrix(StageTurn, turn);
            float clock = Mathf.Repeat(Time.unscaledTime, 4096f);

            var active = RenderTexture.active;
            RenderTexture.active = stage;
            GL.Clear(false, true, Color.clear);
            void Draw(Mesh mesh, int part, int pass, float look)
            {
                stageMaterial.SetVector(StageLook, new Vector4(clock, foil, look, 0f));
                if (stageMaterial.SetPass(pass)) Graphics.DrawMeshNow(mesh, Matrix4x4.identity, part);
            }
            if (aura > .004f) Draw(stageBackdrop, 0, 1, 0f);
            Draw(stageSlab, 2, 0, 2f);                                  // the far side of the edge is clipped, the face covers the rest
            Draw(stageSlab, showFront ? 0 : 1, 0, showFront ? 0f : 1f);
            RenderTexture.active = active;
            stageMaterial.SetTexture("_MainTex", stage);
            Graphics.DrawTexture(place, stage, new Rect(0, 0, 1, 1), 0, 0, 0, 0, Color.white, stageMaterial, 2);
            return true;
        }

        /// <summary>A card of the ordinary size that leans towards the pointer; lift 0 is the flat resting card.</summary>
        private static bool DrawLeaningCard(int key, Rect r, float fullWidth, Card card, int side, float lift, Vector2 pointer, System.Action<Rect> front, float aura = .5f)
        {
            if (lift < .02f) return false;
            float x = Mathf.Clamp((pointer.x - r.center.x) / (r.width * .5f), -1f, 1f), y = Mathf.Clamp((pointer.y - r.center.y) / (r.height * .5f), -1f, 1f);
            return DrawSolidCard(key, r, fullWidth, card, side, -x * .36f * lift, -y * .28f * lift, lift, aura * lift, front, front);
        }

        private static void ReleaseCardStage()
        {
            foreach (var picture in StagePictures.Values) if (picture != null) { picture.Release(); Destroy(picture); }
            StagePictures.Clear();
        }
    }
}
