using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool presetReady, invalidAutosave, loadingPreset, autosaveDirty;
        private bool loadedDifferentPhysics;
        private bool presetTextFocused;
        private string presetName = "", presetMessage = "";
        private float presetMessageUntil;
        private Vector2 presetScroll;
        private readonly List<(string File, string Title)> savedPresets = new();
        private string presetTestFolder;
        private string PresetFolder => presetTestFolder ?? Path.Combine(Application.persistentDataPath, "OrderSandbox");
        private string LastSessionPath => Path.Combine(PresetFolder, SandboxPresets.LastSession);

        private SandboxPresets.Scenario CurrentScenario(string name) =>
            new(name, Lanes(), Mathf.Clamp(pendingPreviewTick >= 0 ? pendingPreviewTick : CaptureParameterTick(),
                0, ArenaSimulation.MaxRecordedTick),loopInTick:loopInTick,loopOutTick:loopOutTick);

        private bool RestoreLastSession(out int tick)
        {
            tick = 0;
            presetReady = true;
            if (!File.Exists(LastSessionPath)) return false;
            if (!SandboxPresets.TryRead(LastSessionPath, out var saved))
            {
                invalidAutosave = true;
                PresetNotice("Автосохранение повреждено. Исходный файл сохранён.", 12);
                return false;
            }
            ApplySavedRows(saved.Lanes);
            loopInTick=saved.LoopInTick;loopOutTick=saved.LoopOutTick;
            WarnPhysicsVersion(saved);
            tick = saved.Tick;
            return true;
        }

        private void ApplySavedRows(IReadOnlyList<Lane> rows)
        {
            ClearLoopRegion(false);CancelCardDrag();
            CancelParameterDrag();
            ResetParameterEditor();
            bodyClickPending = false;
            flatScroll.Clear();CancelFlatScroll();flatLastSelectedLane=-1;flatLastSelectedIndex=-2;
            cards.Clear(); sideLanes[0].Clear(); sideLanes[1].Clear(); laneSides.Clear(); laneSlots.Clear();
            foreach (var row in rows)
            {
                int side = row.Side < 0 ? 0 : 1;
                sideLanes[side].Add(cards.Count);
                laneSides.Add(side);
                laneSlots.Add(row.Slot);
                cards.Add(new List<Card>(row.Whites));
            }
            SelectLane(sideLanes[0][0]);
            drawnCardsTrace = null;
        }

        private bool TryLoadPreset(string file)
        {
            if (hotseatMode) return false;
            if (!SandboxPresets.TryRead(file, out var saved))
            {
                PresetNotice("Не удалось прочитать сценарий. Раскладка не изменена.");
                return false;
            }
            loadingPreset = true;
            try
            {
                ApplySavedRows(saved.Lanes);
                loopInTick=saved.LoopInTick;loopOutTick=saved.LoopOutTick;
                Refresh();
                PreservePreviewTick(saved.Tick);
                UpdateReplayFrame();
            }
            finally { loadingPreset = false; }
            WarnPhysicsVersion(saved);
            SaveLastSession(committedEdit: true);
            return true;
        }

        private void SaveLastSession(bool committedEdit = false)
        {
            if (!presetReady || loadingPreset || hotseatMode) return;
            if (committedEdit) autosaveDirty = true;
            if (invalidAutosave && !autosaveDirty) return;
            try
            {
                if (invalidAutosave)
                {
                    // Preserve invalid data before installing a new valid autosave.
                    File.Move(LastSessionPath, Path.Combine(PresetFolder,
                        "last-session.invalid-" + Guid.NewGuid().ToString("N") + ".json"));
                    invalidAutosave = false;
                }
                SandboxPresets.Write(LastSessionPath, CurrentScenario("Последняя дуэль"), replace: true);
                autosaveDirty = false;
            }
            catch (Exception ex)
            {
                PresetNotice("Не удалось сохранить последнюю дуэль.", 7);
                Debug.LogWarning("Order autosave failed: " + ex.GetType().Name);
            }
        }

        private void OnApplicationQuit() { if(!workerProfileMode){EndAiExchange(); SaveLastSession();} }

        private void WarnPhysicsVersion(SandboxPresets.Scenario saved)
        {
            loadedDifferentPhysics=SandboxPresets.IsDifferentPhysics(saved);
            if(loadedDifferentPhysics)
                PresetNotice($"Старая раскладка · пересчёт на Physics {SandboxPresets.PhysicsVersion}",12);
        }
        private void PresetNotice(string message, float seconds = 4)
        {
            presetMessage = message;
            presetMessageUntil = Time.unscaledTime + seconds;
        }

        private void RefreshPresetList()
        {
            savedPresets.Clear();
            try
            {
                if (!Directory.Exists(PresetFolder)) return;
                foreach (string file in Directory.GetFiles(PresetFolder, "scenario-*.json")
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(100))
                {
                    if (SandboxPresets.TryRead(file, out var saved))
                        savedPresets.Add((file, saved.Title));
                    else savedPresets.Add((file, "Повреждённый сценарий"));
                }
            }
            catch (Exception) { PresetNotice("Не удалось получить список сценариев."); }
        }

        private void SaveNamedPreset()
        {
            if (hotseatMode) return;
            string name = (presetName ?? "").Trim();
            if (name.Length == 0) name = "Дуэль " + DateTime.Now.ToString("dd.MM HH:mm:ss");
            try
            {
                RefreshPresetList();
                string uniqueName = name;
                for (int copy = 2; savedPresets.Any(saved => saved.Title == uniqueName); copy++)
                    uniqueName = name + " (" + copy + ")";
                name = uniqueName;
                string path = Path.Combine(PresetFolder, "scenario-" + Guid.NewGuid().ToString("N") + ".json");
                SandboxPresets.Write(path, CurrentScenario(name), replace: false);
                presetName = "";
                RefreshPresetList();
                PresetNotice("Сохранено: " + name);
            }
            catch (Exception) { PresetNotice("Не удалось сохранить сценарий."); }
        }

        internal bool VerifyPresetApplication(string testFolder, SandboxPresets.Scenario scenario)
        {
            presetTestFolder = testFolder;
            try
            {
                SandboxPresets.Write(LastSessionPath, scenario, replace: false);
                if (!RestoreLastSession(out int restoredTick) || restoredTick != scenario.Tick ||
                    !SameLanes(Lanes(), scenario.Lanes)) return false;
                string named = Path.Combine(testFolder, "scenario-valid.json");
                SandboxPresets.Write(named, scenario, replace: false);
                if (!TryLoadPreset(named) || !SameLanes(Lanes(), scenario.Lanes)) return false;
                string broken = Path.Combine(testFolder, "scenario-broken.json");
                File.WriteAllText(broken, "{broken");
                var existing = Lanes();
                if (TryLoadPreset(broken) || !SameLanes(Lanes(), existing)) return false;
                File.WriteAllText(LastSessionPath, "corrupt-autosave");
                if (RestoreLastSession(out _) || !SameLanes(Lanes(), existing)) return false;
                SaveLastSession();
                if (File.ReadAllText(LastSessionPath) != "corrupt-autosave") return false;
                SaveLastSession(committedEdit: true);
                var backups = Directory.GetFiles(testFolder, "last-session.invalid-*.json");
                return backups.Length == 1 && File.ReadAllText(backups[0]) == "corrupt-autosave" &&
                    SandboxPresets.TryRead(LastSessionPath, out var saved) && SameLanes(saved.Lanes, existing);
            }
            finally
            {
                presetReady = false;
                presetTestFolder = null;
            }
        }

        internal static bool SameLanes(IReadOnlyList<Lane> first, IReadOnlyList<Lane> second)
        {
            if (first.Count != second.Count) return false;
            for (int i = 0; i < first.Count; i++)
                if (first[i].Side != second[i].Side || first[i].Slot != second[i].Slot ||
                    !first[i].Whites.SequenceEqual(second[i].Whites)) return false;
            return true;
        }

        private void DrawPresetNotice(float left, float wide)
        {
            if (Time.unscaledTime < presetMessageUntil)
                Label(new Rect(left + 350, 64, Mathf.Max(0, wide - 370), 20), presetMessage,
                    11, Parchment, TextAnchor.MiddleCenter);
        }

        private void DrawPresetMenu(Rect panel, bool saving)
        {
            Label(new Rect(panel.x + 14, panel.y + 10, panel.width - 28, 27),
                saving ? "СОХРАНИТЬ ДУЭЛЬ" : "ОТКРЫТЬ ДУЭЛЬ", 17, Parchment, TextAnchor.MiddleCenter, true);
            if (saving)
            {
                Label(new Rect(panel.x + 20, panel.y + 49, panel.width - 40, 22), "Имя нового сценария",
                    12, Parchment, TextAnchor.MiddleLeft);
                GUI.SetNextControlName("OrderPresetName");
                presetName = GUI.TextField(new Rect(panel.x + 20, panel.y + 75, panel.width - 40, 33), presetName, 64);
                if (Button(new Rect(panel.x + 20, panel.y + 119, panel.width - 40, 34),
                    "Сохранить копию", Tile, Parchment, true)) SaveNamedPreset();
                Label(new Rect(panel.x + 12, panel.y + 162, panel.width - 24, 24),
                    "Автосохранение включено независимо.", 11, Muted, TextAnchor.MiddleCenter);
            }
            else
            {
                var list = new Rect(panel.x + 16, panel.y + 48, panel.width - 32, panel.height - 112);
                presetScroll = GUI.BeginScrollView(list, presetScroll, new Rect(0, 0, list.width - 17,
                    Mathf.Max(list.height, 34f * savedPresets.Count)));
                string requested = null;
                if (savedPresets.Count == 0)
                    Label(new Rect(0,0,list.width-17,28), "Нет именованных сценариев", 12, Muted, TextAnchor.MiddleCenter);
                for (int i = 0; i < savedPresets.Count; i++)
                {
                    var saved = savedPresets[i];
                    if (Button(new Rect(0, i * 34f + 1, list.width - 17, 30),
                        saved.Title, Tile, Parchment, true)) requested = saved.File;
                }
                GUI.EndScrollView();
                if (requested != null && TryLoadPreset(requested))
                {
                    if(!loadedDifferentPhysics)PresetNotice("Сценарий открыт.");
                    resumeAfterMenu = false;
                    ClosePauseMenu();
                    return;
                }
            }
            if (Time.unscaledTime < presetMessageUntil)
                Label(new Rect(panel.x + 14, panel.yMax - 61, panel.width - 28, 21),
                    presetMessage, 11, Parchment, TextAnchor.MiddleCenter);
            if (Button(new Rect(panel.x + 20, panel.yMax - 38, panel.width - 40, 29),
                "Назад", Tile, Muted, true)) SwitchMenuPage(MenuPage.Pause);
            presetTextFocused = saving && GUI.GetNameOfFocusedControl() == "OrderPresetName";
        }
    }
}
