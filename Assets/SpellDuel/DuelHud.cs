using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const float CardWidth = 68f, CardHeight = 86f, CardGap = 7f;
        private static readonly Color Parchment = new(.87f, .80f, .67f);
        private static readonly Color Ink = new(.024f, .038f, .063f);
        private static readonly Color Tile = new(.205f, .190f, .180f);
        private static readonly Color Letter = new(1f, .95f, .85f);
        private static readonly Color Muted = new(.66f, .61f, .54f);
        private static readonly CardKind[] Shelf =
        {
            CardKind.CreateCube, CardKind.CreateSphere, CardKind.Push, CardKind.Split, CardKind.Compress,
            CardKind.Grow, CardKind.Shrink, CardKind.Heavier, CardKind.Lighter, CardKind.Spin, CardKind.Pause,
            CardKind.Attract,CardKind.Freeze,CardKind.Link,CardKind.RepulseArea,CardKind.Anchor,CardKind.Reflect,CardKind.Repel,CardKind.Fire,CardKind.Chill,CardKind.CreateWater,CardKind.CreateIce
        };
        private const int BasePaletteCount=13;
        // Presentation order only: preserve the canonical Shelf order for replay/dealing and drag IDs.
        private static readonly int[] PaletteOrder = { 0,1,20,21,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19 };
        internal static CardKind PaletteCard(int slot)=>Shelf[PaletteOrder[slot]];
        private int palettePage;
        private int moveLane = -1, moveIndex = -1;
        private bool DraggingCard => dragCard >= 0 || moveLane >= 0;
        private static readonly Color DropDanger = new(.93f, .34f, .26f);
        private const string CreatorDropMessage = "Один начальный объект на ряд";
        private const string TurnDropMessage = "Сейчас ход другой стороны";
        private string rejectedMessage = CreatorDropMessage;
        private float rejectedUntil, timingHintUntil;
        private string timingHint = "";
        private bool timedAppend;
        private int dragCard = -1;
        private Vector2 dragStart;
        private bool dragMoved;
        private bool hudReady;
        private Rect shelfBounds;
        private string hudTooltip;
        private Rect hudTooltipAnchor;

        private void PrepareHud(Camera camera)
        {
            // On platforms with touch Unity maps the primary tap/drag to the same pointer
            // stream used by the mouse. The HUD has no hover-only or right-click actions.
            Input.simulateMouseWithTouches = true;
            camera.rect = new Rect(0, .20f, 1, .75f);
            camera.orthographicSize = 4.65f;
            PrepareArenaCamera(camera);
            hudReady = true;
            var captureFile = System.Environment.GetEnvironmentVariable("ORDER_HUD_CAPTURE");
            if (!string.IsNullOrWhiteSpace(captureFile))
            {
                showWorldCards=true; // explicit internal pointer/capture fixture only
                PrepareTableCards();
                StartCoroutine(CaptureHud(captureFile));
            }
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
            bool beforePush = DropCard(4, true, FlatTestDrop(0, 1), shelfBounds);
            bool start = DropCard(8, true, FlatTestDrop(0, 0), shelfBounds);
            bool end = DropCard(7, true, FlatTestDrop(0, cards[0].Count), shelfBounds);
            bool extra = DropCard(8, true, FlatTestDrop(0, cards[0].Count), shelfBounds);
            bool moved = MovePlacedCard(0, 3, 0, 0);
            var expected = new[] { CardKind.Push, CardKind.Lighter, CardKind.CreateCube,
                CardKind.Compress, CardKind.Heavier, CardKind.Lighter };
            bool compact = VerifyCompactTableChain();
            if (!cube || !push || !beforePush || !start || !end || !extra || !moved ||
                cards[0].Count != expected.Length ||
                !System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.Select(cards[0], c => c.Kind), expected) ||
                DropCard(6, true, Vector2.zero, shelfBounds) || !compact || !VerifyFlatCardView())
            {
                Debug.LogError($"ORDER_HUD_POINTER_CHECK_FAILED cube={cube} push={push} between={beforePush} " +
                    $"start={start} end={end} extra={extra} move={moved} compact={compact}; " +
                    $"cards={string.Join(",", System.Linq.Enumerable.Select(cards[0], c => c.Kind))}");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_HUD_POINTER_CHECK_OK");
            if (!VerifyDragRemoval())
            {
                Debug.LogError("ORDER_DRAG_REMOVAL_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_DRAG_REMOVAL_OK");
            if (!VerifyCreatorPlacement())
            {
                Debug.LogError("ORDER_CREATOR_PLACEMENT_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_CREATOR_PLACEMENT_OK");
            if (!VerifyAdditionalLanes())
            {
                Debug.LogError("ORDER_EXTRA_LANES_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_EXTRA_LANES_OK");
            if (!VerifyArenaCamera())
            {
                Debug.LogError("ORDER_CAMERA_CHECK_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_CAMERA_CHECK_OK");
            if (!VerifyReplaySeek())
            {
                Debug.LogError("ORDER_REPLAY_SEEK_FAILED");
                Application.Quit(1);
                yield break;
            }
            Debug.Log("ORDER_REPLAY_SEEK_OK");
            yield return new WaitForSecondsRealtime(.18f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 40 && !System.IO.File.Exists(file); i++)
                yield return new WaitForSecondsRealtime(.1f);
            yield return new WaitForSecondsRealtime(.2f);
            Application.Quit(System.IO.File.Exists(file) ? 0 : 1);
        }

        private int workerProfileRepaints;
        private static Font browserHudFont;
        private static Font BrowserHudFont()
        {
#if UNITY_WEBGL
            return browserHudFont ??= Resources.Load<Font>("Fonts/OrderUIFont");
#else
            return null;
#endif
        }
        private static Font titleFont, textFont, boldFont, logoFont;
        /// <summary>Headings use a book face, everything else a plain one with a real bold. The web page keeps its own font.</summary>
        private static Font InterfaceFont(bool bold, bool title)
        {
#if UNITY_WEBGL
            return BrowserHudFont();
#else
            if (title && bold) return titleFont ??= Resources.Load<Font>("Fonts/OrderTitle");
            return bold ? boldFont ??= Resources.Load<Font>("Fonts/OrderTextBold") : textFont ??= Resources.Load<Font>("Fonts/OrderText");
#endif
        }
        private const int TitleFrom = 16;
        private static GUIStyle WithDisplayFont(GUIStyle style) => WithInterfaceFont(style, 99, true);
        private static Font LogoFont()
        {
#if UNITY_WEBGL
            return BrowserHudFont();
#else
            return logoFont ??= Resources.Load<Font>("Fonts/OrderLogo") ?? InterfaceFont(true, true);
#endif
        }
        /// <summary>The bundled bold is already bold; the system one still has to be thickened.</summary>
        private static GUIStyle WithInterfaceFont(GUIStyle style, int size, bool bold)
        {
            var font = InterfaceFont(bold, size >= TitleFrom);
            style.font = font != null ? font : GUI.skin.font;
#if UNITY_WEBGL
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
#else
            style.fontStyle = bold && font == null ? FontStyle.Bold : FontStyle.Normal;
#endif
            return style;
        }
        internal static string BrowserSafeGlyphText(string text)
        {
            // WebGL IMGUI sometimes advertises dynamic glyphs without rasterizing them.
            // Use known visible ASCII equivalents instead of relying on OS font fallback.
            return text.Replace("□","[]").Replace("○","O").Replace("→","->").Replace("←","<-")
                .Replace("−","-").Replace("↓","v").Replace("↑","^").Replace("↶","<").Replace("↷",">")
                .Replace("↻","R").Replace("↺","R").Replace("Ⅱ","||").Replace("▶",">").Replace("◀","<")
                .Replace("▾","v").Replace("▴","^").Replace("◢","/").Replace("⠿","::")
                .Replace("↘","\\").Replace("↗","/").Replace("✳","*").Replace("∞","8")
                .Replace("◎","@" ).Replace("⊥","T").Replace("♨","~").Replace("❄","*").Replace("≈","~").Replace("◇","<>");
        }
        private static string BrowserLabelText(string text,GUIStyle style)
        {
#if UNITY_WEBGL
            var regular=BrowserHudFont();
            if(regular==null||string.IsNullOrEmpty(text))return text;
            style.font=regular;
            return BrowserSafeGlyphText(text);
#else
            return text;
#endif
        }
        private static float HudScaleForSize(float width,float height) =>
            Mathf.Min(width / 1120f, height / 730f);

        private void OnGUI()
        {
            if(workerProfileMode&&Event.current.type==EventType.Repaint)workerProfileRepaints++;
            if (!hudReady || shadow == null) return;
            float scale = HudScaleForSize(Screen.width,Screen.height);
            if (scale <= 0) return;
            float width = Screen.width / scale, height = Screen.height / scale;
            var saved = GUI.matrix;
            var savedFont = GUI.skin.font;
            var bundledFont = InterfaceFont(false, false);
            if (bundledFont != null) GUI.skin.font = bundledFont;
            bool profile=FrameProfilingEnabled;
            long started=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1));
            try
            {
                if (clearMenuFocus) { GUI.FocusControl(""); clearMenuFocus = false; }
                if (Event.current.type == EventType.Repaint && orbitCamera != null)
                {
                    var (upper, lower) = HudClearBands(width, height, orbitCamera.rect);
                    DrawTableEdges(upper, lower);
                }
                if (!CameraMenuCapturesInput) HandleCardViewer(width, height);
                if (MenuIsOpen) { TryCloseCameraMenu(); ReleaseCameraMenuPointer(); DrawPauseMenu(width, height); }
                else
                {
                    DrawHud(width, height);
                    DrawDiagnostics(width,height);
                }
                if (!CameraMenuCapturesInput) DrawCardHint(width, height);
                DrawCardViewer(width, height);
            }
            finally
            {
                GUI.matrix = saved;
                GUI.skin.font = savedFont;
                if(profile)MeasureHud(started);
            }
        }

        // Camera clear only covers its viewport. Draw opaque margins before all IMGUI
        // controls so preserved framebuffer pixels cannot become trails after moving cards.
        internal static (Rect Upper, Rect Lower) HudClearBands(float width, float height, Rect camera) =>
            (new Rect(0, 0, width, height * (1f - camera.yMax)),
             new Rect(0, height * (1f - camera.y), width, height * camera.y));

        // The desktop cap is useful on a monitor, but iPhone landscape has a
        // much wider aspect ratio. Use the available safe width on mobile.
        internal static float HudHorizontalMargin(float width,bool mobile,float safeInset)
        {
            if(!mobile)return (width-Mathf.Min(1150f,width-52f))*.5f;
            return Mathf.Clamp(Mathf.Max(12f,safeInset+12f),0f,width*.25f);
        }

        private static float HudHorizontalMargin(float width)
        {
            if(!Application.isMobilePlatform)return HudHorizontalMargin(width,false,0f);
            Rect area=Screen.safeArea;
            float safeInset=Mathf.Max(area.xMin, Screen.width-area.xMax)/Mathf.Max(.001f,HudScale);
            return HudHorizontalMargin(width,true,safeInset);
        }

        private void DrawHud(float width, float height)
        {
            hudTooltip = null;
            float left = HudHorizontalMargin(width);
            float wide = width - 2 * left;
            DrawCameraMenu(left, wide);
            bool editing = cast == null;
            Event e = Event.current;
            if (e.button == 0 && ((gizmoPointerOwned && (e.type == EventType.MouseDown ||
                    e.type == EventType.MouseDrag || e.type == EventType.MouseUp)) ||
                (e.type == EventType.MouseDown && !OverOnlineAiInvite(e.mousePosition,width) && TryGizmoHit(HudToScreen(e.mousePosition), out _, out _))))
                e.Use();
            if (!editing) { CancelCardDrag(); CancelParameterDrag(); }
            if (DraggingCard && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                CancelCardDrag();
                e.Use();
            }
            float top = height - 151;
            var sideColor = (hotseatMode ? localTurn.Side : laneSides[lane]) == 0 ? Blue : Gold;
            HandleInspectorGesture(left,width,height);
            HandleCardLayoutGesture(width,height,left,wide);

            if (hotseatMode) DrawTurnIndicator(width);
            else DrawRoundStatus(width, editing);
            DrawHistoryControls(left);
            DrawCameraControls(left, wide);
            DrawCastCues(width, height);
            DrawFlatCardView(width, left, wide);
            DrawAimControls(left);
            DrawGizmoDraftNotice(left);
            DrawFunctionTools(left);
            DrawReplayBar(left, wide, height);
            if (advancedHud) DrawReplaySpeed(left,wide,height);

            int paletteSide=PaletteSide(hotseatMode,localTurn.Side);
            var (handFill,handBorder)=HandPanelColors(paletteSide);
            Panel(BaseHandHeader(left,wide,height),handFill,handBorder);
            string handTitle=randomHandMode?$"Рука · {HandRemaining(localTurn.Side)}":lessonOpen?"Карты урока":"Карты";
            float handWords=CarvedWidth(handTitle,20);
            Carved(new Rect(left+16,top+7,handWords+12,30),handTitle,20,hotseatMode?sideColor:Letter,TextAnchor.MiddleLeft);
            string hint = "Перетащи карту в свой ряд. Лишнюю карту вытащи из ряда.";
            if (selected >= 0)
            {
                Card detail = cards[lane][selected];
                string mod = ModifierLabel(detail);
                hint = detail.Kind==CardKind.Function?$"ƒ {detail.Function.Name} ×{detail.Function.Repeat}":mod.Length > 0 ? CardLabel(detail.Kind) + "  ·  " + mod : CardLabel(detail.Kind);
            }
            if (lessonOpen && (cast != null || selected < 0)) hint = "";     // the lesson window already says what to do
            else if (cast != null) hint = reveal ? "Раунд сыгран. Измени ряды и попробуй по-другому." : "Карты срабатывают по порядку, как на полосе времени.";
            else if (aiMode && hotseatMode && localTurn.Side == 1) hint = "ИИ собирает свои ряды. Ждать не обязательно: ход можно пропустить.";
            bool rejected = Time.unscaledTime < rejectedUntil;
            if (advancedHud && Button(new Rect(left+wide-452,top+7,234,30),Icon.Clock,"Вставлять в текущий момент",
                timedAppend ? Lively : Tile, timedAppend ? Gold : Muted, editing && !DraggingCard, 12))
                timedAppend = !timedAppend;
            string hintDetail = Time.unscaledTime < timingHintUntil ? timingHint : hint;
            float hintX=left+16+handWords+18;
            Label(new Rect(hintX,top+7,left+wide-(advancedHud?462:220)-hintX,30),
                rejected?rejectedMessage:!string.IsNullOrEmpty(CurrentPushPlanningNotice)?CurrentPushPlanningNotice:hintDetail,13, rejected ? DropDanger : Muted);
            var main=MainButtonRect(left,wide,height);
            bool canPlay = !lessonOpen || !editing && !LessonGoalReached(CurrentLesson.Goal, cast) || editing && LessonReadyToPlay;
            var primary = onlineMode ? OnlineActionLabel() : hotseatMode ? aiMode && localTurn.Side==1 ? "Пропустить ИИ" : "Закончить ход" : editing ? "Разыграть" : reveal ? "Изменить ряды" : lessonOpen ? "Идёт розыгрыш" : "К итогу";
            // A round lasts until everything rests; nobody has to wait for a ball that rolls away.
            bool canSkip = !onlineMode && !hotseatMode && !lessonOpen && !editing && !reveal;
            if (Button(main, hotseatMode ? Icon.Check : reveal ? Icon.Undo : canSkip ? Icon.Right : Icon.Sword, primary,
                    hotseatMode ? localTurn.Side==0?new Color(.13f,.33f,.50f):new Color(.52f,.31f,.11f) : Lively,
                    Letter, onlineMode ? OnlineActionEnabled && PushManualSubmissionAllowed : (editing || reveal || canSkip && !seekToFinish) && canPlay && PushManualSubmissionAllowed, 18))
            {
                if (onlineMode) OnlineAction();
                else if (hotseatMode) EndLocalTurn();
                else if (editing) Cast();
                else if (canSkip) SeekReplayEnd();
                else Refresh();
            }

            var baseShelf=BaseHandShelf(width,height);
            var shelf=baseShelf;
            shelfBounds = shelf;
            if (DraggingCard && e.type == EventType.MouseDrag)
            {
                dragMoved |= (e.mousePosition - dragStart).sqrMagnitude > 49;
                e.Use();
            }
            if (DraggingCard && e.type == EventType.MouseUp && e.button == 0)
            {
                dragMoved |= (e.mousePosition - dragStart).sqrMagnitude > 49;
                if (dragCard >= 0) DropCard(dragCard, dragMoved, e.mousePosition, shelf);
                else ReleasePlacedCard(moveLane, moveIndex, dragMoved, e.mousePosition);
                CancelCardDrag();
                e.Use();
            }

            if (!lessonOpen)
            {
                string pageTitle=palettePage==0?"Ещё карты":"Назад";
                if(randomHandMode)
                {
                    int otherCount=0;
                    for(int i=palettePage==0?BasePaletteCount:0;i<(palettePage==0?Shelf.Length:BasePaletteCount);i++)
                        otherCount+=AvailableCardCount(localTurn.Side,Shelf[PaletteOrder[i]]);
                    pageTitle+=" "+otherCount;
                }
                DrawPageButton(BaseHandPage(baseShelf),pageTitle,handFill,hotseatMode?sideColor:Parchment);
            }
            else if (CurrentLesson.Hand.Length == 0)
                Label(baseShelf, "В этом уроке карты уже лежат в ряду", 14, Muted, TextAnchor.MiddleCenter);
            var palette = VisiblePalette();
            int lifted = -1;
            foreach (int i in palette)
            {
                var rect = ShelfButton(shelf, i);
                bool over = rect.Contains(e.mousePosition) && !DraggingCard && !CardViewerOpen;
                if (over) { lifted = i; NoteCardHover(i, rect, new Card(Shelf[i]), paletteSide); }
                else DrawPaletteCard(rect, i, Ease(i, false), paletteSide, sideColor);
            }
            if (lifted >= 0) DrawPaletteCard(ShelfButton(shelf, lifted), lifted, Ease(lifted, true), paletteSide, sideColor);
            foreach (int i in palette)
            {
                int available=randomHandMode?AvailableCardCount(localTurn.Side,Shelf[i]):int.MaxValue;
                if (editing && !linkPickMode && available>0 && !lessonRect.Contains(e.mousePosition) && e.type == EventType.MouseDown && e.button == 0 && ShelfButton(shelf, i).Contains(e.mousePosition))
                {
                    dragStart = e.mousePosition;
                    dragMoved = false;
                    dragCard = i;
                    e.Use();
                }
            }

            if (advancedHud) DrawCardLayoutHandles(left,wide,height);
            HandleTablePointer(e, editing);
            if (e.type == EventType.Repaint) RenderTableCards(e.mousePosition);

            if (DraggingCard && dragMoved)
            {
                var ghost = new Rect(e.mousePosition.x + 12, e.mousePosition.y - CardHeight - 9, CardWidth, CardHeight);
                Card carried = CarriedCard();
                bool deleting = dragCard < 0 && !FindNewRow(e.mousePosition, out _) &&
                    !FindInsertion(e.mousePosition, out _, out _);
                bool rejectedTarget = InvalidCreatorTarget(e.mousePosition);
                int ghostSide = dragCard < 0 ? laneSides[moveLane] : paletteSide;
                if (FindNewRow(e.mousePosition, out var rowTarget)) ghostSide = rowTarget.Side;
                else if (FindInsertion(e.mousePosition, out int cardTarget, out _)) ghostSide = laneSides[cardTarget];
                DrawSpellCard(ghost, carried, deleting || rejectedTarget ? DropDanger : sideColor, 0, ghostSide, FullEnergy);
                if (deleting || rejectedTarget)
                {
                    float messageWidth = rejectedTarget ? 225f : 147f;
                    float x = Mathf.Clamp(ghost.x - 39, 3, Mathf.Max(3, width - messageWidth - 3));
                    float y = Mathf.Clamp(ghost.y + CardHeight + 4, 3, Mathf.Max(3, height - 31));
                    var message = new Rect(x, y, messageWidth, 28);
                    Panel(message, new Color(.25f,.07f,.06f), DropDanger);
                    Label(message, rejectedTarget ? OpponentPanelDrop(e.mousePosition) ? TurnDropMessage : CreatorDropMessage : "Отпусти: убрать",
                        13, Letter, TextAnchor.MiddleCenter, true);
                }
            }
            DrawPresetNotice(left, wide);
            DrawLessonPanel(width, left, wide, height);
            if (lessonOpen) DrawLessonPointer(width, left, wide, height);
            DrawTrajectoryTooltip();
            DrawHudTooltip(width, height);
        }

        private void RequestHudTooltip(Rect anchor, string value)
        {
            if (Event.current.type != EventType.Repaint || DraggingCard || !anchor.Contains(Event.current.mousePosition)) return;
            hudTooltip = value;
            hudTooltipAnchor = anchor;
        }

        private void DrawHudTooltip(float width, float height)
        {
            if (hudTooltip == null || Event.current.type != EventType.Repaint || DraggingCard) return;
            var style = LabelStyle(11, TextAnchor.MiddleCenter, false);
            float w = Mathf.Min(width - 8, style.CalcSize(new GUIContent(hudTooltip)).x + 14);
            float x = Mathf.Clamp(hudTooltipAnchor.center.x - w * .5f, 4, width - w - 4);
            float y = hudTooltipAnchor.y < 90 ? hudTooltipAnchor.yMax + 6 : hudTooltipAnchor.yMin - 27;
            var rect = new Rect(x, Mathf.Clamp(y, 4, height - 27), w, 23);
            Panel(rect, new Color(.10f,.092f,.090f,.98f), Bronze);
            Label(rect, hudTooltip, 11, Letter, TextAnchor.MiddleCenter);
        }

        private static Rect MainButtonRect(float left, float wide, float height) => new(left + wide - 208, height - 147, 200, 36);

        private void DrawPageButton(Rect r, string title, Color fill, Color ink)
        {
            var face = ButtonFace(r, fill, ink * .6f, !DraggingCard);
            DrawIcon(new Rect(face.x, face.y + 5f, face.width, 26f), palettePage == 0 ? Icon.Right : Icon.Left, ink, 24f);
            Carved(new Rect(face.x + 2f, face.y + 30f, face.width - 4f, 20f), title, CarvedSize(title, 14, face.width - 10f), ink);
            if (!DraggingCard && GUI.Button(r, GUIContent.none, GUIStyle.none)) palettePage = 1 - palettePage;
        }

        /// <summary>A card on the shelf rises a little under the pointer; its hit area never moves.</summary>
        private void DrawPaletteCard(Rect rect, int kind, float lift, int side, Color sideColor)
        {
            if (Event.current.type != EventType.Repaint) return;
            int available = randomHandMode ? AvailableCardCount(localTurn.Side, Shelf[kind]) : int.MaxValue;
            float grow = 1f + .20f * lift, w = rect.width * grow, h = rect.height * grow;
            var r = new Rect(rect.center.x - w * .5f, rect.yMax - h - 4f * lift, w, h);
            var card = new Card(Shelf[kind]);
            float energy = Mathf.Lerp(IdleEnergy, FullEnergy, lift);
            if (kind == dragCard || available == 0 || !DrawLeaningCard(1, r, rect.width * 1.2f, card, side, lift, Event.current.mousePosition, face => DrawSpellCard(face, card, Color.clear, 0, side, energy)))
                DrawSpellCard(r, card, kind == dragCard ? sideColor : Dim(new Color(1f, .84f, .52f), lift * .9f), 0, side, energy);
            if (!randomHandMode) return;
            if (available == 0) Rounded(r, new Color(.05f, .035f, .03f, .66f), 6f);
            var badge = new Rect(r.x + 3f, r.y + 3f, 23f, 18f);
            Panel(badge, available > 0 ? sideColor : Tile, Ink);
            Label(badge, available.ToString(), 12, available > 0 ? Ink : Muted, TextAnchor.MiddleCenter, true);
        }

        private bool DropCard(int from, bool dragged, Vector2 position, Rect shelf)
        {
            if (cast != null || from < 0 || from >= Shelf.Length || lessonOpen && !LessonCardOffered(Shelf[from])) return false;
            var card = new Card(Shelf[from]);
            if (randomHandMode&&!CanSpendCard(localTurn.Side,card.Kind)) { RejectHandDrop(); return false; }
            if (!dragged)
                return ShelfButton(shelf, from).Contains(position) &&
                       InsertPaletteAt(lane, selected < 0 ? cards[lane].Count : selected, card);
            if (OpponentPanelDrop(position)) { RejectTurnDrop(); return false; }
            if (FindNewRow(position, out var zone))
            {
                if (!CanEditSide(zone.Side)) { RejectTurnDrop(); return false; }
                return InsertPaletteAt(AddLane(zone.Side, zone.Before), 0, card);
            }
            if (!FindInsertion(position, out int target, out int index)) return false;
            if (!CanEditLane(target)) { RejectTurnDrop(); return false; }
            selected = -1;
            return InsertPaletteAt(target, index, card);
        }

        private bool InsertPaletteAt(int target, int index, Card card)
        {
            if (cast != null || !CanEditLane(target) || index < 0 || index > cards[target].Count) return false;
            if (!CanSpendCard(laneSides[target],card)) { RejectHandDrop(); return false; }
            if (!SpellModel.CanInsert(cards[target], card))
            {
                RejectCreatorDrop();
                return false;
            }
            var trace = CurrentReplay;
            if (!timedAppend || index != cards[target].Count || trace == null)
                return InsertAt(target, index, card);

            // Capture the actual recorded playhead BEFORE changing the layout or restarting preview.
            int tick = ReplayStepIndex(DisplayedReplayTime(replaySeconds, trace), 0, trace.Frames.Count);
            int end = SpellModel.ScheduledEndTick(cards[target], ArenaSimulation.TickRate);
            var waits = SpellModel.WaitUntil(cards[target], tick, ArenaSimulation.TickRate);
            if(!CanSpendCard(laneSides[target],CardKind.Pause,waits.Length+SpellFunctions.CountKind(card,CardKind.Pause)))
            { RejectHandDrop(); return false; }
            if (end > tick)
            {
                timingHint = $"Конец ряда позже: {end / (float)ArenaSimulation.TickRate:0.##} с";
                timingHintUntil = Time.unscaledTime + 2.5f;
            }
            var proposed=new System.Collections.Generic.List<Card>(cards[target]);proposed.AddRange(waits);proposed.Add(card);
            if(!ValidateProposedRows(target,proposed))return false;
            lane = target;
            selected = -1;
            cards[target].AddRange(waits);
            cards[target].Add(card);
            Refresh();
            PreservePreviewTick(tick);
            return true;
        }

        private void RejectCreatorDrop() { rejectedMessage=CreatorDropMessage; rejectedUntil=Time.unscaledTime+1.6f; }
        private void RejectTurnDrop() { rejectedMessage=TurnDropMessage; rejectedUntil=Time.unscaledTime+1.6f; }

        private bool InvalidCreatorTarget(Vector2 pointer)
        {
            if (!DraggingCard || !dragMoved) return false;
            if (OpponentPanelDrop(pointer)) return true;
            if (FindNewRow(pointer, out _) ||
                !FindInsertion(pointer, out int target, out _)) return false;
            return !CanEditLane(target) || !SpellModel.CanInsert(cards[target], CarriedCard(),
                dragCard < 0 && moveLane == target ? moveIndex : -1);
        }

        internal enum PlacedDrop { Select, NewRow, Move, Remove }
        internal static PlacedDrop ResolvePlacedDrop(bool moved, bool newRow, bool insertion) =>
            !moved ? PlacedDrop.Select : newRow ? PlacedDrop.NewRow : insertion ? PlacedDrop.Move : PlacedDrop.Remove;

        private void CancelCardDrag()
        {
            dragCard = moveLane = moveIndex = -1;
            dragMoved = false;
        }

        private bool ReleasePlacedCard(int source, int index, bool moved, Vector2 position)
        {
            if (cast != null || !CanEditLane(source) || index < 0 || index >= cards[source].Count)
                return false;
            if (moved && OpponentPanelDrop(position)) { RejectTurnDrop(); return false; }
            bool newRow = FindNewRow(position, out var zone);
            bool insertion = FindInsertion(position, out int target, out int at);
            if (moved && (newRow && !CanEditSide(zone.Side) || insertion && !CanEditLane(target)))
            { RejectTurnDrop(); return false; }
            switch (ResolvePlacedDrop(moved, newRow, insertion))
            {
                case PlacedDrop.Select:
                    lane = source;
                    selected = index;
                    selectedFromFragment = false;
                    return false;
                case PlacedDrop.NewRow:
                    return MovePlacedCard(source, index, AddLane(zone.Side, zone.Before), 0);
                case PlacedDrop.Move:
                    return MovePlacedCard(source, index, target, at);
                default:
                    cards[source].RemoveAt(index);
                    lane = source;
                    selected = -1;
                    Refresh();
                    return true;
            }
        }

        private bool MovePlacedCard(int source, int index, int target, int at)
        {
            if (cast != null || !CanEditLane(source) || !CanEditLane(target) ||
                index < 0 || index >= cards[source].Count || at < 0 || at > cards[target].Count)
                return false;
            if (source == target && (at == index || at == index + 1)) return false;
            var card = cards[source][index];
            if (!SpellModel.CanInsert(cards[target], card, source == target ? index : -1))
            {
                RejectCreatorDrop();
                return false;
            }
            var from=new System.Collections.Generic.List<Card>(cards[source]);
            from.RemoveAt(index);
            if(source==target)
            {
                if(at>index)at--;
                from.Insert(at,card);
                if(!ValidateProposedRows(source,from))return false;
                cards[source].Clear();cards[source].AddRange(from);
            }
            else
            {
                var to=new System.Collections.Generic.List<Card>(cards[target]);to.Insert(at,card);
                if(!ValidateProposedRows(source,from,target,to))return false;
                cards[source].Clear();cards[source].AddRange(from);
                cards[target].Clear();cards[target].AddRange(to);
            }
            lane=target;selected=-1;Refresh();return true;
        }

        private Card CarriedCard() => dragCard >= 0 ? new Card(Shelf[dragCard]) : cards[moveLane][moveIndex];

        private bool VerifyDragRemoval()
        {
            const int source = 0, index = 1;
            int count = cards[source].Count;
            var prior = shadow;
            var original = cards[source][index];
            bool tap = !ReleasePlacedCard(source, index, false, Vector2.zero) &&
                selected == index && cards[source].Count == count && ReferenceEquals(shadow, prior);
            moveLane = source;
            moveIndex = index;
            dragMoved = true;
            CancelCardDrag();
            bool cancelled = !DraggingCard && cards[source].Count == count && ReferenceEquals(shadow, prior);
            bool palette = !DropCard(0, true, Vector2.zero, shelfBounds) &&
                cards[source].Count == count && ReferenceEquals(shadow, prior);
            float width = Screen.width / HudScale;
            Vector2 other = FlatRowRect(width, 1).center;
            bool otherTarget = FindInsertion(other, out int destination, out int at) && destination == 1;
            int otherCount = cards[1].Count;
            bool moved = otherTarget && ReleasePlacedCard(source, index, true, other) &&
                cards[source].Count == count - 1 && cards[1].Count == otherCount + 1;
            bool restored = moved && MovePlacedCard(1, at, source, index) && cards[source].Count == count;
            prior = shadow;
            bool deletion = restored && ReleasePlacedCard(source, index, true, Vector2.zero) &&
                cards[source].Count == count - 1 && selected == -1 && !ReferenceEquals(shadow, prior);
            bool restoreFixture = deletion && InsertAt(source, index, original);
            return tap && cancelled && palette && moved && restored && deletion && restoreFixture;
        }

        private bool VerifyCreatorPlacement()
        {
            const int source = 0;
            lane = source;
            selected = -1;
            int creator = cards[source].FindIndex(card => Card.IsCreation(card.Kind));
            int leftCount = cards[source].Count, rightCount = cards[1].Count;
            var prior = shadow;
            bool palette = !DropCard(1, false, ShelfButton(shelfBounds, 1).center, shelfBounds) &&
                cards[source].Count == leftCount && ReferenceEquals(shadow, prior);
            float width = Screen.width / HudScale;
            Vector2 other = FlatRowRect(width, 1).center;
            bool illegal = creator >= 0 && !ReleasePlacedCard(source, creator, true, other) &&
                cards[source].Count == leftCount && cards[1].Count == rightCount && ReferenceEquals(shadow, prior);
            bool reorder = creator > 0 && MovePlacedCard(source, creator, source, 0) &&
                Card.IsCreation(cards[source][0].Kind) && cards[source].Count == leftCount &&
                MovePlacedCard(source, 0, source, creator + 1);
            return palette && illegal && reorder && Card.IsCreation(cards[source][creator].Kind);
        }

        private bool VerifyAdditionalLanes()
        {
            int first = sideLanes[0][0];
            var prior = shadow;
            int stable = laneSlots[first];
            float width = Screen.width / HudScale;
            Vector2 above = FlatNewRowRect(width, 0, true).center;
            bool preview = FindNewRow(above, out var hint) && hint.Side == 0 && hint.Before &&
                           sideLanes[0].Count == 1 && ReferenceEquals(prior, shadow);
            bool placedSecond = DropCard(0, true, above, shelfBounds);
            int second = sideLanes[0][0];
            Vector2 below = FlatNewRowRect(width, 0, false).center;
            bool placedThird = DropCard(0, true, below, shelfBounds);
            int third = sideLanes[0][^1];
            SelectLane(first);
            var bodies = shadow.Frames[0];
            int FindDropAt(int target) => FindInsertion(FlatTestDrop(target, 1), out int actual, out _) ? actual : -1;
            Rect flatFirst = FlatRowRect(width, first);
            Rect flatThird = FlatRowRect(width, third);
            return preview && placedSecond && placedThird && laneSlots[first] == stable &&
                sideLanes[0].Count == 3 && sideLanes[1].Count == 1 && second != first && third != first &&
                System.Linq.Enumerable.Count(bodies, b => b.Id >= 0 && SpellModel.IsLeftObject(b.Id)) == 3 &&
                FindDropAt(first) == first && FindDropAt(second) == second && FindDropAt(third) == third &&
                flatFirst.yMax <= flatThird.yMin && TryFlatInsertion(flatThird.center, out int flatTarget, out _) &&
                flatTarget == third;
        }

        private void HandleTablePointer(Event e, bool editing)
        {
            if (!editing || DraggingCard || gizmoDragging || e.type != EventType.MouseDown || e.button != 0) return;
            if (TryGizmoHit(HudToScreen(e.mousePosition), out _, out _)) { e.Use(); return; }
            float width=Screen.width/Mathf.Max(.001f,HudScale),left=HudHorizontalMargin(width);
            if(OverAimControls(e.mousePosition,left))return;
            if (FindTableCard(e.mousePosition, out int source, out int index))
            {
                if(linkPickMode)
                {
                    if(!TryChooseLinkCreatorCard(source,index))
                    {rejectedMessage="Выбери карту создания другого своего ряда";rejectedUntil=Time.unscaledTime+1.5f;}
                    e.Use();return;
                }
                if (!CanEditLane(source)) { RejectTurnDrop(); e.Use(); return; }
                moveLane = source;
                moveIndex = index;
                dragStart = e.mousePosition;
                dragMoved = false;
                e.Use();
            }
        }

        internal static int PaletteSide(bool localGame,int side) => localGame?side:-1;
        internal static (Color Fill,Color Border) HandPanelColors(int side) => side switch
        {
            0 => (new Color(.074f,.15f,.23f),new Color(.30f,.58f,.78f)),
            1 => (new Color(.24f,.145f,.065f),new Color(.80f,.53f,.24f)),
            _ => (new Color(.12f,.087f,.063f),new Color(.33f,.24f,.15f))
        };

        internal static Color TeamPaper(int side) => side == 0 ? new Color(.53f,.72f,.81f) :
            side == 1 ? new Color(.87f,.62f,.34f) : Parchment;

        /// <summary>The whole card: picture, plate with the name, order number and the main setting.</summary>
        private static void DrawSpellCard(Rect r, Card spell, Color outline, int index, int side = -1, float energy = IdleEnergy)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!DrawCardBody(r, spell.Kind, side, outline, energy)) Panel(r, new Color(.17f, .12f, .10f), outline);
            if (r.width < 18) return;
            float scale = r.width / CardWidth;
            int small = Mathf.Max(6, Mathf.RoundToInt(10 * scale));
            if (index > 0) DrawCardChip(r, index.ToString(), small, false, scale);
            string tag = spell.Kind == CardKind.Function ? $"×{spell.Function?.Repeat ?? 0}" :
                spell.Kind is CardKind.Split or CardKind.Compress ? Axis(DisplayModifier(spell)) :
                spell.Kind == CardKind.Pause ? $"{spell.Strength:0.##} с" :
                Card.HasDuration(spell.Kind) ? $"{spell.Duration:0.#} с" : "";
            // In a row the push shows how it is aimed: at the vial or straight ahead.
            if (spell.Kind == CardKind.Push && (index > 0 || spell.Black == Modifier.AimAtVial))
                DrawCardMark(r, spell.Black == Modifier.AimAtVial ? Icon.Target : Icon.Right, spell.Black == Modifier.AimAtVial ? Gold : CardLettering, scale);
            else if (tag.Length > 0 && (index > 0 || spell.Kind == CardKind.Function)) DrawCardChip(r, tag, small, true, scale);
            if (spell.Kind != CardKind.Function) { DrawCardTitle(r, spell.Kind); return; }
            var area = CardTitleArea(r);
            string name = spell.Function?.Name ?? "ƒ";
            for (int font = TitleSize(r); font >= 6; font--)
            {
                var style = CardFaceText(font);
                style.normal.textColor = CardLettering;
                if (font > 6 && style.CalcSize(new GUIContent(name)).x > area.width) continue;
                GUI.Label(area, name, style);
                break;
            }
        }

        internal static (string First, string Last) CardTitleLines(CardKind kind) => kind switch
        {
            CardKind.Push => ("Толк-", "нуть"),
            CardKind.Split => ("Разде-", "лить"),
            CardKind.Grow => ("Увели-", "чить"),
            CardKind.Shrink => ("Умень-", "шить"),
            CardKind.Heavier => ("Утяже-", "лить"),
            CardKind.Lighter => ("Облег-", "чить"),
            CardKind.Spin => ("Закру-", "тить"),
            CardKind.Attract => ("Притя-","нуть"),
            CardKind.Repel => ("Оттолк-","нуть"),
            CardKind.Freeze => ("Заморо-","зить"),
            CardKind.Link => ("Свя-","зать"),
            CardKind.Reflect => ("Отраже-","ние"),
            _ => (CardLabel(kind), "")
        };

        // One narrow line under the picture; tiny cards keep enough room for two syllables.
        internal static Rect CardTitleArea(Rect r)
        {
            float inset = Mathf.Max(1f, r.width * .045f);
            float bottom = r.yMax - Mathf.Max(2, r.height * .065f) - 2;
            float tall = Mathf.Max(r.height * .150f, Mathf.Min(17f, r.height * .42f));
            return new Rect(r.x + inset, bottom - tall, r.width - 2 * inset, tall);
        }

        private static int TitleSize(Rect r) => Mathf.Clamp(Mathf.RoundToInt(r.width * (r.width > 120f ? .098f : .18f)), 9, r.width > 120f ? 40 : 12);

        private static readonly System.Collections.Generic.Dictionary<int, GUIStyle> CardFaceStyles = new();
        private static GUIStyle CardFaceText(int size)
        {
            if (!CardFaceStyles.TryGetValue(size, out var style))
            {
                // Default IMGUI label padding was as large as the compact title height.
                style = WithInterfaceFont(new GUIStyle(GUI.skin.label)
                {
                    fontSize = size, alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(0,0,0,0), margin = new RectOffset(0,0,0,0),
                    clipping = TextClipping.Clip, wordWrap = false, fixedWidth = 0, fixedHeight = 0
                }, size, true);
                CardFaceStyles.Add(size, style);
            }
            if(BrowserHudFont()!=null)style.font=BrowserHudFont();
            return style;
        }

        internal static (int Size, string First, string Last, float LineHeight) FitCardTitle(
            Rect r, CardKind kind, System.Func<string, int, Vector2> measure)
        {
            Rect area = CardTitleArea(r);
            string whole = CardLabel(kind);
            var (first, last) = CardTitleLines(kind);
            // Prefer a whole word when it fits at the same size; otherwise use a
            // Russian syllable break. Measure BOTH line height and width.
            for (int size = TitleSize(r); size >= 6; size--)
            {
                var measured = measure(whole, size);
                if (measured.x <= area.width * (size > 10 ? .94f : 1f) && measured.y <= area.height)
                    return (size, whole, "", measured.y);
                if (last.Length == 0) continue;
                var one = measure(first, size);
                var two = measure(last, size);
                float line = Mathf.Max(one.y, two.y);
                if (Mathf.Max(one.x, two.x) <= area.width && line * 2 <= area.height)
                    return (size, first, last, line);
            }
            return default;
        }

        private static Vector2 MeasureCardText(string text, int size) =>
            CardFaceText(size).CalcSize(new GUIContent(text));

        private static readonly System.Collections.Generic.Dictionary<(CardKind Kind, int Width, int Height),
            (int Size, string First, string Last, float LineHeight)> titleFits = new();

        private static void DrawCardTitle(Rect r, CardKind kind)
        {
            // Stable card sizes repeat every IMGUI event. Quantize down so a cached
            // measurement never overflows the actual (slightly larger) rectangle.
            var key = (kind, Mathf.FloorToInt(r.width * 8), Mathf.FloorToInt(r.height * 8));
            if (!titleFits.TryGetValue(key, out var fit))
            {
                if (titleFits.Count>=512) titleFits.Clear();
                fit=FitCardTitle(new Rect(0,0,key.Item2/8f,key.Item3/8f),kind,MeasureCardText);
                titleFits.Add(key,fit);
            }
            if (fit.Size == 0) return;
            Rect area = CardTitleArea(r);
            var style = CardFaceText(fit.Size);
            style.normal.textColor = CardLettering;
            if (fit.Last.Length == 0)
                GUI.Label(area, fit.First, style);
            else
            {
                float y = area.center.y - fit.LineHeight;
                GUI.Label(new Rect(area.x, y, area.width, fit.LineHeight), fit.First, style);
                GUI.Label(new Rect(area.x, y + fit.LineHeight, area.width, fit.LineHeight), fit.Last, style);
            }
        }

        private static string Axis(Modifier black) => black == Modifier.AxisZ ? "Z" : black == Modifier.AxisY ? "Y" : "X";
        /// <summary>Shelf indexes on screen now: a page of the hand, or only the cards of the current lesson.</summary>
        private int[] VisiblePalette()
        {
            if (lessonOpen) return System.Array.ConvertAll(CurrentLesson.Hand, kind => System.Array.IndexOf(Shelf, kind));
            int first = palettePage * BasePaletteCount;
            return PaletteOrder[first..Mathf.Min(Shelf.Length, first + BasePaletteCount)];
        }

        private Rect ShelfButton(Rect r, int i)
        {
            if (lessonOpen)
            {
                var hand = CurrentLesson.Hand;
                int at = System.Array.IndexOf(hand, Shelf[i]);
                float cell = CardWidth + 14f;
                return at < 0 ? new Rect(-9999f, -9999f, 1f, 1f) :
                    new Rect(r.center.x + (at - (hand.Length - 1) * .5f) * cell - CardWidth * .5f, r.y, CardWidth, r.height);
            }
            int slot=System.Array.IndexOf(PaletteOrder,i)%BasePaletteCount;
            float w=Mathf.Min(CardWidth*(r.height/CardHeight),r.width/BasePaletteCount-3f);
            return new Rect(r.x+(slot+.5f)*(r.width/BasePaletteCount)-w*.5f,r.y,w,r.height);
        }
        private static void Fill(Rect r, Color c)
        {
            var last = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = last;
        }

        private static readonly System.Collections.Generic.Dictionary<(int, TextAnchor, bool), GUIStyle> Styles = new();
        private static GUIStyle LabelStyle(int size, TextAnchor align, bool bold)
        {
            var key = (size, align, bold);
            if (!Styles.TryGetValue(key, out var style))
            {
                style = WithInterfaceFont(new GUIStyle(GUI.skin.label) { fontSize = size, alignment = align, clipping = TextClipping.Clip }, size, bold);
                Styles.Add(key, style);
            }
            return style;
        }

        private static void Label(Rect r, string text, int size, Color color,
            TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
        {
            var style = LabelStyle(size, align, bold);
            style.normal.textColor = color;
            GUI.Label(r, BrowserLabelText(text,style), style);
        }
    }
}
