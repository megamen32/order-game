"""Static source guard supplementing the Unity pause-menu runtime smoke."""
import re
import unittest
from pathlib import Path

SOURCE = (Path(__file__).resolve().parents[1] / "Assets/SpellDuel/PauseMenu.cs").read_text()


class ResolutionDropdownContract(unittest.TestCase):
    def test_existing_size_choices_are_presented_by_dropdown(self):
        body = SOURCE.split("private void DrawDisplaySettings(Rect panel)", 1)[1]
        self.assertIn("DrawResolutionDropdown(", body)
        self.assertNotIn("float quarter =", body)
        self.assertIn("Размер экрана", body)
        self.assertIn("Screen.width", body)
        self.assertIn("Screen.height", body)
        choices = re.search(r"ResolutionChoices\s*=\s*\{([^}]+)\}", SOURCE).group(1)
        self.assertEqual(re.findall(r"new\((\d+),(\d+)\)", choices),
                         [("1280", "800"), ("1440", "900"), ("1600", "1000"), ("1920", "1200")])
        self.assertIn("SupportsResolution(res,desktop)", body)
        self.assertIn("ChangeDisplay(full,res.x,res.y)", body)

    def test_dropdown_pointer_and_escape_are_view_only(self):
        self.assertIn("private bool resolutionDropdownOpen", SOURCE)
        self.assertIn("TryCloseResolutionDropdown()", SOURCE.split("private bool HandlePauseMenuInput()", 1)[1])
        self.assertIn("ResetResolutionDropdown();", SOURCE.split("private void SwitchMenuPage(", 1)[1])
        self.assertIn("resolutionDropdownDismissPointer", SOURCE)
        self.assertIn("GUI.enabled = enabledBefore && !resolutionDropdownCapturesInput", SOURCE)
        self.assertIn("VerifyResolutionDropdownState()", SOURCE.split("internal bool VerifyPauseMenuState()", 1)[1])
        # Native size changes still use the existing persistence/effect path.
        self.assertEqual(SOURCE.count("Screen.SetResolution("), 2)


if __name__ == "__main__":
    unittest.main()
