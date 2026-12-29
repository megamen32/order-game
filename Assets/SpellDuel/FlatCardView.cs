using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool showFlatCards = true;
        private readonly System.Collections.Generic.Dictionary<int,float> flatScroll=new();
        private int scrollDragLane=-1,flatLastSelectedLane=-1,flatLastSelectedIndex=-2;
        private float scrollGrab;

        private const float NewRowBand = 18f;
        private float FlatStride(int side, float height) =>
            Mathf.Min(75f, Mathf.Min(198f, height * .28f) / Mathf.Max(1, sideLanes[side].Count));

        // Two independent transparent strips share the bottom of the view, above replay controls.
        // Each side's row size depends only on its own number of rows.
        internal static Rect FlatSidePanel(float width, float height, int side, int rowCount,int longestRow=int.MaxValue) =>
            FlatSidePanelForLayout(width,height,side,rowCount,longestRow,HudHorizontalMargin(width),Application.isMobilePlatform);

        internal static Rect FlatSidePanelForLayout(float width,float height,int side,int rowCount,int longestRow,float margin,bool mobile)
        {
            float available = (width - 2f * margin - 144f) * .5f;
            float panelWidth = mobile ? available : Mathf.Min(468f,available);
            float stride = Mathf.Min(75f, Mathf.Min(198f, height * .28f) / Mathf.Max(1, rowCount));
            float panelHeight = 2 * NewRowBand + rowCount * stride;
            float readable=Mathf.Clamp01((stride-4)/72f);
            if(longestRow!=int.MaxValue)
                panelWidth=Mathf.Min(panelWidth,Mathf.Max(112f,(Mathf.Max(1,longestRow)*64-6)*readable+20));
            return new Rect(side == 0 ? margin : width - margin - panelWidth,
                height - 210f - panelHeight, panelWidth, panelHeight);
        }

        private int LongestRow(int side)
        {
            int longest=0;foreach(int target in sideLanes[side])longest=Mathf.Max(longest,cards[target].Count);
            return longest;
        }
        /// <summary>The detailed interface keeps the replay speed under the right rows, so they move up there.</summary>
        private Rect BaseSidePanel(float width, int side)
        {
            var panel = FlatSidePanel(width, Screen.height / HudScale, side, sideLanes[side].Count, LongestRow(side));
            if (side == 1 && advancedHud) panel.y -= 40f;
            return panel;
        }
        private Rect FlatPanelRect(float width, int side) =>
            CardPanelRect(BaseSidePanel(width, side),side);

        private Rect FlatRowRect(float width, int target)
        {
            int side = laneSides[target];
            Rect p = BaseSidePanel(width,side);
            int index = sideLanes[side].IndexOf(target);
            float stride = FlatStride(side, Screen.height / HudScale);
            return CardPanelRect(new Rect(p.x+4,p.y+NewRowBand+index*stride,
                p.width-8,Mathf.Max(1,stride-2)),side);
        }

        private static Rect FlatToggleRect(float left, float wide) => CameraControlButton(left, wide, 4);

        internal static (float Scale,float Content,float MaxScroll,float ClipHeight) FlatMetrics(Rect row,int count)
        {
            float total=Mathf.Max(1,count)*64-6;
            float viewport=Mathf.Max(1,row.width-8);
            float maxHeight=Mathf.Min(1,Mathf.Max(.01f,row.height-2)/72);
            float fit=Mathf.Min(maxHeight,viewport/total);
            float minReadable=Mathf.Min(maxHeight,.58f);
            float scale=Mathf.Max(fit,minReadable);
            bool overflow=total*scale>viewport+.01f;
            float clipHeight=overflow?Mathf.Max(1,row.height-7):row.height;
            if(overflow)scale=Mathf.Min(scale,Mathf.Max(.01f,clipHeight-2)/72);
            float content=total*scale;
            return (scale,content,Mathf.Max(0,content-viewport),clipHeight);
        }

        internal static Rect FlatCardRect(Rect row, int count, int index,float scroll=0)
        {
            var metrics=FlatMetrics(row,count);
            float start=row.x+4-Mathf.Clamp(scroll,0,metrics.MaxScroll);
            return new Rect(start+index*64*metrics.Scale,
                row.y+metrics.ClipHeight*.5f-36*metrics.Scale,58*metrics.Scale,72*metrics.Scale);
        }

        internal static int FlatInsertionAt(Rect row,int count,float x,float scroll)
        {
            var first=FlatCardRect(row,count,0,scroll);
            float stride=first.width*(64f/58f);
            return Mathf.Clamp(Mathf.FloorToInt((x-first.center.x)/stride)+1,0,count);
        }

        private float FlatScroll(int target,Rect row,int count)
        {
            flatScroll.TryGetValue(target,out float value);
            return Mathf.Clamp(value,0,FlatMetrics(row,count).MaxScroll);
        }

        private void SetFlatScroll(int target,Rect row,int count,float value)
        {
            flatScroll[target]=Mathf.Clamp(value,0,FlatMetrics(row,count).MaxScroll);
        }

        private void EnsureFlatCardVisible(int target,int index)
        {
            if(target<0||target>=cards.Count||index<0||index>=cards[target].Count||HudScale<=0)return;
            var row=FlatRowRect(Screen.width/HudScale,target);
            int count=cards[target].Count;
            float scroll=FlatScroll(target,row,count);
            var card=FlatCardRect(row,count,index,scroll);
            if(card.xMin<row.x+4)scroll-=row.x+4-card.xMin;
            else if(card.xMax>row.xMax-4)scroll+=card.xMax-(row.xMax-4);
            SetFlatScroll(target,row,count,scroll);
        }

        private void CancelFlatScroll()=>scrollDragLane=-1;

        private Rect FlatScrollTrack(Rect row)=>new(row.x+4,row.yMax-6,row.width-8,5);

        private Rect FlatScrollThumb(Rect row,int count,float scroll)
        {
            var metrics=FlatMetrics(row,count);
            var track=FlatScrollTrack(row);
            float thumb=Mathf.Clamp(track.width*track.width/Mathf.Max(1,metrics.Content),18,track.width);
            float x=track.x+(track.width-thumb)*Mathf.Clamp01(scroll/Mathf.Max(.01f,metrics.MaxScroll));
            return new Rect(x,track.y,thumb,track.height);
        }

        private void HandleFlatScroll(int target,Rect row,int count)
        {
            var metrics=FlatMetrics(row,count);
            if(metrics.MaxScroll<=0)return;
            var e=Event.current;
            Vector2 pointer=e.mousePosition;
            float scroll=FlatScroll(target,row,count);
            if(!DraggingCard&&e.type==EventType.ScrollWheel&&
                ((TryFlatCard(pointer,out int hovered,out _)&&hovered==target)||FlatScrollTrack(row).Contains(pointer)))
            {
                float delta=Mathf.Abs(e.delta.x)>Mathf.Abs(e.delta.y)?e.delta.x:e.delta.y;
                SetFlatScroll(target,row,count,scroll+delta*26);
                e.Use();return;
            }
            var track=FlatScrollTrack(row);
            var hit=new Rect(track.x,track.y-3,track.width,track.height+6);
            var thumb=FlatScrollThumb(row,count,scroll);
            if(!DraggingCard&&e.type==EventType.MouseDown&&e.button==0&&hit.Contains(pointer))
            {
                scrollDragLane=target;
                scrollGrab=thumb.Contains(pointer)?pointer.x-thumb.x:thumb.width*.5f;
                SetFlatScroll(target,row,count,(pointer.x-track.x-scrollGrab)*metrics.MaxScroll/
                    Mathf.Max(1,track.width-thumb.width));
                e.Use();return;
            }
            if(scrollDragLane==target&&e.type==EventType.MouseDrag)
            {
                SetFlatScroll(target,row,count,(pointer.x-track.x-scrollGrab)*metrics.MaxScroll/
                    Mathf.Max(1,track.width-thumb.width));
                e.Use();return;
            }
            if(scrollDragLane==target&&e.type==EventType.MouseUp&&e.button==0)
            {CancelFlatScroll();e.Use();return;}
            if(DraggingCard&&dragMoved&&CanEditLane(target)&&row.Contains(pointer)&&e.type==EventType.Repaint)
            {
                float edge=28;
                float direction=pointer.x<row.x+edge?-1:pointer.x>row.xMax-edge?1:0;
                if(direction!=0)SetFlatScroll(target,row,count,scroll+direction*230*Time.unscaledDeltaTime);
            }
        }

        private Vector2 FlatTestDrop(int target, int index)
        {
            Rect row = FlatRowRect(Screen.width / HudScale, target);
            int count = cards[target].Count;
            if (index <= 0) return new Vector2(row.xMin + 1, row.center.y);
            if (index >= count) return new Vector2(row.xMax - 1, row.center.y);
            float scroll=FlatScroll(target,row,count);
            return (FlatCardRect(row, count, index - 1,scroll).center + FlatCardRect(row, count, index,scroll).center) * .5f;
        }

        private bool TryFlatRow(Vector2 position, out int target, out Rect row)
        {
            if (showFlatCards)
            {
                float width = Screen.width / HudScale;
                for(int layer=0;layer<2;layer++)
                foreach(int i in sideLanes[layer==0?rowPanelFront:1-rowPanelFront])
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
                at=FlatInsertionAt(row,count,point.x,FlatScroll(target,row,count));
                return true;
            }
            target = at = -1;
            return false;
        }

        private bool TryFlatCard(Vector2 point, out int target, out int at)
        {
            if(showFlatCards)
            {
                float width=Screen.width/HudScale;
                for(int layer=0;layer<2;layer++)
                foreach(int candidate in sideLanes[layer==0?rowPanelFront:1-rowPanelFront])
                {
                    Rect row=FlatRowRect(width,candidate);
                    if(!row.Contains(point))continue;
                    int count=cards[candidate].Count;float scroll=FlatScroll(candidate,row,count);
                    if(point.y>row.y+FlatMetrics(row,count).ClipHeight)continue;
                    for(int i=0;i<count;i++)
                        if(FlatCardRect(row,count,i,scroll).Contains(point))
                        {target=candidate;at=i;return true;}
                }
            }
            target = at = -1;
            return false;
        }

        private bool OverFlatPanel(Vector2 position) =>
            showFlatCards && (FlatPanelRect(Screen.width / HudScale, 0).Contains(position) ||
                FlatPanelRect(Screen.width / HudScale, 1).Contains(position));

        private bool OverFlatControl(Vector2 position)
        {
            if (!showFlatCards) return false;
            if (TryFlatCard(position, out _, out _)) return true;
            float width=Screen.width/HudScale;
            for(int target=0;target<cards.Count;target++)
            {
                var strip=FlatRowRect(width,target);
                if(FlatMetrics(strip,cards[target].Count).MaxScroll<=0)continue;
                var track=FlatScrollTrack(strip);
                if(new Rect(track.x,track.y-3,track.width,track.height+6).Contains(position))return true;
            }
            return false;
        }

        private Rect FlatNewRowRect(float width, int side, bool before)
        {
            var entries = sideLanes[side];
            Rect edge = FlatRowRect(width, before ? entries[0] : entries[^1]);
            float scale=CardPanelScale(side);
            float y=before?edge.yMin-NewRowBand*scale:edge.yMin+FlatStride(side,Screen.height/HudScale)*scale;
            return new Rect(edge.x,y,edge.width,NewRowBand*scale);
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
            if (showFlatCards && !(lessonOpen && !CurrentLesson.Free) && OverFlatPanel(position))
            {
                float width = Screen.width / HudScale;
                for(int layer=0;layer<2;layer++)
                    for (int edge = 0; edge < 2; edge++)
                        if (FlatNewRowRect(width, layer==0?rowPanelFront:1-rowPanelFront, edge == 0).Contains(position))
                        {
                            row = new NewRowTarget(layer==0?rowPanelFront:1-rowPanelFront, edge == 0, true);
                            return true;
                        }
            }
            row = default;
            return false;
        }

        private readonly System.Collections.Generic.List<(Rect Place,Card Card,int Number,int Side,float Lift,SpellModel.CardTiming Timing)> leaningCards=new();
        private void DrawFlatCardView(float width, float left, float wide)
        {
            if (!showFlatCards) return;
            DrawRowPanels(width);

            if(flatLastSelectedLane!=lane||flatLastSelectedIndex!=selected)
            {
                flatLastSelectedLane=lane;flatLastSelectedIndex=selected;
                EnsureFlatCardVisible(lane,selected);
            }
            bool adding = DraggingCard && dragMoved && FindNewRow(Event.current.mousePosition, out _);
            for(int layer=0;layer<2;layer++)
            foreach(int target in sideLanes[layer==0?1-rowPanelFront:rowPanelFront])
            {
                int side = laneSides[target];
                if (LessonHidesSide(side, width)) continue;
                Rect panel = FlatPanelRect(width, side);
                Rect strip = FlatRowRect(width, target);
                Color tint = side == 0 ? new Color(.58f,.78f,.84f) : new Color(.93f,.68f,.36f);
                int index = sideLanes[side].IndexOf(target) + 1;
                int count = cards[target].Count;
                if(scrollDragLane==target||TryFlatRow(Event.current.mousePosition,out int scrollTarget,out _)&&scrollTarget==target)HandleFlatScroll(target,strip,count);
                float scroll=FlatScroll(target,strip,count);
                var metrics=FlatMetrics(strip,count);
                bool overflowing=metrics.MaxScroll>0;
                // Empty row backgrounds and labels are intentionally decorative.
                if (count == 0 && (CanEditSide(side) || !lessonOpen)) DrawEmptyRow(strip, side, tint);
                var clip=new Rect(strip.x,strip.y,strip.width,metrics.ClipHeight);
                Vector2 pointer=Event.current.mousePosition;
                int hovered=-1,firstVisible=-1,lastVisible=-1,scheduleTick=0;
                GUI.BeginGroup(clip);
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        var global=FlatCardRect(strip,count,i,scroll);
                        var card=cards[target][i];
                        int start=scheduleTick;
                        scheduleTick+=SpellModel.PauseTicks(card,ArenaSimulation.TickRate);
                        if (!clip.Overlaps(global))continue;
                        if(firstVisible<0)firstVisible=i;
                        lastVisible=i;
                        if(clip.Contains(pointer)&&global.Contains(pointer))hovered=i;
                        var r=new Rect(global.position-clip.position,global.size);
                        var outline=linkPickMode&&target!=lane&&laneSides[target]==laneSides[lane]&&CanEditLane(target)&&SpellFunctions.ContainsCreator(card)
                            ? Gold : FunctionRangeContains(target,i)?Gold:target == lane && i == selected ? Letter : Color.clear;
                        float lift=Ease(1000+target*200+i,hovered==i&&!CardViewerOpen);
                        var timing=SpellModel.TimingAt(card,start,Mathf.Max(0,renderedFrame),ArenaSimulation.TickRate,CardActionFlashTicks);
                        // The leaning card is painted after the group: a picture made inside it would be cut by the group.
                        if(lift>=.02f&&outline.a==0f&&!DraggingCard&&clip.xMin<=global.xMin&&clip.yMin<=global.yMin&&clip.xMax>=global.xMax&&clip.yMax>=global.yMax&&CardStageReady())
                        {leaningCards.Add((global,card,i+1,side,lift,timing));continue;}
                        DrawSpellCard(r, card, outline, i + 1, side, Mathf.Lerp(IdleEnergy,FullEnergy,lift));
                        DrawCardTiming(r,timing);
                    }
                }
                finally{GUI.EndGroup();}
                foreach(var (place,card,number,cardSide,lift,timing) in leaningCards)
                    DrawLeaningCard(3+cardSide,place,place.width,card,cardSide,lift,pointer,
                        face=>{DrawSpellCard(face,card,Color.clear,number,cardSide,Mathf.Lerp(IdleEnergy,FullEnergy,lift));DrawCardTiming(face,timing);});
                leaningCards.Clear();
                if(hovered>=0)NoteCardHover(1000+target*200+hovered,FlatCardRect(strip,count,hovered,scroll),cards[target][hovered],side);
                if(overflowing)
                {
                    Fill(FlatScrollTrack(strip),new Color(.15f,.10f,.06f,.88f));
                    Fill(FlatScrollThumb(strip,count,scroll),tint*.75f);
                    RequestHudTooltip(FlatScrollTrack(strip),"Прокрутить этот ряд");
                }
                var e = Event.current;
                if (!adding && DraggingCard && dragMoved && TryFlatInsertion(e.mousePosition, out int dest, out int at) &&
                    dest == target)
                {
                    var r = FlatCardRect(strip, Mathf.Max(1,count), Mathf.Min(Mathf.Max(0,count - 1), at),scroll);
                    float x = count == 0 ? strip.center.x : at == count ? r.xMax + 2 : r.x - 3;
                    x=Mathf.Clamp(x,clip.xMin+1,clip.xMax-3);
                    Fill(new Rect(x, Mathf.Max(r.y-1,clip.yMin),3,Mathf.Min(r.height+2,clip.height)), InvalidCreatorTarget(e.mousePosition) ? DropDanger : tint);
                }
            }
            if (DraggingCard && dragMoved) DrawFlatNewRows(width, Event.current.mousePosition);
        }

        /// <summary>A calm glass backing in the colour of the side, so its rows read as one group.</summary>
        private void DrawRowPanels(float width)
        {
            if (Event.current.type != EventType.Repaint) return;
            for (int layer = 0; layer < 2; layer++)
            {
                int side = layer == 0 ? 1 - rowPanelFront : rowPanelFront;
                if (LessonHidesSide(side, width)) continue;
                Color tint = side == 0 ? Blue : Gold;
                bool mine = CanEditSide(side);
                var r = FlatPanelRect(width, side);
                Panel(r, side == 0 ? new Color(.050f, .095f, .135f, .66f) : new Color(.150f, .090f, .045f, .66f), Dim(tint, mine ? .55f : .25f));
                string title = lessonOpen ? side == 0 ? "Твои ряды" : "Ряды соперника" : aiMode ? side == 0 ? "Твои ряды" : "Ряды ИИ" :
                    onlineMode ? side == OnlineLocalSide ? "Твои ряды" : "Ряды соперника" : side == 0 ? "Синие" : "Янтарные";
                float words = CarvedWidth(title, 15);
                var tab = new Rect(side == 0 ? r.x + 8f : r.xMax - words - 42f, r.y - (advancedHud ? 49f : 13f), words + 34f, 22f);     // above the row tools of the detailed interface
                Panel(tab, side == 0 ? new Color(.07f, .15f, .22f, .96f) : new Color(.24f, .14f, .06f, .96f), Dim(tint, .7f));
                DrawIcon(new Rect(tab.x + 4f, tab.y, 20f, tab.height), mine || !hotseatMode && !lessonOpen ? Icon.Vial : Icon.Lock, tint, 17f);
                Carved(new Rect(tab.x + 26f, tab.y, words + 6f, tab.height), title, 15, tint, TextAnchor.MiddleLeft);
            }
        }

        private void DrawEmptyRow(Rect strip, int side, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (hotseatMode && !CanEditSide(side))
            {
                Label(strip, "Пока пусто", 11, Dim(Muted, .8f), TextAnchor.MiddleCenter);
                return;
            }
            float tall = Mathf.Min(strip.height - 4f, 68f), wide = Mathf.Min(strip.width - 8f, 104f);
            var slot = new Rect(strip.center.x - wide * .5f, strip.center.y - tall * .5f, wide, tall);
            float pulse = DraggingCard && CanEditSide(side) ? .55f + .35f * Mathf.Sin(Time.unscaledTime * 5f) : .34f;
            Outline(slot, Dim(tint, pulse), 1.5f, 8f);
            DrawIcon(new Rect(slot.x, slot.y + tall * .06f, wide, tall * .5f), Icon.Plus, Dim(tint, pulse + .2f), Mathf.Min(26f, tall * .42f));
            Label(new Rect(slot.x, slot.y + tall * .54f, wide, tall * .34f), "Сюда карту", CardPanelFont(11, side), Dim(Letter, .7f), TextAnchor.MiddleCenter);
        }

        // A small gold strip is legible even when a long lane scales down.
        // Never dim the writing or replace the selected card border.
        private int CardActionFlashTicks => replayPlaying ? 6 : 0;
        private static readonly Color TimingGold = new(.99f,.89f,.52f);
        private static void DrawCardTiming(Rect r, SpellModel.CardTiming timing)
        {
            float inset = Mathf.Max(1f, r.width * .065f);
            float barHeight = Mathf.Max(2f, r.height * .065f);
            var track = new Rect(r.x + inset, r.yMax - barHeight - 1, r.width - 2 * inset, barHeight);
            if (timing.Phase == SpellModel.CardPhase.Action || timing.Phase == SpellModel.CardPhase.Waiting)
            {
                Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, Mathf.Max(2, barHeight * .65f)), TimingGold);
                Fill(track, new Color(.16f,.12f,.07f,.88f));
                if (timing.Progress > 0)
                    Fill(new Rect(track.x, track.y, track.width * timing.Progress, track.height), TimingGold);
            }
            else
                Fill(track, timing.Phase == SpellModel.CardPhase.Executed
                    ? new Color(.42f,.60f,.38f,.85f) : new Color(0f,0f,0f,.40f));
        }

        private void DrawFlatNewRows(float width, Vector2 pointer)
        {
            bool over = FindNewRow(pointer, out var target) && target.Flat;
            for (int side = 0; side < 2; side++)
            for (int edge = 0; edge < 2; edge++)
            {
                if (!CanEditSide(side) || lessonOpen && !CurrentLesson.Free) continue;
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
                    DrawSpellCard(preview, CarriedCard(), tint, 1, side);
                    Label(new Rect(r.center.x + 35, r.y - 4, 130, 25), "Новый ряд", 11, Parchment);
                }
            }
        }

        internal static Modifier DisplayModifier(Card value)=>
            value.Kind is CardKind.Split or CardKind.Compress
                ? value.Black is Modifier.AxisY or Modifier.AxisZ?value.Black:Modifier.AxisX
                : value.Kind==CardKind.Push&&value.Black==Modifier.AimAtVial?Modifier.AimAtVial:Modifier.None;
        internal static int DisplayModifierBadge(Card value)=>DisplayModifier(value) switch
        {
            Modifier.AxisX=>1,Modifier.AxisY=>2,Modifier.AxisZ=>3,Modifier.AimAtVial=>4,_=>0
        };

        internal static string ModifierLabel(Card value) => value.Kind switch
        {
            CardKind.Push => value.Black == Modifier.AimAtVial ? "В цель" : "По вектору",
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
            var world = TestTableDrop(target, .2f);
            bool worldReadOnly = !OverFlatPanel(world) &&
                !FindTableCard(world, out _, out _) && !FindInsertion(world, out _, out _) && !FindNewRow(world, out _);
            var trace = shadow;
            showFlatCards = false;
            bool hidden = !OverFlatPanel(third) && ReferenceEquals(trace, shadow);
            showFlatCards = true;
            return sharedCard && insertion && hidden && worldReadOnly &&
                ModifierLabel(new Card(CardKind.Push, Modifier.AimAtVial)) == "В цель";
        }
    }
}
