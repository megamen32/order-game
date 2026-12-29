using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpellDuel
{
    /// <summary>
    /// Forged and lacquered plates of the interface. The shader paints each one once at its exact size,
    /// the picture is kept and drawn like any other interface texture.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        // The numbers are the kinds in OrderPlate.shader.
        internal enum Plate { Iron, Lacquer, Coin, Board, Tray, Stroke, Field, Rule, Candle, Snuffed }

        private const int PlateLimit = 220, PlateRest = 600;
        private static readonly Color Steel = new(.56f, .51f, .44f), Gilt = new(.80f, .59f, .30f);

        private readonly struct PlateKey : System.IEquatable<PlateKey>
        {
            private readonly int look, size, tint, edge, pixels;
            internal PlateKey(Plate kind, bool lit, int seed, bool fittings, int wide, int tall, Color32 body, Color32 metal, int perUnit)
            {
                look = (int)kind | (lit ? 32 : 0) | (fittings ? 64 : 0) | seed << 8;
                size = wide << 14 | tall;
                tint = body.r << 24 | body.g << 16 | body.b << 8 | body.a;
                edge = metal.r << 24 | metal.g << 16 | metal.b << 8 | metal.a;
                pixels = perUnit;
            }
            public bool Equals(PlateKey other) => look == other.look && size == other.size && tint == other.tint && edge == other.edge && pixels == other.pixels;
            public override bool Equals(object other) => other is PlateKey key && Equals(key);
            public override int GetHashCode() => System.HashCode.Combine(look, size, tint, edge, pixels);
        }

        private sealed class PlatePicture { internal RenderTexture Texture; internal int Seen; }
        private static readonly Dictionary<PlateKey, PlatePicture> PlatePictures = new();
        private static readonly List<PlateKey> OldPlates = new();
        private static UnityEngine.Material plateMaterial;
        private static Mesh plateSheet;
        private static bool plateMissing;
        private static readonly int PlateBox = Shader.PropertyToID("_Box"), PlateLook = Shader.PropertyToID("_Look"),
            PlateTint = Shader.PropertyToID("_Tint"), PlateEdge = Shader.PropertyToID("_Edge"), PlateFlip = Shader.PropertyToID("_Flip");

        internal static int PlateCount => PlatePictures.Count;

        private static bool PlatesReady()
        {
            if (plateMaterial != null) return true;
            if (plateMissing) return false;
            var shader = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ? null : Resources.Load<Shader>("OrderPlate");
            if (shader == null || !shader.isSupported) { plateMissing = true; return false; }
            plateMaterial = new UnityEngine.Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            plateSheet = new Mesh
            {
                name = "Interface plate", hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { new Vector3(-1, -1), new Vector3(1, -1), new Vector3(-1, 1), new Vector3(1, 1) }, triangles = new[] { 0, 2, 1, 1, 2, 3 }
            };
            return true;
        }

        // Colours that move a little between frames must not ask for a new picture every time.
        private static Color32 PlateColor(Color c)
        {
            static byte Step(float v) => (byte)(Mathf.RoundToInt(Mathf.Clamp01(v) * 51f) * 5);
            return new Color32(Step(c.r), Step(c.g), Step(c.b), Step(c.a));
        }

        private static float PlateMargin(Plate kind) => kind is Plate.Board ? 14f : kind is Plate.Candle or Plate.Snuffed ? 8f : kind is Plate.Stroke or Plate.Rule or Plate.Field ? 2f : 7f;

        /// <summary>Draws one plate; returns false when the graphics device cannot paint it, so the caller can fall back to a simple shape.</summary>
        private static bool DrawPlate(Rect r, Plate kind, Color tint, Color edge, bool lit = false, int seed = 0, bool fittings = false, float strength = 1f)
        {
            if (Event.current.type != EventType.Repaint) return true;
            if (r.width < 2f || r.height < 2f || strength <= .004f) return true;
            if (!PlatesReady()) return false;
            int perUnit = Mathf.Clamp(Mathf.RoundToInt(HudScale * 100f), 50, 400);
            float scale = perUnit * .01f, margin = PlateMargin(kind);
            int wide = Mathf.Clamp(Mathf.RoundToInt((r.width + 2f * margin) * scale), 4, 4096), tall = Mathf.Clamp(Mathf.RoundToInt((r.height + 2f * margin) * scale), 4, 4096);
            seed = (seed & 0x7fffffff) % 7;
            Color32 body = PlateColor(tint), metal = PlateColor(edge);
            var key = new PlateKey(kind, lit, seed, fittings, wide, tall, body, metal, perUnit);
            if (!PlatePictures.TryGetValue(key, out var picture))
            {
                if (PlatePictures.Count >= PlateLimit) DropOldPlates();
                PlatePictures[key] = picture = new PlatePicture
                {
                    Texture = new RenderTexture(wide, tall, 0, RenderTextureFormat.ARGB32)
                    { name = "Interface plate", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }
                };
            }
            picture.Seen = Time.frameCount;
            if (!picture.Texture.IsCreated())
            {
                picture.Texture.Create();
                plateMaterial.SetVector(PlateBox, new Vector4(wide / scale - 2f * margin, tall / scale - 2f * margin, margin, scale));
                plateMaterial.SetVector(PlateLook, new Vector4((int)kind, lit ? 1f : 0f, seed, fittings ? 1f : 0f));
                plateMaterial.SetVector(PlateTint, (Color)body);
                plateMaterial.SetVector(PlateEdge, (Color)metal);
                plateMaterial.SetFloat(PlateFlip, SystemInfo.graphicsUVStartsAtTop ? -1f : 1f);
                var active = RenderTexture.active;
                RenderTexture.active = picture.Texture;
                GL.Clear(false, true, Color.clear);
                if (plateMaterial.SetPass(0)) Graphics.DrawMeshNow(plateSheet, Matrix4x4.identity);
                RenderTexture.active = active;
            }
            var saved = GUI.color;
            if (strength < 1f) GUI.color = Dim(saved, strength);
            GUI.DrawTexture(new Rect(r.x - margin, r.y - margin, r.width + 2f * margin, r.height + 2f * margin), picture.Texture, ScaleMode.StretchToFill, true);
            GUI.color = saved;
            return true;
        }

        private static void DropOldPlates()
        {
            OldPlates.Clear();
            int oldest = int.MaxValue;
            PlateKey last = default;
            foreach (var pair in PlatePictures)
            {
                if (Time.frameCount - pair.Value.Seen > PlateRest) OldPlates.Add(pair.Key);
                if (pair.Value.Seen < oldest) { oldest = pair.Value.Seen; last = pair.Key; }
            }
            if (OldPlates.Count == 0) OldPlates.Add(last);
            foreach (var key in OldPlates)
            {
                var texture = PlatePictures[key].Texture;
                PlatePictures.Remove(key);
                texture.Release();
                Destroy(texture);
            }
        }

        private static void ReleasePlates()
        {
            foreach (var picture in PlatePictures.Values)
                if (picture.Texture != null) { picture.Texture.Release(); DestroyImmediate(picture.Texture); }
            PlatePictures.Clear();
            if (plateMaterial != null) DestroyImmediate(plateMaterial);
            if (plateSheet != null) DestroyImmediate(plateSheet);
            plateMaterial = null;
            plateSheet = null;
            plateMissing = false;
        }
    }
}
