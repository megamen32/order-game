"""Source guard for explicit local preset save/reuse; editor smoke is separate."""
from pathlib import Path
import unittest

SRC = Path(__file__).resolve().parents[1] / "Assets/SpellDuel"


class SavedLocalCustomPreset(unittest.TestCase):
    def test_explicit_save_and_validated_reuse_only_in_local_setup(self):
        menu = (SRC / "PauseMenu.cs").read_text()
        self.assertIn("Сохранить руку", menu)
        self.assertIn("Загрузить сохранённую", menu)
        self.assertEqual(menu.count("PlayerPrefs.SetString(LocalCustomPresetKey"), 1)
        save = menu.split("private void SaveLocalCustomPreset()", 1)[1].split("private ", 1)[0]
        self.assertIn("ValidLocalStartingStock(localCustomHandDraft)", save)
        self.assertIn("PlayerPrefs.Save()", save)
        entry = menu.split("private void OpenLocalCustomHandSetup()", 1)[1].split("private ", 1)[0]
        self.assertIn("LoadLocalCustomPreset()", entry)
        self.assertIn("onlineMode", entry)
        self.assertNotIn("StartHotseat", entry)
        self.assertNotIn("StartLocalCustomHotseat", entry)

    def test_save_reuse_status_fit_below_existing_card_grid(self):
        menu = (SRC / "PauseMenu.cs").read_text()
        hud = (SRC / "DuelHud.cs").read_text()
        import re
        shelf = re.search(r"CardKind\[\] Shelf\s*=\s*\{(.*?)\};", hud, re.S).group(1)
        rows = (len(re.findall(r"CardKind\.\w+", shelf)) + 1) // 2
        panel = int(re.search(r"MenuPage.LocalCustomHandSetup => (\d+)f,\n", menu).group(1))
        preset_bottom = 82 + 38 + 27 + rows * 30 + 2 + 28
        self.assertLessEqual(preset_bottom, panel - 110)
        self.assertLessEqual(panel - 92 + 16, panel - 76)

    def test_corrupt_missing_and_exact_archive_override(self):
        menu = (SRC / "PauseMenu.cs").read_text()
        hotseat = (SRC / "Hotseat.cs").read_text()
        archive = (SRC / "MatchArchivePersistence.cs").read_text()
        self.assertIn("TryDecodeLocalCustomPreset", hotseat)
        self.assertIn("Нет сохранённой руки", menu)
        self.assertIn("Сохранённая рука повреждена", menu)
        self.assertIn("LocalStartingHandPreset(false)", hotseat)
        self.assertIn("VerifySavedLocalCustomPreset()", hotseat)
        entry = archive.split("private bool OpenArchivedLocalCustomHandSetup()", 1)[1].split("private ", 1)[0]
        self.assertIn("localCustomHandDraft=stock", entry)
        self.assertNotIn("LoadLocalCustomPreset", entry)
        self.assertNotIn("PlayerPrefs", entry)


if __name__ == "__main__":
    unittest.main()
