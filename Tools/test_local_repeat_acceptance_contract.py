"""Source guard for the real Unity editor acceptance path, not WebGL execution."""
from pathlib import Path
import unittest

SRC = Path(__file__).resolve().parents[1] / "Assets/SpellDuel"

class LocalRepeatAcceptanceContract(unittest.TestCase):
    def test_explicit_archive_repeat_spends_then_starts_new_match(self):
        archive = (SRC / "MatchArchivePersistence.cs").read_text()
        body = archive.split("private bool VerifyArchivedLocalRepeatAfterSpend()", 1)[1]
        for marker in (
            "InsertAt(", "HandRemaining(0)!=StartingHandSize-1",
            "EndLocalTurn();", "CurrentMatchArchive()", "ParseMatchArchive(saved)",
            "OpenArchivedLocalCustomHandSetup()", "StartLocalCustomHotseat(localCustomHandArtificial,localCustomHandDraft)",
            "localTurn.Number==1", "HandRemaining(0)==StartingHandSize",
            "fresh.File.history.Length==1", "fresh.File.history[0].phase==\"start\"",
        ):
            self.assertIn(marker, body)
        self.assertIn("VerifyArchivedLocalRepeatAfterSpend()", (SRC / "Hotseat.cs").read_text())

    def test_resolution_reload_contract_and_hit_targets_use_runtime_helpers(self):
        menu = (SRC / "PauseMenu.cs").read_text()
        self.assertIn("RestoredDisplaySize(wanted,desktop)", menu)
        self.assertIn("VerifySavedResolutionAndHitTargets()", menu)
        helper = menu.split("private bool VerifySavedResolutionAndHitTargets()", 1)[1]
        self.assertIn("ResolutionChoices", helper)
        self.assertIn("ReadSavedDisplaySize", helper)
        self.assertIn("WriteSavedDisplaySize", helper)
        self.assertIn("RestoredDisplaySize", helper)
        self.assertIn("ReadSavedDisplaySize(PlayerPrefs.GetInt,desktop)", menu)
        self.assertIn("WriteSavedDisplaySize(PlayerPrefs.SetInt", menu)
        self.assertIn("ResolutionDropdownRow", helper)
        self.assertIn("row.Contains(row.center)", helper)
        self.assertNotIn("PlayerPrefs.", helper.split("private ",1)[0])
if __name__ == "__main__":unittest.main()
