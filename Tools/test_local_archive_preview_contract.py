"""Source guard for actual read-only local archive preview/editor smoke."""
from pathlib import Path
import unittest

SRC=Path(__file__).resolve().parents[1]/"Assets/SpellDuel"
ARCHIVE=(SRC/"MatchArchivePersistence.cs").read_text()
MENU=(SRC/"PauseMenu.cs").read_text()

class LocalArchivePreviewContract(unittest.TestCase):
    def test_preview_not_apply_and_online_behavior_preserved(self):
        self.assertIn("SelectArchivedLocalPreview(int index)", ARCHIVE, "missing actual preview selection")
        preview=ARCHIVE.split("private bool SelectArchivedLocalPreview(int index)",1)[1].split("private ",1)[0]
        self.assertIn("hotseatMode||onlineMode||lessonOpen",preview)
        self.assertIn("TryArchivedLocalPreviewLines",preview)
        self.assertNotIn("ApplyMatchArchiveStep",preview)
        self.assertNotIn("SaveLastSession",preview)
        self.assertNotIn("Refresh()",preview)
        self.assertIn("if(localPreview)SelectArchivedLocalPreview(chosen);",ARCHIVE)
        self.assertIn("else if(ApplyMatchArchiveStep(chosen))return;",ARCHIVE)
        self.assertIn("Открыть в песочнице",ARCHIVE)
        self.assertIn("ApplyMatchArchiveStep(archivePreviewIndex)",ARCHIVE)

    def test_visible_recorded_preview_and_reopen_smoke(self):
        self.assertIn("TryArchivedLocalPreviewLines",ARCHIVE,"missing decoded visible preview")
        self.assertIn("step.visibleSides&",ARCHIVE)
        self.assertIn("archive.Scenarios[index].Lanes",ARCHIVE)
        self.assertIn("archivePreviewIndex=-1",ARCHIVE)
        smoke=ARCHIVE.split("private bool VerifyArchivedLocalRepeatAfterSpend()",1)[1]
        for marker in ("SelectArchivedLocalPreview(1)","ReferenceEquals(previewReplay,CurrentReplay)",
                       "SameLanes(previewBefore,Lanes())","archivePreviewIndex!=1","archiveBackupDone",
                       "OpenArchivedLocalCustomHandSetup()", "StartLocalCustomHotseat(localCustomHandArtificial,localCustomHandDraft)"):
            self.assertIn(marker,smoke)
        self.assertIn("MenuPage.MatchArchive when HasLocalArchivePreview",MENU)

if __name__=="__main__":unittest.main()
