using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool showFlatCards = true;

        private float FlatStride => Mathf.Min(75f, 176f / cards.Count);
        private const float NewRowBand = 18f;

        private Rect FlatPanelRect(float width)
        {
            float panelWidth = Mathf.Min(width - 490, 663f);
            return new Rect((width - panelWidth) * .5f, 6, panelWidth, 4 * NewRowBand + cards.Count * FlatStride);
        }

        private Rect FlatRowRect(float width, int target)
        {
            Rect p = FlatPanelRect(width);
            int side = laneSides[target];
            int index = sideLanes[side].IndexOf(target) + (side == 0 ? 0 : sideLanes[0].Count);
            return new Rect(p.x + 85, p.y + NewRowBand + index * FlatStride + side * 2 * NewRowBand,
                p.width - 95, Mathf.Max(1, FlatStride - 2));
        }

        private static Rect FlatToggleRect(float left, float wide) => new(left + wide - 221, 123, 221, 30);

        private static Rect FlatCardRect(Rect row, int count, int index)
        {
            float naturalWidth = 58, stride = naturalWidth + 6;
            float total = Mathf.Max(1, count) * stride - 6;
            float scale = Mathf.Min(1, (row.width - 8) / total, Mathf.Max(.01f, row.height - 2) / 72);
            return new Rect(row.center.x - total * scale * .5f + index * stride * scale,
                row.center.y - 36 * scale, naturalWidth * scale, 72 * scale);
        }

        private bool TryFlatRow(Vector2 position, out int target, out Rect row)
        {
            if (showFlatCards)
            {
                float width = Screen.width / HudScale;
                for (int i = 0; i < cards.Count; i++)
                {
                    row = FlatRowRect(width, i);
                    if (row.Contains(position))
                    {
                        target = i;
                        return true;
                    }
                }
            }
            target = -1;
            row = default;
            return false;
        }

        private bool TryFlatInsertion(Vector2 point, out int target, out int at)
        {
            if (TryFlatRow(point, out target, out Rect row))
            {
                int count = cards[target].Count;
                Rect first = FlatCardRect(row, count, 0);
                float stride = first.width * (64f / 58f);
                at = Mathf.Clamp(Mathf.FloorToInt((point.x - first.center.x) / stride) + 1, 0, count);
                return true;
            }
            target = at = -1;
            return false;
        }

        private bool TryFlatCard(Vector2 point, out int target, out int at)
        {
            if (TryFlatRow(point, out target, out Rect row))
            {
                int count = cards[target].Count;
                for (int i = 0; i < count; i++)
                    if (FlatCardRect(row, count, i).Contains(point))
                    {
                        at = i;
                        return true;
                    }
            }
            target = at = -1;
            return false;
        }

        private bool OverFlatPanel(Vector2 position) =>
            showFlatCards && FlatPanelRect(Screen.width / HudScale).Contains(position);

        private bool OverFlatControl(Vector2 position)
        {
            if (!showFlatCards) return false;
            if (TryFlatCard(position, out _, out _)) return true;
            float width = Screen.width / HudScale;
            for (int target = 0; target < cards.Count; target++)
            {
                Rect strip = FlatRowRect(width, target);
                if (new Rect(strip.x - 81, strip.y, 74, strip.height).Contains(position)) return true;
                if (cards[target].Count == 0 &&
                    new Rect(strip.center.x - 86, strip.y, 172, strip.height).Contains(position)) return true;
            }
            return false;
        }

        private Rect FlatNewRowRect(float width, int side, bool before)
        {
            var entries = sideLanes[side];
            Rect edge = FlatRowRect(width, before ? entries[0] : entries[^1]);
            float y = before ? edge.yMin - NewRowBand : edge.yMin + FlatStride;
            return new Rect(edge.x, y, edge.width, NewRowBand);
        }

        private readonly struct NewRowTarget
        {
            public readonly int Side;
            public readonly bool Before, Flat;
            public NewRowTarget(int side, bool before, bool flat)
            {
                Side = side;
                Before = before;
                Flat = flat;
            }
        }
        private bool FindNewRow(Vector2 position, out NewRowTarget row)
        {
            if (showFlatCards && OverFlatPanel(position))
            {
                float width = Screen.width / HudScale;
                for (int side = 0; side < 2; side++)
                    for (int edge = 0; edge < 2; edge++)
                        if (FlatNewRowRect(width, side, edge == 0).Contains(position))
                        {
                            row = new NewRowTarget(side, edge == 0, true);
                            return true;
                        }
                row = default;
                return false;
            }
            if (TryTablePoint(HudToScreen(position), out var world) &&
                Mathf.Abs(world.x) < TableRowHalfWidth)
                for (int side = 0; side < 2; side++)
                    for (int edge = 0; edge < 2; edge++)
                        if (Mathf.Abs(world.z - WorldNewRowZ(side, edge == 0)) < .105f)
                        {
                            row = new NewRowTarget(side, edge == 0, false);
                            return true;
                        }
            row = default;
            return false;
        }

        private void DrawFlatCardView(float width, float left, float wide)
        {
            var wood = new Color(.16f,.108f,.070f,.96f);
            var border = new Color(.40f,.285f,.16f);
            if (Button(FlatToggleRect(left, wide), showFlatCards ? "Скрыть раскладку" : "Показать раскладку",
                wood, Parchment, !DraggingCard))
                showFlatCards = !showFlatCards;
            if (!showFlatCards) return;

            Rect panel = FlatPanelRect(width);
            bool adding = DraggingCard && dragMoved && FindNewRow(Event.current.mousePosition, out _);
            for (int target = 0; target < cards.Count; target++)
            {
                int side = laneSides[target];
                Rect strip = FlatRowRect(width, target);
                Color tint = side == 0 ? new Color(.58f,.78f,.84f) : new Color(.93f,.68f,.36f);
                int index = sideLanes[side].IndexOf(target) + 1;
                var label = new Rect(panel.x + 4, strip.center.y - 10, 74, 20);
                Panel(label, new Color(.12f,.09f,.062f,.76f), target == lane ? tint * .74f : border * .49f);
                Label(label, $"{(side == 0 ? "СИНИЕ" : "ЯНТАРНЫЕ")} {index}",
                    10, tint, TextAnchor.MiddleCenter, true);
                int count = cards[target].Count;
                if (count == 0)
                    Label(strip, "Перетащи сюда карту", 13, Parchment, TextAnchor.MiddleCenter);
                for (int i = 0; i < count; i++)
                {
                    var r = FlatCardRect(strip, count, i);
                    var card = cards[target][i];
                    DrawSpellCard(r, card, target == lane && i == selected ? tint : border, i + 1);
                    string badge = ModifierLabel(card);
                    if (badge.Length > 0 && card.Black != Modifier.None)
                    {
                        float scale = r.width / 58f;
                        float badgeWidth = badge == "В цель" ? 41 * scale : 24 * scale;
                        var b = new Rect(r.xMax - badgeWidth - 3 * scale, r.y + r.height * .15f,
                            badgeWidth, 16 * scale);
                        Panel(b, new Color(.11f,.075f,.055f), tint * .74f);
                        Label(b, badge, Mathf.Max(6, Mathf.RoundToInt(10 * scale)), Parchment,
                            TextAnchor.MiddleCenter, true);
                    }
                }
                var e = Event.current;
                if (!adding && DraggingCard && dragMoved && TryFlatInsertion(e.mousePosition, out int dest, out int at) &&
                    dest == target)
                {
                    var r = FlatCardRect(strip, Mathf.Max(1,count), Mathf.Min(Mathf.Max(0,count - 1), at));
                    float x = count == 0 ? strip.center.x : at == count ? r.xMax + 2 : r.x - 3;
                    Fill(new Rect(x, r.y - 1, 3, r.height + 2), tint);
                }
            }
            if (DraggingCard && dragMoved) DrawFlatNewRows(width, Event.current.mousePosition);
        }

        private void DrawFlatNewRows(float width, Vector2 pointer)
        {
            bool over = FindNewRow(pointer, out var target) && target.Flat;
            for (int side = 0; side < 2; side++)
            for (int edge = 0; edge < 2; edge++)
            {
                bool before = edge == 0;
                Rect r = FlatNewRowRect(width, side, before);
                Color tint = side == 0 ? new Color(.58f,.78f,.84f) : new Color(.93f,.68f,.36f);
                bool selected = over && target.Side == side && target.Before == before;
                float alpha = selected ? .95f : .38f;
                Fill(new Rect(r.x + 12, r.center.y, r.width - 24, selected ? 2 : 1),
                    new Color(tint.r,tint.g,tint.b,alpha));
                if (selected)
                {
                    var preview = new Rect(r.center.x - 29, Mathf.Max(3, r.center.y - 36), 58, 72);
                    DrawSpellCard(preview, CarriedCard(), tint, 1);
                    Label(new Rect(r.center.x + 35, r.y - 4, 130, 25), "Новый ряд", 11, Parchment);
                }
            }
        }

        private static string ModifierLabel(Card value) => value.Kind switch
        {
            CardKind.Push => value.Black == Modifier.AimAtVial ? "В цель" : "",
            CardKind.Split or CardKind.Compress => Axis(value.Black),
            _ => ""
        };

        private bool VerifyFlatCardView()
        {
            int target = sideLanes[0][0], count = cards[target].Count;
            Rect row = FlatRowRect(Screen.width / HudScale, target);
            var third = FlatCardRect(row,count,2).center;
            bool sharedCard = FindTableCard(third, out int selectedTarget, out int selectedIndex) &&
                              selectedTarget == target && selectedIndex == 2 &&
                              cards[selectedTarget][selectedIndex].Kind == CardKind.CreateCube;
            bool insertion = FindInsertion(new Vector2(row.xMax - 1,row.center.y), out int flatTarget,
                out int flatAt) && flatTarget == target && flatAt == count;
            var trace = shadow;
            showFlatCards = false;
            bool hidden = !OverFlatPanel(third) && ReferenceEquals(trace, shadow);
            showFlatCards = true;
            return sharedCard && insertion && hidden &&
                ModifierLabel(new Card(CardKind.Push, Modifier.AimAtVial)) == "В цель";
        }
    }
}
