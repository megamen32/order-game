using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private Card? functionClipboard;
        private bool functionRangeOpen,functionTextFocused;
        private int functionRangeLane=-1,functionFrom,functionTo,functionEditLane=-1,functionEditIndex=-1;
        private string functionName="Функция",functionEditName="";
        private const string FunctionNameField="OrderFunctionName",FunctionEditField="OrderFunctionEdit";

        private bool ValidateProposedRows(int target,IReadOnlyList<Card> replacement,int target2=-1,IReadOnlyList<Card> replacement2=null)
        {
            if(!CanEditLane(target)||target2>=0&&!CanEditLane(target2))return false;
            int total=0;
            var proposed=randomHandMode?new List<Lane>(cards.Count):null;
            for(int row=0;row<cards.Count;row++)
            {
                var list=row==target?replacement:row==target2?replacement2:cards[row];
                if(list==null||!SpellFunctions.TryExpand(list,out var expanded)||
                    !SpellFunctions.ValidRow(list)||(total+=expanded.Length)>SpellFunctions.MaxExpandedLayout)
                {
                    rejectedMessage="Лимит композиции или один исходный объект";rejectedUntil=Time.unscaledTime+2;
                    return false;
                }
                foreach(var item in expanded)
                {
                    if(!SpellModel.ValidWaveCenter(new SpellContext(laneSides[row]==0?-1:1,laneSlots[row]),item))
                    {rejectedMessage="Точка волны должна быть на своей половине";rejectedUntil=Time.unscaledTime+2;return false;}
                    if(item.Kind==CardKind.Link&&item.LinkSlot==laneSlots[row])
                    {rejectedMessage="Нельзя связать объект с собой";rejectedUntil=Time.unscaledTime+2;return false;}
                }
                proposed?.Add(new Lane(laneSides[row]==0?-1:1,laneSlots[row],list));
            }
            // Only our authenticated hand is known or editable during online
            // planning. Local games still validate both complete inventories.
            if(randomHandMode&&(onlineMode?!CanUseScenarioCards(OnlineLocalSide,proposed):
                !CanUseScenarioCards(0,proposed)||!CanUseScenarioCards(1,proposed)))
            {RejectHandDrop();return false;}
            return true;
        }

        private bool ReplaceFunctionRange(int target,int from,int count,IReadOnlyList<Card> values,int newSelection)
        {
            if(!CanEditLane(target)||from<0||count<0||from+count>cards[target].Count)return false;
            var next=new List<Card>(cards[target]);next.RemoveRange(from,count);next.InsertRange(from,values);
            if(!ValidateProposedRows(target,next))return false;
            int tick=CaptureParameterTick();
            cards[target].Clear();cards[target].AddRange(next);
            lane=target;selected=newSelection;selectedFromFragment=false;
            Refresh();PreservePreviewTick(tick);
            ResetParameterEditor();functionEditLane=-1;clearMenuFocus=true;
            return true;
        }
        private bool CollapseFunction(int target,int from,int to,string name)
        {
            if(!CanEditLane(target)||from<0||to<from||to>=cards[target].Count)return false;
            if(!SpellFunctions.TryMake(name,cards[target].GetRange(from,to-from+1),1,out var function))
            {rejectedMessage="Имя, глубина или количество карт недопустимы";rejectedUntil=Time.unscaledTime+2;return false;}
            if(!ReplaceFunctionRange(target,from,to-from+1,new[]{function},from))return false;
            functionClipboard=function;CancelFunctionRange();return true;
        }
        private bool EditFunction(string name,int repeat)
        {
            if(!SelectedCard||cards[lane][selected].Function==null)return false;
            var current=cards[lane][selected];
            if(!SpellFunctions.TryMake(name,current.Function.Body,repeat,out var replacement))return false;
            if(current.Equals(replacement))return true;
            return ReplaceFunctionRange(lane,selected,1,new[]{replacement},selected);
        }
        private bool ExpandFunctionForEditing(bool keepRepeat)
        {
            if(!SelectedCard||cards[lane][selected].Function==null)return false;
            var card=cards[lane][selected];
            var body=keepRepeat?SpellFunctions.Expand(new[]{card}):card.Function.Body.ToArray();
            return ReplaceFunctionRange(lane,selected,1,body,body.Length>0?selected:-1);
        }
        private void CancelFunctionRange()
        {functionRangeOpen=false;functionRangeLane=-1;functionTextFocused=false;clearMenuFocus=true;}
        private bool FunctionRangeContains(int row,int index)=>functionRangeOpen&&row==functionRangeLane&&index>=functionFrom&&index<=functionTo;

        private Rect FunctionStrip(float left)=>SelectedCard?new Rect(AimControlsRect(left).x,AimControlsRect(left).yMax+5,208,34):new Rect(left,91,208,34);
        private Rect FunctionPopup(float left)
        {var strip=FunctionStrip(left);return new Rect(strip.x,strip.yMax+4,208,156);}
        private bool FunctionToolsVisible=>advancedHud&&cast==null&&CanEditLane(lane)&&(cards[lane].Count>0||functionClipboard.HasValue);
        private bool OverFunctionControls(Vector2 point,float left)=>FunctionToolsVisible&&
            (FunctionStrip(left).Contains(point)||functionRangeOpen&&FunctionPopup(left).Contains(point));

        private void DrawFunctionTools(float left)
        {
            if(!functionRangeOpen&&(!SelectedCard||cards[lane][selected].Kind!=CardKind.Function))functionTextFocused=false;
            if(!FunctionToolsVisible){if(functionRangeOpen)CancelFunctionRange();return;}
            if(functionRangeOpen&&(lane!=functionRangeLane||!CanEditLane(functionRangeLane)))CancelFunctionRange();
            var strip=FunctionStrip(left);
            if(Button(new Rect(strip.x,strip.y,102,31),functionRangeOpen?"Отмена":"ƒ Свернуть",
                functionRangeOpen?new Color(.35f,.25f,.12f):Tile,Parchment,cards[lane].Count>0))
            {
                if(functionRangeOpen)CancelFunctionRange();
                else
                {
                    functionRangeOpen=true;functionRangeLane=lane;
                    functionFrom=0;functionTo=cards[lane].Count-1;functionName="Функция";
                }
            }
            if(Button(new Rect(strip.x+106,strip.y,102,31),"ƒ Вставить",Tile,
                functionClipboard.HasValue?Parchment:Muted,functionClipboard.HasValue))
            {
                var copy=functionClipboard.Value;
                int index=selected>=0?selected+1:cards[lane].Count;
                InsertPaletteAt(lane,index,copy);
            }
            if(functionClipboard.HasValue)RequestHudTooltip(new Rect(strip.x+106,strip.y,102,31),
                "Вставить копию "+functionClipboard.Value.Function.Name);
            if(!functionRangeOpen)return;
            var popup=FunctionPopup(left);
            Panel(popup,new Color(.13f,.094f,.063f,.97f),new Color(.41f,.29f,.16f));
            Label(new Rect(popup.x+6,popup.y+3,196,21),"Выделить диапазон",12,Parchment,TextAnchor.MiddleCenter,true);
            void Pick(int y,string text,ref int value,int min,int max)
            {
                Label(new Rect(popup.x+8,popup.y+y,70,24),text,11,Parchment);
                if(Button(new Rect(popup.x+80,popup.y+y,30,24),"−",Tile,Parchment,value>min))value--;
                Label(new Rect(popup.x+112,popup.y+y,48,24),(value+1).ToString(),12,Parchment,TextAnchor.MiddleCenter);
                if(Button(new Rect(popup.x+163,popup.y+y,30,24),"+",Tile,Parchment,value<max))value++;
            }
            int maximum=cards[lane].Count-1;
            functionFrom=Mathf.Clamp(functionFrom,0,maximum);functionTo=Mathf.Clamp(functionTo,functionFrom,maximum);
            Pick(28,"Начало",ref functionFrom,0,functionTo);
            Pick(54,"Конец",ref functionTo,functionFrom,maximum);
            GUI.SetNextControlName(FunctionNameField);
            functionName=TextBox(new Rect(popup.x+8,popup.y+82,192,25),functionName,SpellFunctions.MaxName);
            functionTextFocused=GUI.GetNameOfFocusedControl()==FunctionNameField;
            if(Button(new Rect(popup.x+8,popup.y+115,192,31),"Свернуть в функцию",Tile,Parchment,true))
                CollapseFunction(lane,functionFrom,functionTo,functionName);
        }

        private void DrawFunctionInspector(Rect r,Card card)
        {
            ResetParameterEditor();
            if(functionEditLane!=lane||functionEditIndex!=selected)
            {functionEditLane=lane;functionEditIndex=selected;functionEditName=card.Function.Name;}
            Panel(r,new Color(.13f,.094f,.063f,.93f),new Color(.41f,.29f,.16f));
            DrawInspectorHandle(r);
            Label(new Rect(r.x+25,r.y+3,158,23),"ƒ Именованная функция",12,Parchment,TextAnchor.MiddleCenter,true);
            GUI.SetNextControlName(FunctionEditField);
            functionEditName=TextBox(new Rect(r.x+7,r.y+29,151,25),functionEditName,SpellFunctions.MaxName);
            if(Button(new Rect(r.x+162,r.y+29,38,25),"✓",Tile,Parchment,!string.IsNullOrWhiteSpace(functionEditName)))
                EditFunction(functionEditName,card.Function.Repeat);
            functionTextFocused=GUI.GetNameOfFocusedControl()==FunctionEditField;
            Label(new Rect(r.x+7,r.y+58,84,26),"Повторы",12,Parchment);
            int repeat=card.Function.Repeat;
            if(Button(new Rect(r.x+91,r.y+58,28,26),"−",Tile,Parchment,repeat>0))
                EditFunction(card.Function.Name,repeat-1);
            Label(new Rect(r.x+122,r.y+58,37,26),repeat.ToString(),13,Parchment,TextAnchor.MiddleCenter,true);
            if(Button(new Rect(r.x+167,r.y+58,33,26),"+",Tile,Parchment,repeat<SpellFunctions.MaxRepeat))
                EditFunction(card.Function.Name,repeat+1);
            int expanded=SpellFunctions.Expand(new[]{card}).Length;
            Label(new Rect(r.x+7,r.y+89,193,22),$"{card.Function.Body.Count} в теле · {expanded} действий",10,Muted,TextAnchor.MiddleCenter);
            if(Button(new Rect(r.x+7,r.y+114,93,28),"Копировать",Tile,Parchment,true))
                functionClipboard=card;
            if(Button(new Rect(r.x+106,r.y+114,94,28),"Тело ×1",Tile,Parchment,true))
                ExpandFunctionForEditing(false);
            if(Button(new Rect(r.x+7,r.y+145,193,26),"Развернуть повторы",Tile,Parchment,true))
                ExpandFunctionForEditing(true);
        }

        internal bool VerifyFunctionHand()
        {
            var original=Lanes();StartHotseat(randomHand:true);
            int target=sideLanes[0][0],stock=AvailableCardCount(0,CardKind.Push);
            bool valid=stock>0&&InsertAt(target,0,new Card(CardKind.Push));
            valid &= CollapseFunction(target,0,0,"Толчок")&&AvailableCardCount(0,CardKind.Push)==stock-1;
            valid &= !EditFunction("Толчок",stock+1)&&AvailableCardCount(0,CardKind.Push)==stock-1;
            valid &= EditFunction("Толчок",stock)&&AvailableCardCount(0,CardKind.Push)==0;
            valid &= !InsertAt(target,1,functionClipboard.Value);
            EndLocalTurn();
            valid &= !CanEditLane(target)&&!EditFunction("Нельзя",0);
            ReturnToSandbox();
            return valid&&SameLanes(original,Lanes());
        }

        internal bool VerifyFunctionEditor()
        {
            int target=sideLanes[0][0];
            var original=cards[target].ToArray();cards[target].Clear();
            var initial=new[]{new Card(CardKind.CreateCube),new Card(CardKind.Pause,strength:.25f),new Card(CardKind.Spin)};
            cards[target].AddRange(initial);lane=target;selected=1;Refresh();
            bool valid=CollapseFunction(target,1,2,"Фрагмент")&&cards[target].Count==2&&
                SpellFunctions.Expand(cards[target]).SequenceEqual(initial);
            valid &= EditFunction("Фрагмент",2)&&SpellFunctions.Expand(cards[target]).Length==5&&
                SpellModel.ScheduledEndTick(cards[target],120)==60;
            valid &= ExpandFunctionForEditing(true)&&cards[target].Count==5;
            // A function containing a creator cannot be repeated twice or inserted
            // in a row that already has a creator.
            valid &= CollapseFunction(target,0,1,"Старт")&&!EditFunction("Старт",2);
            cards[target].Clear();cards[target].AddRange(original);selected=-1;Refresh();
            return valid;
        }
    }
}
