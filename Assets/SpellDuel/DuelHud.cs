using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const int SlotCount = 5;
        private const float PanelHeight = 258;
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
        private readonly Rect[] visibleSlots = new Rect[2 * SlotCount];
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
            camera.rect = new Rect(0, .23f, 1, .72f);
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
            bool beforePush = DropCard(4, true, visibleSlots[1].center, shelfBounds);
            if (!cube || !push || !beforePush || cards[0].Count != 3 ||
                cards[0][0].Kind != CardKind.CreateCube || cards[0][1].Kind != CardKind.Compress ||
                cards[0][2].Kind != CardKind.Push)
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
            float top = height - PanelHeight - 16;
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

            Panel(new Rect(left, top, wide, PanelHeight), Ink, new Color(.24f, .33f, .44f));
            Fill(new Rect(left + 1, top + 1, wide - 2, 2), new Color(.24f, .38f, .56f));
            Label(new Rect(left + 15, top + 10, 187, 28), "ДОРОЖКИ", 14, Letter, TextAnchor.MiddleLeft, true);
            string hint = selected >= 0 ? "Добавление перед выбранной картой" : "Тапни карту или перетащи её на дорожку";
            Label(new Rect(left + 190, top + 9, wide - 630, 30), hint, 13, Muted);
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

            DrawLane(0, new Rect(left + 13, top + 48, wide - 26, 54), editing);
            DrawLane(1, new Rect(left + 13, top + 108, wide - 26, 54), editing);
            var shelf = new Rect(left + 13, top + 177, wide - 26, 66);
            shelfBounds = shelf;

            Event e = Event.current;
            if (!editing) dragCard = -1;
            if (dragCard >= 0 && e.type == EventType.MouseDrag)
            {
                dragMoved |= (e.mousePosition - dragStart).sqrMagnitude > 49;
                e.Use();
            }
            if (dragCard >= 0 && e.type == EventType.MouseUp)
            {
                DropCard(dragCard, dragMoved, e.mousePosition, shelf);
                dragCard = -1;
                e.Use();
            }
            for (int i = 0; i < Shelf.Length; i++)
            {
                var rect = ShelfButton(shelf, i);
                Panel(rect, Tile, i == dragCard ? sideColor : new Color(.17f, .23f, .32f));
                Label(new Rect(rect.x, rect.y + 5, rect.width, 25), ShelfIcon[i], 20, editing ? sideColor : Muted,
                    TextAnchor.MiddleCenter, true);
                Label(new Rect(rect.x + 2, rect.y + 31, rect.width - 4, 26), CardLabel(Shelf[i]), 12,
                    editing ? Letter : Muted, TextAnchor.MiddleCenter, true);
                if (editing && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
                {
                    dragStart = e.mousePosition;
                    dragMoved = false;
                    dragCard = i;
                    e.Use();
                }
            }

            if (dragCard >= 0 && dragMoved)
            {
                var ghost = new Rect(e.mousePosition.x + 15, e.mousePosition.y - 48, 118, 44);
                Panel(ghost, Tile, sideColor);
                Label(ghost, CardLabel(Shelf[dragCard]), 13, Letter, TextAnchor.MiddleCenter, true);
            }
        }

        private bool DropCard(int from, bool dragged, Vector2 position, Rect shelf)
        {
            if (cast != null || from < 0 || from >= Shelf.Length) return false;
            var kind = Shelf[from];
            if (!dragged && ShelfButton(shelf, from).Contains(position))
            {
                int count = cards[lane].Count;
                Insert(new Card(kind));
                return cards[lane].Count == count + 1;
            }
            if (!dragged) return false;
            for (int i = 0; i < visibleSlots.Length; i++)
            {
                if (!visibleSlots[i].Contains(position)) continue;
                lane = shownLanes[i / SlotCount];
                int count = cards[lane].Count;
                int slot = i % SlotCount;
                selected = slot < count ? slot : -1;
                Insert(new Card(kind));
                return cards[lane].Count == count + 1;
            }
            return false;
        }

        private void DrawLane(int side, Rect row, bool editing)
        {
            int visible = shownLanes[side];
            var tint = side == 0 ? Blue : Gold;
            bool active = lane == visible;
            Panel(row, active ? new Color(.064f, .099f, .15f) : new Color(.039f, .058f, .088f),
                active ? tint * .58f : new Color(.12f, .17f, .25f));
            Fill(new Rect(row.x, row.y, 3, row.height), tint);
            Label(new Rect(row.x + 11, row.y + 3, 134, 17), side == 0 ? "СИНИЕ" : "ЯНТАРНЫЕ", 12, tint,
                TextAnchor.MiddleLeft, true);
            for (int j = 0; j < 2; j++)
            {
                var r = new Rect(row.x + 10 + j * 68, row.y + 23, 65, 26);
                int index = side * 2 + j;
                if (Button(r, j == 0 ? "Центр" : "Фланг", index == visible ? Tile : Ink,
                            index == visible ? tint : Muted, editing && dragCard < 0))
                {
                    shownLanes[side] = index;
                    lane = index;
                    selected = -1;
                }
            }
            float span = (row.width - 164) / SlotCount;
            for (int i = 0; i < SlotCount; i++)
            {
                var card = new Rect(row.x + 151 + i * span, row.y + 6, span - 7, row.height - 12);
                visibleSlots[side * SlotCount + i] = card;
                bool hasCard = i < cards[visible].Count;
                bool chosen = active && (hasCard ? selected == i : selected < 0 && i == cards[visible].Count);
                Color border = chosen ? tint : new Color(.15f, .22f, .32f);
                Panel(card, hasCard ? Tile : new Color(.047f, .071f, .105f), border);
                if (hasCard)
                {
                    var c = cards[visible][i];
                    string tag = c.Kind is CardKind.Split or CardKind.Compress ? Axis(c.Black) :
                        c.Black == Modifier.AimAtVial ? "ЦЕЛЬ" : "";
                    Label(new Rect(card.x + 7, card.y + 1, 21, 16), (i + 1).ToString("00"), 10, Muted);
                    if (tag.Length != 0)
                        Label(new Rect(card.x + 23, card.y + 1, card.width - 29, 16), tag, 10, tint,
                            TextAnchor.MiddleRight, true);
                    Label(new Rect(card.x + 7, card.y + 16, card.width - 12, 24), CardLabel(c.Kind), 14, Letter,
                        TextAnchor.MiddleLeft, true);
                }
                else Label(card, i == cards[visible].Count ? "+" : "·", 23, chosen ? tint : Muted,
                    TextAnchor.MiddleCenter);
                if (editing && dragCard < 0 && GUI.Button(card, GUIContent.none, GUIStyle.none))
                {
                    lane = visible;
                    selected = hasCard ? i : -1;
                }
            }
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
            new Rect(r.x + i * (r.width / Shelf.Length), r.y, r.width / Shelf.Length - 5, r.height);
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
