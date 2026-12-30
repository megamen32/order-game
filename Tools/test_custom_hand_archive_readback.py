"""Source guard for explicit local starting-hand readback, not native execution."""
from pathlib import Path
import unittest

SRC = Path(__file__).resolve().parents[1] / "Assets/SpellDuel"


class CustomHandArchiveReadback(unittest.TestCase):
    def test_exact_recorded_start_stock_not_seed_or_current_stock(self):
        archive = (SRC / "MatchArchivePersistence.cs").read_text()
        self.assertIn("TryArchivedLocalStartingHand", archive)
        helper = archive.split("private static bool TryArchivedLocalStartingHand", 1)[1]
        helper = helper.split("private bool OpenArchivedLocalCustomHandSetup", 1)[0]
        self.assertIn("file.hasSeed", helper)
        self.assertIn('file.mode!="local"&&file.mode!="ai"', helper)
        self.assertIn("file.history[0]", helper)
        self.assertIn('first.phase!="start"', helper)
        self.assertIn("first.visibleSides!=MatchArchive.Both", helper)
        self.assertIn("ValidLocalStartingStock(first.blueHand)", helper)
        self.assertIn("SequenceEqual(first.blueHand,first.amberHand)", helper)
        self.assertIn("(int[])first.blueHand.Clone()", helper)
        self.assertNotIn("DealStartingHand", helper)

    def test_explicit_new_local_setup_and_existing_archive_replay_unchanged(self):
        menu = (SRC / "PauseMenu.cs").read_text()
        archive = (SRC / "MatchArchivePersistence.cs").read_text()
        hotseat = (SRC / "Hotseat.cs").read_text()
        self.assertIn("Повторить стартовую руку", archive)
        self.assertIn("localCustomHandDraft=stock", archive)
        self.assertIn("localCustomHandReturn=MenuPage.MatchArchive", archive)
        self.assertIn("localCustomHandArtificial=artificial", archive)
        self.assertIn("StartLocalCustomHotseat(localCustomHandArtificial,localCustomHandDraft)", menu)
        self.assertIn("ApplyMatchArchiveStep(chosen)", archive)
        self.assertIn("VerifyArchivedLocalStartingHand(customArchive,custom)", hotseat)


if __name__ == "__main__":
    unittest.main()
