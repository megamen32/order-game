using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    // The order of the cells in OrderIcons.png, painted by Tools/draw_order_icons.py.
    internal enum Icon
    {
        Play, Pause, StepBack, StepForward, ToStart, Loop, Undo, Redo,
        Menu, Gear, Help, Book, Close, Check, Lock, Target,
        Right, Left, Down, Up, Plus, Trash, Camera, Cube,
        Eye, Clock, Share, Shield, Sword, Robot, People, Globe,
        Folder, Save, Hand, Vial, Broken, Trophy, Speed, Grip, Corner, Exit, Bulb, Star,
        Dot, Minus, Flip, Mouse
    }

    /// <summary>One look for every panel, button, icon and text of the interface.</summary>
    internal sealed partial class DuelPrototype
    {
        internal const int IconColumns = 8, IconRows = 6;
        private const string AdvancedKey = "Order.Interface.v1.Advanced";
        private static readonly Color Bronze = new(.60f, .47f, .30f);
        private static readonly Color Glass = new(.075f, .070f, .072f, .86f);
        private static readonly Color Lively = new(.47f, .085f, .058f);             // the red lacquer of the main action
        private static Texture2D iconAtlas, sheen, fade;

        // Exact coordinates, tempo, functions and row handles stay available, but not in everybody's way.
        private bool detailedInterface;
        private bool advancedHud => detailedInterface && !lessonOpen;

        private void LoadInterfacePreferences() => detailedInterface = PlayerPrefs.GetInt(AdvancedKey, 0) != 0;

        private void SetAdvancedHud(bool value)
        {
            detailedInterface = value;
            if (!value) { timedAppend = false; replaySpeedMenuOpen = false; if (functionRangeOpen) CancelFunctionRange(); }
            PlayerPrefs.SetInt(AdvancedKey, value ? 1 : 0);
            PlayerPrefs.Save();
        }

        private static Texture2D Column(System.Func<float, Color> at)
        {
            const int size = 64;
            var texture = new Texture2D(1, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < size; y++) texture.SetPixel(0, y, at(y / (size - 1f)));
            texture.Apply(false, true);
            return texture;
        }

        // Lit from above; multiplied by the colour of a panel or a button.
        private static Texture2D Sheen() => sheen != null ? sheen : sheen = Column(t =>
        {
            float light = Mathf.Lerp(.74f, 1f, t);
            return new Color(light, light, light, 1f);
        });

        /// <summary>Opaque at the bottom, clear at the top.</summary>
        private static Texture2D Fade() => fade != null ? fade : fade = Column(t => new Color(1f, 1f, 1f, 1f - t * t * (3f - 2f * t)));

        private static Color Dim(Color color, float alpha) => new(color.r, color.g, color.b, color.a * alpha);

        private static void Rounded(Rect r, Color color, float radius, Texture texture = null) =>
            GUI.DrawTexture(r, texture != null ? texture : Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Dim(color, GUI.color.a), 0, radius);

        private static void Outline(Rect r, Color color, float width, float radius) =>
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Dim(color, GUI.color.a), width, radius);

        /// <summary>A small piece is a tag cut from tinted iron, a large one a dark tray with an uneven edge.</summary>
        private static void Panel(Rect r, Color fill, Color border)
        {
            if (Event.current.type != EventType.Repaint) return;
            bool tag = r.height <= 42f && r.width <= 420f;
            if (DrawPlate(r, tag ? Plate.Iron : Plate.Tray, fill, Color.Lerp(tag ? Steel : Gilt, border, .55f), false, Mathf.RoundToInt(r.width))) return;
            float radius = Mathf.Min(8f, Mathf.Min(r.width, r.height) * .3f);
            Rounded(r, new Color(Mathf.Min(1f, fill.r * 1.16f), Mathf.Min(1f, fill.g * 1.16f), Mathf.Min(1f, fill.b * 1.16f), fill.a), radius, Sheen());
            Outline(r, border, 1.2f, radius);
        }

        /// <summary>A board lying above everything else, its corners bound in brass.</summary>
        private static void Window(Rect r, Color accent)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (DrawPlate(r, Plate.Board, new Color(.080f, .073f, .074f, .96f), Color.Lerp(Gilt, accent, .45f), false, 0, true)) return;
            Rounded(r, new Color(.080f, .073f, .074f, .965f), 12f, Sheen());
            Outline(r, accent, 1.5f, 12f);
        }

        /// <summary>A thin inked line with a stud in the middle.</summary>
        private static void Rule(Rect r, Color color)
        {
            if (!DrawPlate(r, Plate.Rule, Color.white, color)) Fill(new Rect(r.x, r.center.y - .6f, r.width, 1.2f), Dim(color, .55f));
        }

        // Hover grows and fades instead of switching; one value per place on the screen.
        private static readonly Dictionary<int, (float Value, float Time)> hovered = new();
        private static float Hover(Rect r, bool over)
        {
            int key = System.HashCode.Combine(Mathf.RoundToInt(r.x), Mathf.RoundToInt(r.y), Mathf.RoundToInt(r.width));
            float now = Time.unscaledTime;
            bool known = hovered.TryGetValue(key, out var state);
            if (!known && !over) return 0f;
            float value = Mathf.MoveTowards(state.Value, over ? 1f : 0f, known ? Mathf.Clamp(now - state.Time, 0f, .05f) / .12f : 0f);
            if (Event.current.type != EventType.Repaint) return state.Value;
            if (value <= 0f && !over) hovered.Remove(key); else hovered[key] = (value, now);
            return value;
        }

        internal static Rect IconRegion(Icon icon)
        {
            int cell = (int)icon, column = cell % IconColumns, row = cell / IconColumns;
            return new Rect(column / (float)IconColumns, 1f - (row + 1f) / IconRows, 1f / IconColumns, 1f / IconRows);
        }

        private static void DrawIcon(Rect area, Icon icon, Color color, float size)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (iconAtlas == null) iconAtlas = Resources.Load<Texture2D>("OrderIcons");
            if (iconAtlas == null) return;
            var saved = GUI.color;
            GUI.color = Dim(color, saved.a);
            GUI.DrawTextureWithTexCoords(new Rect(area.center.x - size * .5f, area.center.y - size * .5f, size, size), iconAtlas, IconRegion(icon), true);
            GUI.color = saved;
        }

        private static bool Lacquered(Color fill) => Mathf.Max(fill.r, fill.b) - Mathf.Min(fill.r, Mathf.Min(fill.g, fill.b)) > .28f;

        /// <summary>
        /// The main action is a pointed lacquer plate, a square button is a coin, all others are pieces of forged iron.
        /// Hover warms the metal, pressing sinks it by a pixel. Returns the shifted content area.
        /// </summary>
        private static Rect ButtonFace(Rect r, Color fill, Color edge, bool enabled, int seed = 0)
        {
            bool over = enabled && GUI.enabled && r.Contains(Event.current.mousePosition);
            bool down = over && Input.GetMouseButton(0);
            float warm = Hover(r, over);
            if (down) r.y += 1.2f;
            if (Event.current.type != EventType.Repaint) return r;
            bool lacquer = Lacquered(fill), coin = r.width <= r.height * 1.25f && r.width <= 46f;
            var kind = coin ? Plate.Coin : lacquer && r.width > r.height * 1.6f ? Plate.Lacquer : Plate.Iron;
            var metal = lacquer ? Gilt : Color.Lerp(Steel, edge, .25f);
            var body = fill;
            if (coin && !lacquer) body = new Color(fill.r * .92f, fill.g * .92f, fill.b * .92f, fill.a);
            if (seed == 0) seed = Mathf.RoundToInt(r.x * .37f + r.y * .61f);
            var saved = GUI.color;
            if (!enabled) GUI.color = Dim(new Color(saved.r * .62f, saved.g * .62f, saved.b * .62f, saved.a), .72f);
            else if (down) GUI.color = new Color(saved.r * .82f, saved.g * .82f, saved.b * .82f, saved.a);
            if (!DrawPlate(r, kind, body, metal, false, seed))
            {
                if (over) fill = Color.Lerp(fill, new Color(1f, .82f, .50f, fill.a), .2f);
                Rounded(r, fill, Mathf.Min(8f, r.height * .3f), Sheen());
                Outline(r, edge, 1.2f, Mathf.Min(8f, r.height * .3f));
            }
            else if (warm > 0f) DrawPlate(r, kind, body, metal, true, seed, false, Smooth01(warm));
            GUI.color = saved;
            return r;
        }

        private static readonly Dictionary<(int, TextAnchor), GUIStyle> CarvedStyles = new();
        private static GUIStyle CarvedStyle(int size, TextAnchor align)
        {
            if (!CarvedStyles.TryGetValue((size, align), out var style))
            {
                style = WithDisplayFont(new GUIStyle(GUI.skin.label) { fontSize = size, alignment = align, clipping = TextClipping.Overflow, wordWrap = false, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) });
                CarvedStyles.Add((size, align), style);
            }
            return style;
        }

        private static float CarvedWidth(string text, int size) => CarvedStyle(size, TextAnchor.MiddleLeft).CalcSize(new GUIContent(text)).x;

        /// <summary>The largest size, not above the wanted one, at which the words fit.</summary>
        private static int CarvedSize(string text, int size, float room)
        {
            while (size > 9 && CarvedWidth(text, size) > room) size--;
            return size;
        }

        /// <summary>Words struck into metal: a dark cut above and to the left of the bright letters.</summary>
        private static void Carved(Rect r, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleCenter)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            var style = CarvedStyle(size, align);
            text = BrowserLabelText(text, style);
            style.normal.textColor = new Color(.02f, .012f, .010f, .80f * color.a);
            GUI.Label(new Rect(r.x, r.y + 1.3f, r.width, r.height), text, style);
            GUI.Label(new Rect(r.x - .6f, r.y - .7f, r.width, r.height), text, style);
            style.normal.textColor = color;
            GUI.Label(r, text, style);
        }

        private static bool Button(Rect r, string text, Color fill, Color color, bool enabled)
        {
            var face = ButtonFace(r, fill, color * .55f, enabled, text.Length + 1);
            float room = r.width - (Lacquered(fill) ? r.height * .7f : 12f);
            Carved(face, text, CarvedSize(text, 15, room), enabled ? color : Dim(color, .45f));
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        // A picture beside the words stays only where it says something the words do not.
        private static bool TellingIcon(Icon icon) => icon is Icon.Play or Icon.Pause or Icon.Sword or Icon.Target;

        private static bool Button(Rect r, Icon icon, string text, Color fill, Color color, bool enabled, int size = 14)
        {
            if (!TellingIcon(icon)) return CarvedButton(r, text, fill, color, enabled, size + 2);
            var face = ButtonFace(r, fill, color * .55f, enabled, text.Length + 1);
            if (!enabled) color = Dim(color, .45f);
            float mark = Mathf.Min(r.height * .60f, 22f), room = r.width - mark - (Lacquered(fill) ? r.height * .95f : 16f);
            size = CarvedSize(text, size + 2, room);
            float words = CarvedWidth(text, size), start = face.center.x - (mark + 6f + words) * .5f;
            DrawIcon(new Rect(start, face.y + 1.2f, mark, face.height), icon, new Color(.02f, .012f, .010f, .7f * color.a), mark);
            DrawIcon(new Rect(start, face.y, mark, face.height), icon, color, mark);
            Carved(new Rect(start + mark + 6f, face.y, words + 4f, face.height), text, size, color, TextAnchor.MiddleLeft);
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private static bool CarvedButton(Rect r, string text, Color fill, Color color, bool enabled, int size)
        {
            var face = ButtonFace(r, fill, color * .55f, enabled, text.Length + 1);
            Carved(face, text, CarvedSize(text, size, r.width - (Lacquered(fill) ? r.height * .7f : 12f)), enabled ? color : Dim(color, .45f));
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private bool IconButton(Rect r, Icon icon, string tip, bool enabled = true, bool active = false)
        {
            RequestHudTooltip(r, tip);
            var face = ButtonFace(r, active ? Lively : Tile, active ? Gold : Bronze, enabled);
            float mark = Mathf.Min(r.width, r.height) * .60f;
            DrawIcon(new Rect(face.x, face.y + 1.2f, face.width, face.height), icon, new Color(.02f, .012f, .010f, enabled ? .75f : .3f), mark);
            DrawIcon(face, icon, enabled ? active ? Letter : Parchment : Dim(Parchment, .34f), mark);
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>A text field in the look of the other controls.</summary>
        private static GUIStyle fieldStyle;
        private static string TextBox(Rect r, string text, int limit, int size = 14)
        {
            fieldStyle ??= new GUIStyle(LabelStyle(size, TextAnchor.MiddleLeft, false)) { padding = new RectOffset(10, 10, 0, 0), clipping = TextClipping.Clip };
            fieldStyle.fontSize = size;
            fieldStyle.normal.textColor = fieldStyle.focused.textColor = fieldStyle.hover.textColor = Letter;
            GUI.skin.settings.cursorColor = Letter;
            bool over = r.Contains(Event.current.mousePosition);
            if (!DrawPlate(r, Plate.Field, new Color(.050f, .045f, .046f, .95f), Steel, over)) Rounded(r, new Color(.045f, .040f, .040f, .92f), 3f);
            return GUI.TextField(r, text ?? "", limit, fieldStyle);
        }

        private bool Switch(Rect r, string text, bool on)
        {
            Label(new Rect(r.x, r.y, r.width - 50f, r.height), text, 14, on ? Letter : Muted, TextAnchor.MiddleLeft);
            DrawCandle(new Rect(r.xMax - 34f, r.center.y - 17f, 26f, 34f), Ease(6400 + text.GetHashCode() % 997, on), 1f);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) ? !on : on;
        }

        /// <summary>A switch is a candle: lit when the option works, snuffed when it does not.</summary>
        private static void DrawCandle(Rect r, float lit, float strength)
        {
            if (Event.current.type != EventType.Repaint) return;
            float flicker = 1f - .10f * Mathf.PerlinNoise(Time.unscaledTime * 3.1f, r.y * .37f);
            if (!DrawPlate(r, Plate.Snuffed, Color.white, Gilt, false, 0, false, strength))
            {
                Rounded(new Rect(r.center.x - 6f, r.center.y - 6f, 12f, 12f), lit > .5f ? Gold : Dim(Muted, .35f), 6f);
                return;
            }
            if (lit > .01f) DrawPlate(r, Plate.Candle, Color.white, Gilt, false, 0, false, lit * strength * flicker);
        }

        private static readonly Dictionary<(int, TextAnchor, bool), GUIStyle> WrappedStyles = new();
        private static GUIStyle WrappedStyle(int size, TextAnchor align, bool bold)
        {
            var key = (size, align, bold);
            if (!WrappedStyles.TryGetValue(key, out var style))
            {
                style = new GUIStyle(LabelStyle(size, align, bold)) { wordWrap = true, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
                WrappedStyles.Add(key, style);
            }
            return style;
        }

        private static float ParagraphHeight(string text, float width, int size, bool bold = false) =>
            WrappedStyle(size, TextAnchor.UpperLeft, bold).CalcHeight(new GUIContent(text), width);

        private static void Paragraph(Rect r, string text, int size, Color color, TextAnchor align = TextAnchor.UpperLeft, bool bold = false)
        {
            var style = WrappedStyle(size, align, bold);
            style.normal.textColor = color;
            GUI.Label(r, BrowserLabelText(text, style), style);
        }

        // A value per control that moves smoothly towards its target; used for hover movements only.
        private readonly Dictionary<int, (float Value, float Time)> eased = new();
        private float Ease(int key, bool on, float seconds = .14f)
        {
            float now = Time.unscaledTime;
            eased.TryGetValue(key, out var state);
            if (Event.current.type != EventType.Repaint) return Smooth01(state.Value);
            float step = Mathf.Clamp(now - state.Time, 0f, .05f) / seconds;
            float value = Mathf.MoveTowards(state.Value, on ? 1f : 0f, step);
            eased[key] = (value, now);
            return Smooth01(value);
        }

        /// <summary>The dark table edge above and below the arena, melting into the picture.</summary>
        private static void DrawTableEdges(Rect upper, Rect lower)
        {
            var wood = new Color(.075f, .050f, .036f);
            Fill(upper, wood);
            Fill(lower, wood);
            var saved = GUI.color;
            GUI.color = wood;
            if (lower.height > 1f) GUI.DrawTexture(new Rect(lower.x, lower.y - 46f, lower.width, 46f), Fade(), ScaleMode.StretchToFill, true);
            if (upper.height > 1f) GUI.DrawTextureWithTexCoords(new Rect(upper.x, upper.yMax, upper.width, 34f), Fade(), new Rect(0f, 1f, 1f, -1f), true);
            GUI.color = saved;
        }
    }
}
