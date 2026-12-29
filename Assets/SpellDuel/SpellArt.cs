using UnityEngine;

namespace SpellDuel
{
    /// <summary>One painted piece of a card picture: its place in the square picture and its atlas frames.</summary>
    internal readonly struct SpellArtLayer
    {
        public readonly Rect Box;
        public readonly Rect[] Frames;
        public SpellArtLayer(Rect box, Rect[] frames) { Box = box; Frames = frames; }
    }

    internal readonly struct SpellPicture
    {
        public readonly Rect Ground;
        public readonly SpellArtLayer[] Layers;
        public SpellPicture(Rect ground, params SpellArtLayer[] layers) { Ground = ground; Layers = layers; }
    }

    /// <summary>Where a layer is right now, in fractions of the picture. Purely visual.</summary>
    internal struct SpellPose
    {
        public Vector2 Shift, Scale, Anchor;
        public float Alpha, Frame;
        public static SpellPose Rest => new() { Scale = Vector2.one, Anchor = new Vector2(.5f, .86f), Alpha = 1f };
    }

    internal sealed partial class DuelPrototype
    {
        private const float IdleEnergy = .70f, FullEnergy = 1f;
        private static readonly Color CardLettering = new(.98f, .90f, .72f);
        private static Texture2D spellArt, cardFrame, softDot;

        // Pictures follow Shelf, then the function card.
        internal static int SpellArtIndex(CardKind kind) =>
            kind == CardKind.Function ? Shelf.Length : System.Array.IndexOf(Shelf, kind);

        private static bool CardTexturesReady()
        {
            if (spellArt == null) spellArt = Resources.Load<Texture2D>("OrderSpellArt");
            if (cardFrame == null) cardFrame = Resources.Load<Texture2D>("OrderCardFrame");
            return spellArt != null && cardFrame != null;
        }

