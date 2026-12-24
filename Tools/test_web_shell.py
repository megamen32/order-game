import tempfile,unittest
from pathlib import Path
from patch_web_shell import patch

class WebShellTest(unittest.TestCase):
    def test_fill_page_and_branding(self):
        with tempfile.TemporaryDirectory() as d:
            p=Path(d); (p/'TemplateData').mkdir(); (p/'TemplateData/style.css').write_text('body { margin: 0 }')
            (p/'index.html').write_text('<html><head><title>Unity Web Player | SpellDuel</title><link rel="shortcut icon" href="TemplateData/favicon.ico"></head><body>fullscreenContainer.style.width = "960px"; fullscreenContainer.style.height = "600px";</body></html>')
            icon=p/'icon.png'; icon.write_bytes(b'icon')
            patch(p,icon)
            html=(p/'index.html').read_text(); css=(p/'TemplateData/style.css').read_text()
            self.assertIn('<title>Порядок</title>',html); self.assertNotIn('960px',html); self.assertNotIn('600px',html)
            self.assertIn('100dvh',css); self.assertIn('transform: none',css); self.assertIn('#unity-footer { display: none',css)
            self.assertEqual((p/'TemplateData/order-icon.png').read_bytes(),b'icon')
            patch(p,icon); self.assertEqual(css,(p/'TemplateData/style.css').read_text())
if __name__=='__main__':unittest.main()
