using System;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        internal enum MenuPage { Closed, Pause, Save, Load, Settings, Main, ConfirmNew, SingleSetup, AiSetup, MultiplayerSetup, LocalSetup, OnlineCardSetup, OnlineSetup, MatchArchive, Guide, Lessons, LocalCustomHandSetup }
        private MenuPage menuPage;
        private bool resumeAfterMenu, clearMenuFocus;
        private float menuSince;
        private MenuPage settingsReturn = MenuPage.Pause;
        // Setup draft only, never persisted or shared with online state.
        private int[] localCustomHandDraft;
        private MenuPage localCustomHandReturn;
        private bool localCustomHandArtificial;
        private string localCustomPresetNotice="";
        private const string LocalCustomPresetKey="Order.LocalCustomStartingHand.v1";
        private const int LocalCustomPresetSlotCount=3;
        private const string LocalCustomPresetNameField="OrderLocalCustomPresetName";
        private int localCustomPresetSlot;
        private string localCustomPresetName="Мой набор 1";
        private static string LocalCustomPresetKeyForSlot(int slot) => slot==0?LocalCustomPresetKey:LocalCustomPresetKey+"."+slot;
        private static string LocalCustomPresetNameKeyForSlot(int slot) => LocalCustomPresetKeyForSlot(slot)+".name";
        private static string DefaultLocalCustomPresetName(int slot) => "Мой набор "+(slot+1);
        private static string ReadLocalCustomPresetName(int slot)
        {
            string name=PlayerPrefs.GetString(LocalCustomPresetNameKeyForSlot(slot),DefaultLocalCustomPresetName(slot)).Trim();
            return string.IsNullOrWhiteSpace(name)||name.Length>24?DefaultLocalCustomPresetName(slot):name;
        }
        private void SelectLocalCustomPresetSlot(int slot)
        {
            if(slot<0||slot>=LocalCustomPresetSlotCount)return;
            localCustomPresetSlot=slot;
            localCustomPresetName=ReadLocalCustomPresetName(slot);
            localCustomPresetNotice="Выбран набор · загрузить или сохранить";
        }

        private bool MenuIsOpen => menuPage != MenuPage.Closed;
        private bool candleLighting = true;
        private int displayWidth = 1440, displayHeight = 900;
        private const string DisplayPrefix = "Order.Display.v1.";
        private const string SmoothPlaybackRecoveryKey = DisplayPrefix+"SmoothPlaybackRecovery";
        // Slowing for insufficient computed frames is mandatory; only recovery is optional.
        private bool smoothPlaybackRecovery = true;

        private static bool ReadSmoothPlaybackRecovery(Func<string,int,int> getInt) =>
            getInt(SmoothPlaybackRecoveryKey, 1) != 0;

        private void SetSmoothPlaybackRecovery(bool value)
        {
            smoothPlaybackRecovery = value;
            PlayerPrefs.SetInt(SmoothPlaybackRecoveryKey, value ? 1 : 0);
            PlayerPrefs.Save();
        }

        // Exercise the real load path with synthetic preference values; never touch a player's prefs.
        internal static bool VerifySmoothPlaybackRecoveryPreference() =>
            ReadSmoothPlaybackRecovery((key, fallback) => key == SmoothPlaybackRecoveryKey ? fallback : 0) &&
            !ReadSmoothPlaybackRecovery((key, fallback) => 0) &&
            ReadSmoothPlaybackRecovery((key, fallback) => 1);

        // Transient settings view state only; never saved or used by the game.
        private bool resolutionDropdownOpen, resolutionDropdownDismissPointer;

        private static readonly Vector2Int[] ResolutionChoices =
            {new(1280,800), new(1440,900), new(1600,1000), new(1920,1200)};

        internal static MenuPage EscapeMenuDestination(MenuPage current) => current switch
        {
            MenuPage.Closed => MenuPage.Pause,
            MenuPage.Pause => MenuPage.Closed,
            MenuPage.SingleSetup or MenuPage.MultiplayerSetup => MenuPage.Main,
            MenuPage.ConfirmNew or MenuPage.AiSetup or MenuPage.MatchArchive => MenuPage.SingleSetup,
            MenuPage.LocalSetup or MenuPage.OnlineCardSetup => MenuPage.MultiplayerSetup,
            MenuPage.LocalCustomHandSetup => MenuPage.LocalSetup,
            MenuPage.OnlineSetup => MenuPage.OnlineCardSetup,
            MenuPage.Guide or MenuPage.Lessons => MenuPage.Main,
            _ => MenuPage.Pause
        };

        private void ShowStartupMainMenu()
        {
            // Keep the existing arena/scenario alive underneath the menu. Opt-in
            // worker and capture fixtures still start with an unobscured arena.
            if(!Application.isPlaying||workerProfileMode||
                !string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("ORDER_HUD_CAPTURE")))return;
#if UNITY_STANDALONE
            if(Array.IndexOf(System.Environment.GetCommandLineArgs(),"--order-render-smoke")>=0)return;
