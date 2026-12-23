using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const float TableCardY = .026f, TableRowHalfWidth = 2.70f;
        private const float WorldCardWidth = .68f, WorldCardDepth = .91f, WorldCardGap = .055f;
        private static readonly Color InkBlue = new(.28f,.48f,.57f), InkGold = new(.62f,.35f,.13f);
        private readonly List<List<GameObject>> tableCardViews = new();
        private Mesh cardQuad;
        private bool showWorldCards;
        private UnityEngine.Material tableCardMaterial;
        private MaterialPropertyBlock tableProperties;
        private RoundTrace drawnCardsTrace;
        private int drawnCardsLane = -1, drawnCardsSelected = -2, drawnLaneCount = -1;
        private int drawnTimingFrame = -2, drawnTimingFlash = -1;
        private readonly Dictionary<(int Row,int Card),Vector4> worldTimingCache=new();
        private GameObject worldInsertion, worldNewCard;
        private readonly GameObject[] newRowGuides = new GameObject[4];
        private readonly List<GameObject> cardRails = new();

        internal static Vector4 CardAtlas(int face) =>
            new(1f / 7f, 1f/3f, (face % 7) / 7f, (2f-face/7)/3f);

        private void PrepareTableCards()
        {
            var shader = Resources.Load<Shader>("OrderTableCard");
            tableCardMaterial = new UnityEngine.Material(shader);
            materials.Add(tableCardMaterial);
            tableCardMaterial.SetTexture("_BaseMap", Resources.Load<Texture2D>("SpellCardFaces"));
            tableProperties = new MaterialPropertyBlock();
            // The front looks upward. The illustration remains anchored in tabletop space.
            cardQuad = new Mesh
            {
                name = "Flat tabletop card",
                vertices = new[] { new Vector3(-.5f,0,-.5f), new Vector3(-.5f,0,.5f),
                    new Vector3(.5f,0,.5f), new Vector3(.5f,0,-.5f) },
                uv = new[] { new Vector2(0,0), new Vector2(0,1), new Vector2(1,1), new Vector2(1,0) },
                triangles = new[] { 0,1,2, 0,2,3 }
            };
            cardQuad.RecalculateBounds();
            cardQuad.RecalculateNormals();
            Keep(cardQuad);
            worldInsertion = Ornament("Left or right of card", new Unity.Mathematics.float3(0),
                new Unity.Mathematics.float3(.028f,.018f,.89f), Brass, .16f);
            worldInsertion.SetActive(false);
            worldNewCard = new GameObject("Preview of a new row");
            worldNewCard.transform.SetParent(transform);
            worldNewCard.AddComponent<MeshFilter>().sharedMesh = cardQuad;
            worldNewCard.AddComponent<MeshRenderer>().sharedMaterial = tableCardMaterial;
            worldNewCard.SetActive(false);
            for (int i = 0; i < newRowGuides.Length; i++)
            {
                newRowGuides[i] = Ornament("New row guide", new Unity.Mathematics.float3(0),
                    new Unity.Mathematics.float3(4.5f,.008f,.026f), i < 2 ? InkBlue : InkGold, .12f);
                newRowGuides[i].SetActive(false);
            }
        }

        private (float Center, float Depth) TableBand(int target)
        {
            int side = laneSides[target];
            int i = sideLanes[side].IndexOf(target);
            int count = sideLanes[side].Count;
            float depth = Mathf.Min(1.13f, 1.68f / count);
            float groupCenter = side == 0 ? -.67f : 1.46f;
            return (groupCenter + (i - (count - 1) * .5f) * depth, depth);
        }

        private float WorldNewRowZ(int side, bool before)
        {
            var entries = sideLanes[side];
            var row = TableBand(before ? entries[0] : entries[^1]);
            return row.Center + (before ? -1 : 1) * (row.Depth * .5f + .115f);
        }

        private float TableCardScale(int target, int count) =>
            Mathf.Min(1f, (2 * TableRowHalfWidth - .10f) /
                (Mathf.Max(1, count) * (WorldCardWidth + WorldCardGap) - WorldCardGap),
                (TableBand(target).Depth - Mathf.Min(.095f, TableBand(target).Depth * .18f)) / WorldCardDepth);

        private Vector3 CardOnTable(int target, int count, int index) => new(
            (index - (count - 1) * .5f) * (WorldCardWidth + WorldCardGap) * TableCardScale(target, count),
            TableCardY, TableBand(target).Center);

        private int TableInsertion(int target, int count, float x)
        {
            if (count == 0) return 0;
            float first = CardOnTable(target, count, 0).x;
            float stride = (WorldCardWidth + WorldCardGap) * TableCardScale(target, count);
            return Mathf.Clamp(Mathf.FloorToInt((x - first) / stride) + 1, 0, count);
        }

        private int TableRowOf(Vector3 point)
        {
            if (Mathf.Abs(point.x) > TableRowHalfWidth) return -1;
            for (int target = 0; target < cards.Count; target++)
            {
                var band = TableBand(target);
                if (Mathf.Abs(point.z - band.Center) < band.Depth * .5f) return target;
            }
            return -1;
        }

        private bool TryTablePoint(Vector2 screen, out Vector3 point)
        {
            point = default;
            if (orbitCamera == null || !orbitCamera.pixelRect.Contains(screen)) return false;
            Ray ray = orbitCamera.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.up, new Vector3(0, TableCardY, 0));
            if (!plane.Raycast(ray, out float distance)) return false;
            point = ray.GetPoint(distance);
            return true;
        }

        private static float HudScale => Mathf.Min(Screen.width / 1120f, Screen.height / 730f);
        private static Vector2 HudToScreen(Vector2 point) =>
            new(point.x * HudScale, Screen.height - point.y * HudScale);
        private Vector2 TableToHud(Vector3 point)
        {
            var screen = orbitCamera.WorldToScreenPoint(point);
            return new Vector2(screen.x, Screen.height - screen.y) / HudScale;
        }

        private Vector2 TestTableDrop(int target, float x) => TableToHud(new Vector3(x, TableCardY, TableBand(target).Center));

        // World spell cards are display-only: all editing belongs to the readable 2D strips.
        private bool FindInsertion(Vector2 point, out int target, out int index) =>
            TryFlatInsertion(point, out target, out index);

        private bool FindTableCard(Vector2 point, out int target, out int index) =>
            TryFlatCard(point, out target, out index);

        private void RenderTableCards(Vector2 pointer)
        {
            if(!showWorldCards)return;
            if(cardQuad==null)PrepareTableCards();
            if (!ReferenceEquals(drawnCardsTrace, shadow) || drawnCardsLane != lane ||
                drawnCardsSelected != selected || drawnLaneCount != cards.Count)
            {
                DrawChangedTableCards();
                drawnCardsTrace = shadow;
                drawnCardsLane = lane;
                drawnCardsSelected = selected;
                drawnLaneCount = cards.Count;
                drawnTimingFrame = -2;
            }
            if (drawnTimingFrame != renderedFrame || drawnTimingFlash != CardActionFlashTicks)
            {
                DrawWorldCardTiming();
                drawnTimingFrame = renderedFrame;
                drawnTimingFlash = CardActionFlashTicks;
            }
            if (worldInsertion.activeSelf) worldInsertion.SetActive(false);
            DrawNewWorldRows(false, false, default);
        }

        private void SetWorldCardsEnabled(bool enabled)
        {
            showWorldCards=enabled;
            if(enabled)
            {
                // Initialization and layout allocation happen only on the next enabled repaint.
                drawnCardsTrace=null;
                return;
            }
            foreach(var list in tableCardViews)foreach(var card in list)card.SetActive(false);
            foreach(var rail in cardRails)rail.SetActive(false);
            foreach(var guide in newRowGuides)if(guide!=null)guide.SetActive(false);
            if(worldInsertion!=null)worldInsertion.SetActive(false);
            if(worldNewCard!=null)worldNewCard.SetActive(false);
        }

        private void DrawChangedTableCards()
        {
            worldTimingCache.Clear();
            while (tableCardViews.Count < cards.Count)
            {
                int id = tableCardViews.Count;
                tableCardViews.Add(new List<GameObject>());
                var rail = Ornament("Inlaid spell row", new Unity.Mathematics.float3(0),
                    new Unity.Mathematics.float3(1), laneSides[id] == 0 ? InkBlue : InkGold, .12f);
                cardRails.Add(rail);
            }
            for (int target = cards.Count; target < tableCardViews.Count; target++)
            {
                cardRails[target].SetActive(false);
                foreach (var unused in tableCardViews[target]) unused.SetActive(false);
            }
            for (int target = 0; target < cards.Count; target++)
            {
                int side = laneSides[target];
                cardRails[target].SetActive(true);
                cardRails[target].GetComponent<MeshRenderer>().sharedMaterial.SetColor("_BaseColor",
                    side == 0 ? InkBlue : InkGold);
                var list = tableCardViews[target];
                var band = TableBand(target);
                int count = cards[target].Count;
                float scale = TableCardScale(target, count);
                var rail = cardRails[target].transform;
                rail.position = new Vector3(0, .008f, band.Center - band.Depth * .46f);
                rail.localScale = new Vector3(TableRowHalfWidth * 1.8f, .008f, target == lane ? .025f : .012f);
                while (list.Count < count)
                {
                    var card = new GameObject("Parchment spell card");
                    card.transform.SetParent(transform);
                    card.AddComponent<MeshFilter>().sharedMesh = cardQuad;
                    card.AddComponent<MeshRenderer>().sharedMaterial = tableCardMaterial;
                    var modifier = new GameObject("Overlaid dark modifier card");
                    modifier.transform.SetParent(card.transform, false);
                    modifier.transform.localPosition = new Vector3(.35f,.012f,.28f);
                    modifier.transform.localRotation = Quaternion.Euler(0, -11, 0);
                    modifier.transform.localScale = new Vector3(.43f,1,.45f);
                    modifier.AddComponent<MeshFilter>().sharedMesh = cardQuad;
                    modifier.AddComponent<MeshRenderer>().sharedMaterial = tableCardMaterial;
                    list.Add(card);
                }

                for (int i = 0; i < list.Count; i++)
                {
                    var card = list[i];
                    card.SetActive(i < count);
                    if (i >= count) continue;
                    bool chosen = target == lane && i == selected;
                    var pose = CardOnTable(target, count, i);
                    if (chosen) pose.y += .014f;
                    card.transform.SetPositionAndRotation(pose, Quaternion.identity);
                    card.transform.localScale = new Vector3(WorldCardWidth * scale, 1, WorldCardDepth * scale);
                    Card value = cards[target][i];
                    int face = value.Kind==CardKind.Function?18:value.Kind==CardKind.Fire?19:value.Kind==CardKind.Chill?20:Card.IsCreation(value.Kind)&&value.Kind!=CardKind.CreateCube?1:Mathf.Max(0, System.Array.IndexOf(Shelf, value.Kind));
                    tableProperties.SetVector("_Atlas", CardAtlas(face));
                    tableProperties.SetColor("_Accent", chosen ? Brass : side == 0 ? InkBlue : InkGold);
                    tableProperties.SetColor("_FaceTint", TeamPaper(side));
                    tableProperties.SetVector("_Badge", Vector4.zero);
                    tableProperties.SetVector("_Timing", Vector4.zero);
                    card.GetComponent<MeshRenderer>().SetPropertyBlock(tableProperties);
                    var modifier = card.transform.GetChild(0).gameObject;
                    float badge = DisplayModifierBadge(value);
                    modifier.SetActive(badge > 0);
                    if (badge > 0)
                    {
                        tableProperties.SetVector("_Badge", new Vector4(0,0,badge,1));
                        tableProperties.SetColor("_Accent", Brass);
                        modifier.GetComponent<MeshRenderer>().SetPropertyBlock(tableProperties);
                    }
                }
            }
        }

        private void DrawWorldCardTiming()
        {
            for (int target = 0; target < cards.Count; target++)
            {
                int tick = 0;
                for (int i = 0; i < cards[target].Count; i++)
                {
                    var value = cards[target][i];
                    var timing = SpellModel.TimingAt(value, tick, Mathf.Max(0, renderedFrame),
                        ArenaSimulation.TickRate, CardActionFlashTicks);
                    // Phase transitions remain exact, only sub-pixel world-card bar
                    // progress is rounded. Unchanged materials never cross the engine boundary.
                    float progress=timing.Phase==SpellModel.CardPhase.Waiting?Mathf.Round(timing.Progress*60)/60:timing.Progress;
                    var state=new Vector4((int)timing.Phase,progress,0,1);
                    var key=(target,i);
                    if(!worldTimingCache.TryGetValue(key,out var previous)||previous!=state)
                    {
                        worldTimingCache[key]=state;
                        var renderer=tableCardViews[target][i].GetComponent<MeshRenderer>();
                        renderer.GetPropertyBlock(tableProperties);
                        tableProperties.SetVector("_Timing",state);
                        renderer.SetPropertyBlock(tableProperties);
                    }
                    tick += SpellModel.PauseTicks(value, ArenaSimulation.TickRate);
                }
            }
        }

        private void DrawNewWorldRows(bool moving, bool preview, NewRowTarget row)
        {
            for (int i = 0; i < newRowGuides.Length; i++)
            {
                int side = i / 2;
                bool before = i % 2 == 0;
                var guide = newRowGuides[i];
                if (guide.activeSelf != moving) guide.SetActive(moving);
                if (!moving) continue;
                guide.transform.position = new Vector3(0, .012f, WorldNewRowZ(side, before));
                guide.transform.localScale = new Vector3(4.5f,.008f,
                    preview && row.Side == side && row.Before == before ? .058f : .022f);
            }
            if (worldNewCard.activeSelf != preview) worldNewCard.SetActive(preview);
            if (!preview) return;
            int face = CarriedCard().Kind==CardKind.Function?18:CarriedCard().Kind==CardKind.Fire?19:CarriedCard().Kind==CardKind.Chill?20:Card.IsCreation(CarriedCard().Kind)&&CarriedCard().Kind!=CardKind.CreateCube?1:Mathf.Max(0, System.Array.IndexOf(Shelf, CarriedCard().Kind));
            tableProperties.SetVector("_Atlas", CardAtlas(face));
            tableProperties.SetColor("_Accent", row.Side == 0 ? InkBlue : InkGold);
            tableProperties.SetColor("_FaceTint", TeamPaper(row.Side));
            tableProperties.SetVector("_Badge", Vector4.zero);
            worldNewCard.GetComponent<MeshRenderer>().SetPropertyBlock(tableProperties);
            worldNewCard.transform.position = new Vector3(0, TableCardY + .014f, WorldNewRowZ(row.Side, row.Before));
            worldNewCard.transform.localScale = new Vector3(.38f,1,.50f);
        }

        internal bool VerifyWorldCardsToggle()
        {
            if(showWorldCards||cardQuad!=null||tableCardViews.Count!=0)return false;
            RenderTableCards(Vector2.zero);
            if(cardQuad!=null||tableCardViews.Count!=0)return false;
            SetWorldCardsEnabled(true);
            RenderTableCards(Vector2.zero);
            bool valid=cardQuad!=null&&tableCardViews.Count==cards.Count;
            SetWorldCardsEnabled(false);
            RenderTableCards(Vector2.zero);
            foreach(var list in tableCardViews)foreach(var card in list)valid&=!card.activeSelf;
            foreach(var rail in cardRails)valid&=!rail.activeSelf;
            foreach(var guide in newRowGuides)valid&=guide==null||!guide.activeSelf;
            valid&=worldInsertion==null||!worldInsertion.activeSelf;
            valid&=worldNewCard==null||!worldNewCard.activeSelf;
            return valid;
        }

        internal bool VerifyTeamCardsForRender()
        {
            if (cardQuad == null) PrepareTableCards();
            if (cards[0].Count == 0) cards[0].Add(new Card(CardKind.CreateCube));
            DrawChangedTableCards();
            var properties = new MaterialPropertyBlock();
            for (int side = 0; side < 2; side++)
            {
                tableCardViews[side][0].GetComponent<MeshRenderer>().GetPropertyBlock(properties);
                var color = properties.GetColor("_FaceTint");
                if (color != TeamPaper(side)) return false;
            }
            tableCardViews[1][1].transform.GetChild(0).GetComponent<MeshRenderer>().GetPropertyBlock(properties);
            return properties.GetVector("_Badge").w > .5f;
        }

        internal void PrepareDemoCardRender()
        {
            if (cardQuad == null) PrepareTableCards();
            foreach (var row in cards) row.Clear();
            foreach (var dem in SpellModel.DemoLanes())
            {
                int side = dem.Side < 0 ? 0 : 1;
                int target = dem.Slot == 0 ? sideLanes[side][0] : AddLane(side);
                cards[target].AddRange(dem.Whites);
            }
            SelectLane(sideLanes[1][1]);
            DrawChangedTableCards();
            DrawWorldCardTiming();
        }

        private bool VerifyCompactTableChain()
        {
            const int count = 18;
            Vector3 first = CardOnTable(0, count, 0), last = CardOnTable(0, count, count - 1);
            float scale = TableCardScale(0, count);
            bool inside = first.x - WorldCardWidth * scale * .5f > -TableRowHalfWidth &&
                          last.x + WorldCardWidth * scale * .5f < TableRowHalfWidth;
            bool projection = TryTablePoint(HudToScreen(TestTableDrop(1, .2f)), out var roundTrip) &&
                TableRowOf(roundTrip) == 1 && Mathf.Abs(roundTrip.x - .2f) < .02f;
            bool noCardColliders = true;
            foreach (var list in tableCardViews)
                foreach (var go in list) noCardColliders &= go.GetComponentsInChildren<Collider>(true).Length == 0;
            return scale < 1 && inside &&
                TableInsertion(0, count, -TableRowHalfWidth) == 0 &&
                TableInsertion(0, count, TableRowHalfWidth) == count &&
                TableInsertion(0, count, 0) == 9 && projection && noCardColliders;
        }
    }
}
