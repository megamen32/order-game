"""Source-level contract for persisted completed custom hands and named local slots."""
from pathlib import Path
import unittest

S = Path(__file__).resolve().parents[1] / 'Assets/SpellDuel'

def method(source, name):
    start = source.index(name)
    return source[start:source.index('\n        private ', start+len(name))] if '\n        private ' in source[start+len(name):] else source[start:]

class CompletedLocalArchivePersistence(unittest.TestCase):
    def test_only_completed_local_custom_matches_are_remembered(self):
        source = (S / 'MatchArchivePersistence.cs').read_text()
        hook = method(source, 'private void CaptureMatchArchiveFinished()')
        self.assertIn('RememberCompletedLocalCustomArchive()', hook)
        persist = method(source, 'private void RememberCompletedLocalCustomArchive()')
        for token in ('onlineMode', 'localCustomHandMode', 'presetTestFolder', 'CurrentMatchArchive()', 'TryCompletedLocalCustomArchive', 'PlayerPrefs.Save()'):
            self.assertIn(token, persist)
        validate = method(source, 'private static bool TryCompletedLocalCustomArchive(')
        self.assertIn('MatchArchive.TryDecode', validate)
        self.assertIn('TryArchivedLocalStartingHand', validate)
        self.assertIn('current.phase=="final"', validate)

    def test_reload_uses_existing_validated_archive_reader(self):
        source = (S / 'MatchArchivePersistence.cs').read_text()
        body = method(source, 'private bool OpenRememberedLocalCustomArchive()')
        for token in ('PlayerPrefs.GetString', 'TryCompletedLocalCustomArchive', 'ParseMatchArchive'):
            self.assertIn(token, body)
        self.assertIn('Последний локальный матч', source)
        self.assertNotIn('dealtHands', body)
        self.assertNotIn('StartLocalCustomHotseat', body)

    def test_three_named_slots_preserve_legacy_key_and_explicit_save(self):
        source=(S / 'PauseMenu.cs').read_text()
        for token in ('LocalCustomPresetSlotCount=3', 'LocalCustomPresetKeyForSlot', 'localCustomPresetName', 'TextBox(', 'Мой набор'):
            self.assertIn(token, source)
        self.assertIn('slot==0?LocalCustomPresetKey', source)
        save=method(source, 'private void SaveLocalCustomPreset()')
        self.assertIn('PlayerPrefs.SetString(LocalCustomPresetKeyForSlot', save)
        self.assertIn('PlayerPrefs.SetString(LocalCustomPresetNameKeyForSlot', save)
        self.assertIn('ValidLocalStartingStock', save)
        self.assertIn('onlineMode', save)

    def test_archive_repeat_restores_selected_slot_name_without_loading_its_hand(self):
        source=(S / 'MatchArchivePersistence.cs').read_text()
        body=method(source, 'private bool OpenArchivedLocalCustomHandSetup()')
        self.assertIn('localCustomPresetName=ReadLocalCustomPresetName(localCustomPresetSlot);', body)
        self.assertIn('localCustomHandDraft=stock;', body)
        self.assertNotIn('LoadLocalCustomPreset()', body)
        self.assertLess(body.index('localCustomPresetName=ReadLocalCustomPresetName'),body.index('SwitchMenuPage(MenuPage.LocalCustomHandSetup)'))

    def test_named_slot_rows_fit_below_card_grid(self):
        import re
        menu=(S / 'PauseMenu.cs').read_text()
        hud=(S / 'DuelHud.cs').read_text()
        shelf=re.search(r"CardKind\[\] Shelf\s*=\s*\{(.*?)\};", hud, re.S).group(1)
        rows=(len(re.findall(r"CardKind\.\w+", shelf))+1)//2
        panel=int(re.search(r"MenuPage.LocalCustomHandSetup => (\d+)f,\n", menu).group(1))
        self.assertLessEqual(82+38+27+rows*30+2+32+32+28,panel-110)
        self.assertIn('presetTextFocused=GUI.GetNameOfFocusedControl()==LocalCustomPresetNameField', menu)

if __name__ == '__main__': unittest.main()
