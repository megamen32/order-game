import re
import unittest
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"Backend/order-room"))
import server
SRC=ROOT/"Assets/SpellDuel"
def source(name): return (SRC/name).read_text()
class CardModeContract(unittest.TestCase):
    def test_pool_and_hand_size_match(self):
        shelf=re.search(r"CardKind\[\] Shelf\s*=\s*\{(.*?)\};",source("DuelHud.cs"),re.S)
        self.assertEqual(tuple(re.findall(r"CardKind\.(\w+)",shelf.group(1))),server.SHELF)
        self.assertRegex(source("Hotseat.cs"),rf"StartingHandSize\s*=\s*{server.STARTING_HAND_SIZE}")
    def test_random_ai_and_online_stock(self):
        self.assertNotIn("randomHandMode=randomHand&&!artificial",source("Hotseat.cs"))
        self.assertIn("TryDecodeOnlineHand",source("OnlineMultiplayer.cs"))
        self.assertIn("CanUseScenarioCards",source("Hotseat.cs"))
        self.assertIn("cardMode",source("OnlineMultiplayer.cs"))
    def test_all_edit_paths_use_viewer_stock(self):
        edit=source("FunctionEditor.cs").split("private bool ReplaceFunctionRange",1)[0]
        self.assertIn("CanUseScenarioCards(OnlineLocalSide,proposed)",edit)
        self.assertIn("CanUseScenarioCards(0,proposed)",edit)
        self.assertIn("CanUseScenarioCards(1,proposed)",edit)
        self.assertNotIn("dealtHands[",edit)
        self.assertNotIn("Shelf.Length",edit)
    def test_root_menu_and_startup(self):
        menu=source("PauseMenu.cs")
        self.assertIn('"Одиночная игра"',menu)
        self.assertIn('"Мультиплеер"',menu)
        self.assertIn('"Случайные"',menu)
        self.assertIn("ShowStartupMainMenu();",source("DuelPrototype.cs"))
if __name__=="__main__": unittest.main()
