using System;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        internal enum MenuPage { Closed, Pause, Save, Load, Settings, Main, ConfirmNew, SingleSetup, AiSetup, MultiplayerSetup, LocalSetup, OnlineCardSetup, OnlineSetup, MatchArchive }
        private MenuPage menuPage;
        private bool resumeAfterMenu, clearMenuFocus;
        private bool MenuIsOpen => menuPage != MenuPage.Closed;
        private bool candleLighting = true;
        private int displayWidth = 1440, displayHeight = 900;
        private const string DisplayPrefix = "Order.Display.v1.";
        private static readonly Vector2Int[] ResolutionChoices =
            {new(1280,800), new(1440,900), new(1600,1000), new(1920,1200)};

        internal static MenuPage EscapeMenuDestination(MenuPage current) => current switch
        {
            MenuPage.Closed => MenuPage.Pause,
            MenuPage.Pause => MenuPage.Closed,
            MenuPage.SingleSetup or MenuPage.MultiplayerSetup => MenuPage.Main,
            MenuPage.ConfirmNew or MenuPage.AiSetup or MenuPage.MatchArchive => MenuPage.SingleSetup,
            MenuPage.LocalSetup or MenuPage.OnlineCardSetup => MenuPage.MultiplayerSetup,
            MenuPage.OnlineSetup => MenuPage.OnlineCardSetup,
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
            menuPage = MenuPage.Pause;
            clearMenuFocus = true;
        }

        private void ClosePauseMenu()
        {
            menuPage = MenuPage.Closed;
            replayPlaying = resumeAfterMenu;
            presetTextFocused = false;
            clearMenuFocus = true;
        }

        private void SwitchMenuPage(MenuPage page)
        {
            if(menuPage==MenuPage.OnlineSetup&&page!=MenuPage.OnlineSetup&&!onlineMode)StopOnlineSession();
            if (page == MenuPage.Closed) { ClosePauseMenu(); return; }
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
            Fill(new Rect(0,0,width,height), new Color(.035f,.023f,.015f,.58f));
#if UNITY_WEBGL && !UNITY_EDITOR
            const float singleMenuHeight=371;
#else
            const float singleMenuHeight=415;
#endif
            float panelHeight=menuPage==MenuPage.Settings?530:menuPage==MenuPage.OnlineSetup?562:
                menuPage==MenuPage.SingleSetup?singleMenuHeight:328;
            float panelWidth=menuPage==MenuPage.OnlineSetup?420:338;
            var panel = new Rect(width*.5f-panelWidth*.5f, height*.5f-panelHeight*.5f, panelWidth, panelHeight);
            Panel(panel, new Color(.105f,.075f,.05f,.98f), new Color(.53f,.37f,.19f));
            if (menuPage == MenuPage.Save || menuPage == MenuPage.Load)
            {
                DrawPresetMenu(panel, menuPage == MenuPage.Save);
                return;
            }
            if (menuPage == MenuPage.Settings) { DrawDisplaySettings(panel); return; }
            if(menuPage==MenuPage.MatchArchive)
            {
                if(hotseatMode){SwitchMenuPage(MenuPage.Main);return;}
                DrawMatchArchiveMenu(panel);return;
            }
            if (menuPage == MenuPage.ConfirmNew)
            {
                Label(new Rect(panel.x+10,panel.y+25,panel.width-20,34), "НОВАЯ ПЕСОЧНИЦА", 18, Parchment, TextAnchor.MiddleCenter, true);
                Label(new Rect(panel.x+10,panel.y+76,panel.width-20,28), "Заменить текущую раскладку?", 14, Parchment, TextAnchor.MiddleCenter);
                Label(new Rect(panel.x+10,panel.y+112,panel.width-20,26), "Именованные копии останутся.", 12, Muted, TextAnchor.MiddleCenter);
                if (MenuButton(panel, 0, "Да, начать с пустого поля", 168)) NewEmptySandbox();
                if (MenuButton(panel, 1, "Отмена", 168)) SwitchMenuPage(MenuPage.SingleSetup);
                return;
            }
            if(menuPage==MenuPage.OnlineSetup){DrawOnlineSetup(panel);return;}
            if (menuPage == MenuPage.AiSetup || menuPage == MenuPage.LocalSetup || menuPage == MenuPage.OnlineCardSetup)
            {
                bool ai=menuPage==MenuPage.AiSetup, online=menuPage==MenuPage.OnlineCardSetup;
                Label(new Rect(panel.x+10,panel.y+20,panel.width-20,34), ai?"ПРОТИВ ИИ":online?"СЕТЕВАЯ ИГРА":"ДВА ИГРОКА", 22, Parchment, TextAnchor.MiddleCenter, true);
                Label(new Rect(panel.x+10,panel.y+62,panel.width-20,25), "Выберите режим карт", 14, Muted, TextAnchor.MiddleCenter);
                void Begin(bool random)
                {
                    if(online)SelectOnlineCardMode(random);
                    else StartHotseat(artificial:ai,randomHand:random);
                }
                if (MenuButton(panel,0,"Все карты",101)) Begin(false);
                Label(new Rect(panel.x+10,panel.y+141,panel.width-20,20),"Свободная сборка без ограничений",11,Muted,TextAnchor.MiddleCenter);
                if (MenuButton(panel,0,"Случайные",174)) Begin(true);
                Label(new Rect(panel.x+10,panel.y+213,panel.width-20,22),online?"7 карт на сторону в этом раунде":"7 карт, +1 каждый следующий свой ход",11,Muted,TextAnchor.MiddleCenter);
                if (MenuButton(panel,0,"Назад",258)) SwitchMenuPage(ai?MenuPage.SingleSetup:MenuPage.MultiplayerSetup);
                return;
            }
            if(menuPage==MenuPage.SingleSetup)
            {
                Label(new Rect(panel.x+10,panel.y+14,panel.width-20,43),"ОДИНОЧНАЯ ИГРА",23,Parchment,TextAnchor.MiddleCenter,true);
                if(MenuButton(panel,0,"Продолжить песочницу",60,43))ClosePauseMenu();
                if(MenuButton(panel,1,"Новая песочница",60,43))SwitchMenuPage(MenuPage.ConfirmNew);
                if(MenuButton(panel,2,"Против ИИ",60,43))SwitchMenuPage(MenuPage.AiSetup);
                if(MenuButton(panel,3,"Открыть сценарий",60,43))SwitchMenuPage(MenuPage.Load);
                if(MenuButton(panel,4,"Архив матчей",60,43))SwitchMenuPage(MenuPage.MatchArchive);
#if !UNITY_WEBGL || UNITY_EDITOR
                if(MenuButton(panel,5,"Внешний агент",60,43))StartHotseat(artificial:true,externalAi:true);
                if(MenuButton(panel,6,"Назад",60,43))SwitchMenuPage(MenuPage.Main);
#else
                if(MenuButton(panel,5,"Назад",60,43))SwitchMenuPage(MenuPage.Main);
#endif
                return;
            }
            if(menuPage==MenuPage.MultiplayerSetup)
            {
                Label(new Rect(panel.x+10,panel.y+14,panel.width-20,43),"МУЛЬТИПЛЕЕР",25,Parchment,TextAnchor.MiddleCenter,true);
                if(MenuButton(panel,0,"По сети",101))SwitchMenuPage(MenuPage.OnlineCardSetup);
                if(MenuButton(panel,1,"На одном устройстве",101))SwitchMenuPage(MenuPage.LocalSetup);
                if(MenuButton(panel,2,"Назад",101))SwitchMenuPage(MenuPage.Main);
                return;
            }
            if (menuPage == MenuPage.Main)
            {
                Label(new Rect(panel.x+10,panel.y+14,panel.width-20,43), "ПОРЯДОК", 30, Parchment, TextAnchor.MiddleCenter, true);
                Label(new Rect(panel.x+10,panel.y+56,panel.width-20,23), "ПЕСОЧНИЦА ЗАКЛИНАНИЙ", 11, Muted, TextAnchor.MiddleCenter);
                if (hotseatMode)
                {
                    // A running match is not replaced when opening the menu.
                    if (MenuButton(panel,0,"Продолжить игру",112)) ClosePauseMenu();
                    if (MenuButton(panel,1,"Вернуться в песочницу",112)) ReturnToSandbox();
                    if (MenuButton(panel,2,"Настройки",112)) SwitchMenuPage(MenuPage.Settings);
                }
                else
                {
                    if (MenuButton(panel,0,"Одиночная игра",112)) SwitchMenuPage(MenuPage.SingleSetup);
                    if (MenuButton(panel,1,"Мультиплеер",112)) SwitchMenuPage(MenuPage.MultiplayerSetup);
                    if (MenuButton(panel,2,"Настройки",112)) SwitchMenuPage(MenuPage.Settings);
                }
                return;
            }
            Label(new Rect(panel.x+10,panel.y+13,panel.width-20,37), "ПАУЗА", 24, Parchment, TextAnchor.MiddleCenter, true);
            if (MenuButton(panel, 0, "Продолжить", 60)) ClosePauseMenu();
            if (hotseatMode)
            {
                if (MenuButton(panel,1,"Настройки",60)) SwitchMenuPage(MenuPage.Settings);
                if (MenuButton(panel,2,"Главное меню",60)) SwitchMenuPage(MenuPage.Main);
                Label(new Rect(panel.x+10,panel.y+207,panel.width-20,48),"Раскладка игры отдельна от песочницы.",11,Muted,TextAnchor.MiddleCenter);
            }
            else
            {
                if (MenuButton(panel,1,"Сохранить",60)) SwitchMenuPage(MenuPage.Save);
                if (MenuButton(panel,2,"Загрузить",60)) SwitchMenuPage(MenuPage.Load);
                if (MenuButton(panel,3,"Настройки",60)) SwitchMenuPage(MenuPage.Settings);
                if (MenuButton(panel,4,"Главное меню",60)) SwitchMenuPage(MenuPage.Main);
            }
            Label(new Rect(panel.x+8,panel.yMax-25,panel.width-16,16), "Esc · продолжить", 10, Muted, TextAnchor.MiddleCenter);
        }

        private static bool MenuButton(Rect panel, int index, string title, float start, float stride=43, float height=36) =>
            Button(new Rect(panel.x+24,panel.y+start+index*stride,panel.width-48,height),
                title, Tile, Parchment, true);

        internal bool VerifyPauseMenuState()
        {
            var trace = CurrentReplay;
            var prior = Lanes();
            replayPlaying = true;
            OpenPauseMenu();
            bool valid = MenuIsOpen && !replayPlaying && ReferenceEquals(trace, CurrentReplay);
            SwitchMenuPage(MenuPage.Settings);
            valid &= menuPage == MenuPage.Settings && !replayPlaying;
            SwitchMenuPage(EscapeMenuDestination(menuPage));
            valid &= menuPage == MenuPage.Pause;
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

        private static bool CommandLineHas(string flag)
        {
            foreach (string arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase) ||
                    arg.StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void InitializeDisplayPreferences()
        {
            LoadCardPanelLayout();
            LoadInspectorLayout();
            candleLighting = PlayerPrefs.GetInt(DisplayPrefix+"CandleLighting",1)!=0;
            SetCandleLights(candleLighting);
            SetCandleShadows(PlayerPrefs.GetInt(DisplayPrefix+"CandleShadows",0)!=0);
            SetWorldCardsEnabled(PlayerPrefs.GetInt(DisplayPrefix+"WorldCards",0)!=0);
            diagnosticsVisible=PlayerPrefs.GetInt(DisplayPrefix+"Diagnostics",0)!=0;
            backgroundPreview=PlayerPrefs.GetInt(DisplayPrefix+"BackgroundPreview",1)!=0;
            liveGizmoPreview=PlayerPrefs.GetInt(DisplayPrefix+"LiveGizmoPreview",1)!=0;
            if (!PlayerPrefs.HasKey(DisplayPrefix+"Width") && !PlayerPrefs.HasKey(DisplayPrefix+"Fullscreen")) return;
            bool explicitSize = CommandLineHas("-screen-width") || CommandLineHas("-screen-height");
            bool explicitMode = CommandLineHas("-screen-fullscreen") || CommandLineHas("-window-mode");
            displayWidth = PlayerPrefs.GetInt(DisplayPrefix+"Width",1440);
            displayHeight = PlayerPrefs.GetInt(DisplayPrefix+"Height",900);
            var desktop = new Vector2Int(Screen.currentResolution.width,Screen.currentResolution.height);
            var wanted = new Vector2Int(displayWidth,displayHeight);
            if (!SupportsResolution(wanted,desktop)) { displayWidth=1280;displayHeight=800; }
            var mode = explicitMode ? Screen.fullScreenMode :
                PlayerPrefs.GetInt(DisplayPrefix+"Fullscreen",0)!=0 ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (!explicitSize || !explicitMode)
                Screen.SetResolution(explicitSize ? Screen.width : displayWidth,
                    explicitSize ? Screen.height : displayHeight,mode);
        }

        private void SaveDisplayPreferences(bool fullscreen)
        {
            PlayerPrefs.SetInt(DisplayPrefix+"Width",displayWidth);
            PlayerPrefs.SetInt(DisplayPrefix+"Height",displayHeight);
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

        private void DrawDisplaySettings(Rect panel)
        {
            Label(new Rect(panel.x+12,panel.y+12,panel.width-24,28), "НАСТРОЙКИ", 18, Parchment, TextAnchor.MiddleCenter, true);
            bool full = Screen.fullScreen;
            if (Button(new Rect(panel.x+20,panel.y+48,144,31), "В окне",
                full ? Tile : new Color(.35f,.25f,.12f), full ? Muted : Gold,true))
                ChangeDisplay(false,displayWidth,displayHeight);
            if (Button(new Rect(panel.x+174,panel.y+48,144,31), "На весь экран",
                full ? new Color(.35f,.25f,.12f) : Tile, full ? Gold : Muted,true))
                ChangeDisplay(true,displayWidth,displayHeight);
            Label(new Rect(panel.x+20,panel.y+86,panel.width-40,20), "Разрешение", 12, Parchment);
            var desktop=new Vector2Int(Screen.currentResolution.width,Screen.currentResolution.height);
            for (int i=0;i<ResolutionChoices.Length;i++)
            {
                var res=ResolutionChoices[i];
                bool supported=SupportsResolution(res,desktop);
                bool chosen=res.x==Screen.width && res.y==Screen.height;
                if (Button(new Rect(panel.x+20+i%2*154,panel.y+110+i/2*36,144,31),
                    $"{res.x} × {res.y}",chosen ? new Color(.35f,.25f,.12f) : Tile,
                    supported ? chosen ? Gold : Parchment : Muted*.65f,supported))
                    ChangeDisplay(full,res.x,res.y);
            }
            if (Button(new Rect(panel.x+20,panel.y+190,panel.width-40,35),
                candleLighting ? "Освещение свечей: вкл." : "Освещение свечей: выкл.",
                candleLighting ? new Color(.35f,.25f,.12f) : Tile,candleLighting ? Gold : Muted,true))
            {
                candleLighting=!candleLighting;
                SetCandleLights(candleLighting);
                PlayerPrefs.SetInt(DisplayPrefix+"CandleLighting",candleLighting ? 1 : 0);
                PlayerPrefs.Save();
            }
            if(Button(new Rect(panel.x+20,panel.y+232,panel.width-40,34),
                candleShadows?"Тени свечей: вкл.":"Тени свечей: выкл.",
                candleShadows?new Color(.35f,.25f,.12f):Tile,candleShadows?Gold:Muted,CandleShadowsSupported))
            {
                SetCandleShadows(!candleShadows);
                PlayerPrefs.SetInt(DisplayPrefix+"CandleShadows",candleShadows?1:0);
                PlayerPrefs.Save();
            }
            if(Button(new Rect(panel.x+20,panel.y+273,panel.width-40,34),
                showWorldCards?"3D-карты: вкл.":"3D-карты: выкл.",
                showWorldCards?new Color(.35f,.25f,.12f):Tile,showWorldCards?Gold:Muted,true))
            {
                SetWorldCardsEnabled(!showWorldCards);
                PlayerPrefs.SetInt(DisplayPrefix+"WorldCards",showWorldCards?1:0);
                PlayerPrefs.Save();
            }
            if(Button(new Rect(panel.x+20,panel.y+314,panel.width-40,34),
                diagnosticsVisible?"Диагностика: вкл. (F3)":"Диагностика: выкл. (F3)",
                diagnosticsVisible?new Color(.35f,.25f,.12f):Tile,diagnosticsVisible?Gold:Muted,true))
                ToggleDiagnostics();
            if(Button(new Rect(panel.x+20,panel.y+355,panel.width-40,34),
                backgroundPreview?"Фоновый расчёт: вкл.":"Фоновый расчёт: выкл.",
                backgroundPreview?new Color(.35f,.25f,.12f):Tile,backgroundPreview?Gold:Muted,true))
            {
                backgroundPreview=!backgroundPreview;
                DelayBackgroundPreview();
                PlayerPrefs.SetInt(DisplayPrefix+"BackgroundPreview",backgroundPreview?1:0);
                PlayerPrefs.Save();
            }
            Label(new Rect(panel.x+10,panel.y+392,panel.width-20,18),
                "На паузе, медленно, отдельный поток.",11,Muted,TextAnchor.MiddleCenter);
            if(Button(new Rect(panel.x+20,panel.y+414,panel.width-40,34),
                liveGizmoPreview?"Предпросмотр при перемещении: вкл.":"Предпросмотр при перемещении: выкл.",
                liveGizmoPreview?new Color(.35f,.25f,.12f):Tile,liveGizmoPreview?Gold:Muted,true))
            {
                liveGizmoPreview=!liveGizmoPreview;PlayerPrefs.SetInt(DisplayPrefix+"LiveGizmoPreview",liveGizmoPreview?1:0);PlayerPrefs.Save();
            }
            if (Button(new Rect(panel.x+20,panel.yMax-42,panel.width-40,32),"Назад",Tile,Muted,true))
                SwitchMenuPage(MenuPage.Pause);
        }
    }
}
