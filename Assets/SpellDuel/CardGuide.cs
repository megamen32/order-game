using UnityEngine;

namespace SpellDuel
{
    /// <summary>All cards on one page, grouped by what they are for. A click opens the closer look.</summary>
    internal sealed partial class DuelPrototype
    {
        private MenuPage guideReturn = MenuPage.Main;
        private Vector2 guideScroll;

        internal static readonly CardFamily[] GuideFamilies = (CardFamily[])System.Enum.GetValues(typeof(CardFamily));

        private void OpenCardGuide()
        {
            if (MenuIsOpen) guideReturn = menuPage;
            else { OpenPauseMenu(); guideReturn = MenuPage.Closed; }
            SwitchMenuPage(MenuPage.Guide);
        }

        internal static CardKind[] GuideCards(CardFamily family)
        {
            var found = new System.Collections.Generic.List<CardKind>();
            for (int slot = 0; slot < Shelf.Length; slot++)
                if (CardNotes.Of(PaletteCard(slot)).Family == family) found.Add(PaletteCard(slot));
            return found.ToArray();
        }

        private static Rect GuidePanel(float width, float height)
        {
            float wide = Mathf.Min(980f, width - 40f), tall = Mathf.Min(650f, height - 40f);
            return new Rect((width - wide) * .5f, (height - tall) * .5f, wide, tall);
        }

        private void DrawCardGuide(Rect panel)
        {
            float title = CarvedWidth("Справочник карт", 30);
            Carved(new Rect(panel.x + 28f, panel.y + 12f, title + 10f, 38f), "Справочник карт", 30, Letter, TextAnchor.MiddleLeft);
            Label(new Rect(panel.x + 46f + title, panel.y + 15f, panel.width - 200f - title, 36f), "Нажми на карту, чтобы рассмотреть её и перевернуть", 13, Muted);
            if (Button(new Rect(panel.xMax - 132f, panel.y + 14f, 112f, 34f), Icon.Left, "Назад", Tile, Parchment, true)) { SwitchMenuPage(guideReturn); return; }

            var view = new Rect(panel.x + 18f, panel.y + 62f, panel.width - 36f, panel.height - 78f);
            const float cardWide = 92f, cardTall = cardWide * CardHeight / CardWidth, gapX = 12f, head = 30f, gapY = 16f;
            float inner = view.width - 18f;

            // Small families share a line; the measured height feeds the scroll area.
            float Layout(bool draw)
            {
                float x = 0f, y = 0f;
                foreach (var family in GuideFamilies)
                {
                    var kinds = GuideCards(family);
                    if (kinds.Length == 0) continue;
                    float wide = kinds.Length * (cardWide + gapX) - gapX;
                    if (x > 0f && x + wide > inner) { x = 0f; y += head + cardTall + gapY; }
                    if (draw)
                    {
                        var tint = CardNotes.Tint(family);
                        Carved(new Rect(x, y, Mathf.Max(wide, 140f), 22f), CardNotes.Title(family), 18, tint, TextAnchor.MiddleLeft);
                    }
                    for (int i = 0; i < kinds.Length; i++)
                    {
                        var r = new Rect(x + i * (cardWide + gapX), y + head, cardWide, cardTall);
                        if (draw) DrawGuideCard(r, kinds[i], view);
                    }
                    x += wide + 34f;
                }
                return y + head + cardTall + 8f;
            }

            float content = Layout(false);
            guideScroll = GUI.BeginScrollView(view, guideScroll, new Rect(0f, 0f, inner, Mathf.Max(content, view.height - 2f)));
            Layout(true);
            GUI.EndScrollView();
        }

        private void DrawGuideCard(Rect r, CardKind kind, Rect view)
        {
            var e = Event.current;
            bool over = !CardViewerOpen && r.Contains(e.mousePosition);
            float lift = Ease(5000 + (int)kind, over);
            if (e.type == EventType.Repaint)
            {
                var shown = new Rect(r.x - 3f * lift, r.y - 5f * lift, r.width + 6f * lift, r.height + 6f * lift);
                DrawSpellCard(shown, new Card(kind), Dim(new Color(1f, .84f, .52f), lift), 0, -1, Mathf.Lerp(IdleEnergy, FullEnergy, lift));
            }
            if (!over || e.type != EventType.MouseUp || e.button > 1) return;
            OpenCardViewer(new Card(kind), -1, new Rect(view.x + r.x - guideScroll.x, view.y + r.y - guideScroll.y, r.width, r.height));
            e.Use();
        }
    }
}
