"""Apply Order's responsive browser shell to generated Unity WebGL output."""
from pathlib import Path
import shutil,sys
from patch_web_touch_jspi import patch_frameworks

MARKER='/* ORDER_FULL_VIEWPORT */'
STYLE='''
/* ORDER_FULL_VIEWPORT */
html, body { width: 100%; height: 100%; margin: 0; padding: 0; overflow: hidden; background: #100e0b; }
#unity-container, #unity-container.unity-desktop, #unity-container.unity-mobile { position: fixed; inset: 0; width: 100%; height: 100vh; height: 100dvh; transform: none; }
#unity-fullscreen-container { position: absolute; inset: 0; width: 100% !important; height: 100% !important; }
#unity-canvas { position: absolute; inset: 0; width: 100%; height: 100%; display: block; outline: none; touch-action: none; }
#unity-footer { display: none; }
'''

def patch(root:Path, icon:Path):
    index=root/'index.html'; css=root/'TemplateData/style.css'
    data=index.read_text(encoding='utf-8').replace('Unity Web Player | SpellDuel','Порядок').replace('TemplateData/favicon.ico','TemplateData/order-icon.png').replace('fullscreenContainer.style.width = "960px"','fullscreenContainer.style.width = "100%"').replace('fullscreenContainer.style.height = "600px"','fullscreenContainer.style.height = "100%"')
    index.write_text(data,encoding='utf-8')
    styles=css.read_text(encoding='utf-8').split(MARKER,1)[0].rstrip()
    css.write_text(styles+'\n'+STYLE,encoding='utf-8')
    shutil.copyfile(icon,root/'TemplateData/order-icon.png')
    patch_frameworks(root)

if __name__=='__main__': patch(Path(sys.argv[1]),Path(sys.argv[2]))
