"""Static source wiring guard; numeric tests execute in the Unity editor smoke."""
from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[1] / 'Assets/SpellDuel'

class AdaptiveReplayContract(unittest.TestCase):
    def test_live_clock_uses_adaptive_controller_not_refill_hysteresis(self):
        replay=(ROOT/'ReplayControls.cs').read_text()
        self.assertIn('AdaptiveReplayClock.Step',replay)
        self.assertNotIn('NeedsReplayBuffer',replay)
        self.assertIn('smoothPlaybackRecovery',replay)
    def test_wall_delta_is_not_scaled_before_the_live_cap(self):
        replay=(ROOT/'ReplayControls.cs').read_text()
        self.assertIn('Step(adaptiveReplayState,dt,replaySpeed,',replay)
        self.assertNotIn('Step(adaptiveReplayState,dt*pace',replay)
    def test_interpolation_uses_actual_display_rate(self):
        replay=(ROOT/'ReplayControls.cs').read_text()
        self.assertIn('ReplayPoseSample(replaySeconds,trace.Frames.Count,replayPlaying,effectiveReplaySpeed',replay)
    def test_editor_smoke_runs_numeric_controller_checks(self):
        self.assertIn('AdaptiveReplayClock.VerifySamples()', (ROOT/'Editor/ArenaEditor.cs').read_text())

if __name__ == '__main__': unittest.main()
