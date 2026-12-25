using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const float MinCardScale=.58f,MaxCardScale=6f;
        private const string CardLayoutPrefix="Order.RowLayout.v3.";
        private readonly float[] cardPanelScale={1,1};
        private readonly float[] cardPanelWidthScale={0,0};
        private readonly Vector2[] cardPanelShift={Vector2.zero,Vector2.zero};
        private int cardLayoutGesture,cardLayoutSide,rowPanelFront=1; // last moved side draws above others
        private Vector2 cardLayoutStartPointer,cardLayoutStartShift;
        private float cardLayoutStartScale,cardLayoutStartWidthScale,cardLayoutOriginalWidthScale;
        private Rect cardLayoutStartBounds;

        internal readonly struct CardLayoutPlacement
        {
            public readonly float Scale,WidthScale;
            public readonly Vector2 Translation;
            public CardLayoutPlacement(float scale,float widthScale,Vector2 translation){Scale=scale;WidthScale=widthScale;Translation=translation;}
            public Rect Rect(Rect original){var factors=new Vector2(WidthScale,Scale);return new Rect(Vector2.Scale(original.position,factors)+Translation,Vector2.Scale(original.size,factors));}
        }
        internal static Rect BaseCardPanelBounds(float width,float height,int side,int count=3,int longest=3)
        {
            var p=FlatSidePanel(width,height,side,count,longest);
            return new Rect(p.x,p.y-28,p.width,p.height+28);
        }
        internal static CardLayoutPlacement CardPanelPlacement(float width,float height,float scale,Vector2 shift,int side,int count=3,int longest=3,float widthScale=0)
        {
            Rect original=BaseCardPanelBounds(width,height,side,count,longest);
            float max=Mathf.Min(MaxCardScale,(height-271)/original.height);
            scale=Mathf.Clamp(scale,MinCardScale,Mathf.Max(MinCardScale,max));
            widthScale=Mathf.Clamp(widthScale>0?widthScale:scale,MinCardScale,(width-12)/original.width);
            Vector2 factors=new(widthScale,scale);
            Vector2 anchor=original.center;
            Vector2 translation=Vector2.Scale(anchor,Vector2.one-factors)+Vector2.Scale(shift,new Vector2(width,height));
            Rect r=new(Vector2.Scale(original.position,factors)+translation,Vector2.Scale(original.size,factors));
            translation.x+=Mathf.Clamp(r.xMin,6,width-6-r.width)-r.xMin;
            translation.y+=Mathf.Clamp(r.yMin,64,height-207-r.height)-r.yMin;
            return new CardLayoutPlacement(scale,widthScale,translation);
        }
        private CardLayoutPlacement CurrentCardPanelPlacement(int side)
        {
            float scale=Mathf.Max(.001f,HudScale);
            return CardPanelPlacement(Screen.width/scale,Screen.height/scale,cardPanelScale[side],cardPanelShift[side],side,sideLanes[side].Count,LongestRow(side),cardPanelWidthScale[side]);
        }
        private Rect CardPanelRect(Rect rect,int side)=>CurrentCardPanelPlacement(side).Rect(rect);
        private float CardPanelScale(int side)=>CurrentCardPanelPlacement(side).Scale;
        private int CardPanelFont(int size,int side)=>Mathf.Max(8,Mathf.RoundToInt(size*CardPanelScale(side)));
        private bool CardPanelButton(Rect rect,string text,Color fill,Color color,bool enabled)
        {
            Panel(rect,fill,color*.55f);
            Label(rect,text,13,color,TextAnchor.MiddleCenter,true);
            return enabled&&GUI.Button(rect,GUIContent.none,GUIStyle.none);
        }
        private void LoadCardPanelLayout()
        {
            for(int side=0;side<2;side++)
            {
                string key=CardLayoutPrefix+side+".";
                float scale=PlayerPrefs.GetFloat(key+"Scale",1f);
                float x=PlayerPrefs.GetFloat(key+"X",0f),y=PlayerPrefs.GetFloat(key+"Y",0f);
                float width=PlayerPrefs.GetFloat(key+"Width",0);
                cardPanelWidthScale[side]=float.IsNaN(width)||float.IsInfinity(width)?0:Mathf.Max(0,width);
                cardPanelScale[side]=float.IsNaN(scale)||float.IsInfinity(scale)?1f:Mathf.Clamp(scale,MinCardScale,MaxCardScale);
                cardPanelShift[side]=new Vector2(float.IsNaN(x)||float.IsInfinity(x)?0:Mathf.Clamp(x,-1,1),
                    float.IsNaN(y)||float.IsInfinity(y)?0:Mathf.Clamp(y,-1,1));
            }
            rowPanelFront=Mathf.Clamp(PlayerPrefs.GetInt(CardLayoutPrefix+"Front",1),0,1);
        }
        private void SaveCardPanelLayout()
        {
            if(!Application.isPlaying)return;
            for(int side=0;side<2;side++)
            {
                string key=CardLayoutPrefix+side+".";
                PlayerPrefs.SetFloat(key+"Scale",cardPanelScale[side]);
                PlayerPrefs.SetFloat(key+"Width",cardPanelWidthScale[side]);
                PlayerPrefs.SetFloat(key+"X",cardPanelShift[side].x);
                PlayerPrefs.SetFloat(key+"Y",cardPanelShift[side].y);
            }
            PlayerPrefs.SetInt(CardLayoutPrefix+"Front",rowPanelFront);PlayerPrefs.Save();
        }
        private static Rect BaseHandHeader(float left,float wide,float height)=>new(left,height-157,wide,44);
        private static Rect BaseHandShelf(float width,float height)=>new((width-750)*.5f,height-104,750,CardHeight);
        private static Rect BaseHandPage(Rect shelf)=>new(shelf.x-94,shelf.y+14,84,54);
        private (Rect Grip,Rect Resize,Rect Reset) RowHandleRects(float left,float wide,float height,int side)
        {
            var p=FlatSidePanel(left*2+wide,height,side,sideLanes[side].Count,LongestRow(side));
            var header=CardPanelRect(new Rect(p.x+4,p.y-25,90,24),side);
            header.width=Mathf.Min(100,90*CardPanelScale(side));
            // A selected card's inspector always wins. Keep all controls together,
            // immediately beside the panel, if its original handle overlaps it.
            if(SelectedCard)
            {
                var inspector=AimControlsRect(left);
                if(header.Overlaps(inspector))header.x=Mathf.Min(left*2+wide-6-header.width,inspector.xMax+4);
            }
            float one=header.width/3f,gap=Mathf.Min(4,one*.1f);
            return (new Rect(header.x,header.y,one-gap,header.height),
                new Rect(header.x+2*one,header.y,one-gap,header.height),
                new Rect(header.x+one,header.y,one-gap,header.height));
        }
        private bool OverHandControl(Vector2 point,float width,float left,float wide,float height)
        {
            if(BaseHandHeader(left,wide,height).Contains(point))return true;
            var shelf=BaseHandShelf(width,height);
            if(BaseHandPage(shelf).Contains(point))return true;
            for(int i=palettePage*BasePaletteCount;i<Mathf.Min(Shelf.Length,(palettePage+1)*BasePaletteCount);i++)
                if(ShelfButton(shelf,PaletteOrder[i]).Contains(point))return true;
            return false;
        }
        private bool OverRowHandles(Vector2 point,float left,float wide,float height)
        {
            if(!showFlatCards)return false;
            for(int side=0;side<2;side++)
            {
                var h=RowHandleRects(left,wide,height,side);
                if(h.Grip.Contains(point)||h.Resize.Contains(point)||h.Reset.Contains(point))return true;
            }
            return false;
        }
        private bool OverCardUI(Vector2 point,float width,float left,float wide,float height)=>
            OverOnlineAiInvite(point,width)||OverFlatControl(point)||OverRowHandles(point,left,wide,height)||OverHandControl(point,width,left,wide,height)||
            ReplayBarRect(left,wide,height).Contains(point)||OverLoopFlags(point,left,wide,height);
        private void CancelCardLayout(bool restore)
        {
            if(cardLayoutGesture==0)return;
            if(restore){cardPanelScale[cardLayoutSide]=cardLayoutStartScale;cardPanelWidthScale[cardLayoutSide]=cardLayoutOriginalWidthScale;cardPanelShift[cardLayoutSide]=cardLayoutStartShift;}
            cardLayoutGesture=0;
        }
        private void HandleCardLayoutGesture(float width,float height,float left,float wide)
        {
            if(!showFlatCards){CancelCardLayout(true);return;}
            var e=Event.current;
            if(cardLayoutGesture!=0)
            {
                if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
                {CancelCardLayout(true);e.Use();return;}
                if(e.type==EventType.MouseDrag)
                {
                    int side=cardLayoutSide,count=sideLanes[side].Count;
                    Vector2 delta=e.mousePosition-cardLayoutStartPointer;
                    var baseRect=BaseCardPanelBounds(width,height,side,count,LongestRow(side));
                    float nextScale=cardLayoutStartScale,nextWidth=cardLayoutStartWidthScale;
                    Vector2 desired=cardLayoutStartBounds.position;
                    if(cardLayoutGesture==1)desired+=delta;
                    else
                    {
                        // Resize from the right upper handle; keep the base top-left stable.
                        nextScale=Mathf.Clamp(cardLayoutStartScale+delta.y/Mathf.Max(1,baseRect.height),MinCardScale,MaxCardScale);
                        nextWidth=Mathf.Clamp(cardLayoutStartWidthScale+delta.x/Mathf.Max(1,baseRect.width),MinCardScale,(width-12)/baseRect.width);
                        nextScale=CardPanelPlacement(width,height,nextScale,Vector2.zero,side,count,LongestRow(side),nextWidth).Scale;
                    }
                    Vector2 factors=new(nextWidth,nextScale);
                    Vector2 shift=desired-Vector2.Scale(baseRect.position,factors)-Vector2.Scale(baseRect.center,Vector2.one-factors);
                    var clamped=CardPanelPlacement(width,height,nextScale,new Vector2(shift.x/width,shift.y/height),side,count,LongestRow(side),nextWidth);
                    shift=clamped.Translation-Vector2.Scale(baseRect.center,Vector2.one-new Vector2(clamped.WidthScale,clamped.Scale));
                    cardPanelWidthScale[side]=clamped.WidthScale;cardPanelScale[side]=clamped.Scale;cardPanelShift[side]=new Vector2(shift.x/width,shift.y/height);
                    e.Use();return;
                }
                if(e.type==EventType.MouseUp&&e.button==0)
                {CancelCardLayout(false);SaveCardPanelLayout();e.Use();return;}
            }
            if(cardLayoutGesture!=0||DraggingCard||gizmoDragging||scalarDragging||e.type!=EventType.MouseDown||e.button!=0)return;
            for(int layer=0;layer<2;layer++)
            {
                int side=layer==0?rowPanelFront:1-rowPanelFront;
                var h=RowHandleRects(left,wide,height,side);
                if(h.Reset.Contains(e.mousePosition))
                {
                    cardPanelScale[side]=1;cardPanelWidthScale[side]=0;cardPanelShift[side]=Vector2.zero;rowPanelFront=side;
                    SaveCardPanelLayout();e.Use();return;
                }
                if(!h.Grip.Contains(e.mousePosition)&&!h.Resize.Contains(e.mousePosition))continue;
                var place=CurrentCardPanelPlacement(side);
                rowPanelFront=cardLayoutSide=side;
                cardLayoutGesture=h.Grip.Contains(e.mousePosition)?1:2;
                cardLayoutStartScale=place.Scale;cardLayoutStartWidthScale=place.WidthScale;cardLayoutOriginalWidthScale=cardPanelWidthScale[side];cardLayoutStartShift=cardPanelShift[side];
                cardLayoutStartBounds=place.Rect(BaseCardPanelBounds(width,height,side,sideLanes[side].Count,LongestRow(side)));
                cardLayoutStartPointer=e.mousePosition;mouseOrbit=false;bodyClickPending=false;e.Use();return;
            }
        }
        private void DrawCardLayoutHandles(float left,float wide,float height)
        {
            if(!showFlatCards)return;
            for(int layer=0;layer<2;layer++)
            {
                int side=layer==0?1-rowPanelFront:rowPanelFront;
                var h=RowHandleRects(left,wide,height,side);Color tint=side==0?Blue:Gold;
                Panel(h.Grip,Tile,tint);Label(h.Grip,"⠿",CardPanelFont(16,side),tint,TextAnchor.MiddleCenter,true);
                Panel(h.Resize,Tile,tint);Label(h.Resize,"◢",CardPanelFont(12,side),tint,TextAnchor.MiddleCenter,true);
                Panel(h.Reset,Tile,tint);Label(h.Reset,"↺",CardPanelFont(13,side),tint,TextAnchor.MiddleCenter,true);
                string name=side==0?"синих":"янтарных";
                RequestHudTooltip(h.Grip,"Переместить ряды "+name);
                RequestHudTooltip(h.Resize,"Размер: в стороны — ширина, вверх/вниз — высота · "+name);
                RequestHudTooltip(h.Reset,"Вернуть положение рядов "+name);
            }
        }
        internal bool VerifyRowsOnlyLayout()
        {
            float scale=Mathf.Max(.001f,HudScale),width=Screen.width/scale,height=Screen.height/scale;
            float left=HudHorizontalMargin(width),wide=width-2*left;
            var priorScale=(float[])cardPanelScale.Clone();var priorShift=(Vector2[])cardPanelShift.Clone();
            for(int side=0;side<2;side++){cardPanelScale[side]=1;cardPanelShift[side]=Vector2.zero;}
            Rect first=FlatRowRect(width,sideLanes[0][0]),second=FlatRowRect(width,sideLanes[1][0]);
            Rect fixedReplay=ReplayBarRect(left,wide,height),header=BaseHandHeader(left,wide,height),shelf=BaseHandShelf(width,height);
            var fixedPoint=ShelfButton(shelf,0).center;
            var handles=RowHandleRects(left,wide,height,0);
            bool compactHandles=handles.Resize.xMax-handles.Grip.xMin<100&&handles.Grip.yMax<=first.yMin;
            cardPanelScale[0]=.76f;cardPanelShift[0]=new Vector2(.03f,-.12f);
            Rect placed=FlatRowRect(width,sideLanes[0][0]);
            bool valid=compactHandles&&first!=placed&&second==FlatRowRect(width,sideLanes[1][0])&&placed.width<first.width;
            cardPanelScale[1]=.8f;cardPanelShift[1]=new Vector2(-.03f,-.11f);
            Rect placedRight=FlatRowRect(width,sideLanes[1][0]);
            valid &= placed==FlatRowRect(width,sideLanes[0][0])&&second!=placedRight&&placedRight.width<second.width&&
                fixedReplay==ReplayBarRect(left,wide,height)&&header==BaseHandHeader(left,wide,height)&&shelf==BaseHandShelf(width,height)&&
                OverHandControl(fixedPoint,width,left,wide,height)&&placed.yMax<fixedReplay.yMin&&placedRight.yMax<fixedReplay.yMin;
            for(int side=0;side<2;side++){cardPanelScale[side]=priorScale[side];cardPanelShift[side]=priorShift[side];}
            return valid;
        }
    }
}
