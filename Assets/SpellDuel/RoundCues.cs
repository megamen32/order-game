using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// What fires and when, told in the same way in both places: the cards of both sides on the time bar
    /// and a short tag above the object at the moment its card works. Reads the recording and the rows only.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private const float CueSeconds = .95f, SlowBefore = .24f, SlowAfter = .16f, SlowPace = .28f, LessonPace = .60f;
        private const float MarkSize = 17f;
        private readonly struct TimeMark
        {
            public readonly int Lane, Index, Start, End;
            public readonly CardKind Kind;
            public TimeMark(int lane, int index, int start, int end, CardKind kind) { Lane = lane; Index = index; Start = start; End = end; Kind = kind; }
        }
        private readonly List<TimeMark>[] timeMarks = { new(), new() };
        private readonly List<(float X, float Closing)> hitMarks = new();
        private readonly List<Rect> cueTags = new();
        private readonly List<int> cueCards = new();
        private float barExtent;
        private int barEaseFrame = -1;
        private Vector3 cameraShake;

        internal static Rect ReplayTrackRect(float left, float wide, float height) => new(left + 185f, height - 192f, wide - 320f, 28f);

        /// <summary>The decisive hit plays slowly; lessons are calmer from start to end. The recording stays the same.</summary>
        internal static float CuePace(float seconds, float decision, bool lesson)
        {
            float pace = lesson ? LessonPace : 1f;
            if (decision < 0f || seconds < decision - SlowBefore || seconds > decision + SlowAfter) return pace;
            float edge = Mathf.Min(seconds - (decision - SlowBefore), decision + SlowAfter - seconds);
            return Mathf.Lerp(pace, SlowPace, Smooth01(edge / .07f));
        }

        private float RoundPace()
        {
            if (cast == null || advancedHud || !combatEffects || replaySpeed != 1f) return cast != null && lessonOpen && replaySpeed == 1f ? LessonPace : 1f;
            return CuePace(replaySeconds, cast.DecisionTick < 0 ? -1f : cast.DecisionTick / (float)ArenaSimulation.TickRate, lessonOpen);
        }

        /// <summary>The picture trembles for a moment when a vial breaks or something heavy lands.</summary>
        internal static Vector3 ShakeAt(RoundTrace trace, float seconds)
        {
            float power = 0f;
            for (int vial = 0; vial < 2; vial++)
            {
                float age = seconds - trace.BreakTick(vial) / (float)ArenaSimulation.TickRate;
                if (trace.BreakTick(vial) >= 0 && age >= 0f && age < .45f) power += .085f * Mathf.Pow(1f - age / .45f, 2f);
            }
            return power <= 0f ? Vector3.zero : new Vector3(Mathf.Sin(seconds * 71f), Mathf.Sin(seconds * 93f + 1f), 0f) * power;
        }

        private void ShakeCamera()
        {
            if (orbitCamera == null) return;
            var trace = CurrentReplay;
            var next = cast != null && trace != null && combatEffects && replayPlaying ? orbitCamera.transform.rotation * ShakeAt(trace, replaySeconds) : Vector3.zero;
            if (next == cameraShake) return;
            orbitCamera.transform.position += next - cameraShake;
            cameraShake = next;
        }

        /// <summary>
        /// The length shown by the bar. A round is computed while it plays, so its end is known late:
        /// the simple bar starts with room for every card and moves to the final length smoothly.
        /// </summary>
        private float BarExtent(RoundTrace trace)
        {
            float known = ViewportExtent(trace);
            if (advancedHud) return known;
            float target = known;
            if (!trace.Complete)
            {
                int last = 0;
                for (int i = 0; i < cards.Count; i++) last = Mathf.Max(last, SpellModel.ScheduledEndTick(cards[i], ArenaSimulation.TickRate));
                target = Mathf.Max(known, last / (float)ArenaSimulation.TickRate + 1.2f);
            }
            if (barExtent <= 0f) barExtent = target;
            if (barEaseFrame != Time.frameCount)
            {
                barEaseFrame = Time.frameCount;
                barExtent = Mathf.Abs(barExtent - target) < .004f ? target : Mathf.Lerp(barExtent, target, 1f - Mathf.Exp(-9f * Mathf.Min(.05f, Time.unscaledDeltaTime)));
            }
            return barExtent;
        }

        private void CollectTimeMarks()
        {
            timeMarks[0].Clear(); timeMarks[1].Clear();
            for (int row = 0; row < cards.Count; row++)
                for (int i = 0; i < cards[row].Count; i++)
                {
                    var (start, end) = SpellModel.ScheduledCardInterval(cards[row], i, ArenaSimulation.TickRate);
                    if (start >= 0) timeMarks[laneSides[row]].Add(new TimeMark(row, i, start, end, cards[row][i].Kind));
                }
            foreach (var marks in timeMarks) marks.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Lane != b.Lane ? a.Lane.CompareTo(b.Lane) : a.Index.CompareTo(b.Index));
        }

        private static string TimeText(float seconds) => $"{seconds:0.0}".Replace('.', ',') + " с";

        /// <summary>Blue cards above the line, amber ones below it, each at the moment it works.</summary>
        private void DrawTimeMarks(Rect track, float extent, float now, int decision)
        {
            CollectTimeMarks();
            float length = Mathf.Max(1f / ArenaSimulation.TickRate, extent);
            for (int side = 0; side < 2; side++)
            {
                var marks = timeMarks[side];
                Color tint = side == 0 ? Blue : Gold;
                float y = side == 0 ? track.center.y - 6f - MarkSize : track.center.y + 6f, rail = side == 0 ? track.center.y - 5f : track.center.y + 4f;
                DrawIcon(new Rect(track.x - 27f, y, MarkSize, MarkSize), Icon.Vial, Dim(tint, marks.Count > 0 ? .95f : .35f), 15f);
                for (int first = 0; first < marks.Count;)
                {
                    int next = first;
                    while (next < marks.Count && marks[next].Start == marks[first].Start) next++;
                    float seconds = marks[first].Start / (float)ArenaSimulation.TickRate, x = track.x + track.width * seconds / length;
                    if (x > track.xMax + 1f) break;
                    float limit = (next < marks.Count ? Mathf.Min(track.xMax + 40f, track.x + track.width * marks[next].Start / (float)ArenaSimulation.TickRate / length) : track.xMax + 40f) - 2f;
                    int count = next - first, room = Mathf.Max(1, Mathf.FloorToInt((limit - x) / (MarkSize + 1f)));
                    int shown = count <= room ? count : Mathf.Max(1, room - 1);
                    bool passed = now >= seconds, late = decision >= 0 && marks[first].Start >= decision;
                    float flash = replayPlaying && passed ? Mathf.Clamp01(1f - (now - seconds) / .35f) : 0f;
                    Fill(new Rect(x - .75f, side == 0 ? y : track.center.y, 1.5f, MarkSize + 6f), Dim(tint, passed ? .95f : .6f));
                    for (int i = 0; i < shown; i++)
                    {
                        var mark = marks[first + i];
                        float size = MarkSize + 5f * flash;
                        var spot = new Rect(x + 1f + i * (MarkSize + 1f) - 2.5f * flash, y - 2.5f * flash, size, size);
                        Rounded(new Rect(spot.x - .5f, spot.y - .5f, size + 1f, size + 1f), Color.Lerp(Dim(tint, late ? .35f : .9f), Letter, flash), 4f);
                        var saved = GUI.color;
                        GUI.color = Dim(saved, late ? .35f : passed || !replayPlaying ? 1f : .72f);
                        DrawSpellPicture(new Rect(spot.x + 1f, spot.y + 1f, size - 2f, size - 2f), mark.Kind, 0f);
                        GUI.color = saved;
                        if (SelectedCard && lane == mark.Lane && selected == mark.Index) Outline(new Rect(spot.x - 2f, spot.y - 2f, size + 4f, size + 4f), Letter, 1.5f, 5f);
                        // How long a card works or waits.
                        if (mark.End > mark.Start)
                        {
                            float stop = Mathf.Min(track.xMax, track.x + track.width * mark.End / (float)ArenaSimulation.TickRate / length);
                            bool wait = mark.Kind == CardKind.Pause;
                            if (stop > x) Fill(new Rect(x, rail, stop - x, 1.6f), Dim(wait ? Parchment : tint, wait ? .45f : .75f));
                        }
                        var card = cards[mark.Lane][mark.Index];
                        string name = card.Kind == CardKind.Function ? card.Function.Name : CardLabel(card.Kind);
                        RequestHudTooltip(spot, $"{(side == 0 ? "Синие" : "Янтарные")}: {name} · {TimeText(seconds)}" + (late ? " · не успеет" : ""));
                    }
                    if (shown < count) Label(new Rect(x + 1f + shown * (MarkSize + 1f), y, 22f, MarkSize), "+" + (count - shown), 10, tint, TextAnchor.MiddleLeft, true);
                    first = next;
                }
            }
        }

        /// <summary>Loud hits as small sparks on the line itself.</summary>
        private void DrawHitMarks(RoundTrace trace, Rect track, float extent)
        {
            hitMarks.Clear();
            float length = Mathf.Max(1f / ArenaSimulation.TickRate, extent);
            foreach (var hit in trace.TimelineContacts)
            {
                if (hit.Closing < 2.2f || hit.RootA < 0 && !ArenaSimulation.IsVial(hit.BodyA) || hit.RootB < 0 && !ArenaSimulation.IsVial(hit.BodyB) || hit.Tick == trace.DecisionTick) continue;
                float x = track.x + track.width * Mathf.Clamp01(hit.Tick / (float)ArenaSimulation.TickRate / length);
                if (hitMarks.Count > 0 && x - hitMarks[^1].X < 9f) continue;
                hitMarks.Add((x, hit.Closing));
                if (hitMarks.Count >= 24) break;
            }
            foreach (var (x, closing) in hitMarks)
            {
                var spot = new Rect(x - 5f, track.center.y - 5f, 10f, 10f);
                DrawIcon(spot, Icon.Star, new Color(1f, .95f, .80f, .95f), Mathf.Lerp(8f, 13f, Mathf.InverseLerp(2f, 9f, closing)));
                RequestHudTooltip(spot, "Предметы столкнулись");
            }
        }

        /// <summary>A lacquered bead: the hand of the time bar and of every slider.</summary>
        private static void DrawBead(Vector2 at, float size, bool bright)
        {
            var r = new Rect(at.x - size * .5f, at.y - size * .5f, size, size);
            if (!DrawPlate(r, Plate.Coin, bright ? new Color(.66f, .13f, .07f) : new Color(.24f, .22f, .21f), Gilt)) Rounded(r, bright ? Letter : Muted, size * .5f);
        }

        private void DrawSimpleTimeline(RoundTrace trace, Rect bar, Rect track, float extent, float now, float recorded)
        {
            float length = Mathf.Max(1f / ArenaSimulation.TickRate, extent), middle = track.center.y;
            float At(float seconds) => track.x + track.width * Mathf.Clamp01(seconds / length);
            if (!DrawPlate(new Rect(track.x - 4f, middle - 6f, track.width + 8f, 12f), Plate.Field, new Color(.045f, .040f, .041f, .95f), Steel)) Rounded(new Rect(track.x - 2f, middle - 4f, track.width + 4f, 8f), new Color(.02f, .014f, .012f, .80f), 4f);
            float end = At(recorded), cursor = At(now);
            if (end > track.x + 1f) Rounded(new Rect(track.x, middle - 3f, end - track.x, 6f), new Color(.27f, .24f, .21f), 2f);
            if (cursor > track.x + 1f) Rounded(new Rect(track.x, middle - 3f, Mathf.Min(cursor, end) - track.x, 6f), new Color(.70f, .17f, .08f), 2f);
            for (float s = .5f; s < length - .05f; s += .5f)
                Fill(new Rect(At(s) - .5f, middle - 3f, 1f, 6f), new Color(0f, 0f, 0f, .38f));
            DrawTimeMarks(track, extent, now, trace.DecisionTick);
            DrawHitMarks(trace, track, extent);
            int decided = trace.DecisionTick;
            if (decided >= 0)
            {
                float x = At(decided / (float)ArenaSimulation.TickRate);
                Color tint = trace.BrokenVials == 1 ? Blue : trace.BrokenVials == 2 ? Gold : Parchment;
                Fill(new Rect(x - 1f, bar.y + 5f, 2f, bar.height - 10f), Dim(tint, .9f));
                var seal = new Rect(x - 10f, middle - 10f, 20f, 20f);
                if (!DrawPlate(seal, Plate.Coin, new Color(.13f, .12f, .12f), tint)) Rounded(seal, new Color(.10f, .065f, .05f), 10f);
                DrawIcon(seal, Icon.Broken, tint, 15f);
                RequestHudTooltip(seal, (trace.BrokenVials == 1 ? "Разбилась синяя склянка" : trace.BrokenVials == 2 ? "Разбилась янтарная склянка" : "Разбились обе склянки") + " · " + TimeText(decided / (float)ArenaSimulation.TickRate));
            }
            bool waiting = pendingPreviewTick >= 0 && now > recorded;
            Color hand = waiting ? Muted : Letter;
            Fill(new Rect(cursor - 1f, bar.y + 4f, 2f, bar.height - 8f), Dim(hand, .85f));
            DrawBead(new Vector2(cursor, middle), 18f, !waiting);
            var clock = new Rect(bar.xMax - 131f, bar.y + 6f, 72f, 22f);
            Label(clock, TimeText(now), 16, Letter, TextAnchor.MiddleCenter, true);
            Label(new Rect(clock.x, clock.yMax - 2f, clock.width, 14f), trace.Complete ? "из " + TimeText(recorded) : "считаю…", 10, Muted, TextAnchor.MiddleCenter);
        }

        /// <summary>At the moment a card works, its picture and name appear above the object it works on.</summary>
        private void DrawCastCues(float width, float height)
        {
            if (Event.current.type != EventType.Repaint || !combatEffects || CardViewerOpen) return;
            var trace = CurrentReplay;
            if (trace == null || !replayPlaying && cast == null && replaySeconds <= 0f || DraggingCard || gizmoDragging) return;
            if (cast != null && reveal && !replayPlaying) return;
            float now = CursorTime(trace);
            int frame = Mathf.Clamp(renderedFrame, 0, trace.Frames.Count - 1);
            cueTags.Clear();
            for (int row = 0; row < cards.Count; row++)
            {
                var line = cards[row];
                int root = new SpellContext(laneSides[row] == 0 ? -1 : 1, laneSlots[row]).ObjectId;
                if (line.Count == 0 || !Extent(trace, frame, renderedFraction, root, out var centre, out float radius, out _)) continue;
                if (!TryProject(centre + Vector3.up * (radius * 1.45f + .10f), out var at)) continue;
                cueCards.Clear();
                float youngest = CueSeconds, before = CueSeconds;       // how long ago the last card worked, and the one before it
                for (int i = 0; i < line.Count; i++)
                {
                    int start = SpellModel.ScheduledCardInterval(line, i, ArenaSimulation.TickRate).Start;
                    float age = now - start / (float)ArenaSimulation.TickRate;
                    if (start < 0 || age < 0f || age > CueSeconds || trace.DecisionTick >= 0 && start >= trace.DecisionTick) continue;
                    cueCards.Add(i);
                    if (age < youngest) { before = youngest; youngest = age; }
                    else before = Mathf.Min(before, age);
                }
                if (cueCards.Count == 0) continue;
                // One tag for a row: the pictures of all cards that have just worked and the name of the last one.
                var last = line[cueCards[^1]];
                string name = last.Kind == CardKind.Function ? last.Function.Name : CardLabel(last.Kind);
                int first = Mathf.Max(0, cueCards.Count - 4), pictures = cueCards.Count - first;
                float words = CarvedWidth(name, 14), wide = words + 18f + pictures * 21f;
                var tag = new Rect(Mathf.Clamp(at.x - wide * .5f, 6f, width - wide - 6f), at.y - 32f, wide, 25f);
                if (lessonOpen && lessonRect.width > 0f && tag.yMax > lessonRect.y && tag.y < lessonRect.yMax) tag.x = Mathf.Min(tag.x, lessonRect.x - wide - 8f);
                for (int i = 0; i < cueTags.Count; i++)
                    if (tag.Overlaps(new Rect(cueTags[i].x - 3f, cueTags[i].y - 3f, cueTags[i].width + 6f, cueTags[i].height + 6f)))
                    {
                        tag.y = cueTags[i].y - tag.height - 3.5f;
                        i = -1;
                    }
                if (tag.y < 66f) continue;
                cueTags.Add(tag);
                // A tag that is already there only changes its words, it does not blink.
                float there = Smooth01((CueSeconds - before) / .30f), seen = Mathf.Max(Smooth01(youngest / .10f), there) * Smooth01((CueSeconds - youngest) / .30f);
                tag.y += 6f * (1f - Smooth01(youngest / .16f)) * (1f - there);
                Color tint = laneSides[row] == 0 ? Blue : Gold;
                var saved = GUI.color;
                GUI.color = Dim(saved, seen);
                Panel(tag, laneSides[row] == 0 ? new Color(.07f, .16f, .24f, .96f) : new Color(.27f, .15f, .05f, .96f), tint);
                for (int i = 0; i < pictures; i++)
                    DrawSpellPicture(new Rect(tag.x + 3f + i * 21f, tag.y + 3f, 19f, 19f), line[cueCards[first + i]].Kind, 0f);
                Carved(new Rect(tag.x + 7f + pictures * 21f, tag.y, words + 8f, tag.height), name, 14, Letter, TextAnchor.MiddleLeft);
                GUI.color = saved;
            }
        }

        /// <summary>The bar, the pace and the shake follow the recording only.</summary>
        internal string VerifyRoundCues()
        {
            bool pace = CuePace(.5f, -1f, false) == 1f && CuePace(.1f, 1f, false) == 1f && CuePace(1.5f, 1f, false) == 1f &&
                Mathf.Abs(CuePace(.98f, 1f, false) - SlowPace) < .001f && CuePace(.1f, 1f, true) == LessonPace;
            for (float s = 0f; s < 2f; s += .01f) pace &= CuePace(s, 1f, false) is > SlowPace - .001f and < 1.001f;
            var rows = new[] { new Lane(-1, 0, new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Push, Modifier.AimAtVial) }), new Lane(1, 0, System.Array.Empty<Card>()) };
            var trace = ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(), rows);
            float broke = trace.BreakTick(1) / (float)ArenaSimulation.TickRate;
            bool shake = trace.BreakTick(1) > 0 && ShakeAt(trace, broke - .02f) == Vector3.zero && ShakeAt(trace, broke + .03f) != Vector3.zero &&
                ShakeAt(trace, broke + .03f) == ShakeAt(trace, broke + .03f) && ShakeAt(trace, broke + .5f) == Vector3.zero;
            CollectTimeMarks();
            int total = 0;
            foreach (var row in cards) total += row.Count;
            bool marks = timeMarks[0].Count + timeMarks[1].Count == total;
            var bar = ReplayBarRect(20f, 1080f, 730f);
            var track = ReplayTrackRect(20f, 1080f, 730f);
            bool layout = bar.Contains(track.min) && bar.Contains(track.max) && Mathf.Abs(bar.center.y - track.center.y) < .01f;
            return !pace ? "slow motion leaves its range" : !shake ? "the camera moves outside a break" : !marks ? "the bar misses a card" : !layout ? "the track leaves the bar" : "";
        }
    }
}
