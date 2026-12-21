using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool showFlatCards = true;

        private float FlatStride => Mathf.Min(79f, 201f / cards.Count);

        private Rect FlatPanelRect(float width)
        {
            float panelWidth = Mathf.Min(width - 490, 663f);
            return new Rect((width - panelWidth) * .5f, 19, panelWidth, 20 + cards.Count * FlatStride);
        }

        private Rect FlatRowRect(float width, int target)
        {
            Rect p = FlatPanelRect(width);
            int side = laneSides[target];
            int index = sideLanes[side].IndexOf(target) + (side == 0 ? 0 : sideLanes[0].Count);
            return new Rect(p.x + 85, p.y + 5 + index * FlatStride + (side == 0 ? 0 : 10),
                p.width - 95, Mathf.Max(1, FlatStride - 4));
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

        private void DrawFlatCardView(float width, float left, float wide)
        {
            var wood = new Color(.16f,.108f,.070f,.96f);
            var border = new Color(.40f,.285f,.16f);
            if (Button(FlatToggleRect(left, wide), showFlatCards ? "Скрыть раскладку" : "Показать раскладку",
                wood, Parchment, !DraggingCard))
                showFlatCards = !showFlatCards;
            if (!showFlatCards) return;

            Rect panel = FlatPanelRect(width);
            Panel(panel, wood, border);
            for (int target = 0; target < cards.Count; target++)
            {
                int side = laneSides[target];
                Rect strip = FlatRowRect(width, target);
                Color tint = side == 0 ? new Color(.58f,.78f,.84f) : new Color(.93f,.68f,.36f);
                int index = sideLanes[side].IndexOf(target) + 1;
                var rowArea = new Rect(panel.x + 4, strip.y, panel.width - 8, strip.height);
                Panel(rowArea, side == 0 ? new Color(.12f,.18f,.19f) : new Color(.21f,.134f,.076f),
                    target == lane ? tint * .74f : border * .71f);
                Label(new Rect(panel.x + 4, strip.y, 74, strip.height),
                    $"{(side == 0 ? "СИНИЕ" : "ЯНТАРНЫЕ")} {index}",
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
                if (DraggingCard && dragMoved && TryFlatInsertion(e.mousePosition, out int dest, out int at) &&
                    dest == target)
                {
                    var r = FlatCardRect(strip, Mathf.Max(1,count), Mathf.Min(Mathf.Max(0,count - 1), at));
                    float x = count == 0 ? strip.center.x : at == count ? r.xMax + 2 : r.x - 3;
                    Fill(new Rect(x, r.y - 1, 3, r.height + 2), tint);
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
