import pathlib, unittest

ROOT = pathlib.Path(__file__).resolve().parents[1] / 'Assets/SpellDuel'

class PushVectorUIContract(unittest.TestCase):
    def test_simple_and_advanced_share_xyz_fields(self):
        simple=(ROOT/'SimpleInspector.cs').read_text()
        detailed=(ROOT/'ParameterGizmo.cs').read_text()
        self.assertIn('DrawPushCoordinateFields(r, card, y)', simple)
        self.assertIn('DrawPushCoordinateFields(r, card, r.y + 76)', detailed)
        self.assertIn('ParameterField(', detailed.split('private void DrawPushCoordinateFields',1)[1].split('private void DrawAimControls',1)[0])
    def test_simple_path_keeps_numeric_input_commit(self):
        body=(ROOT/'ParameterGizmo.cs').read_text().split('private void DrawAimControls',1)[1]
        self.assertLess(body.index('CloseActiveParameterText(e.keyCode'),body.index('DrawSimpleInspector(r, card)'))


    def test_locked_pending_submission_keeps_explicit_direction(self):
        planning=(ROOT/'PushPlanning.cs').read_text()
        hud=(ROOT/'DuelHud.cs').read_text()
        self.assertIn('pushLockState == PushLockState.Ready && CurrentPushTrace(out _)',planning)
        self.assertIn('StartSnapshot(), rows',planning)
        self.assertIn('ReferenceEquals(pushPlanningTrace, shadow)',planning)
        self.assertIn('SameLanes(pushPlanningRows, rows)',planning)
        self.assertIn('PushManualSubmissionAllowed',hud)
        self.assertIn('ReleasePushPlanningForSubmission()', (ROOT/'Hotseat.cs').read_text())
        self.assertIn('ReleasePushPlanningForSubmission()', (ROOT/'OnlineMultiplayer.cs').read_text())
    def test_new_manual_edits_are_explicit_and_locked_gizmo_cannot_edit(self):
        detailed=(ROOT/'ParameterGizmo.cs').read_text()
        draft=(ROOT/'GizmoDraftPreview.cs').read_text()
        self.assertIn('card.WithModifier(Modifier.None).WithDirection(coordinates)',detailed)
        self.assertIn('gizmoOriginal.WithModifier(Modifier.None).WithDirection(gizmoOffset)',draft)
        self.assertIn('if(SelectedPushLocked)return false;',detailed)
        self.assertIn('float length = visible && !SelectedPushLocked ? AxisGizmoLength(target, i) : 0f;',detailed)
        self.assertIn('gizmo[i].SetActive(length > 0f)',detailed)
        self.assertNotIn('ChoosePushMode(',detailed)

if __name__ == '__main__': unittest.main()
