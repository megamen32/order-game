using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const float CardWidth = 68f, CardHeight = 86f, CardGap = 7f;
        private static readonly Color Parchment = new(.83f, .72f, .53f);
        private static readonly Color CardInk = new(.20f, .14f, .095f);
        private static readonly Color Ink = new(.024f, .038f, .063f);
        private static readonly Color Tile = new(.067f, .099f, .153f);
        private static readonly Color Letter = new(.91f, .95f, 1f);
        private static readonly Color Muted = new(.57f, .66f, .76f);
        private static readonly CardKind[] Shelf =
        {
            CardKind.CreateCube, CardKind.CreateSphere, CardKind.Push, CardKind.Split, CardKind.Compress,
            CardKind.Grow, CardKind.Shrink, CardKind.Heavier, CardKind.Lighter, CardKind.Spin
        };
        private static readonly string[] ShelfIcon = { "□", "●", "→", "÷", "><", "+", "−", "↓", "↑", "↻" };
        private readonly int[] shownLanes = { 0, 2 };
        private readonly Rect[] laneStrips = new Rect[2];
        private int moveLane = -1, moveIndex = -1;
        private bool DraggingCard => dragCard >= 0 || moveLane >= 0;
        private int dragCard = -1;
        private Vector2 dragStart;
        private bool dragMoved;
        private bool hudReady;
        private Rect shelfBounds;

        private void PrepareHud(Camera camera)
        {
            // On platforms with touch Unity maps the primary tap/drag to the same pointer
            // stream used by the mouse. The HUD has no hover-only or right-click actions.
            Input.simulateMouseWithTouches = true;
            camera.rect = new Rect(0, .20f, 1, .75f);
            camera.orthographicSize = 3.65f;
            PrepareArenaCamera(camera);
            hudReady = true;
            var captureFile = System.Environment.GetEnvironmentVariable("ORDER_HUD_CAPTURE");
            if (!string.IsNullOrWhiteSpace(captureFile)) StartCoroutine(CaptureHud(captureFile));
        }

        private System.Collections.IEnumerator CaptureHud(string file)
        {
            Application.runInBackground = true;
            float timeout = Time.realtimeSinceStartup + 10f;
            while (!UnityEngine.Rendering.SplashScreen.isFinished && Time.realtimeSinceStartup < timeout)
                yield return null;
            yield return new WaitForSecondsRealtime(.35f);
            yield return new WaitForEndOfFrame();
            // Exercise the same release handler used by a tap and by drag/drop.
            lane = 0;
            selected = -1;
            bool cube = DropCard(0, false, ShelfButton(shelfBounds, 0).center, shelfBounds);
            bool push = DropCard(2, false, ShelfButton(shelfBounds, 2).center, shelfBounds);
            Rect strip = laneStrips[0];
            float midY = strip.center.y;
            bool beforePush = DropCard(4, true, new Vector2((ChainCard(strip, 2, 0).xMax + ChainCard(strip, 2, 1).xMin) * .5f, midY), shelfBounds);
            bool start = DropCard(8, true, new Vector2(strip.x + 1, midY), shelfBounds);
            bool end = DropCard(7, true, new Vector2(strip.xMax - 2, midY), shelfBounds);
            bool extra = DropCard(8, true, new Vector2(strip.xMax - 2, midY), shelfBounds);
            bool moved = MovePlacedCard(0, 3, 0, 0);
            var expected = new[] { CardKind.Push, CardKind.Lighter, CardKind.CreateCube,
                CardKind.Compress, CardKind.Heavier, CardKind.Lighter };
            if (!cube || !push || !beforePush || !start || !end || !extra || !moved ||
                cards[0].Count != expected.Length ||
                !System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.Select(cards[0], c => c.Kind), expected) ||
                DropCard(6, true, Vector2.zero, shelfBounds) || !VerifyCompactChain(strip))
            {
                Debug.LogError("ORDER_HUD_POINTER_CHECK_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_HUD_POINTER_CHECK_OK");
            if (!VerifyArenaCamera())
            {
                Debug.LogError("ORDER_CAMERA_CHECK_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_CAMERA_CHECK_OK");
            yield return new WaitForSecondsRealtime(.18f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 40 && !System.IO.File.Exists(file); i++)
                yield return new WaitForSecondsRealtime(.1f);
            yield return new WaitForSecondsRealtime(.2f);
            Application.Quit(System.IO.File.Exists(file) ? 0 : 1);
        }

        private void OnGUI()
        {
            if (!hudReady || shadow == null) return;
            float scale = Mathf.Min(Screen.width / 1120f, Screen.height / 730f);
            if (scale <= 0) return;
            float width = Screen.width / scale, height = Screen.height / scale;
            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1));
            try { DrawHud(width, height); }
            finally { GUI.matrix = saved; }
        }

        private void DrawHud(float width, float height)
        {
            bool editing = cast == null;
            float left = (width - Mathf.Min(1150, width - 52)) * .5f;
            float wide = width - 2 * left;
            float top = height - 157;
            var sideColor = lane < 2 ? Blue : Gold;

            Fill(new Rect(left, 22, 30, 3), Blue);
            Fill(new Rect(left + 35, 22, 14, 3), Gold);
            Label(new Rect(left, 29, 320, 35), "ПОРЯДОК", 30, Letter, TextAnchor.MiddleLeft, true);
            Label(new Rect(left + 1, 66, 330, 19), "АРЕНА   /   ДУЭЛЬ ЗАКЛИНАНИЙ", 12, Muted);
            var status = editing ? "СБОРКА" : reveal ? verdict switch
            {
                RoundVerdict.LeftWins => "ПОБЕДА СИНИХ",
                RoundVerdict.RightWins => "ПОБЕДА ЯНТАРНЫХ",
                _ => "НЕТ ПОБЕДИТЕЛЯ"
            } : "РОЗЫГРЫШ";
            var statusColor = reveal && verdict == RoundVerdict.RightWins ? Gold : Blue;
            Panel(new Rect(left + wide - 221, 34, 221, 42), Tile, statusColor * .5f);
            Label(new Rect(left + wide - 214, 34, 208, 42), status, 13, statusColor, TextAnchor.MiddleCenter, true);
            DrawCameraControls(left, wide);

            Panel(new Rect(left, top, wide, 44), new Color(.12f, .087f, .063f), new Color(.33f, .24f, .15f));
            Label(new Rect(left + 15, top + 8, 155, 28), "ЗАКЛИНАНИЯ", 14, Letter, TextAnchor.MiddleLeft, true);
            string hint = selected >= 0 ? "Добавление перед выбранной картой" : "Перетащи карту в любое место цепочки";
            Label(new Rect(left + 167, top + 8, wide - 590, 28), hint, 13, Muted);
            if (selected >= 0 && editing)
            {
                var rect = new Rect(left + wide - 417, top + 7, 110, 32);
                var prior = cards[lane][selected];
                if (prior.Kind is CardKind.Split or CardKind.Compress or CardKind.Push)
                {
                    var label = prior.Kind == CardKind.Push ? "Цель" : "Ось " + Axis(prior.Black);
                    if (Button(rect, label, Tile, sideColor, true)) ChangeModifier();
                }
                if (Button(new Rect(left + wide - 300, top + 7, 96, 32), "Убрать", Tile, Muted, true))
                {
                    cards[lane].RemoveAt(selected);
                    selected = -1;
                    Refresh();
                }
            }

            var main = new Rect(left + wide - 192, top + 6, 178, 34);
            var primary = editing ? "Разыграть" : reveal ? "Новая дуэль" : "Разыгрывается";
            if (Button(main, primary, editing || reveal ? new Color(.13f, .25f, .37f) : Tile,
                    editing || reveal ? Letter : Muted, editing || reveal))
            {
                if (editing) Cast();
                else Refresh();
            }

            var shelf = new Rect((width - 750) * .5f, top + 53, 750, CardHeight);
            shelfBounds = shelf;
            laneStrips[0] = ChainStrip(width, height, 0);
            laneStrips[1] = ChainStrip(width, height, 1);

            Event e = Event.current;
            if (!editing) dragCard = moveLane = moveIndex = -1;
            if (DraggingCard && e.type == EventType.MouseDrag)
            {
                dragMoved |= (e.mousePosition - dragStart).sqrMagnitude > 49;
                e.Use();
            }
            if (DraggingCard && e.type == EventType.MouseUp && e.button == 0)
            {
                if (dragCard >= 0) DropCard(dragCard, dragMoved, e.mousePosition, shelf);
                else if (dragMoved && FindInsertion(e.mousePosition, out int target, out int at))
                    MovePlacedCard(moveLane, moveIndex, target, at);
                else if (!dragMoved)
                {
                    lane = moveLane;
                    selected = moveIndex;
                }
                dragCard = moveLane = moveIndex = -1;
                e.Use();
            }

            DrawLane(0, editing);
            DrawLane(1, editing);
            for (int i = 0; i < Shelf.Length; i++)
            {
                var rect = ShelfButton(shelf, i);
                DrawSpellCard(rect, new Card(Shelf[i]), i == dragCard ? sideColor : Muted, 0);
                if (editing && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
                {
                    dragStart = e.mousePosition;
                    dragMoved = false;
                    dragCard = i;
                    e.Use();
                }
            }

            if (DraggingCard && dragMoved)
            {
                var ghost = new Rect(e.mousePosition.x + 12, e.mousePosition.y - CardHeight - 9, CardWidth, CardHeight);
                Card carried = dragCard >= 0 ? new Card(Shelf[dragCard]) : cards[moveLane][moveIndex];
                DrawSpellCard(ghost, carried, sideColor, 0);
            }
        }

        private bool DropCard(int from, bool dragged, Vector2 position, Rect shelf)
        {
            if (cast != null || from < 0 || from >= Shelf.Length) return false;
            var card = new Card(Shelf[from]);
            if (!dragged)
                return ShelfButton(shelf, from).Contains(position) &&
                       InsertAt(lane, selected < 0 ? cards[lane].Count : selected, card);
            if (!FindInsertion(position, out int target, out int index)) return false;
            selected = -1;
            return InsertAt(target, index, card);
        }

        private bool MovePlacedCard(int source, int index, int target, int at)
        {
            if (source == target && (at == index || at == index + 1)) return false;
            var card = cards[source][index];
            cards[source].RemoveAt(index);
            if (source == target && at > index) at--;
            selected = -1;
            return InsertAt(target, at, card);
        }

        private static Rect ChainStrip(float width, float height, int side)
        {
            float wide = Mathf.Min(width - 296, 830f);
            float top = Mathf.Min(height * .53f, height - 344f);
            return new Rect((width - wide) * .5f, top + side * 89, wide, CardHeight);
        }

        private static Rect ChainControlRect(Rect strip) => new(strip.x - 113, strip.y + 21, 107, 47);

        private static Rect ChainCard(Rect strip, int count, int index)
        {
            int length = Mathf.Max(1, count);
            float scale = Mathf.Min(1, (strip.width - 12) / (length * (CardWidth + CardGap) - CardGap));
            float step = scale * (CardWidth + CardGap);
            float total = (length * (CardWidth + CardGap) - CardGap) * scale;
            return new Rect(strip.center.x - total * .5f + index * step, strip.center.y - CardHeight * scale * .5f,
                CardWidth * scale, CardHeight * scale);
        }

        private static int InsertionAt(Rect strip, int count, float x)
        {
            if (count == 0) return 0;
            Rect first = ChainCard(strip, count, 0);
            float stride = first.width * (1 + CardGap / CardWidth);
            return Mathf.Clamp(Mathf.FloorToInt((x - first.center.x) / stride) + 1, 0, count);
        }

        private static bool VerifyCompactChain(Rect strip)
        {
            const int count = 18;
            Rect first = ChainCard(strip, count, 0), last = ChainCard(strip, count, count - 1);
            return first.width < CardWidth && first.xMin > strip.xMin && last.xMax < strip.xMax &&
                   InsertionAt(strip, count, first.xMin) == 0 && InsertionAt(strip, count, last.xMax) == count &&
                   InsertionAt(strip, count, (ChainCard(strip, count, 8).xMax +
                       ChainCard(strip, count, 9).xMin) * .5f) == 9;
        }

        private bool FindInsertion(Vector2 point, out int target, out int index)
        {
            for (int side = 0; side < laneStrips.Length; side++)
            {
                var strip = laneStrips[side];
                if (!strip.Contains(point)) continue;
                target = shownLanes[side];
                index = InsertionAt(strip, cards[target].Count, point.x);
                return true;
            }
            target = index = -1;
            return false;
        }

        private void DrawLane(int side, bool editing)
        {
            int visible = shownLanes[side];
            var tint = side == 0 ? Blue : Gold;
            bool active = lane == visible;
            Rect strip = laneStrips[side], controls = ChainControlRect(strip);
            var dark = new Color(.16f, .113f, .075f, .94f);
            Panel(controls, dark, active ? tint * .6f : new Color(.37f, .27f, .17f));
            Label(new Rect(controls.x + 4, controls.y + 2, 99, 17), side == 0 ? "СИНИЕ" : "ЯНТАРНЫЕ", 11, tint,
                TextAnchor.MiddleCenter, true);
            for (int j = 0; j < 2; j++)
            {
                var r = new Rect(controls.x + 4 + j * 50, controls.y + 20, 49, 23);
                int index = side * 2 + j;
                if (Button(r, j == 0 ? "Центр" : "Фланг", index == visible ? dark : Ink,
                            index == visible ? tint : Muted, editing && !DraggingCard))
                {
                    shownLanes[side] = index;
                    lane = index;
                    selected = -1;
                }
            }

            int count = cards[visible].Count;
            if (count == 0)
            {
                var guide = new Rect(strip.center.x - 103, strip.center.y - 20, 206, 40);
                Panel(guide, dark, tint * .42f);
                Label(guide, "Положи первую карту", 13, Letter, TextAnchor.MiddleCenter);
            }
            for (int i = 0; i < count; i++)
            {
                var card = ChainCard(strip, count, i);
                bool chosen = active && selected == i;
                DrawSpellCard(card, cards[visible][i], chosen ? tint : tint * .76f, i + 1);
                var e = Event.current;
                if (editing && !DraggingCard && e.type == EventType.MouseDown && e.button == 0 &&
                    card.Contains(e.mousePosition))
                {
                    moveLane = visible;
                    moveIndex = i;
                    dragStart = e.mousePosition;
                    dragMoved = false;
                    e.Use();
                }
            }

            if (editing && !DraggingCard && Event.current.type == EventType.MouseDown &&
                Event.current.button == 0 && strip.Contains(Event.current.mousePosition))
            {
                lane = visible;
                selected = -1;
                Event.current.Use();
            }
            if (DraggingCard && dragMoved && FindInsertion(Event.current.mousePosition, out int target, out int at) &&
                target == visible)
            {
                Rect reference = ChainCard(strip, count, Mathf.Min(at, Mathf.Max(0, count - 1)));
                float padding = reference.width / CardWidth * CardGap * .5f;
                float markerX = count == 0 ? strip.center.x : at == count ? reference.xMax + padding :
                    reference.xMin - padding;
                Fill(new Rect(markerX - 1.5f, reference.y - 2, 3, reference.height + 4), tint);
            }
        }

        private static void DrawSpellCard(Rect r, Card spell, Color border, int index)
        {
            Panel(new Rect(r.x + 2, r.y + 3, r.width, r.height), Ink, Ink);
            Panel(r, Parchment, border);
            float scale = r.width / CardWidth;
            if (r.width < 18) return;
            Color washed = new(.67f, .53f, .34f);
            string tag = spell.Kind is CardKind.Split or CardKind.Compress ? Axis(spell.Black) :
                spell.Black == Modifier.AimAtVial ? "Ц" : "";
            if (index > 0) Label(new Rect(r.x + 4 * scale, r.y, r.width * .4f, 16 * scale), index.ToString(),
                Mathf.Max(6, Mathf.RoundToInt(10 * scale)), CardInk, TextAnchor.MiddleLeft, true);
            if (tag.Length > 0) Label(new Rect(r.x + r.width * .6f - 3 * scale, r.y, r.width * .4f, 16 * scale),
                tag, Mathf.Max(6, Mathf.RoundToInt(11 * scale)), CardInk, TextAnchor.MiddleRight, true);
            var art = new Rect(r.x + r.width * .17f, r.y + r.height * .21f, r.width * .66f, r.height * .42f);
            Panel(art, washed, CardInk);
            int i = System.Array.IndexOf(Shelf, spell.Kind);
            if (i >= 0) Label(art, ShelfIcon[i], Mathf.Max(8, Mathf.RoundToInt(25 * scale)),
                CardInk, TextAnchor.MiddleCenter, true);
            if (r.width >= 32) Label(new Rect(r.x + 2 * scale, r.y + r.height * .68f, r.width - 4 * scale,
                r.height * .25f), CardLabel(spell.Kind), Mathf.Max(7, Mathf.RoundToInt(10 * scale)),
                CardInk, TextAnchor.MiddleCenter, true);
        }

        private void ChangeModifier()
        {
            var card = cards[lane][selected];
            var next = card.Kind == CardKind.Push
                ? card.Black == Modifier.AimAtVial ? Modifier.None : Modifier.AimAtVial
                : card.Black switch { Modifier.AxisY => Modifier.AxisZ, Modifier.AxisZ => Modifier.AxisX, _ => Modifier.AxisY };
            cards[lane][selected] = new Card(card.Kind, next);
            Refresh();
        }

        private static string Axis(Modifier black) => black == Modifier.AxisZ ? "Z" : black == Modifier.AxisY ? "Y" : "X";
        private static Rect ShelfButton(Rect r, int i) =>
            new Rect(r.x + (i + .5f) * (r.width / Shelf.Length) - CardWidth * .5f, r.y, CardWidth, r.height);
        private static void Fill(Rect r, Color c)
        {
            var last = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = last;
        }

        private static void Panel(Rect r, Color fill, Color border)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, border, 0, 7);
            var inner = new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2);
            GUI.DrawTexture(inner, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, fill, 0, 6);
        }

        private static bool Button(Rect r, string text, Color fill, Color color, bool enabled)
        {
            Panel(r, fill, color * .55f);
            Label(r, text, 13, color, TextAnchor.MiddleCenter, true);
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private static readonly System.Collections.Generic.Dictionary<(int, TextAnchor, bool), GUIStyle> Styles = new();
        private static void Label(Rect r, string text, int size, Color color,
            TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
        {
            var key = (size, align, bold);
            if (!Styles.TryGetValue(key, out var style))
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = align,
                    fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, clipping = TextClipping.Clip };
                Styles.Add(key, style);
            }
            style.normal.textColor = color;
            GUI.Label(r, text, style);
        }
    }
}