#endif
            OpenPauseMenu();
            SwitchMenuPage(MenuPage.Main);
        }

        private void OpenPauseMenu()
        {
            ClearTrajectoryHover();
            resumeAfterMenu = replayPlaying;
            replayPlaying = false;
            SnapReplayPose();
            mouseOrbit = false;
            CancelFlatScroll();
            CancelLoopDrag(true);CancelPauseTimeline();CancelReplayScrub();
            bodyClickPending = false;
            replayKeyDirection = 0;
            replayKeyCountdown = 0;
            ResetResolutionDropdown();
            menuPage = MenuPage.Pause;
            menuSince = Time.unscaledTime;
            clearMenuFocus = true;
        }

        private void ClosePauseMenu()
        {
            ResetResolutionDropdown();
            menuPage = MenuPage.Closed;
            localCustomHandDraft=null;localCustomHandArtificial=false;localCustomPresetNotice="";
            replayPlaying = resumeAfterMenu;
            presetTextFocused = false;
            clearMenuFocus = true;
        }

        private void SwitchMenuPage(MenuPage page)
        {
            if(menuPage==MenuPage.LocalCustomHandSetup&&page!=menuPage){localCustomHandDraft=null;localCustomHandArtificial=false;localCustomPresetNotice="";}
            if(menuPage==MenuPage.OnlineSetup&&page!=MenuPage.OnlineSetup&&!onlineMode)StopOnlineSession();
            if (page == MenuPage.Closed) { ClosePauseMenu(); return; }
            if (page == MenuPage.Settings) settingsReturn = menuPage == MenuPage.Main ? MenuPage.Main : MenuPage.Pause;
            if (menuPage != page) { ResetResolutionDropdown(); menuSince = Time.unscaledTime; }
            menuPage = page;
            presetTextFocused = false;
            clearMenuFocus = true;
            if (page == MenuPage.Save || page == MenuPage.Load)
            {
                presetScroll = Vector2.zero;
                RefreshPresetList();
            }
        }

        // Escape first cancels in-progress edits. Menu transitions otherwise never
        // touch the spell layout, solver iterator, recorded frames or saved files.
        private bool HandlePauseMenuInput()
        {
            if (!Input.GetKeyDown(KeyCode.Escape)) return false;
            if(CameraMenuCapturesInput){TryCloseCameraMenu();cameraMenuDismissPointer=false;return true;}
            if(CardViewerOpen){CloseCardViewer();return true;}
            if(menuPage==MenuPage.Guide){SwitchMenuPage(guideReturn);return true;}
            if (TryCloseResolutionDropdown()) return true;
            if(menuPage==MenuPage.Settings){SwitchMenuPage(settingsReturn);return true;}
            if(menuPage==MenuPage.LocalCustomHandSetup){if(presetTextFocused){presetTextFocused=false;clearMenuFocus=true;}else SwitchMenuPage(localCustomHandReturn);return true;}
            if(onlineAiInviteOpen&&!MenuIsOpen){onlineAiInviteOpen=false;return true;}
            if (MenuIsOpen)
            {
                if (presetTextFocused)
                {
                    presetTextFocused = false;
                    clearMenuFocus = true;
                }
                else SwitchMenuPage(EscapeMenuDestination(menuPage));
                return true;
            }
            if(functionRangeOpen){CancelFunctionRange();return true;}
            if(functionTextFocused){functionTextFocused=false;clearMenuFocus=true;return true;}
            if(linkPickMode){linkPickMode=false;return true;}
            if(loopDragBound!=0){CancelLoopDrag(true);return true;}
            if(pauseTimelineDragging){CancelPauseTimeline();return true;}
            if(replayScrubbing){CancelReplayScrub();return true;}
            if(inspectorDragging){CancelInspectorGesture(true);return true;}
            if(cardLayoutGesture!=0){CancelCardLayout(true);return true;}
            if(replaySpeedMenuOpen){replaySpeedMenuOpen=false;return true;}
            if (DraggingCard) { CancelCardDrag(); return true; }
            if (gizmoDragging) { CancelParameterDrag(); return true; }
            if (parameterTextFocused || replaySpeedTextFocused || scalarDragging) return false; // inspector consumes Escape itself.
            OpenPauseMenu();
            return true;
        }

        private void NewEmptySandbox()
        {
            if (hotseatMode) return;
            loadingPreset = true;
            try
            {
                ApplySavedRows(new[] { new Lane(-1,0,Array.Empty<Card>()), new Lane(1,0,Array.Empty<Card>()) });
                Refresh();
                PreservePreviewTick(0);
                UpdateReplayFrame();
            }
            finally { loadingPreset = false; }
            SaveLastSession(committedEdit: true);
            resumeAfterMenu = false;
            ClosePauseMenu();
        }

        private void DrawPauseMenu(float width, float height)
        {
            if (clearMenuFocus)
            {
                GUI.FocusControl("");
                clearMenuFocus = false;
            }
            float shown = Smooth01((Time.unscaledTime - menuSince) / .18f);
            bool front = menuPage == MenuPage.Main;
            Fill(new Rect(0,0,width,height), new Color(.030f,.020f,.016f, front ? .46f : .54f));
            var panel = MenuPanelRect(width, height);
            if (front && width >= 1000f) DrawMenuFan(new Vector2(panel.xMax + 330f, height * .53f));
            var saved = GUI.color;
            GUI.color = Dim(saved, .25f + .75f * shown);
            if (front) DrawMenuShade(panel, height); else Window(panel, Bronze);
            try { DrawMenuPage(panel); }
            finally { GUI.color = saved; }
        }

        private Rect MenuPanelRect(float width, float height)
        {
            if (menuPage == MenuPage.Guide) return GuidePanel(width, height);
            float wide = menuPage switch { MenuPage.OnlineSetup => 420f, MenuPage.Settings => 470f, MenuPage.MatchArchive when HasLocalArchivePreview => 510f, MenuPage.LocalCustomHandSetup => 540f, MenuPage.Lessons => 430f, MenuPage.Main => 370f, _ => 360f };
            float tall = menuPage switch
            {
                MenuPage.OnlineSetup => 562f,
                MenuPage.Settings => 640f,
                MenuPage.MatchArchive when HasLocalArchivePreview => 590f,
                MenuPage.LocalCustomHandSetup => 690f,
                MenuPage.AiSetup or MenuPage.LocalSetup or MenuPage.OnlineCardSetup => 395f,
                MenuPage.Lessons => 84f + Lessons.Length * 47f + 62f,
                MenuPage.Main => 134f + MainMenuRows * 50f + 18f,
                MenuPage.Pause => 78f + (hotseatMode ? 4 : lessonOpen ? 5 : 6) * 47f + 30f,
                MenuPage.SingleSetup => 72f + SingleMenuRows * 47f + 16f,
                MenuPage.MultiplayerSetup => 72f + 3 * 47f + 16f,
                _ => 345f
            };
            float x = menuPage == MenuPage.Main && width >= 1000f ? width * .5f - wide - 40f : (width - wide) * .5f;
            return new Rect(x, (height - tall) * .5f, wide, tall);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        private const bool CanQuit = false;
        private const int SingleMenuRows = 6;
#else
        private const bool CanQuit = true;
        private const int SingleMenuRows = 7;
#endif
        private int MainMenuRows => (hotseatMode || lessonOpen ? 4 : 5) + (CanQuit ? 1 : 0);

        /// <summary>A living hand of cards beside the main menu.</summary>
        private static readonly CardKind[] FanCards = { CardKind.CreateSphere, CardKind.Push, CardKind.Reflect, CardKind.Fire, CardKind.CreateCube };
        private Vector2 menuLean;
        private void DrawMenuFan(Vector2 center)
        {
            if (Event.current.type != EventType.Repaint) return;
            const float wide = 186f, tall = wide * CardHeight / CardWidth;
            float open = Smooth01((Time.unscaledTime - menuSince) / .55f);
            var saved = GUI.matrix;
            var pointer = Event.current.mousePosition;
            menuLean = Vector2.Lerp(menuLean, new Vector2(Mathf.Clamp((pointer.x - center.x) / 420f, -1f, 1f), Mathf.Clamp((pointer.y - center.y) / 300f, -1f, 1f)), 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f));
            var lean = menuLean;
            for (int i = 0; i < FanCards.Length; i++)
            {
                float turn = (i - 2f) * 12.5f * open + Mathf.Sin(Time.unscaledTime * .55f + i * 1.3f) * .7f;
                var pivot = new Vector3(center.x, center.y + 330f, 0f);
                GUI.matrix = saved * Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, turn)) * Matrix4x4.Translate(-pivot);
                var r = new Rect(center.x - wide * .5f, center.y - tall * .5f - 30f, wide, tall);
                var card = new Card(FanCards[i]);
                int side = i < 2 ? 0 : i > 2 ? 1 : -1;
                // Each card breathes on its own; together they lean a little towards the pointer.
                float time = Time.unscaledTime, yaw = .16f * Mathf.Sin(time * .62f + i * 1.1f) - lean.x * .20f, pitch = .10f * Mathf.Sin(time * .47f + i * 1.7f) - lean.y * .12f;
                if (!DrawSolidCard(2, r, wide, card, side, yaw * open, pitch * open, .85f * open, 0f, face => DrawSpellCard(face, card, Color.clear, 0, side), null))
                    DrawSpellCard(r, card, Color.clear, 0, side);
            }
            GUI.matrix = saved;
        }

        private void MenuTitle(Rect panel, string text, string note = null)
        {
            Carved(new Rect(panel.x + 12f, panel.y + 11f, panel.width - 24f, 38f), text, CarvedSize(text, 30, panel.width - 64f), Letter);
            if (note != null) Label(new Rect(panel.x + 12f, panel.y + 47f, panel.width - 24f, 20f), note, 13, Muted, TextAnchor.MiddleCenter);
        }

        /// <summary>The first menu has no box: only a deep shadow under the words.</summary>
        private static void DrawMenuShade(Rect panel, float height)
        {
            if (Event.current.type != EventType.Repaint) return;
            var saved = GUI.color;
            GUI.color = new Color(.016f, .012f, .011f, .90f * saved.a);
            float edge = panel.xMax - 60f;
            GUI.DrawTexture(new Rect(0f, 0f, edge, height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(edge, 0f, 360f, height), SideFade(), ScaleMode.StretchToFill, true);
            GUI.color = saved;
        }

        private static Texture2D sideFade;
        private static Texture2D SideFade()
        {
            if (sideFade != null) return sideFade;
            sideFade = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int x = 0; x < 64; x++) { float t = x / 63f; sideFade.SetPixel(x, 0, new Color(1f, 1f, 1f, 1f - t * t * (3f - 2f * t))); }
            sideFade.Apply(false, true);
            return sideFade;
        }

        private bool MenuLine(Rect panel, int row, float top, Icon icon, string text, bool primary = false, string note = null, float stride = 47f)
        {
            // A line of the menu is only words; the brush runs over it when it is the one to choose.
            var r = new Rect(panel.x + 24f, panel.y + top + row * stride, panel.width - 48f, stride - 8f);
            bool over = r.Contains(Event.current.mousePosition), down = over && Input.GetMouseButton(0);
            float warm = Smooth01(Hover(r, over));
            int size = stride >= 50f ? 27 : 21;
            var line = new Rect(r.x - 14f, r.y - 1f, Mathf.Min(r.width + 28f, CarvedWidth(text, size) + (note != null ? LabelStyle(13, TextAnchor.MiddleLeft, false).CalcSize(new GUIContent(note)).x + 24f : 0f) + 92f), r.height + 2f);
            Brush(line, primary ? Color.Lerp(new Color(.52f, .085f, .055f), new Color(.70f, .14f, .07f), warm) : new Color(.36f, .29f, .23f), row + 1, primary ? 1f : warm * .85f);
            var words = new Rect(r.x + 10f + 7f * warm, r.y + (down ? 1f : 0f), r.width - 16f, r.height);
            Carved(words, text, size, primary ? Letter : Color.Lerp(Parchment, Letter, warm), TextAnchor.MiddleLeft);
            if (note != null) Label(new Rect(words.x + CarvedWidth(text, size) + 14f, r.y + 2f, 160f, r.height), note, 13, primary ? new Color(1f, .84f, .66f) : Muted);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private static void Brush(Rect r, Color color, int seed, float strength)
        {
            if (strength <= .01f || Event.current.type != EventType.Repaint) return;
            var saved = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, saved.a * strength);
            if (!DrawPlate(r, Plate.Stroke, Color.white, Color.white, false, seed)) GUI.DrawTexture(r, SideFade(), ScaleMode.StretchToFill, true);
            GUI.color = saved;
        }

        private void OpenLessons()
        {
            if (LessonsFinished == 0) StartLesson(0);
            else SwitchMenuPage(MenuPage.Lessons);
        }

        private static void QuitGame()
        {
#if !UNITY_EDITOR
            Application.Quit();
#endif
        }

        private void DrawMenuPage(Rect panel)
        {
            if (menuPage == MenuPage.Guide) { DrawCardGuide(panel); return; }
            if (menuPage == MenuPage.Lessons) { DrawLessonList(panel); return; }
            if (menuPage == MenuPage.Save || menuPage == MenuPage.Load)
            {
                DrawPresetMenu(panel, menuPage == MenuPage.Save);
                return;
            }
            if (menuPage == MenuPage.Settings) { DrawDisplaySettings(panel); return; }
            if (menuPage == MenuPage.LocalCustomHandSetup) { DrawLocalCustomHandSetup(panel); return; }
            if(menuPage==MenuPage.MatchArchive)
            {
                if(hotseatMode){SwitchMenuPage(MenuPage.Main);return;}
                DrawMatchArchiveMenu(panel);return;
            }
            if (menuPage == MenuPage.ConfirmNew)
            {
                MenuTitle(panel, "Новая песочница");
                Paragraph(new Rect(panel.x + 34f, panel.y + 82f, panel.width - 68f, 80f), "Текущая раскладка будет заменена пустым столом. Сохранённые сценарии останутся.", 14, Parchment, TextAnchor.UpperCenter);
                if (MenuLine(panel, 0, 176f, Icon.Check, "Да, начать заново", true)) NewEmptySandbox();
                if (MenuLine(panel, 1, 176f, Icon.Left, "Отмена")) SwitchMenuPage(MenuPage.SingleSetup);
                return;
            }
            if(menuPage==MenuPage.OnlineSetup){DrawOnlineSetup(panel);return;}
            if (menuPage == MenuPage.AiSetup || menuPage == MenuPage.LocalSetup || menuPage == MenuPage.OnlineCardSetup)
            {
                bool ai=menuPage==MenuPage.AiSetup, online=menuPage==MenuPage.OnlineCardSetup;
                MenuTitle(panel, ai?"Против компьютера":online?"Игра по сети":"Два игрока", "Какие карты будут в руке?");
                void Begin(bool random)
                {
                    if(online)SelectOnlineCardMode(random);
                    else StartHotseat(artificial:ai,randomHand:random);
                }
                if (MenuButton(panel,0,"Все карты",86,43,42,true)) Begin(false);
                Label(new Rect(panel.x+10,panel.y+131,panel.width-20,20),"Любые карты без ограничений",12,Muted,TextAnchor.MiddleCenter);
                if (MenuButton(panel,0,"Случайные",166,43,42)) Begin(true);
                Label(new Rect(panel.x+10,panel.y+211,panel.width-20,22),online?"По 7 карт на сторону в этом раунде":"7 карт в начале и ещё одна каждый свой ход",12,Muted,TextAnchor.MiddleCenter);
                if(online)
                    Label(new Rect(panel.x+10,panel.y+255,panel.width-20,30),"Собственная рука недоступна по сети",12,Muted,TextAnchor.MiddleCenter);
                else if(MenuButton(panel,0,"Своя рука (локально)",246,43,42))OpenLocalCustomHandSetup();
                if (MenuLine(panel,0,panel.height-60f,Icon.Left,"Назад")) SwitchMenuPage(ai?MenuPage.SingleSetup:MenuPage.MultiplayerSetup);
                return;
            }
            if(menuPage==MenuPage.SingleSetup)
            {
                MenuTitle(panel, "Одиночная игра");
                if(MenuLine(panel,0,72f,Icon.Robot,"Против компьютера",true))SwitchMenuPage(MenuPage.AiSetup);
                if(MenuLine(panel,1,72f,Icon.Cube,"Продолжить песочницу"))ClosePauseMenu();
                if(MenuLine(panel,2,72f,Icon.Plus,"Новая песочница"))SwitchMenuPage(MenuPage.ConfirmNew);
                if(MenuLine(panel,3,72f,Icon.Folder,"Открыть сценарий"))SwitchMenuPage(MenuPage.Load);
                if(MenuLine(panel,4,72f,Icon.Clock,"Архив матчей"))SwitchMenuPage(MenuPage.MatchArchive);
#if !UNITY_WEBGL || UNITY_EDITOR
                if(MenuLine(panel,5,72f,Icon.Share,"Внешний агент"))StartHotseat(artificial:true,externalAi:true);
#endif
                if(MenuLine(panel,SingleMenuRows-1,72f,Icon.Left,"Назад"))SwitchMenuPage(MenuPage.Main);
                return;
            }
            if(menuPage==MenuPage.MultiplayerSetup)
            {
                MenuTitle(panel, "Мультиплеер");
                if(MenuLine(panel,0,72f,Icon.Globe,"По сети"))SwitchMenuPage(MenuPage.OnlineCardSetup);
                if(MenuLine(panel,1,72f,Icon.People,"На одном устройстве"))SwitchMenuPage(MenuPage.LocalSetup);
                if(MenuLine(panel,2,72f,Icon.Left,"Назад"))SwitchMenuPage(MenuPage.Main);
                return;
            }
            if (menuPage == MenuPage.Main) { DrawMainMenu(panel); return; }

            MenuTitle(panel, "Пауза");
            int row = 0;
            if (MenuLine(panel, row++, 70f, Icon.Play, "Продолжить", true)) ClosePauseMenu();
            if (lessonOpen && MenuLine(panel, row++, 70f, Icon.Undo, "Начать урок сначала")) { StartLesson(lessonIndex); return; }
            if (!hotseatMode && !lessonOpen)
            {
                if (MenuLine(panel, row++, 70f, Icon.Save, "Сохранить")) SwitchMenuPage(MenuPage.Save);
                if (MenuLine(panel, row++, 70f, Icon.Folder, "Загрузить")) SwitchMenuPage(MenuPage.Load);
            }
            if (MenuLine(panel, row++, 70f, Icon.Book, "Справочник карт")) OpenCardGuide();
            if (MenuLine(panel, row++, 70f, Icon.Gear, "Настройки")) SwitchMenuPage(MenuPage.Settings);
            if (MenuLine(panel, row, 70f, Icon.Left, "Главное меню")) SwitchMenuPage(MenuPage.Main);
            Label(new Rect(panel.x+8,panel.yMax-28,panel.width-16,18), "Esc: вернуться к игре", 11, Muted, TextAnchor.MiddleCenter);
        }

        private void DrawMainMenu(Rect panel)
        {
            DrawLogo(new Rect(panel.x + 26f, panel.y - 6f, panel.width + 60f, 84f));
            Label(new Rect(panel.x + 34f, panel.y + 78f, panel.width, 22f), "Дуэль заклинаний, где решает порядок карт", 15, Muted);
            const float top = 122f, stride = 50f;
            int row = 0;
            if (hotseatMode || lessonOpen)
            {
                // A running match or lesson is not replaced when opening the menu.
                if (MenuLine(panel,row++,top,Icon.Play,lessonOpen?"Продолжить урок":"Продолжить игру",true,null,stride)) ClosePauseMenu();
                if (MenuLine(panel,row++,top,Icon.Cube,"Вернуться в песочницу",false,null,stride)) { if(lessonOpen)LeaveLessons();else ReturnToSandbox(); return; }
            }
            else
            {
                int learned = LessonsFinished;
                bool fresh = learned < Lessons.Length;
                if (MenuLine(panel,row++,top,Icon.Bulb,"Обучение",fresh,learned==0?"начни отсюда":fresh?$"{learned} из {Lessons.Length}":"пройдено",stride)) { OpenLessons(); return; }
                if (MenuLine(panel,row++,top,Icon.Sword,"Одиночная игра",!fresh,null,stride)) SwitchMenuPage(MenuPage.SingleSetup);
                if (MenuLine(panel,row++,top,Icon.People,"Мультиплеер",false,null,stride)) SwitchMenuPage(MenuPage.MultiplayerSetup);
            }
            if (MenuLine(panel,row++,top,Icon.Book,"Справочник карт",false,null,stride)) OpenCardGuide();
            if (MenuLine(panel,row++,top,Icon.Gear,"Настройки",false,null,stride)) SwitchMenuPage(MenuPage.Settings);
            if (CanQuit && MenuLine(panel,row,top,Icon.Exit,"Выйти из игры",false,null,stride)) QuitGame();
        }

        private static GUIStyle logoStyle;
        private static void DrawLogo(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            logoStyle ??= new GUIStyle(GUI.skin.label) { font = LogoFont(), fontSize = 72, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Overflow, wordWrap = false };
            logoStyle.normal.textColor = new Color(0f, 0f, 0f, .8f);
            GUI.Label(new Rect(r.x + 2f, r.y + 4f, r.width, r.height), "Порядок", logoStyle);
            logoStyle.normal.textColor = Letter;
            GUI.Label(r, "Порядок", logoStyle);
        }

        private void DrawLessonList(Rect panel)
        {
            MenuTitle(panel, "Обучение", "Уроки можно проходить в любом порядке");
            int learned = LessonsFinished;
            for (int i = 0; i < Lessons.Length; i++)
                if (MenuLine(panel, i, 80f, i < learned ? Icon.Check : Icon.Play, $"{i + 1}. {Lessons[i].Title}", i == learned, i < learned ? "пройден" : i == learned ? "следующий" : null))
                { StartLesson(i); return; }
            if (MenuLine(panel, Lessons.Length, 90f, Icon.Left, "Назад")) SwitchMenuPage(MenuPage.Main);
        }

        private static bool MenuButton(Rect panel, int index, string title, float start, float stride=43, float height=36, bool main=false) =>
            CarvedButton(new Rect(panel.x+24,panel.y+start+index*stride,panel.width-48,height),
                title, main ? Lively : Tile, main ? Letter : Parchment, true, 19);

        internal bool VerifyPauseMenuState()
        {
            var trace = CurrentReplay;
            var prior = Lanes();
            replayPlaying = true;
            OpenPauseMenu();
            bool valid = MenuIsOpen && !replayPlaying && ReferenceEquals(trace, CurrentReplay);
            SwitchMenuPage(MenuPage.Settings);
            valid &= menuPage == MenuPage.Settings && !replayPlaying;
            valid &= VerifyResolutionDropdownState()&&VerifySavedResolutionAndHitTargets();
            resolutionDropdownOpen = true;
            SwitchMenuPage(EscapeMenuDestination(menuPage));
            valid &= menuPage == MenuPage.Pause && !resolutionDropdownOpen && !resolutionDropdownDismissPointer;
            valid &= VerifyCombinedLocalMenus();
            SwitchMenuPage(MenuPage.Main);
            SwitchMenuPage(MenuPage.SingleSetup);
            SwitchMenuPage(MenuPage.ConfirmNew);
            SwitchMenuPage(EscapeMenuDestination(menuPage));
            valid &= menuPage == MenuPage.SingleSetup && SameLanes(prior,Lanes());
            SwitchMenuPage(MenuPage.AiSetup);
            SwitchMenuPage(EscapeMenuDestination(menuPage));
            valid &= menuPage == MenuPage.SingleSetup;
            SwitchMenuPage(MenuPage.MultiplayerSetup);
            SwitchMenuPage(MenuPage.OnlineCardSetup);
            SwitchMenuPage(MenuPage.OnlineSetup);
            SwitchMenuPage(EscapeMenuDestination(menuPage));
            valid &= menuPage == MenuPage.OnlineCardSetup&&SameLanes(prior,Lanes());
            SwitchMenuPage(MenuPage.Pause);
            ClosePauseMenu();
            valid &= !MenuIsOpen && replayPlaying && ReferenceEquals(trace,CurrentReplay) && SameLanes(prior,Lanes());
            replayPlaying = false;
            OpenPauseMenu();
            ClosePauseMenu();
            valid &= !replayPlaying;
            SetCandleLights(false);
            foreach (var light in candleLights) valid &= !light.enabled;
            SetCandleLights(true);
            foreach (var light in candleLights) valid &= light.enabled;
            return valid;
        }

        internal static bool SupportsResolution(Vector2Int resolution, Vector2Int desktop) =>
            resolution.x > 0 && resolution.y > 0 && resolution.x <= desktop.x && resolution.y <= desktop.y;

        private static Vector2Int RestoredDisplaySize(Vector2Int wanted,Vector2Int desktop) =>
            SupportsResolution(wanted,desktop)?wanted:new Vector2Int(1280,800);

        private static Vector2Int ReadSavedDisplaySize(Func<string,int,int> read,Vector2Int desktop)
        {
            var wanted=new Vector2Int(read(DisplayPrefix+"Width",1440),read(DisplayPrefix+"Height",900));
            return RestoredDisplaySize(wanted,desktop);
        }

        private static void WriteSavedDisplaySize(Action<string,int> write,Vector2Int size)
        {
            write(DisplayPrefix+"Width",size.x);
            write(DisplayPrefix+"Height",size.y);
        }

        private static bool CommandLineHas(string flag)
        {
            foreach (string arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase) ||
                    arg.StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void InitializeDisplayPreferences()
        {
            LoadInterfacePreferences();
            LoadCardPanelLayout();
            LoadInspectorLayout();
            candleLighting = PlayerPrefs.GetInt(DisplayPrefix+"CandleLighting",1)!=0;
            SetCandleLights(candleLighting);
            SetCandleShadows(PlayerPrefs.GetInt(DisplayPrefix+"CandleShadows",0)!=0);
            SetWorldCardsEnabled(PlayerPrefs.GetInt(DisplayPrefix+"WorldCards",0)!=0);
            diagnosticsVisible=PlayerPrefs.GetInt(DisplayPrefix+"Diagnostics",0)!=0;
            backgroundPreview=PlayerPrefs.GetInt(DisplayPrefix+"BackgroundPreview",1)!=0;
            combatEffects=PlayerPrefs.GetInt(DisplayPrefix+"CombatEffects",1)!=0;
            liveGizmoPreview=PlayerPrefs.GetInt(DisplayPrefix+"LiveGizmoPreview",1)!=0;
            smoothPlaybackRecovery = ReadSmoothPlaybackRecovery(PlayerPrefs.GetInt);
            if (!PlayerPrefs.HasKey(DisplayPrefix+"Width") && !PlayerPrefs.HasKey(DisplayPrefix+"Fullscreen")) return;
            bool explicitSize = CommandLineHas("-screen-width") || CommandLineHas("-screen-height");
            bool explicitMode = CommandLineHas("-screen-fullscreen") || CommandLineHas("-window-mode");
            var desktop = new Vector2Int(Screen.currentResolution.width,Screen.currentResolution.height);
            var restored=ReadSavedDisplaySize(PlayerPrefs.GetInt,desktop);
            displayWidth=restored.x;displayHeight=restored.y;
            var mode = explicitMode ? Screen.fullScreenMode :
                PlayerPrefs.GetInt(DisplayPrefix+"Fullscreen",0)!=0 ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (!explicitSize || !explicitMode)
                Screen.SetResolution(explicitSize ? Screen.width : displayWidth,
                    explicitSize ? Screen.height : displayHeight,mode);
        }

        private void SaveDisplayPreferences(bool fullscreen)
        {
            WriteSavedDisplaySize(PlayerPrefs.SetInt,new Vector2Int(displayWidth,displayHeight));
            PlayerPrefs.SetInt(DisplayPrefix+"Fullscreen",fullscreen ? 1 : 0);
            PlayerPrefs.SetInt(DisplayPrefix+"CandleLighting",candleLighting ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void ChangeDisplay(bool fullscreen, int width, int height)
        {
            displayWidth=width;displayHeight=height;
            Screen.SetResolution(width,height,fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
            SaveDisplayPreferences(fullscreen);
        }

        private void LoadLocalCustomPreset()
        {
            if(onlineMode||hotseatMode||lessonOpen||
                (menuPage!=MenuPage.AiSetup&&menuPage!=MenuPage.LocalSetup&&menuPage!=MenuPage.LocalCustomHandSetup))return;
            string key=LocalCustomPresetKeyForSlot(localCustomPresetSlot);
            bool present=PlayerPrefs.HasKey(key);
            localCustomPresetName=ReadLocalCustomPresetName(localCustomPresetSlot);
            localCustomHandDraft=LocalCustomPresetDraft(present,present?PlayerPrefs.GetString(key,""):null,out var state);
            localCustomPresetNotice=state switch
            {
                LocalPresetReadState.Saved=>"Сохранённая рука загружена",
                LocalPresetReadState.Invalid=>"Сохранённая рука повреждена · набор Баланс",
                _=>"Нет сохранённой руки · набор Баланс"
            };
        }

        private void SaveLocalCustomPreset()
        {
            if(menuPage!=MenuPage.LocalCustomHandSetup||onlineMode||hotseatMode||lessonOpen||
                !ValidLocalStartingStock(localCustomHandDraft))return;
            string encoded=EncodeLocalCustomPreset(localCustomHandDraft);
            if(encoded==null)return;
            string name=localCustomPresetName.Trim();
            if(string.IsNullOrWhiteSpace(name))name=DefaultLocalCustomPresetName(localCustomPresetSlot);
            PlayerPrefs.SetString(LocalCustomPresetKeyForSlot(localCustomPresetSlot),encoded);
            PlayerPrefs.SetString(LocalCustomPresetNameKeyForSlot(localCustomPresetSlot),name);
            PlayerPrefs.Save();
            localCustomPresetName=name;
            localCustomPresetNotice="Рука сохранена в наборе "+name;
        }

        private void MarkLocalCustomPresetEdited() => localCustomPresetNotice="Изменения не сохранены";

        private void OpenLocalCustomHandSetup()
        {
            if(onlineMode||hotseatMode||lessonOpen||
                (menuPage!=MenuPage.AiSetup&&menuPage!=MenuPage.LocalSetup))return;
            localCustomHandReturn=menuPage;
            localCustomHandArtificial=menuPage==MenuPage.AiSetup;
            LoadLocalCustomPreset();
            SwitchMenuPage(MenuPage.LocalCustomHandSetup);
        }

        private void DrawLocalCustomHandSetup(Rect panel)
        {
            if(localCustomHandDraft==null||(localCustomHandReturn!=MenuPage.AiSetup&&localCustomHandReturn!=MenuPage.LocalSetup&&localCustomHandReturn!=MenuPage.MatchArchive))
            {
                SwitchMenuPage(MenuPage.LocalSetup);
                return;
            }
            MenuTitle(panel,"Своя стартовая рука",localCustomHandReturn==MenuPage.MatchArchive?
                "Новая локальная игра, рука из архива":"Локально: одинаковые 7 карт каждому");
            float x=panel.x+18f,w=panel.width-36f,half=(w-10f)*.5f,y=panel.y+82f;
            if(Button(new Rect(x,y,half,32f),"Набор: баланс",Tile,Parchment,true))
            {localCustomHandDraft=LocalStartingHandPreset(false);MarkLocalCustomPresetEdited();}
            if(Button(new Rect(x+half+10f,y,half,32f),"Набор: сила",Tile,Parchment,true))
            {localCustomHandDraft=LocalStartingHandPreset(true);MarkLocalCustomPresetEdited();}
            y+=38f;
            int total=System.Linq.Enumerable.Sum(localCustomHandDraft);
            Label(new Rect(x,y,w,24f),$"Карты: {total}/{StartingHandSize} · 2 куба/сферы, толчок, пауза",13,Parchment,TextAnchor.MiddleCenter);
            y+=27f;
            int rows=(Shelf.Length+1)/2;
            for(int i=0;i<Shelf.Length;i++)
            {
                var kind=Shelf[i];
                float col=x+(i/rows)*(half+10f),row=y+(i%rows)*30f;
                int index=(int)kind,count=localCustomHandDraft[index];
                Label(new Rect(col,row,half-94f,28f),CardLabel(kind),12,Parchment);
                if(Button(new Rect(col+half-92f,row,28f,28f),"−",Tile,Parchment,count>0))
                {localCustomHandDraft[index]--;total--;MarkLocalCustomPresetEdited();}
                Label(new Rect(col+half-63f,row,30f,28f),localCustomHandDraft[index].ToString(),13,Parchment,TextAnchor.MiddleCenter);
                if(Button(new Rect(col+half-30f,row,28f,28f),"+",Tile,Parchment,total<StartingHandSize))
                {localCustomHandDraft[index]++;total++;MarkLocalCustomPresetEdited();}
            }
            bool valid=ValidLocalStartingStock(localCustomHandDraft);
            float presetY=y+rows*30f+2f;
            float slotWidth=(w-12f)/LocalCustomPresetSlotCount;
            for(int slot=0;slot<LocalCustomPresetSlotCount;slot++)
                if(Button(new Rect(x+slot*(slotWidth+6f),presetY,slotWidth,28f),
                    ReadLocalCustomPresetName(slot),slot==localCustomPresetSlot?Lively:Tile,Parchment,true))
                    SelectLocalCustomPresetSlot(slot);
            presetY+=32f;
            GUI.SetNextControlName(LocalCustomPresetNameField);
            localCustomPresetName=TextBox(new Rect(x,presetY,w,28f),localCustomPresetName,24,12);
            presetTextFocused=GUI.GetNameOfFocusedControl()==LocalCustomPresetNameField;
            presetY+=32f;
            if(Button(new Rect(x,presetY,half,28f),"Сохранить руку",Tile,Parchment,valid))SaveLocalCustomPreset();
            if(Button(new Rect(x+half+10f,presetY,half,28f),"Загрузить сохранённую",Tile,Parchment,true))
            {LoadLocalCustomPreset();valid=ValidLocalStartingStock(localCustomHandDraft);}
            Label(new Rect(x,panel.yMax-110f,w,18f),
                valid?"Новые карты — случайные, как в режиме руки":"Нужно ровно 7 карт и обязательные позиции",
                12,valid?Muted:DropDanger,TextAnchor.MiddleCenter);
            Label(new Rect(x,panel.yMax-92f,w,16f),localCustomPresetNotice,11,Muted,TextAnchor.MiddleCenter);
            if(Button(new Rect(x,panel.yMax-76f,half,40f),localCustomHandReturn==MenuPage.MatchArchive?"Новая игра":"Начать",Lively,Letter,valid))
                StartLocalCustomHotseat(localCustomHandArtificial,localCustomHandDraft);
            if(Button(new Rect(x+half+10f,panel.yMax-76f,half,40f),"Назад",Tile,Parchment,true))
                SwitchMenuPage(localCustomHandReturn);
        }

        private void DrawDisplaySettings(Rect panel)
        {
            MenuTitle(panel, "Настройки");
            bool full = Screen.fullScreen;
            float x = panel.x + 22f, w = panel.width - 44f, half = (w - 10f) * .5f, y = panel.y + 60f;
            var anchor = ResolutionDropdownAnchor(panel);
            var popup = ResolutionDropdownPopup(anchor);
            bool resolutionDropdownCapturesInput = CaptureResolutionDropdownInput(anchor, popup, Event.current);
            bool enabledBefore = GUI.enabled;
            GUI.enabled = enabledBefore && !resolutionDropdownCapturesInput;
            try
            {
                if (Button(new Rect(x, y, half, 32f), "В окне", full ? Tile : Lively, full ? Parchment : Letter, true)) ChangeDisplay(false,displayWidth,displayHeight);
                if (Button(new Rect(x + half + 10f, y, half, 32f), "На весь экран", full ? Lively : Tile, full ? Letter : Parchment, true)) ChangeDisplay(true,displayWidth,displayHeight);
            }
            finally { GUI.enabled = enabledBefore; }
            y += 40f;
            var desktop=new Vector2Int(Screen.currentResolution.width,Screen.currentResolution.height);
            string sizeText = $"Размер экрана: {Screen.width} × {Screen.height}  {(resolutionDropdownOpen ? "Свернуть" : "Выбрать")}";
            if (Button(anchor, sizeText, resolutionDropdownOpen ? Lively : Tile, Parchment, !resolutionDropdownDismissPointer))
            {
                resolutionDropdownOpen = !resolutionDropdownOpen;
                resolutionDropdownCapturesInput = true;
            }
            y += 42f;
            // Underlying controls remain visible but disabled while this
            // dropdown owns the pointer. The popup draws above them.
            GUI.enabled = enabledBefore && !resolutionDropdownCapturesInput;
            try
            {
                void Remember(string key, bool value) { PlayerPrefs.SetInt(DisplayPrefix+key,value?1:0); PlayerPrefs.Save(); }
                if (Toggle(ref y, x, w, "Эффекты в бою", "Вспышки, следы и волны на столе", combatEffects)) { combatEffects=!combatEffects; Remember("CombatEffects",combatEffects); }
                if (Toggle(ref y, x, w, "Подробный интерфейс", "Точные координаты, темп, функции и ручки рядов", detailedInterface)) SetAdvancedHud(!detailedInterface);
                if (Toggle(ref y, x, w, "Свет свечей", "Тёплый свет на столе", candleLighting)) { candleLighting=!candleLighting; SetCandleLights(candleLighting); Remember("CandleLighting",candleLighting); }
                if (Toggle(ref y, x, w, "Тени от свечей", "Красивее, но нагружает видеокарту", candleShadows, CandleShadowsSupported)) { SetCandleShadows(!candleShadows); Remember("CandleShadows",candleShadows); }
                if (Toggle(ref y, x, w, "Карты на столе", "Объёмные карты рядом с предметами", showWorldCards)) { SetWorldCardsEnabled(!showWorldCards); Remember("WorldCards",showWorldCards); }
                if (Toggle(ref y, x, w, "Расчёт заранее", "Считает бой, пока ты думаешь", backgroundPreview)) { backgroundPreview=!backgroundPreview; DelayBackgroundPreview(); Remember("BackgroundPreview",backgroundPreview); }
                if (Toggle(ref y, x, w, "Плавное восстановление скорости", "Замедление при нехватке кадров всегда включено", smoothPlaybackRecovery)) SetSmoothPlaybackRecovery(!smoothPlaybackRecovery);
                if (Toggle(ref y, x, w, "Путь при перемещении", "Показывает полёт, пока двигаешь предмет", liveGizmoPreview)) { liveGizmoPreview=!liveGizmoPreview; Remember("LiveGizmoPreview",liveGizmoPreview); }
                if (Toggle(ref y, x, w, "Диагностика", "Счётчик кадров и расчёта, клавиша F3", diagnosticsVisible)) ToggleDiagnostics();
                if (Button(new Rect(x, panel.yMax - 50f, w, 36f), Icon.Left, "Назад", Tile, Parchment, true)) SwitchMenuPage(settingsReturn);
            }
            finally { GUI.enabled = enabledBefore; }
            if (resolutionDropdownOpen) DrawResolutionDropdown(anchor, popup, desktop, full);
        }

        private void ResetResolutionDropdown()
        {
            resolutionDropdownOpen = false;
            resolutionDropdownDismissPointer = false;
        }

        private bool TryCloseResolutionDropdown()
        {
            if (menuPage != MenuPage.Settings || (!resolutionDropdownOpen && !resolutionDropdownDismissPointer)) return false;
            ResetResolutionDropdown();
            return true;
        }

        private static Rect ResolutionDropdownAnchor(Rect panel) =>
            new Rect(panel.x+22f,panel.y+100f,panel.width-44f,30f);

        private static Rect ResolutionDropdownPopup(Rect anchor) =>
            new Rect(anchor.x, anchor.yMax + 4f, anchor.width, 12f + ResolutionChoices.Length * 34f);

        private static Rect ResolutionDropdownRow(Rect popup, int index) =>
            new Rect(popup.x + 6f, popup.y + 6f + index * 34f, popup.width - 12f, 30f);

        private bool CaptureResolutionDropdownInput(Rect anchor, Rect popup, Event e)
        {
            if (resolutionDropdownDismissPointer)
            {
                if (e.type == EventType.MouseUp) { resolutionDropdownDismissPointer = false; e.Use(); }
                else if (e.type == EventType.MouseDown || e.type == EventType.MouseDrag || e.type == EventType.ScrollWheel) e.Use();
                return true;
            }
            if (!resolutionDropdownOpen) return false;
            if (e.type == EventType.MouseDown && !anchor.Contains(e.mousePosition) && !popup.Contains(e.mousePosition))
            {
                resolutionDropdownOpen = false;
                resolutionDropdownDismissPointer = true;
                e.Use();
            }
            return true;
        }

        private void DrawResolutionDropdown(Rect anchor, Rect popup, Vector2Int desktop, bool full)
        {
            var e = Event.current;
            int depth = GUI.depth;
            GUI.depth = -100;
            try
            {
                Panel(popup, Tile, Bronze);
                for (int i=0;i<ResolutionChoices.Length;i++)
                {
                    var res=ResolutionChoices[i];
                    bool supported=SupportsResolution(res,desktop), chosen=res.x==Screen.width && res.y==Screen.height;
                    if (Button(ResolutionDropdownRow(popup, i), $"{res.x} × {res.y}", chosen ? Lively : Tile, chosen ? Letter : Parchment, supported))
                    {
                        ResetResolutionDropdown();
                        ChangeDisplay(full,res.x,res.y);
                        break;
                    }
                }
            }
            finally { GUI.depth = depth; }
            if (!anchor.Contains(e.mousePosition) && (e.type == EventType.MouseDown || e.type == EventType.MouseUp ||
                e.type == EventType.MouseDrag || e.type == EventType.ScrollWheel)) e.Use();
        }

        // Combined editor smoke: exercise the same popup input and menu
        // transitions with fictional view state. No Screen.SetResolution,
        // PlayerPrefs, archive file, game action or actual input is involved.
        private bool VerifyCombinedLocalMenus()
        {
            SwitchMenuPage(MenuPage.Settings);
            var anchor = new Rect(22f,100f,426f,30f);
            var popup = ResolutionDropdownPopup(anchor);
            resolutionDropdownOpen=true;
            var outside=new Vector2(popup.xMax+10f,popup.yMax+10f);
            var down=new Event{type=EventType.MouseDown,mousePosition=outside};
            bool valid=CaptureResolutionDropdownInput(anchor,popup,down)&&down.type==EventType.Used&&
                !resolutionDropdownOpen&&resolutionDropdownDismissPointer;
            var up=new Event{type=EventType.MouseUp,mousePosition=outside};
            valid &= CaptureResolutionDropdownInput(anchor,popup,up)&&up.type==EventType.Used&&
                !resolutionDropdownDismissPointer;
            resolutionDropdownOpen=true;
            valid &= TryCloseResolutionDropdown()&&menuPage==MenuPage.Settings&&!resolutionDropdownOpen;
            // Direct page change also clears a pending dismissed pointer, so
            // the custom selector cannot inherit the display modal.
            resolutionDropdownOpen=true;resolutionDropdownDismissPointer=true;
            SwitchMenuPage(MenuPage.LocalSetup);
            valid &= !resolutionDropdownOpen&&!resolutionDropdownDismissPointer;
            var hand=LocalStartingHandPreset(true);
            localCustomHandDraft=hand;localCustomHandReturn=MenuPage.LocalSetup;
            localCustomHandArtificial=false;localCustomPresetNotice="fictional draft";
            SwitchMenuPage(MenuPage.LocalCustomHandSetup);
            valid &= !TryCloseResolutionDropdown()&&ReferenceEquals(localCustomHandDraft,hand)&&
                ValidLocalStartingStock(localCustomHandDraft)&&!resolutionDropdownOpen;
            SwitchMenuPage(localCustomHandReturn);
            valid &= menuPage==MenuPage.LocalSetup&&localCustomHandDraft==null&&
                !localCustomHandArtificial&&localCustomPresetNotice=="";
            SwitchMenuPage(MenuPage.Pause);
            return valid&&!resolutionDropdownOpen&&!resolutionDropdownDismissPointer;
        }

        // Logical hit target and saved-size roundtrip contract used by the
        // real HUD scale and settings geometry. No Screen or PlayerPrefs IO.
        private bool VerifySavedResolutionAndHitTargets()
        {
            if(menuPage!=MenuPage.Settings)return false;
            var desktop=ResolutionChoices[ResolutionChoices.Length-1];
            foreach(var size in ResolutionChoices)
            {
                var saved=new System.Collections.Generic.Dictionary<string,int>();
                WriteSavedDisplaySize((key,value)=>saved[key]=value,size);
                // Fresh read callback represents reload without touching real
                // preferences. It uses the same keys/defaults as production.
                var restored=ReadSavedDisplaySize((key,fallback)=>saved.TryGetValue(key,out var value)?value:fallback,desktop);
                if(saved.Count!=2||restored!=size)return false;
                float scale=HudScaleForSize(restored.x,restored.y);
                var panel=MenuPanelRect(size.x/scale,size.y/scale);
                var popup=ResolutionDropdownPopup(ResolutionDropdownAnchor(panel));
                if(popup.xMin<0||popup.yMin<0||popup.xMax*scale>size.x||popup.yMax*scale>size.y)return false;
                for(int i=0;i<ResolutionChoices.Length;i++)
                {
                    var row=ResolutionDropdownRow(popup,i);
                    var pixel=row.center*scale;
                    var click=pixel/scale;
                    if(!row.Contains(row.center)||!row.Contains(click))return false;
                    for(int j=0;j<ResolutionChoices.Length;j++)
                        if(j!=i&&ResolutionDropdownRow(popup,j).Contains(click))return false;
                }
            }
            return RestoredDisplaySize(new Vector2Int(-1,900),desktop)==ResolutionChoices[0]&&
                RestoredDisplaySize(new Vector2Int(9999,900),desktop)==ResolutionChoices[0];
        }

        private bool VerifyResolutionDropdownState()
        {
            resolutionDropdownOpen = true;
            bool valid = TryCloseResolutionDropdown() && !resolutionDropdownOpen &&
                !resolutionDropdownDismissPointer && menuPage == MenuPage.Settings;
            var anchor = new Rect(22f, 100f, 426f, 30f);
            var popup = ResolutionDropdownPopup(anchor);
            valid &= popup.yMin > anchor.yMax && popup.yMax < 590f;
            for (int i = 0; i < ResolutionChoices.Length; i++)
            {
                var row = ResolutionDropdownRow(popup, i);
                valid &= row.xMin >= popup.xMin && row.xMax <= popup.xMax &&
                    row.yMin >= popup.yMin && row.yMax <= popup.yMax;
                if (i > 0) valid &= row.yMin > ResolutionDropdownRow(popup, i - 1).yMax;
            }
            return valid;
        }

        private bool Toggle(ref float y, float x, float w, string title, string note, bool on, bool enabled = true)
        {
            var r = new Rect(x, y, w, 43f);
            y += 48f;
            float dim = enabled ? 1f : .45f, move = Ease(6000 + title.GetHashCode() % 997, on), warm = Smooth01(Hover(r, enabled && r.Contains(Event.current.mousePosition)));
            Brush(new Rect(r.x - 6f, r.y + 1f, r.width + 6f, r.height - 2f), new Color(.30f, .245f, .20f), title.Length, warm * .75f);
            Label(new Rect(r.x + 10f, r.y + 2f, w - 80f, 22f), title, 15, Dim(Color.Lerp(Parchment, Letter, move), dim), TextAnchor.MiddleLeft, true);
            Label(new Rect(r.x + 10f, r.y + 22f, w - 80f, 18f), note, 12, Dim(Muted, dim));
            Label(new Rect(r.xMax - 82f, r.y, 34f, r.height), on ? "да" : "нет", 13, Dim(Color.Lerp(Muted, Letter, move), dim), TextAnchor.MiddleRight);
            DrawCandle(new Rect(r.xMax - 38f, r.y + 2f, 29f, 39f), move, dim);
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }
}
