"""Source-level guard for local-only custom starting stock; Unity editor smoke is separate."""
from pathlib import Path
import re
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "Assets/SpellDuel"
sys.path.insert(0, str(ROOT / "Backend/order-room"))
import server


def source(name):
    return (SRC / name).read_text()


class LocalCustomHandContract(unittest.TestCase):
    def test_local_ui_and_exact_stock_path(self):
        menu = source("PauseMenu.cs")
        hotseat = source("Hotseat.cs")
        self.assertIn("Своя рука (локально)", menu)
        self.assertIn("Собственная рука недоступна по сети", menu)
        self.assertIn("StartLocalCustomHotseat", menu)
        self.assertIn("TryLocalStartingHands", hotseat)
        self.assertIn("preparedCustomHands", hotseat)
        self.assertIn("randomHandMode=randomHand||localCustomHandMode", hotseat)
        self.assertIn("new[]{DealStartingHand(handRandom),DealStartingHand(handRandom)}", hotseat)
        self.assertLess(hotseat.index("TryLocalStartingHands(customStartingStock"),
                        hotseat.index("SaveLastSession();", hotseat.index("private void StartHotseat")))
        self.assertIn("VerifyLocalCustomHands()", hotseat)

    def test_preset_cards_follow_existing_pool_and_stock_shape(self):
        hotseat = source("Hotseat.cs")
        self.assertIn("private static int[] LocalStartingHandPreset", hotseat)
        presets = hotseat.split("private static int[] LocalStartingHandPreset", 1)[1].split("private static bool TryLocalStartingHands", 1)[0]
        groups = re.findall(r"new\s*\[\]\s*\{([^}]+)\}", presets)
        self.assertEqual(len(groups), 2)
        for group in groups:
            cards = re.findall(r"CardKind\.(\w+)", group)
            self.assertEqual(len(cards), server.STARTING_HAND_SIZE)
            self.assertTrue(all(card in server.SHELF for card in cards))
            self.assertEqual(sum(c in ("CreateCube", "CreateSphere") for c in cards), 2)
            self.assertIn("Push", cards)
            self.assertIn("Pause", cards)

    def test_custom_archive_is_not_mislabeled_as_seeded_random_deal(self):
        archive = source("MatchArchivePersistence.cs")
        self.assertIn("hasSeed=!onlineMode&&randomHandMode&&!localCustomHandMode", archive)
        self.assertIn("blueHand=randomHandMode", archive)
        self.assertIn("amberHand=randomHandMode", archive)


if __name__ == "__main__":
    unittest.main()
