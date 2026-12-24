import pathlib,re,unittest

ROOT=pathlib.Path(__file__).resolve().parents[1]
class RuntimeShaderRetention(unittest.TestCase):
    def test_runtime_shaders_are_retained(self):
        text=(ROOT/'ProjectSettings/GraphicsSettings.asset').read_text()
        entries=text.split('m_AlwaysIncludedShaders:',1)[1].split('m_PreloadedShaders:',1)[0]
        for shader in (ROOT/'Assets/SpellDuel/Resources').glob('*.shader.meta'):
            with self.subTest(shader=shader.name):
                guid=re.search(r'^guid: (\w+)',shader.read_text(),re.M).group(1)
                self.assertIn(guid,entries)
    def test_runtime_postprocessing_resources_are_retained(self):
        text=(ROOT/'Assets/Settings/UniversalRenderPipelineGlobalSettings.asset').read_text()
        # Both serialized settings must keep the runtime data required by PC SSAO.
        self.assertNotRegex(text,r'm_StripUnusedPostProcessingVariants(?:AndResources)?: 1')

if __name__=='__main__':unittest.main()
