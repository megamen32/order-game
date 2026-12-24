import pathlib,unittest
ROOT=pathlib.Path(__file__).resolve().parents[1]/'Assets/SpellDuel'
class RuntimeUX(unittest.TestCase):
 def test_current_public_origin(self):
  src=(ROOT/'OnlineMultiplayer.cs').read_text();self.assertIn('DefaultOnlineEndpoint(Application.absoluteURL',src);self.assertIn('18780-server-100-oh2iwb2mqcm2.t.gptadmin.bezrabotnyi.com',src)
 def test_visible_web_glyphs(self):
  src=(ROOT/'DuelHud.cs').read_text();self.assertIn('BrowserSafeGlyphText(text)',src);self.assertIn('.Replace("−","-")',src)
 def test_primary_creators(self):
  src=(ROOT/'DuelHud.cs').read_text();self.assertIn('BasePaletteCount=13',src);self.assertIn('PaletteOrder = { 0,1,20,21,2,3,4,5,6,7,8,9,10',src)
if __name__=='__main__':unittest.main()
