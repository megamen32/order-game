import pathlib, unittest

ROOT=pathlib.Path(__file__).resolve().parents[1]/'Assets/SpellDuel'
class GizmoProjectionContract(unittest.TestCase):
    def test_move_draw_and_pick_share_projected_axis_geometry(self):
        source=(ROOT/'ParameterGizmo.cs').read_text()
        self.assertIn('AxisGizmoLength(origin, i)',source)
        self.assertIn('AxisGizmoLength(target, i)',source)
        self.assertIn('SetAxisGizmoGeometry(i, origin, length)',source)
        self.assertIn('SetAxisGizmoGeometry(i, target, length)',source)
    def test_rotation_draw_and_pick_share_projected_radius(self):
        source=(ROOT/'TransformGizmo.cs').read_text()
        self.assertGreaterEqual(source.count('RingRadius(origin, axis)'),1)
        self.assertGreaterEqual(source.count('RingRadius(origin, i)'),1)
        self.assertIn('ArenaGizmoSizing.RingRadius',source)
    def test_visual_direction_endpoint_remains_unchanged(self):
        source=(ROOT/'ParameterGizmo.cs').read_text()
        self.assertIn('new Vector3(1,delta.magnitude,1)',source)
        self.assertIn('SetDirectionArrowThickness(anchor, delta)',source)
    def test_pixel_projection_has_viewport_and_depth_guards(self):
        source=(ROOT/'ArenaGizmoSizing.cs').read_text()
        for value in ('camera.pixelRect','camera.nearClipPlane','camera.farClipPlane','MinHandlePixels = 44f','VerifyProjectionSamples'):
            self.assertIn(value,source)

if __name__=='__main__': unittest.main()
