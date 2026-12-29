using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// A closer look at any card: a short hint under the pointer, then the enlarged solid card that can be
    /// turned by hand in any direction and explains itself on the back. Never touches rows, replay or physics.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private const float HintDelay = .40f, ViewerOpening = .30f, ViewerTurning = .42f;
        private const float DragTurn = .0105f, DragLimit = 1.15f, SpinCatch = 3.4f, SpinFriction = 1.5f, TurnSpring = 9f;
        private Card? viewedCard;
        private int viewedSide = -1;
        private Rect viewedFrom;
        private bool viewerNoticed, viewerHeld, viewerFree;
        private int viewerTurns, viewerFrame = -1;                // half turns to rest at: an odd number shows the back
        private float viewerYaw, viewerPitch, viewerSpin, viewerNod, viewerMoved;
        private Vector2 viewerPull, viewerPointer;
        private float viewerOpenedAt, viewerTurnedAt = -10f;
        private int hoverKey = -1, hoverSide;
        private float hoverSince;
        private bool hoverSeen;
        private Card hoverCard;
        private Rect hoverRect;

        private bool CardViewerOpen => viewedCard.HasValue;
        private bool viewedBack => (viewerTurns & 1) != 0;

        /// <summary>Reports the card under the pointer; the topmost card reports last.</summary>
        private void NoteCardHover(int key, Rect rect, Card card, int side)
        {
            if (DraggingCard || CardViewerOpen) return;
            if (hoverKey != key) { hoverKey = key; hoverSince = Time.unscaledTime; }
            hoverSeen = true;
            hoverRect = rect;
            hoverCard = card;
            hoverSide = side;
        }

        private void OpenCardViewer(Card card, int side, Rect from)
        {
            viewedCard = card;
            viewedSide = side;
            viewedFrom = from;
            viewerTurns = 0;
            viewerYaw = .95f;                                      // the card swings into place on its way
            viewerPitch = -.22f;
            viewerSpin = viewerNod = 0f;
            viewerHeld = viewerFree = false;
            viewerPull = Vector2.zero;
            viewerPointer = Vector2.zero;
            viewerNoticed = true;
            viewerOpenedAt = Time.unscaledTime;
            viewerTurnedAt = -10f;
            hoverKey = -1;
            CancelCardDrag();
        }

        private void CloseCardViewer()
        {
            viewedCard = null;
            viewerHeld = false;
            clearMenuFocus = true;
        }

        private void TurnViewedCard()
        {
            viewerTurns++;
            viewerFree = false;
            viewerTurnedAt = Time.unscaledTime;
        }

        /// <summary>An exact critically damped spring: the same movement at any frame rate, without overshoot.</summary>
        internal static void SpringTo(ref float angle, ref float speed, float target, float stiffness, float seconds)
        {
            float away = angle - target, push = speed + stiffness * away, rest = Mathf.Exp(-stiffness * seconds);
            angle = target + (away + push * seconds) * rest;
            speed = (speed - stiffness * push * seconds) * rest;
        }

        /// <summary>Moves the card once per drawn frame: held by the hand, spinning freely or coming to rest on a face.</summary>
        private void MoveViewedCard(Rect card, Vector2 pointer)
        {
            if (viewerFrame == Time.frameCount) return;
            viewerFrame = Time.frameCount;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, .0005f, .05f), time = Time.unscaledTime;
            if (viewerHeld && !Input.GetMouseButton(0) && Input.touchCount == 0) ReleaseViewedCard();
            if (viewerHeld)
            {
                float soft = 1f - Mathf.Clamp01(Mathf.Abs(viewerPitch) / DragLimit) * (Mathf.Sign(-viewerPull.y) == Mathf.Sign(viewerPitch) ? 1f : 0f);
                float yaw = -viewerPull.x * DragTurn, pitch = -viewerPull.y * DragTurn * .8f * soft;
                viewerPull = Vector2.zero;
                viewerYaw += yaw;
                viewerPitch = Mathf.Clamp(viewerPitch + pitch, -DragLimit, DragLimit);
                float follow = 1f - Mathf.Exp(-dt * 22f);
                viewerSpin = Mathf.Lerp(viewerSpin, yaw / dt, follow);
                viewerNod = Mathf.Lerp(viewerNod, pitch / dt, follow);
                viewerTurns = Mathf.RoundToInt(viewerYaw / Mathf.PI);
            }
            else
            {
                // At rest the card looks at the pointer and sways a little, so the foil never goes dead.
                var look = new Vector2(Mathf.Clamp((pointer.x - card.center.x) / card.width, -1f, 1f), Mathf.Clamp((pointer.y - card.center.y) / card.height, -1f, 1f));
                viewerPointer = Vector2.Lerp(viewerPointer, look, 1f - Mathf.Exp(-dt * 7f));
                float swayYaw = .055f * Mathf.Sin(time * .83f) - viewerPointer.x * .30f, swayPitch = .035f * Mathf.Sin(time * .61f + 1f) - viewerPointer.y * .22f;
                if (viewerFree)
                {
                    viewerYaw += viewerSpin * dt;
                    viewerSpin *= Mathf.Exp(-SpinFriction * dt);
                    viewerTurns = Mathf.RoundToInt((viewerYaw + viewerSpin * .16f) / Mathf.PI);
                    if (Mathf.Abs(viewerSpin) < SpinCatch) viewerFree = false;
                }
                else SpringTo(ref viewerYaw, ref viewerSpin, viewerTurns * Mathf.PI + swayYaw, TurnSpring, dt);
                SpringTo(ref viewerPitch, ref viewerNod, swayPitch, TurnSpring * .8f, dt);
            }
            int full = Mathf.FloorToInt(viewerTurns / 2f) * 2;       // whole turns look the same; keep the numbers small
            viewerTurns -= full;
            viewerYaw -= full * Mathf.PI;
        }

        private void ReleaseViewedCard()
        {
            viewerHeld = false;
            if (viewerMoved < 5f) { TurnViewedCard(); return; }
            viewerSpin = Mathf.Clamp(viewerSpin, -16f, 16f);
            viewerNod = Mathf.Clamp(viewerNod, -6f, 6f);
            viewerFree = Mathf.Abs(viewerSpin) > SpinCatch;
            if (!viewerFree) viewerTurns = Mathf.RoundToInt((viewerYaw + viewerSpin * .12f) / Mathf.PI);
        }

        private void StepViewedCard(int direction)
        {
            var kind = viewedCard.Value.Kind;
            if (kind == CardKind.Function) return;
            int at = System.Array.IndexOf(PaletteOrder, System.Array.IndexOf(Shelf, kind));
            viewedCard = new Card(PaletteCard((at + direction + Shelf.Length) % Shelf.Length));
        }

        internal static Rect ViewedCardRect(float width, float height)
        {
            float tall = Mathf.Min(468f, height - 176f), wide = tall * CardWidth / CardHeight;
            return new Rect((width - wide) * .5f, (height - tall) * .5f - 24f, wide, tall);
        }

        /// <summary>Runs before the rest of the interface and swallows its input while a card is open.</summary>
        private void HandleCardViewer(float width, float height)
        {
            var e = Event.current;
            if (!CardViewerOpen)
            {
                bool look = e.type == EventType.MouseDown && e.button == 1 ||
                    e.type == EventType.KeyDown && e.keyCode == KeyCode.F && !parameterTextFocused && !presetTextFocused &&
                    !functionTextFocused && !replaySpeedTextFocused;
                if (!look || hoverKey < 0 || DraggingCard || !hoverRect.Contains(e.mousePosition)) return;
                OpenCardViewer(hoverCard, hoverSide, hoverRect);
                e.Use();
                return;
            }
            var card = ViewedCardRect(width, height);
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode is KeyCode.F or KeyCode.Space or KeyCode.Return) TurnViewedCard();
                else if (e.keyCode is KeyCode.LeftArrow or KeyCode.A) StepViewedCard(-1);
                else if (e.keyCode is KeyCode.RightArrow or KeyCode.D) StepViewedCard(1);
                e.Use();
            }
            else if (e.type == EventType.MouseDown)
            {
                var (turn, close, previous, next) = ViewerButtons(card);
                var p = e.mousePosition;
                if (card.Contains(p) && e.button == 0) { viewerHeld = true; viewerFree = false; viewerMoved = 0f; viewerPull = Vector2.zero; }
                else if (turn.Contains(p) || card.Contains(p)) TurnViewedCard();
                else if (previous.Contains(p)) StepViewedCard(-1);
                else if (next.Contains(p)) StepViewedCard(1);
                else CloseCardViewer();
                e.Use();
            }
            else if (e.type == EventType.MouseDrag)
            {
                if (viewerHeld)
                {
                    viewerMoved += e.delta.magnitude;
                    if (viewerMoved >= 5f) viewerPull += e.delta;
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp)
            {
                if (viewerHeld && e.button == 0) ReleaseViewedCard();
                e.Use();
            }
            else if (e.type == EventType.ScrollWheel) e.Use();
        }

        private static (Rect Turn, Rect Close, Rect Previous, Rect Next) ViewerButtons(Rect card) =>
            (new Rect(card.center.x - 172f, card.yMax + 16f, 196f, 40f), new Rect(card.center.x + 34f, card.yMax + 16f, 138f, 40f),
             new Rect(card.x - 66f, card.center.y - 24f, 46f, 48f), new Rect(card.xMax + 20f, card.center.y - 24f, 46f, 48f));

        private void DrawCardViewer(float width, float height)
        {
            if (!CardViewerOpen || Event.current.type != EventType.Repaint) return;
            float now = Time.unscaledTime, open = Smooth01((now - viewerOpenedAt) / ViewerOpening);
            Fill(new Rect(0, 0, width, height), new Color(.020f, .013f, .012f, .80f * open));
            var target = ViewedCardRect(width, height);
            var from = viewedFrom.width > 1f ? viewedFrom : new Rect(target.center.x - 40f, target.center.y - 50f, 80f, 100f);
            var r = new Rect(Mathf.Lerp(from.x, target.x, open), Mathf.Lerp(from.y, target.y, open),
                Mathf.Lerp(from.width, target.width, open), Mathf.Lerp(from.height, target.height, open));
            var card = viewedCard.Value;
            MoveViewedCard(target, Event.current.mousePosition);
            float bright = Smooth01((now - viewerOpenedAt) / .5f);
            if (!DrawSolidCard(0, r, target.width, card, viewedSide, viewerYaw, viewerPitch, bright, bright,
                face => DrawSpellCard(face, card, Color.clear, 0, viewedSide, FullEnergy), face => DrawCardBack(face, card, viewedSide)))
                DrawFlatViewedCard(r, card, now);

            if (open < .98f) return;
            var (flip, close, previous, next) = ViewerButtons(target);
            ViewerButton(flip, Icon.Flip, viewedBack ? "Показать картинку" : "Перевернуть", Lively, Letter);
            ViewerButton(close, Icon.Close, "Закрыть", Tile, Parchment);
            if (card.Kind != CardKind.Function)
            {
                ViewerButton(previous, Icon.Left, null, Tile, Parchment);
                ViewerButton(next, Icon.Right, null, Tile, Parchment);
            }
            Label(new Rect(target.center.x - 230f, flip.yMax + 7f, 460f, 18f), "Тяни карту, чтобы покрутить · клик переворачивает · ← → листают · Esc закрывает",
                11, Muted, TextAnchor.MiddleCenter);
        }

        /// <summary>The same card without the solid one, for devices that cannot draw it.</summary>
        private void DrawFlatViewedCard(Rect r, Card card, float now)
        {
            float turn = Smooth01((now - viewerTurnedAt) / ViewerTurning);
            float angle = (viewedBack ? turn : 1f - turn) * Mathf.PI;          // 0 shows the picture, half a turn the text
            float lift = 1f + .05f * Mathf.Sin(angle);
            var matrix = GUI.matrix;
            var pivot = new Vector3(r.center.x, r.center.y, 0f);
            GUI.matrix = matrix * Matrix4x4.Translate(pivot) *
                Matrix4x4.Scale(new Vector3(Mathf.Max(.012f, Mathf.Abs(Mathf.Cos(angle))) * lift, lift, 1f)) * Matrix4x4.Translate(-pivot);
            if (angle < Mathf.PI * .5f) DrawSpellCard(r, card, Color.clear, 0, viewedSide, FullEnergy);
            else DrawCardBack(r, card, viewedSide);
            GUI.matrix = matrix;
        }

        private static void ViewerButton(Rect r, Icon icon, string text, Color fill, Color ink)
        {
            var face = ButtonFace(r, fill, ink * .55f, true);
            if (text == null) { DrawIcon(face, icon, ink, 28f); return; }
            Carved(face, text, CarvedSize(text, 18, r.width - (Lacquered(fill) ? r.height * .8f : 14f)), ink);
        }

        internal static (string Head, string Text)[] CardBackText(CardKind kind)
        {
            var note = CardNotes.Of(kind);
            return new[] { ("Что делает", note.What), ("Зачем нужна", note.Why), ("Запомни", note.Tip) };
        }

        /// <summary>The largest text size at which all three notes fit the back of a card.</summary>
        internal static int FitCardBack(CardKind kind, float width, float height, System.Func<string, float, int, float> measure)
        {
            for (int size = 18; size >= 10; size--)
            {
                float total = 0f;
                foreach (var (_, text) in CardBackText(kind)) total += size * 1.5f + measure(text, width, size) + size * .8f;
                if (total <= height) return size;
            }
            return 0;
        }

        internal static Rect CardBackBody(Rect r) =>
            new(r.x + r.width * .115f, r.y + r.height * .235f, r.width * .77f, r.height * .665f);

        private static void DrawCardBack(Rect r, Card card, int side)
        {
            if (!CardTexturesReady()) return;
            var note = CardNotes.Of(card.Kind);
            var tint = CardNotes.Tint(note.Family);
            GUI.DrawTextureWithTexCoords(r, cardFrame, FrameCell(3, false), true);
            GUI.DrawTextureWithTexCoords(r, cardFrame, FrameCell(FrameColumn(side), false), true);
            float unit = r.height / 468f;
            string name = card.Kind == CardKind.Function && card.Function != null ? card.Function.Name : CardLabel(card.Kind);
            Label(new Rect(r.x, r.y + 36f * unit, r.width, 34f * unit), name, Mathf.RoundToInt(27f * unit), CardLettering, TextAnchor.MiddleCenter, true);
            Label(new Rect(r.x, r.y + 70f * unit, r.width, 20f * unit), CardNotes.Title(note.Family), Mathf.RoundToInt(14f * unit), tint, TextAnchor.MiddleCenter, true);
            Fill(new Rect(r.center.x - r.width * .30f, r.y + 97f * unit, r.width * .60f, Mathf.Max(1f, 1.4f * unit)), Dim(tint, .55f));
            var body = CardBackBody(r);
            int size = Mathf.Max(8, FitCardBack(card.Kind, body.width, body.height, (text, width, font) => ParagraphHeight(text, width, font)));
            float y = body.y;
            foreach (var (head, text) in CardBackText(card.Kind))
            {
                Label(new Rect(body.x - 3f, y, body.width, size * 1.4f), head, Mathf.Max(8, size - 2), tint, TextAnchor.MiddleLeft, true);
                y += size * 1.5f;
                float tall = ParagraphHeight(text, body.width, size);
                Paragraph(new Rect(body.x, y, body.width, tall + 2f), text, size, CardLettering);
                y += tall + size * .8f;
            }
        }

        /// <summary>After a short rest on a card: its name, what it does and how to look closer.</summary>
        private void DrawCardHint(float width, float height)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!hoverSeen) hoverKey = -1;
            hoverSeen = false;
            if (hoverKey < 0 || DraggingCard || CardViewerOpen) return;
            float shown = Smooth01((Time.unscaledTime - hoverSince - HintDelay) / .15f);
            if (shown <= 0f) return;
            var note = CardNotes.Of(hoverCard.Kind);
            var tint = CardNotes.Tint(note.Family);
            const float wide = 292f;
            float words = ParagraphHeight(note.What, wide - 28f, 13), tall = 36f + words + 36f;
            float x = Mathf.Clamp(hoverRect.center.x - wide * .5f, 6f, width - wide - 6f);
            float y = hoverRect.y - tall - 12f + 6f * (1f - shown);
            if (y < 6f) y = Mathf.Min(hoverRect.yMax + 12f, height - tall - 6f);
            var r = new Rect(x, y, wide, tall);
            var saved = GUI.color;
            GUI.color = Dim(saved, shown);
            Window(r, tint * .85f);
            string name = hoverCard.Kind == CardKind.Function ? hoverCard.Function.Name : CardLabel(hoverCard.Kind);
            Label(new Rect(r.x + 14f, r.y + 8f, wide - 28f, 24f), name, 16, Letter, TextAnchor.MiddleLeft, true);
            Label(new Rect(r.x + 14f, r.y + 8f, wide - 28f, 24f), CardNotes.Title(note.Family), 11, tint, TextAnchor.MiddleRight, true);
            Paragraph(new Rect(r.x + 14f, r.y + 34f, wide - 28f, words + 2f), note.What, 13, Parchment);
            DrawIcon(new Rect(r.x + 12f, r.yMax - 28f, 20f, 20f), Icon.Mouse, Muted, 19f);
            Label(new Rect(r.x + 34f, r.yMax - 28f, wide - 44f, 20f), "Правая кнопка или F: рассмотреть и перевернуть", 11, Muted);
            GUI.color = saved;
        }
    }
}
