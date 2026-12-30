"""Combined local preset and display dropdown regression source guard."""
from pathlib import Path
import unittest

SRC = Path(__file__).resolve().parents[1] / "Assets/SpellDuel"
MENU = (SRC / "PauseMenu.cs").read_text()


class CombinedOrderUiContract(unittest.TestCase):
    def test_modal_escape_and_menu_transitions_preserve_both_controls(self):
        close = MENU.split("private void ClosePauseMenu()", 1)[1].split("private ", 1)[0]
        self.assertIn("ResetResolutionDropdown();", close)
        self.assertIn("localCustomHandDraft=null", close)
        switch = MENU.split("private void SwitchMenuPage(", 1)[1].split("private ", 1)[0]
        self.assertIn("ResetResolutionDropdown()", switch)
        self.assertIn("menuPage==MenuPage.LocalCustomHandSetup", switch)
        self.assertIn("localCustomHandDraft=null", switch)
        escape = MENU.split("private bool HandlePauseMenuInput()", 1)[1].split("private ", 1)[0]
        self.assertLess(escape.index("TryCloseResolutionDropdown()"), escape.index("SwitchMenuPage(settingsReturn)"))
        self.assertIn("SwitchMenuPage(localCustomHandReturn)", escape)

    def test_custom_setup_does_not_inherit_display_modal_or_overwrite_archive(self):
        self.assertIn("VerifyCombinedLocalMenus()", MENU)
        self.assertIn("DrawResolutionDropdown(", MENU)
        self.assertIn("DrawLocalCustomHandSetup(panel)", MENU)
        self.assertEqual(MENU.count("PlayerPrefs.SetString(LocalCustomPresetKey"), 1)
        archive = (SRC / "MatchArchivePersistence.cs").read_text()
        entry = archive.split("private bool OpenArchivedLocalCustomHandSetup()", 1)[1].split("private ", 1)[0]
        self.assertIn("localCustomHandDraft=stock", entry)
        self.assertNotIn("LoadLocalCustomPreset", entry)
        self.assertNotIn("PlayerPrefs", entry)


if __name__ == "__main__":
    unittest.main()