        private static Texture2D SoftDot()
        {
            if (softDot != null) return softDot;
            const int size = 32;
            softDot = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude / (size * .5f);
                float a = Mathf.Clamp01(1f - d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * a * a * (3f - 2f * a)));
            }
            softDot.SetPixels32(pixels);
            softDot.Apply(false, true);
            return softDot;
        }

        // Layout of OrderCardFrame.png, painted by Tools/draw_card_frame.py.
        private static Rect FrameCell(int column, bool plate) => plate ?
            new Rect(column * 408f / 1624f, 0f, 400f / 1624f, 128f / 642f) :
            new Rect(column * 408f / 1624f, 136f / 642f, 400f / 1624f, 506f / 642f);
        private static int FrameColumn(int side) => side == 0 ? 1 : side == 1 ? 2 : 0;

        /// <summary>The part of dest inside clip, with matching texture coordinates. No GUI group is needed.</summary>
        internal static bool ClipPiece(Rect clip, Rect dest, Rect uv, out Rect shown, out Rect part)
        {
            shown = Rect.MinMaxRect(Mathf.Max(clip.xMin, dest.xMin), Mathf.Max(clip.yMin, dest.yMin),
                Mathf.Min(clip.xMax, dest.xMax), Mathf.Min(clip.yMax, dest.yMax));
            part = default;
            if (shown.width <= 0f || shown.height <= 0f || dest.width <= 0f || dest.height <= 0f) return false;
            float x0 = (shown.xMin - dest.xMin) / dest.width, x1 = (shown.xMax - dest.xMin) / dest.width;
            float y0 = (shown.yMin - dest.yMin) / dest.height, y1 = (shown.yMax - dest.yMin) / dest.height;
            part = Rect.MinMaxRect(uv.x + uv.width * x0, uv.y + uv.height * (1f - y1),
                uv.x + uv.width * x1, uv.y + uv.height * (1f - y0));
            return true;
        }

        private static void DrawPiece(Rect clip, Rect dest, Rect uv, float alpha)
        {
            if (alpha <= .004f || !ClipPiece(clip, dest, uv, out var shown, out var part)) return;
            var saved = GUI.color;
            GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * alpha);
            GUI.DrawTextureWithTexCoords(shown, spellArt, part, true);
            GUI.color = saved;
        }

        private static float Smooth01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>0, a smooth rise to 1, a rest there and a smooth way back.</summary>
        internal static float Beat(float k, float rise, float hold, float fall)
        {
            if (k <= 0f || k >= rise + hold + fall) return 0f;
            if (k < rise) return Smooth01(k / rise);
            return k <= rise + hold ? 1f : 1f - Smooth01((k - rise - hold) / fall);
        }

        /// <summary>
        /// A short loop that shows what the card does. Energy 0 is the resting picture;
        /// hovering a card plays the same movement with full amplitude.
        /// </summary>
        internal static SpellPose PoseOf(CardKind kind, int layer, float time, float energy)
        {
            var pose = SpellPose.Rest;
            float Loop(float period) => Mathf.Repeat(time / period, 1f);
            float wave = Mathf.Sin(time * 1.7f), k;
            switch (kind)
            {
                case CardKind.CreateCube:
                    pose.Shift.y = -.022f * (.5f + .5f * wave) * energy;
                    break;
                case CardKind.CreateSphere:
                    pose.Shift = new Vector2(.022f * wave, -.012f * Mathf.Abs(wave)) * energy;
                    break;
                case CardKind.Push:
                    k = Loop(2.4f);
                    pose.Shift.x = layer == 0 ? .055f * Beat(k - .27f, .06f, .12f, .34f) * energy :
                        (-.05f * Beat(k, .20f, .03f, .05f) + .035f * Beat(k - .24f, .04f, .16f, .32f)) * energy;
                    if (layer == 0) pose.Shift.y = -.016f * Beat(k - .27f, .06f, .04f, .2f) * energy;
                    break;
                case CardKind.Split:
                    k = 1f - Beat(Loop(3.2f), .16f, .16f, .05f);
                    if (layer == 2) pose.Shift.y = -.085f * (1f - k) * energy;
                    else pose.Shift.x = (layer == 0 ? .034f : -.034f) * (1f - k) * energy;
                    break;
                case CardKind.Compress:
                    k = Beat(Loop(2.8f), .22f, .28f, .26f);
                    if (layer == 1) { pose.Scale.y = 1f + .22f * (1f - k) * energy; pose.Anchor.y = .74f; }
                    else if (layer >= 2) pose.Shift.y = (layer == 2 ? -.048f : -.06f) * (1f - k) * energy;
                    break;
                case CardKind.Grow:
                    k = Beat(Loop(3f), .34f, .42f, .16f);
                    if (layer == 0) { pose.Scale = Vector2.one * (1f - .20f * (1f - k) * energy); pose.Anchor = new Vector2(.62f, .84f); }
                    else if (layer == 2) { pose.Shift.y = .035f * (1f - k) * energy; pose.Alpha = 1f - .45f * (1f - k) * energy; }
                    break;
                case CardKind.Shrink:
                    k = Beat(Loop(3f), .34f, .42f, .16f);
                    if (layer == 1) { pose.Scale = Vector2.one * (1f + .30f * (1f - k) * energy); pose.Anchor = new Vector2(.79f, .90f); }
                    else if (layer == 2) { pose.Shift.y = -.035f * (1f - k) * energy; pose.Alpha = 1f - .45f * (1f - k) * energy; }
                    break;
                case CardKind.Heavier:
                case CardKind.Anchor:
                    k = Loop(kind == CardKind.Heavier ? 2.8f : 3.6f);
                    pose.Shift.y = -.06f * Beat(k, .42f, .04f, .05f) * energy;
                    pose.Scale.y = 1f - .035f * Beat(k - .50f, .02f, .02f, .10f) * energy;
                    break;
                case CardKind.Lighter:
                    if (layer == 0) pose.Shift = new Vector2(.022f * Mathf.Sin(time * 1.1f), -.022f * Mathf.Sin(time * 1.9f)) * energy;
                    else { k = Loop(1.8f); pose.Shift.y = (.03f - .06f * k) * energy; pose.Alpha = 1f - energy * (1f - Beat(k, .25f, .4f, .35f)); }
                    break;
                case CardKind.Spin:
                    if (layer == 1) pose.Frame = Mathf.Floor(time * 6f);
                    break;
                case CardKind.Pause:
                    pose.Frame = Mathf.Min(5f, Loop(6f) * 6.4f);
                    break;
                case CardKind.Attract:
                    k = Beat(Loop(2.4f), .34f, .18f, .26f);
                    if (layer == 0) pose.Shift.x = .005f * Mathf.Sin(time * 34f) * k * energy;
                    else if (layer == 1) pose.Shift = new Vector2(-.085f, -.045f) * (k * energy);
                    else pose.Shift.x = -.03f * k * energy;
                    break;
                case CardKind.Repel:
                    k = Loop(1.9f);
                    pose.Anchor = new Vector2(.5f, .497f);
                    if (layer == 0) pose.Scale = Vector2.one * (1f + .07f * Beat(k, .08f, .04f, .4f) * energy);
                    else { pose.Scale = Vector2.one * (1f + (-.14f + .20f * Smooth01(k * 1.3f)) * energy); pose.Alpha = 1f - energy * Smooth01((k - .55f) / .42f); }
                    break;
                case CardKind.Freeze:
                    k = Beat(Loop(3.6f), .12f, .62f, .14f);
                    if (layer == 0) pose.Shift.x = .010f * Mathf.Sin(time * 21f) * (1f - k) * energy;
                    else { pose.Alpha = 1f - .85f * (1f - k) * energy; pose.Scale = Vector2.one * (1f - .05f * (1f - k) * energy); pose.Anchor.y = .5f; }
                    break;
                case CardKind.Link:
                    k = .5f + .5f * Mathf.Sin(time * 2.1f);
                    pose.Anchor = new Vector2(.5f, .5f);
                    if (layer == 2) pose.Scale = Vector2.one * (1f - .10f * k * energy);
                    else pose.Shift = new Vector2(.022f, .015f) * ((layer == 0 ? 1f : -1f) * k * energy);
                    break;
                case CardKind.RepulseArea:
                    k = Loop(2.2f);
                    pose.Anchor = new Vector2(.5f, .64f);
                    if (layer == 0) pose.Scale = Vector2.one * (1f + .16f * Beat(k, .07f, .03f, .3f) * energy);
                    else if (layer == 1) pose.Scale = Vector2.one * (1f + .12f * Beat(k - .05f, .16f, .10f, .55f) * energy);
                    else { pose.Scale = Vector2.one * (1f + (-.16f + .22f * Smooth01(k * 1.4f)) * energy); pose.Alpha = 1f - energy * Smooth01((k - .55f) / .42f); }
                    break;
                case CardKind.Reflect:
                    k = Loop(2.6f);
                    if (layer == 0) pose.Shift.x = .018f * Beat(k - .33f, .02f, .03f, .14f) * energy;
                    else if (layer == 2)
                    {
                        Vector2 hit = SpellArtLayout.ReflectPath[1];
                        pose.Shift = (k < .34f ? Vector2.Lerp(SpellArtLayout.ReflectPath[0], hit, k / .34f) :
                            Vector2.Lerp(hit, SpellArtLayout.ReflectPath[2], (k - .34f) / .36f)) - hit;
                        pose.Alpha = Beat(k, .05f, .58f, .08f) * Mathf.Clamp01(energy * 3f);
                    }
                    break;
                case CardKind.Fire:
                    if (layer == 1) { pose.Frame = time * 9f; pose.Scale.y = 1f + .03f * Mathf.Sin(time * 7.3f) * energy; pose.Anchor.y = .70f; }
                    break;
                case CardKind.Chill:
                    pose.Anchor = new Vector2(.5f, .5f);
                    pose.Scale = Vector2.one * (1f + .03f * wave * energy);
                    break;
                case CardKind.CreateWater:
                    k = Loop(2.2f);
                    if (layer == 0)
                    {
                        pose.Anchor = new Vector2(.5f, .84f);
                        pose.Scale = Vector2.one * (1f + (-.12f + .20f * k) * energy);
                        pose.Alpha = 1f - energy * Smooth01((k - .6f) / .38f);
                    }
                    else { pose.Shift.y = -.04f * Beat(k - .35f, .30f, .02f, .32f) * energy; pose.Scale = new Vector2(1f + .03f * wave * energy, 1f - .03f * wave * energy); }
                    break;
                case CardKind.CreateIce:
                    pose.Scale = Vector2.one * (1f - .05f * (.5f - .5f * wave) * energy);
                    break;
                case CardKind.Function:
                    pose.Shift.y = -.018f * (.5f + .5f * wave) * energy;
                    break;
            }
            return pose;
        }

        /// <summary>Draws a square picture so that it covers the slot, cropping instead of stretching.</summary>
        private static void DrawSpellPicture(Rect slot, CardKind kind, float energy, float phase = 0f)
        {
            int index = SpellArtIndex(kind);
            if (index < 0 || index >= SpellArtLayout.Pictures.Length || slot.width <= 0f || slot.height <= 0f) return;
            var picture = SpellArtLayout.Pictures[index];
            float cover = Mathf.Max(slot.width, slot.height);
            float size = Mathf.Min(cover, Mathf.Min(slot.width, slot.height) * 1.2f);
            Rect Square(float side) => new(slot.center.x - side * .5f, slot.center.y - side * .52f, side, side);
            // On a turned card the background and the painted pieces lie at different depths.
            var look = pictureLook;
            var ground = Square(cover * (look == Vector2.zero ? 1.04f : 1.14f));
            ground.position += new Vector2(look.x, -look.y) * (cover * .07f);
            DrawPiece(slot, ground, picture.Ground, 1f);
            var whole = Square(size);
            float time = Time.unscaledTime + index * .73f + phase;
            // Resting cards move one after another and pause in between; a card under the pointer plays all the time.
            float turn = Beat(Mathf.Repeat(Time.unscaledTime / 11f + index * .381f, 1f), .06f, .30f, .06f);
            energy *= Mathf.Lerp(turn, 1f, Mathf.InverseLerp(IdleEnergy, FullEnergy, energy));
            for (int i = 0; i < picture.Layers.Length; i++)
            {
                var layer = picture.Layers[i];
                var pose = PoseOf(kind, i, time, energy);
                Rect box = layer.Box;
                float depth = .055f + .022f * i;
                float x = pose.Anchor.x + (box.x - pose.Anchor.x) * pose.Scale.x + pose.Shift.x - look.x * depth;
                float y = pose.Anchor.y + (box.y - pose.Anchor.y) * pose.Scale.y + pose.Shift.y + look.y * depth;
                var dest = new Rect(whole.x + x * size, whole.y + y * size, box.width * pose.Scale.x * size, box.height * pose.Scale.y * size);
                int count = layer.Frames.Length;
                int frame = Mathf.FloorToInt(pose.Frame);
                DrawPiece(slot, dest, layer.Frames[(frame % count + count) % count], pose.Alpha);
                float blend = pose.Frame - frame;
                if (count > 1 && blend > .01f && (kind != CardKind.Pause || frame + 1 < count))
                    DrawPiece(slot, dest, layer.Frames[((frame + 1) % count + count) % count], pose.Alpha * blend);
            }
            float motes = Mathf.InverseLerp(.80f, 1f, energy);
            if (motes > 0f) DrawMotes(slot, kind, time, motes);
        }

        // A few drifting specks on the card under the pointer: snow falls, embers and the rest rise.
        private static void DrawMotes(Rect slot, CardKind kind, float time, float strength)
        {
            var tint = CardNotes.Tint(CardNotes.Of(kind).Family);
            var saved = GUI.color;
            bool falls = kind is CardKind.Chill or CardKind.CreateIce;
            for (int i = 0; i < 9; i++)
            {
                float seed = i * 12.9898f, life = Mathf.Repeat(time * (.16f + .05f * (i % 3)) + i * .37f, 1f);
                float x = Mathf.Repeat(Mathf.Sin(seed) * 43758.547f, 1f) + .03f * Mathf.Sin(time * 1.3f + i);
                float size = slot.width * (.018f + .012f * (i % 3));
                var centre = new Vector2(slot.x + slot.width * Mathf.Clamp(x, .04f, .96f),
                    slot.y + slot.height * (falls ? .05f + .9f * life : .95f - .9f * life));
                GUI.color = new Color(Mathf.Lerp(tint.r, 1f, .55f), Mathf.Lerp(tint.g, 1f, .55f), Mathf.Lerp(tint.b, 1f, .55f),
                    saved.a * .55f * strength * Mathf.Sin(life * Mathf.PI));
                var dest = new Rect(centre.x - size, centre.y - size, size * 2f, size * 2f);
                if (ClipPiece(slot, dest, new Rect(0, 0, 1, 1), out var shown, out var part))
                    GUI.DrawTextureWithTexCoords(shown, SoftDot(), part, true);
            }
            GUI.color = saved;
        }

        internal static float CardPlateTop(Rect card) => CardTitleArea(card).y - Mathf.Max(1f, card.height * .022f);

        /// <summary>Shadow, picture, name plate and metal frame: everything on a card except its texts.</summary>
        private static bool DrawCardBody(Rect r, CardKind kind, int side, Color outline, float energy)
        {
            if (!CardTexturesReady()) return false;
            int column = FrameColumn(side);
            var saved = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, saved.a * .42f);
            GUI.DrawTextureWithTexCoords(new Rect(r.x + r.width * .03f, r.y + r.height * .055f, r.width, r.height), cardFrame, FrameCell(3, false), true);
            GUI.color = saved;
            float thick = r.width * .016f, round = r.width * .075f;
            if (outline.a > 0f)
            {
                float edge = Mathf.Max(1.5f, r.width * .028f);
                GUI.DrawTexture(new Rect(r.x - edge, r.y - edge, r.width + 2f * edge, r.height + thick + 2f * edge), Texture2D.whiteTexture,
                    ScaleMode.StretchToFill, true, 0, new Color(outline.r, outline.g, outline.b, outline.a * saved.a), 0, r.width * .075f + edge);
            }
            // The lower edge of the card: a dark side with a lit line right under the frame.
            var metal = side == 0 ? new Color(.34f, .46f, .60f) : side == 1 ? new Color(.66f, .41f, .14f) : new Color(.56f, .39f, .19f);
            GUI.DrawTexture(new Rect(r.x, r.y + thick, r.width, r.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(metal.r * .42f, metal.g * .42f, metal.b * .42f, saved.a), 0, round);
            GUI.DrawTexture(new Rect(r.x, r.y + thick * .45f, r.width, r.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(metal.r * .85f, metal.g * .85f, metal.b * .85f, saved.a), 0, round);
            float inset = r.width * .034f, plateTop = CardPlateTop(r);
            DrawSpellPicture(new Rect(r.x + inset, r.y + inset, r.width - 2f * inset, plateTop - r.y - inset + 1f), kind, energy);
            GUI.DrawTextureWithTexCoords(new Rect(r.x + inset, plateTop, r.width - 2f * inset, r.yMax - inset - plateTop), cardFrame, FrameCell(column, true), true);
            GUI.DrawTextureWithTexCoords(r, cardFrame, FrameCell(column, false), true);
            return true;
        }

        private static void DrawCardMark(Rect card, Icon icon, Color ink, float scale)
        {
            float side = 16f * scale, inset = card.width * .062f;
            var chip = new Rect(card.xMax - inset - side, card.y + inset, side, side);
            Rounded(chip, new Color(.05f, .035f, .05f, .82f), 4f * scale);
            DrawIcon(chip, icon, ink, side * .88f);
        }

        /// <summary>A small dark plate keeps the order number and the parameter readable over a picture.</summary>
        private static void DrawCardChip(Rect card, string text, int size, bool right, float scale)
        {
            float width = Mathf.Min(card.width * .55f, (6f + 6.4f * text.Length) * scale), height = 13f * scale;
            float inset = card.width * .062f;
            var chip = new Rect(right ? card.xMax - inset - width : card.x + inset, card.y + inset, width, height);
            GUI.DrawTexture(chip, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(.05f, .035f, .05f, .80f * GUI.color.a), 0, 3.5f * scale);
            Label(chip, text, size, CardLettering, TextAnchor.MiddleCenter, true);
        }
    }
}
