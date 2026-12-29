using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>Explains a recorded round in plain words. Reads the recording only.</summary>
    internal static class RoundStory
    {
        internal static bool Known(RoundTrace trace) => trace != null && (trace.DecisionTick >= 0 || trace.Complete);

        internal static string Title(RoundTrace trace) => trace.BrokenVials switch
        {
            1 => "Победа янтарных",
            2 => "Победа синих",
            3 => "Ничья",
            _ => "Склянки целы"
        };

        private static string Owner(int side) => side < 0 ? "синих" : "янтарных";

        private static string ItemName(CardKind kind) => kind switch
        {
            CardKind.CreateCube => "Куб",
            CardKind.CreateSphere => "Шар",
            CardKind.CreateWater => "Вода",
            CardKind.CreateIce => "Лёд",
            _ => "Предмет"
        };

        private static bool TryItem(IReadOnlyList<Lane> lanes, int body, out string name, out int side)
        {
            int root = SpellModel.RootId(body);
            foreach (var lane in lanes)
            {
                if (new SpellContext(lane.Side, lane.Slot).ObjectId != root) continue;
                side = lane.Side;
                name = "Предмет";
                foreach (var card in SpellFunctions.Expand(lane.Whites))
                    if (Card.IsCreation(card.Kind)) { name = ItemName(card.Kind); return true; }
                return true;
            }
            name = "Предмет";
            side = 0;
            return false;
        }

        /// <summary>Why the round ended this way. The side is the one that needs advice when nobody wins.</summary>
        internal static string Cause(RoundTrace trace, IReadOnlyList<Lane> lanes, int adviceSide)
        {
            if (trace.BrokenVials == 3) return "Обе склянки разбились одновременно.";
            if (trace.BrokenVials != 0)
            {
                int broken = trace.BrokenVials == 1 ? -1 : 1;
                foreach (var hit in trace.Contacts)
                {
                    if ((hit.BrokenMask & trace.BrokenVials) == 0 || hit.Tick != trace.DecisionTick) continue;
                    if (hit.BreakKind != "direct") return $"Склянка {Owner(broken)} упала и разбилась.";
                    int other = ArenaSimulation.IsVial(hit.BodyA) ? hit.BodyB : hit.BodyA;
                    if (ArenaSimulation.IsVial(other)) return "Склянки столкнулись друг с другом.";
                    if (!TryItem(lanes, other, out string item, out int side)) break;
                    return side == broken ? $"{item} {Owner(side)} задел свою же склянку." :
                        $"{item} {Owner(side)} попал в склянку на скорости {hit.ClosingSpeed:0.#} м/с.";
                }
                return $"Склянка {Owner(broken)} не выдержала.";
            }
            return Advice(trace, lanes, adviceSide);
        }

        // An explicitly entered vector is straight only if it actually has the default direction.
        internal static bool IsDefaultPushDirection(Card card, int side) =>
            card.Kind == CardKind.Push && card.Black == Modifier.None &&
            math.lengthsq(math.normalizesafe(card.DirectionForSide(side)) - new float3(-side, 0, 0)) < 1e-8f;

        /// <summary>The first thing that kept a side from winning, with the next step to try.</summary>
        internal static string Advice(RoundTrace trace, IReadOnlyList<Lane> lanes, int side)
        {
            bool cards = false, item = false, mover = false, early = false, aimed = false, straight = false;
            var roots = new HashSet<int>();
            foreach (var lane in lanes)
            {
                if (lane.Side != side) continue;
                bool here = false;
                foreach (var card in SpellFunctions.Expand(lane.Whites))
                {
                    cards = true;
                    if (Card.IsCreation(card.Kind)) { here = item = true; roots.Add(new SpellContext(lane.Side, lane.Slot).ObjectId); }
                    else if (card.Kind == CardKind.Push)
                    {
                        if (!here) { early = true; continue; }
                        mover = true;
                        if (IsDefaultPushDirection(card, side)) straight = true; else aimed = true;
                    }
                    else if (card.Kind is CardKind.Attract or CardKind.Repel or CardKind.RepulseArea) mover |= here;
                }
            }
            if (!cards) return "Рядов ещё нет. Начни с карты «Шар» или «Куб».";
            if (!item) return "В ряду нет предмета. Поставь первой карту «Шар» или «Куб».";
            if (early && !mover) return "«Толкнуть» стоит раньше предмета и сработала впустую. Перенеси её правее.";
            if (!mover) return "Предмет никто не толкнул. Добавь после него карту «Толкнуть».";

            int target = SpellModel.VialId(-side);
            float best = 0f;
            bool blocked = false;
            foreach (var hit in trace.TimelineContacts)
            {
                int other = roots.Contains(hit.RootA) ? hit.RootB : roots.Contains(hit.RootB) ? hit.RootA : int.MinValue;
                if (other == int.MinValue) continue;
                if (other == target) best = Mathf.Max(best, hit.Closing);
                else if (other >= 0 && !roots.Contains(other) && SpellModel.IsLeftObject(other) != side < 0) blocked = true;
            }
            if (best > 0f) return $"Удар по склянке вышел слабым: {best:0.#} м/с, а нужно {ArenaSimulation.DirectBreakSpeed:0.#}. Добавь силы.";
            if (blocked) return "Предмет соперника встал на пути снаряда. Обойди его или подожди с «Паузой».";
            if (straight && !aimed) return "Обычный толчок не достаёт до склянки. Нажми на «Толкнуть» в ряду и выбери «В цель».";
            return "Снаряд не долетел до склянки. Попробуй другую силу или порядок карт.";
        }
    }

    internal sealed partial class DuelPrototype
    {
        private Rect storyRect;
        private float storySince;
        private bool storyRevealed, storyAgain;
        private const float StoryDelay = .9f;     // the vial finishes breaking before the window opens
        private RoundTrace storyTrace;
        private string storyTitle = "", storyCause = "";

        private void DescribeRound(RoundTrace trace)
        {
            if (ReferenceEquals(storyTrace, trace) && storyTitle.Length > 0) return;
            storyTrace = trace;
            var lanes = Lanes();
            storyTitle = RoundStory.Title(trace);
            storyCause = RoundStory.Cause(trace, lanes, lanes[0].Whites.Count > 0 || lanes[^1].Whites.Count == 0 ? -1 : 1);
        }

        private void DrawStatusPill(float width, Icon icon, string text, Color tint)
        {
            float words = CarvedWidth(text, 19), wide = Mathf.Max(180f, words + 52f);
            var pill = new Rect(width * .5f - wide * .5f, 27f, wide, 34f);
            Panel(pill, new Color(.135f, .125f, .122f, .96f), tint);
            Carved(pill, text, 19, tint);
        }

        /// <summary>What is going on in the sandbox: building, playing or the result with its reason.</summary>
        private void DrawRoundStatus(float width, bool editing)
        {
            storyRect = default;
            if (lessonOpen) return;
            if (!reveal || editing) storyRevealed = storyAgain = false;
            else if (!storyRevealed) { storyRevealed = true; storySince = Time.unscaledTime; }
            if (!editing && reveal)
            {
                DescribeRound(CurrentReplay);
                int decided = CurrentReplay.DecisionTick >= 0 ? CurrentReplay.DecisionTick : CurrentReplay.Frames.Count - 1;
                if (storyAgain && (!replayPlaying || renderedFrame >= decided && renderedFrame > 2)) { storyAgain = false; storySince = Time.unscaledTime; }
                if (storyAgain) DrawStatusPill(width, Icon.Loop, "Повтор", Gold);
                else if (Time.unscaledTime - storySince < StoryDelay)
                    DrawStatusPill(width, Icon.Vial, storyTitle, verdict == RoundVerdict.LeftWins ? Blue : verdict == RoundVerdict.RightWins ? Gold : Parchment);
                else DrawRoundResult(width);
                return;
            }
            DrawStatusPill(width, editing ? Icon.Cube : Icon.Play, editing ? "Песочница" : "Идёт розыгрыш", editing ? Parchment : Gold);
            if (editing) DrawForecast(width, 66f);
        }

        /// <summary>One line about the current rows once the recording reaches a decision.</summary>
        private void DrawForecast(float width, float y)
        {
            var trace = CurrentReplay;
            if (Event.current.type != EventType.Repaint || gizmoDragging || !RoundStory.Known(trace) || replayPlaying) return;
            if (trace.BrokenVials == 0 && Lanes().Length == 2 && cards[0].Count == 0 && cards[1].Count == 0) return;
            DescribeRound(trace);
            var tint = trace.BrokenVials switch { 1 => Gold, 2 => Blue, _ => Muted };
            string text = "Сейчас: " + char.ToLowerInvariant(storyTitle[0]) + storyTitle[1..] + ". " + storyCause;
            float wide = Mathf.Min(width - 560f, LabelStyle(12, TextAnchor.MiddleCenter, false).CalcSize(new GUIContent(text)).x + 26f);
            wide = Mathf.Max(260f, wide);
            float tall = ParagraphHeight(text, wide - 20f, 12) + 9f;
            var r = new Rect(width * .5f - wide * .5f, y, wide, tall);
            Panel(r, new Color(.060f, .055f, .056f, .78f), Dim(Steel, .6f));
            Paragraph(new Rect(r.x + 10f, r.y + 4f, r.width - 20f, r.height - 6f), text, 12, tint, TextAnchor.UpperCenter);
        }

        private void DrawRoundResult(float width)
        {
            float shown = Smooth01((Time.unscaledTime - storySince - StoryDelay) / .30f);
            const float wide = 470f;
            float words = ParagraphHeight(storyCause, wide - 48f, 15), tall = 74f + words + 58f;
            storyRect = new Rect(width * .5f - wide * .5f, 36f - 14f * (1f - shown), wide, tall);
            var tint = verdict == RoundVerdict.LeftWins ? Blue : verdict == RoundVerdict.RightWins ? Gold : Parchment;
            var saved = GUI.color;
            GUI.color = Dim(saved, shown);
            Window(storyRect, tint);
            Carved(new Rect(storyRect.x + 20f, storyRect.y + 12f, wide - 40f, 40f), storyTitle, CarvedSize(storyTitle, 34, wide - 60f), tint);
            Paragraph(new Rect(storyRect.x + 24f, storyRect.y + 62f, wide - 48f, words + 4f), storyCause, 15, Letter, TextAnchor.UpperCenter);
            float y = storyRect.yMax - 50f;
            if (Button(new Rect(storyRect.center.x - 204f, y, 196f, 36f), Icon.Loop, "Посмотреть ещё раз", Tile, Parchment, true)) { SeekReplay(0); if (!replayPlaying) ToggleReplay(); storyAgain = true; }
            if (!onlineMode && Button(new Rect(storyRect.center.x + 8f, y, 196f, 36f), Icon.Undo, "Изменить ряды", Lively, Letter, true)) Refresh();
            GUI.color = saved;
        }
    }
}
