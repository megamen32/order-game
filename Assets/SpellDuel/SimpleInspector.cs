using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// The everyday settings of a selected card: aim, strength, time and direction.
    /// Exact coordinates stay in the detailed interface (Settings) and on the 3D handles.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private static bool SimpleHasPlace(Card card) => Card.IsCreation(card.Kind) || Card.IsPointForce(card.Kind);

        internal static float SimpleInspectorHeight(Card card)
        {
            float h = 40f;
            if (card.Kind == CardKind.Push) h += 42f;
            if (card.Kind is CardKind.Split or CardKind.Compress) h += 58f;
            if (Card.HasMagnitude(card.Kind)) h += 44f;
            if (Card.HasDuration(card.Kind)) h += 44f;
            if (card.Kind == CardKind.RepulseArea) h += 44f;
            if (card.Kind == CardKind.Link) h += 62f;
            if (SimpleHasPlace(card)) h += 38f;
            return h + 42f;
        }

        private static string SimpleMagnitude(CardKind kind) => kind switch
        {
            CardKind.Pause => "Ждать, секунд",
            CardKind.Grow or CardKind.Shrink => "Размер",
            CardKind.Compress => "Толщина",
            CardKind.Heavier or CardKind.Lighter => "Масса",
            CardKind.Link => "Сила связи",
            _ => "Сила"
        };

        private void SimpleSlider(Rect r, ref float y, string title, int index, float value, string unit = "")
        {
            float shown = scalarDragging && scalarIndex == index ? scalarPreview : value;
            Label(new Rect(r.x + 12f, y, 130f, 19f), title, 12, Parchment);
            Label(new Rect(r.xMax - 82f, y, 70f, 19f), $"{shown:0.##}{unit}", 13, Letter, TextAnchor.MiddleRight, true);
            DrawParameterSlider(new Rect(r.x + 12f, y + 20f, r.width - 24f, 18f), index, value, !gizmoDragging);
            y += 44f;
        }

        private void DrawSimpleInspector(Rect r, Card card)
        {
            bool free = !gizmoDragging && !scalarDragging;
            var tint = CardNotes.Tint(CardNotes.Of(card.Kind).Family);
            Panel(r, Glass, Dim(tint, .7f));
            Carved(new Rect(r.x + 12f, r.y + 6f, r.width - 50f, 26f), CardLabel(card.Kind), 20, Letter, TextAnchor.MiddleLeft);
            if (IconButton(new Rect(r.xMax - 34f, r.y + 6f, 27f, 25f), Icon.Help, "Что делает эта карта")) OpenCardViewer(card, laneSides[lane], r);
            float y = r.y + 40f;
            if (card.Kind == CardKind.Push)
            {
                bool aimed = card.Black == Modifier.AimAtVial;
                var (target, ahead) = SimplePushButtons(r);
                RequestHudTooltip(target, "Снаряд полетит прямо в склянку соперника");
                RequestHudTooltip(ahead, "Толчок прямо вперёд. Направление можно повернуть стрелками на столе");
                if (Button(target, Icon.Target, "В цель", aimed ? Lively : Tile, aimed ? Letter : Muted, free, 13)) ChoosePushMode(true);
                if (Button(ahead, Icon.Right, "Вперёд", aimed ? Tile : Lively, aimed ? Muted : Letter, free, 13)) ChoosePushMode(false);
                y += 42f;
            }
            if (card.Kind is CardKind.Split or CardKind.Compress)
            {
                Label(new Rect(r.x + 12f, y, r.width - 24f, 18f), card.Kind == CardKind.Split ? "Как разрезать" : "Откуда сжать", 12, Parchment);
                string[] names = card.Kind == CardKind.Split ? new[] { "Поперёк", "Плашмя", "Вдоль" } : new[] { "С боков", "Сверху", "Спереди" };
                for (int axis = 0; axis < 3; axis++)
                {
                    bool chosen = DisplayModifier(card) == AxisModifier(axis);
                    var button = new Rect(r.x + 8f + axis * 65f, y + 20f, 62f, 30f);
                    if (Button(button, names[axis], chosen ? Lively : Tile, chosen ? Letter : Muted, free)) ChooseParameterAxis(axis);
                }
                y += 58f;
            }
            if (Card.HasMagnitude(card.Kind)) SimpleSlider(r, ref y, SimpleMagnitude(card.Kind), 3, card.Strength, card.Kind == CardKind.Pause ? " с" : card.Kind is CardKind.Grow or CardKind.Shrink or CardKind.Compress or CardKind.Heavier or CardKind.Lighter ? "×" : "");
            if (Card.HasDuration(card.Kind)) SimpleSlider(r, ref y, "Сколько длится", 4, card.Duration, " с");
            if (card.Kind == CardKind.RepulseArea) SimpleSlider(r, ref y, "Радиус", 5, card.Radius, " м");
            if (card.Kind == CardKind.Link)
            {
                Label(new Rect(r.x + 8f, y, r.width - 16f, 20f), card.LinkSlot >= 0 ? "Второй предмет выбран" : "Второй предмет не выбран", 12, card.LinkSlot >= 0 ? Parchment : DropDanger, TextAnchor.MiddleCenter);
                if (Button(new Rect(r.x + 8f, y + 24f, r.width - 16f, 30f), Icon.Hand, linkPickMode ? "Отменить выбор" : "Выбрать предмет", linkPickMode ? Lively : Tile, Letter, free, 13)) linkPickMode = !linkPickMode;
                y += 62f;
            }
            if (SimpleHasPlace(card))
            {
                Paragraph(new Rect(r.x + 12f, y, r.width - 24f, 34f), "Место можно менять: тяни цветные стрелки на столе.", 11, Muted);
                y += 38f;
            }
            float half = (r.width - 22f) * .5f;
            if (Button(new Rect(r.x + 8f, y, half, 30f), Icon.Undo, "Сброс", Tile, Muted, free, 12))
            {
                CommitParameterCard(new Card(card.Kind), CaptureParameterTick());
                ResetParameterEditor();
            }
            else if (Button(new Rect(r.x + 14f + half, y, half, 30f), Icon.Trash, "Убрать", Tile, Muted, free, 12))
                ReleasePlacedCard(lane, selected, true, new Vector2(-1000f, -1000f));
        }

        private static (Rect Target, Rect Ahead) SimplePushButtons(Rect r) =>
            (new Rect(r.x + 8f, r.y + 40f, 95f, 34f), new Rect(r.x + 106f, r.y + 40f, 94f, 34f));
    }
}
