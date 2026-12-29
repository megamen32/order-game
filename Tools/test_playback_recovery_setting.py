"""Source-level contract; actual PlayerPrefs/Unity hook is checked by integration."""
import re
import unittest
from pathlib import Path

SOURCE = (Path(__file__).resolve().parents[1] / "Assets/SpellDuel/PauseMenu.cs").read_text()


class PlaybackRecoverySetting(unittest.TestCase):
    def test_default_and_restore_before_display_early_return(self):
        self.assertIn('private bool smoothPlaybackRecovery = true;', SOURCE)
        self.assertIn('DisplayPrefix+"SmoothPlaybackRecovery"', SOURCE)
        self.assertIn('getInt(SmoothPlaybackRecoveryKey, 1) != 0', SOURCE)
        self.assertLess(SOURCE.index('smoothPlaybackRecovery = ReadSmoothPlaybackRecovery(PlayerPrefs.GetInt)'),
                        SOURCE.index('if (!PlayerPrefs.HasKey(DisplayPrefix+"Width")'))

    def test_ui_toggles_only_recovery_and_persists(self):
        self.assertIn('Плавное восстановление скорости', SOURCE)
        self.assertIn('Замедление при нехватке кадров всегда включено', SOURCE)
        self.assertIn('SetSmoothPlaybackRecovery(!smoothPlaybackRecovery);', SOURCE)
        self.assertIn('PlayerPrefs.SetInt(SmoothPlaybackRecoveryKey, value ? 1 : 0);', SOURCE)

    def test_all_settings_rows_fit_above_back_button(self):
        panel_height = float(re.search(r'MenuPage.Settings => (\d+)f,\n', SOURCE).group(1))
        settings = SOURCE.split('private void DrawDisplaySettings(Rect panel)', 1)[1].split('private bool Toggle(', 1)[0]
        rows = settings.count('Toggle(ref y')
        self.assertEqual(rows, 9)
        self.assertLessEqual(60 + 40 + 42 + (rows-1)*48 + 43, panel_height-50)


if __name__ == "__main__":
    unittest.main()
