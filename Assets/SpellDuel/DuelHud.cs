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
            CardKind.Grow, CardKind.Shrink, CardKind.Heavier, CardKind.Lighter, CardKind.Spin, CardKind.Pause,
            CardKind.Attract,CardKind.Freeze,CardKind.Link,CardKind.RepulseArea,CardKind.Anchor,CardKind.Reflect,CardKind.Repel,CardKind.Fire,CardKind.Chill,CardKind.CreateWater,CardKind.CreateIce
        };
        private static readonly string[] ShelfIcon = { "□", "○", "→", "÷", "><", "+", "−", "↓", "↑", "↻", "Ⅱ", "↘", "✳", "∞", "◎", "⊥", "↶", "↗", "♨", "❄", "≈", "◇" };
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
        private void OnGUI()
        {
            if(workerProfileMode&&Event.current.type==EventType.Repaint)workerProfileRepaints++;
            if (!hudReady || shadow == null) return;
            float scale = Mathf.Min(Screen.width / 1120f, Screen.height / 730f);
            if (scale <= 0) return;
            float width = Screen.width / scale, height = Screen.height / scale;
            var saved = GUI.matrix;
            var savedFont = GUI.skin.font;
            var bundledFont = BrowserHudFont();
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
                    var backdrop = new Color(.055f, .035f, .021f, 1f);
                    Fill(upper, backdrop);
                    Fill(lower, backdrop);
                }
                if (MenuIsOpen) DrawPauseMenu(width, height);
                else
                {
                    DrawHud(width, height);
                    DrawDiagnostics(width,height);
                }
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
            float left = HudHorizontalMargin(width);
            float wide = width - 2 * left;
            float top = height - 157;
            var sideColor = (hotseatMode ? localTurn.Side : laneSides[lane]) == 0 ? Blue : Gold;
            HandleInspectorGesture(left,width,height);
            HandleCardLayoutGesture(width,height,left,wide);

            var status = hotseatMode ? TurnLabel() : editing ? "СБОРКА" : reveal ? verdict switch
            {
                RoundVerdict.LeftWins => "ПОБЕДА СИНИХ",
                RoundVerdict.RightWins => "ПОБЕДА ЯНТАРНЫХ",
                _ => "НЕТ ПОБЕДИТЕЛЯ"
            } : "РОЗЫГРЫШ";
            var statusColor = hotseatMode ? sideColor : reveal && verdict == RoundVerdict.RightWins ? Gold : Blue;
            var toolbar = CameraControlsRect(left, wide);
            if(!hotseatMode)
                Label(new Rect(toolbar.x - 152, toolbar.y, 143, toolbar.height), status,
                    10, statusColor, TextAnchor.MiddleRight, true);
            else DrawTurnIndicator(width);
            DrawHistoryControls(left);
            DrawCameraControls(left, wide);
            DrawFlatCardView(width, left, wide);
            DrawAimControls(left);
            DrawGizmoDraftNotice(left);
            DrawFunctionTools(left);
            DrawReplayBar(left, wide, height);
            DrawReplaySpeed(left,wide,height);

            int paletteSide=PaletteSide(hotseatMode,localTurn.Side);
            var (handFill,handBorder)=HandPanelColors(paletteSide);
            Panel(BaseHandHeader(left,wide,height),handFill,handBorder);
            Label(new Rect(left+10,top+8,140,28),randomHandMode?$"РУКА · {HandRemaining(localTurn.Side)}":"ЗАКЛИНАНИЯ",12,
                hotseatMode?sideColor:Letter, TextAnchor.MiddleLeft, true);
            string hint = "Перетащи карту в цепочку или за поле";
            if (selected >= 0)
            {
                Card detail = cards[lane][selected];
                string mod = ModifierLabel(detail);
                hint = detail.Kind==CardKind.Function?$"ƒ {detail.Function.Name} ×{detail.Function.Repeat}":mod.Length > 0 ? CardLabel(detail.Kind) + "  ·  " + mod : CardLabel(detail.Kind);
            }
            bool rejected = Time.unscaledTime < rejectedUntil;
            if (CardPanelButton(new Rect(left+164,top+7,234,30),"Вставлять в текущий момент",
                timedAppend ? new Color(.40f,.28f,.13f) : Tile, timedAppend ? Gold : Muted, editing && !DraggingCard))
                timedAppend = !timedAppend;
            string hintDetail = Time.unscaledTime < timingHintUntil ? timingHint : hint;
            Label(new Rect(left+403,top+8,wide-823,28),
                rejected?rejectedMessage:hintDetail,12, rejected ? DropDanger : Muted);
            var main=new Rect(left+wide-192,top+6,178,34);
            var primary = onlineMode ? OnlineActionLabel() : hotseatMode ? aiMode && localTurn.Side==1 ? "Пропустить ИИ" : "Закончить ход" : editing ? "Разыграть" : reveal ? "Новая дуэль" : "Разыгрывается";
            if (CardPanelButton(main, primary, hotseatMode ? localTurn.Side==0?new Color(.14f,.29f,.42f):new Color(.43f,.27f,.12f) :
                    editing || reveal ? new Color(.13f, .25f, .37f) : Tile,
                    editing || reveal ? Letter : Muted, onlineMode ? OnlineActionEnabled : editing || reveal))
            {
                if (onlineMode) OnlineAction();
                else if (hotseatMode) EndLocalTurn();
                else if (editing) Cast();
                else Refresh();
            }

            var baseShelf=BaseHandShelf(width,height);
            var shelf=baseShelf;
            shelfBounds = shelf;
            if(hotseatMode)
                Panel(new Rect(baseShelf.x-7,baseShelf.y-5,baseShelf.width+14,baseShelf.height+10),handFill,handBorder);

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

            var pageButton=BaseHandPage(baseShelf);
            string pageTitle=palettePage==0?"Эффекты →":"← Основные";
            if(randomHandMode)
            {
                int otherCount=0;
                for(int i=palettePage==0?BasePaletteCount:0;i<(palettePage==0?Shelf.Length:BasePaletteCount);i++)
                    otherCount+=AvailableCardCount(localTurn.Side,Shelf[PaletteOrder[i]]);
                pageTitle+=" "+otherCount;
            }
            if(CardPanelButton(pageButton,pageTitle,handFill,hotseatMode?sideColor:Parchment,!DraggingCard))
                palettePage=1-palettePage;
            int firstPalette=palettePage*BasePaletteCount,endPalette=Mathf.Min(Shelf.Length,firstPalette+BasePaletteCount);
            for (int slot = firstPalette; slot < endPalette; slot++)
            {
                int i=PaletteOrder[slot];
                var rect = ShelfButton(shelf, i);
                int available=randomHandMode?AvailableCardCount(localTurn.Side,Shelf[i]):int.MaxValue;
                DrawSpellCard(rect, new Card(Shelf[i]), i == dragCard ? sideColor : hotseatMode?handBorder:Muted, 0,paletteSide);
                if(Shelf[i]==CardKind.RepulseArea)RequestHudTooltip(rect,"Однократная волна · центр тела или пустая точка");
                if(randomHandMode)
                {
                    if(available==0) Fill(rect,new Color(.05f,.04f,.035f,.39f));
                    var badge=new Rect(rect.x+3,rect.y+2,24,17);
                    Panel(badge,available>0?sideColor:Tile,Ink);
                    Label(badge,available.ToString(),11,available>0?Ink:Muted,TextAnchor.MiddleCenter,true);
                }
                if (editing && !linkPickMode && available>0 && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
                {
                    dragStart = e.mousePosition;
                    dragMoved = false;
                    dragCard = i;
                    e.Use();
                }
            }

            DrawCardLayoutHandles(left,wide,height);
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
                DrawSpellCard(ghost, carried, deleting || rejectedTarget ? DropDanger : sideColor, 0, ghostSide);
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
            Panel(rect, new Color(.09f,.065f,.042f,.97f), new Color(.46f,.34f,.20f));
            Label(rect, hudTooltip, 11, Parchment, TextAnchor.MiddleCenter);
        }

        private bool DropCard(int from, bool dragged, Vector2 position, Rect shelf)
        {
            if (cast != null || from < 0 || from >= Shelf.Length) return false;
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

        private static void DrawSpellCard(Rect r, Card spell, Color border, int index, int side = -1)
        {
            Color face = TeamPaper(side);
            Panel(new Rect(r.x + 2, r.y + 3, r.width, r.height), Ink, Ink);
            Panel(r, face, border);
            float scale = r.width / CardWidth;
            if (r.width < 18) return;
            string tag = spell.Kind==CardKind.Function?$"×{spell.Function?.Repeat??0}":spell.Kind is CardKind.Split or CardKind.Compress ? Axis(DisplayModifier(spell)) :
                spell.Black == Modifier.AimAtVial ? "Ц" :
                spell.Kind == CardKind.Pause ? $"{spell.Strength:0.###}с" :
                Card.HasDuration(spell.Kind)?$"{spell.Duration:0.#}с":"";
            if (index > 0) Label(new Rect(r.x + 4 * scale, r.y, r.width * .4f, 16 * scale), index.ToString(),
                Mathf.Max(6, Mathf.RoundToInt(10 * scale)), CardInk, TextAnchor.MiddleLeft, true);
            if (tag.Length > 0) Label(new Rect(r.x + r.width * .6f - 3 * scale, r.y, r.width * .4f, 16 * scale),
                tag, Mathf.Max(6, Mathf.RoundToInt(11 * scale)), CardInk, TextAnchor.MiddleRight, true);
            var art = new Rect(r.x + r.width * .12f, r.y + r.height * .15f, r.width * .76f, r.height * .32f);
            int i = System.Array.IndexOf(Shelf, spell.Kind);
            if (i >= 0||spell.Kind==CardKind.Function)
            {
                var icon = CardFaceText(Mathf.Max(8, Mathf.Min(Mathf.RoundToInt(25 * scale), Mathf.FloorToInt(art.height * .78f))));
                icon.normal.textColor = CardInk;
                GUI.Label(art, BrowserLabelText(spell.Kind==CardKind.Function?"ƒ":ShelfIcon[i],icon), icon);
            }
            if(spell.Kind==CardKind.Function)
            {
                var area=CardTitleArea(r);
                string name=spell.Function?.Name??"ƒ";
                for(int font=Mathf.Min(12,Mathf.RoundToInt(r.width*.17f));font>=6;font--)
                {
                    var style=CardFaceText(font);style.normal.textColor=CardInk;
                    if(style.CalcSize(new GUIContent(name)).x<=area.width||font==6)
                    {GUI.Label(area,name,style);break;}
                }
            }
            else DrawCardTitle(r, spell.Kind);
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

        // Preserve a separate title area above the timeline strip even on tiny cards.
        internal static Rect CardTitleArea(Rect r)
        {
            float inset = Mathf.Max(1f, r.width * .045f);
            float top = r.y + r.height * .47f;
            float bottom = r.yMax - Mathf.Max(2, r.height * .065f) - 2;
            return new Rect(r.x + inset, top, r.width - 2 * inset, Mathf.Max(0, bottom - top));
        }

        private static readonly System.Collections.Generic.Dictionary<int, GUIStyle> CardFaceStyles = new();
        private static GUIStyle CardFaceText(int size)
        {
            if (!CardFaceStyles.TryGetValue(size, out var style))
            {
                // Default IMGUI label padding was as large as the compact title height.
                style = new GUIStyle(GUI.skin.label)
                {
                    font = BrowserHudFont() ?? GUI.skin.font,
                    fontSize = size, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold,
                    padding = new RectOffset(0,0,0,0), margin = new RectOffset(0,0,0,0),
                    clipping = TextClipping.Clip, wordWrap = false, fixedWidth = 0, fixedHeight = 0
                };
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
            for (int size = Mathf.Clamp(Mathf.RoundToInt(r.width * .18f), 9, 12); size >= 6; size--)
            {
                var measured = measure(whole, size);
                if (measured.x <= area.width && measured.y <= area.height)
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
            style.normal.textColor = CardInk;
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
        private static Rect ShelfButton(Rect r, int i)
        {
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
        private static GUIStyle LabelStyle(int size, TextAnchor align, bool bold)
        {
            var key = (size, align, bold);
            if (!Styles.TryGetValue(key, out var style))
            {
                style = new GUIStyle(GUI.skin.label) { font = BrowserHudFont() ?? GUI.skin.font, fontSize = size, alignment = align,
                    fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, clipping = TextClipping.Clip };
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
