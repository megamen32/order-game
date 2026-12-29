"""Static source guard supplementing the Unity camera-menu runtime smoke."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1] / "Assets/SpellDuel"
def source(name): return (ROOT / name).read_text(encoding="utf-8")

class CameraMenuContract(unittest.TestCase):
    def test_explicit_menu_actions_shared_with_runtime_hook(self):
        camera = source("ArenaCamera.cs")
        self.assertIn("Камера", camera)
        self.assertIn("Перспектива", camera)
        self.assertIn("Ортографический вид", camera)
        self.assertIn("ChooseCameraMenuAction(CameraMenuAction.Reset)", camera)
        self.assertIn("ChooseCameraMenuAction(CameraMenuAction.Perspective)", camera)
        self.assertIn("ChooseCameraMenuAction(CameraMenuAction.Orthographic)", camera)
        self.assertIn("VerifyCameraMenu(camera)", source("Editor/ArenaRenderCheck.cs"))

    def test_modal_input_guard(self):
        self.assertIn("CameraMenuCapturesInput", source("DuelPrototype.cs"))
        self.assertIn("DrawCameraMenu", source("DuelHud.cs"))
        self.assertIn("TryCloseCameraMenu", source("PauseMenu.cs"))

if __name__ == "__main__":
    unittest.main()
