using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private float replaySeconds;
        private bool replayPlaying, replayScrubbing;
        private RoundTrace CurrentReplay => cast ?? shadow;

        private static float ReplayEnd(RoundTrace trace) =>
            (trace.Frames.Count - 1 + (trace.BrokenVials != 0 ? BreakHoldTicks : 0)) /
            (float)ArenaSimulation.TickRate;

        private void StartReplay()
        {
            replaySeconds = 0;
            replayPlaying = true;
            replayScrubbing = false;
        }

        private void AdvanceReplay(float dt)
        {
            var trace = CurrentReplay;
            if (trace == null) return;
            if (replayPlaying)
            {
                replaySeconds = Mathf.Min(replaySeconds + dt, ReplayEnd(trace));
                if (replaySeconds >= ReplayEnd(trace)) replayPlaying = false;
            }
            UpdateReplayFrame();
        }

        private void SeekReplay(float seconds)
        {
            replaySeconds = Mathf.Clamp(seconds, 0, ArenaSimulation.ReplaySeconds);
            replayPlaying = false;
            UpdateReplayFrame();
        }

        private void ToggleReplay()
        {
            if (CurrentReplay == null) return;
            if (!replayPlaying && replaySeconds >= ReplayEnd(CurrentReplay))
                replaySeconds = 0;
            replayPlaying = !replayPlaying;
            UpdateReplayFrame();
        }

        private void UpdateReplayFrame()
        {
            var trace = CurrentReplay;
            if (trace == null) return;
            int ticks = Mathf.Max(0, Mathf.RoundToInt(replaySeconds * ArenaSimulation.TickRate));
            int frame = Mathf.Min(ticks, trace.Frames.Count - 1);
            if (cast != null && !reveal && frame == trace.Frames.Count - 1)
            {
                reveal = true;
                verdict = RoundPlayback.Verdict(trace.BrokenVials);
            }
            if (frame == renderedFrame && ReferenceEquals(trace, renderedTrace)) return;
            RenderFrame(trace, frame, frame == trace.Frames.Count - 1 ? trace.BrokenVials : 0);
            renderedTrace = trace;
            renderedFrame = frame;
        }

        private static Rect ReplayBarRect(float left, float wide, float height) =>
            new(left, height - 203, wide, 40);

        private void DrawReplayBar(float left, float wide, float height)
        {
            var trace = CurrentReplay;
            if (trace == null) return;
            var bar = ReplayBarRect(left, wide, height);
            var track = new Rect(bar.x + 212, bar.y + 6, bar.width - 304, 28);
            var ink = new Color(.13f,.094f,.063f,.93f);
            var accent = new Color(.84f,.65f,.38f);
            Panel(bar, ink, new Color(.32f,.23f,.16f,.72f));
            if (Button(new Rect(bar.x + 7, bar.y + 5, 85, 30), replayPlaying ? "Пауза" : "Смотреть",
                ink, Parchment, !DraggingCard))
                ToggleReplay();
            if (Button(new Rect(bar.x + 98, bar.y + 5, 99, 30), "Сначала", ink, Parchment, !DraggingCard))
            {
                StartReplay();
                UpdateReplayFrame();
            }

            var e = Event.current;
            if (!DraggingCard && !replayScrubbing && e.type == EventType.MouseDown &&
                e.button == 0 && track.Contains(e.mousePosition))
            {
                replayScrubbing = true;
                SeekReplay(SecondsAtTrack(track, e.mousePosition.x));
                e.Use();
            }
            if (replayScrubbing && e.type == EventType.MouseDrag)
            {
                SeekReplay(SecondsAtTrack(track, e.mousePosition.x));
                e.Use();
            }
            if (replayScrubbing && e.type == EventType.MouseUp && e.button == 0)
            {
                SeekReplay(SecondsAtTrack(track, e.mousePosition.x));
                replayScrubbing = false;
                e.Use();
            }
            float actualEnd = (trace.Frames.Count - 1) / (float)ArenaSimulation.TickRate;
            float endX = track.x + track.width * Mathf.Clamp01(actualEnd / ArenaSimulation.ReplaySeconds);
            float cursor = track.x + track.width * Mathf.Clamp01(replaySeconds / ArenaSimulation.ReplaySeconds);
            Fill(new Rect(track.x, track.center.y - 2, track.width, 4), new Color(.30f,.24f,.18f));
            Fill(new Rect(track.x, track.center.y - 2, endX - track.x, 4), new Color(.64f,.48f,.27f));
            for (int i = 0; i <= 6; i++)
            {
                float x = Mathf.Lerp(track.x, track.xMax, i / 6f);
                Fill(new Rect(x, track.center.y + 4, 1, 5), new Color(.51f,.40f,.27f));
            }
            if (trace.BrokenVials != 0)
                Fill(new Rect(endX - 1, track.center.y - 8, 2, 16), new Color(.90f,.44f,.24f));
            Fill(new Rect(cursor - 3, track.center.y - 8, 6, 16), accent);
            Label(new Rect(track.xMax + 8, bar.y + 4, 75, 30),
                $"{replaySeconds:0.0} / 30 с", 11, Parchment, TextAnchor.MiddleCenter);
        }

        private static float SecondsAtTrack(Rect track, float x) =>
            Mathf.Clamp01((x - track.x) / track.width) * ArenaSimulation.ReplaySeconds;

        private bool VerifyReplaySeek()
        {
            RoundTrace existing = shadow;
            SeekReplay(17.5f);
            int expected = Mathf.Min(17 * ArenaSimulation.TickRate + ArenaSimulation.TickRate / 2,
                shadow.Frames.Count - 1);
            bool seeking = !replayPlaying && renderedFrame == expected && ReferenceEquals(renderedTrace, existing);
            SeekReplay(0);
            bool reset = renderedFrame == 0;
            bool duration = SecondsAtTrack(new Rect(0,0,100,10), 50) == 15 &&
                SecondsAtTrack(new Rect(0,0,100,10), 160) == 30;
            Cast();
            bool committed = ReferenceEquals(cast, existing) && ReferenceEquals(shadow, existing);
            cast = null;
            reveal = false;
            verdict = RoundVerdict.Pending;
            StartReplay();
            return seeking && reset && duration && committed;
        }
    }
}
