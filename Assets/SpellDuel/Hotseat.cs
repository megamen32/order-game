using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    internal readonly struct LocalTurn
    {
        internal const float Duration = 60f;
        internal readonly int Side, Number;
        internal readonly float Remaining;
        internal LocalTurn(int side,int number,float remaining)
        {Side=side;Number=number;Remaining=remaining;}
        internal static LocalTurn Start => new(0,1,Duration);
        internal LocalTurn Next() => new(1-Side,Number+1,Duration);
        internal bool CanEdit(int side) => side==Side;
        internal LocalTurn Advance(float seconds) =>
            seconds<=0 || float.IsNaN(seconds) ? this : seconds>=Remaining ? Next() :
            new LocalTurn(Side,Number,Remaining-seconds);
    }

    internal static class CardHandRules
    {
        internal static bool FitsStock(IEnumerable<Lane> own,int[] stock)
        {
            if(stock==null)return true;
            var remaining=(int[])stock.Clone();
            foreach(var lane in own)
            {
                if(!SpellFunctions.TryExpand(lane.Whites,out var leaves))return false;
                foreach(var leaf in leaves)
                {
                    int kind=(int)leaf.Kind;
                    if(leaf.Kind==CardKind.Function||kind<0||kind>=remaining.Length||--remaining[kind]<0)return false;
                }
            }
            return true;
        }
    }

    internal sealed partial class DuelPrototype
    {
        private bool hotseatMode;
        private bool randomHandMode;
        private int[][] dealtHands;
        private System.Random handRandom;
        private const int StartingHandSize = 7;

        internal static int[] DealStartingHand(System.Random random)
        {
            var dealt = new int[System.Enum.GetValues(typeof(CardKind)).Length];
            // Two creators allow an offense and a defense, plus a push and a pause.
            dealt[(int)(random.Next(2)==0?CardKind.CreateCube:CardKind.CreateSphere)]++;
            dealt[(int)(random.Next(2)==0?CardKind.CreateCube:CardKind.CreateSphere)]++;
            dealt[(int)CardKind.Push]++;
            dealt[(int)CardKind.Pause]++;
            for(int i=4;i<StartingHandSize;i++)
                dealt[(int)Shelf[random.Next(2,Shelf.Length)]]++;
            return dealt;
        }

        private int AvailableCardCount(int side, CardKind kind)
        {
            if(!randomHandMode) return int.MaxValue;
            if(kind==CardKind.Function||dealtHands==null||side<0||side>=dealtHands.Length||dealtHands[side]==null)return 0;
            int remaining=dealtHands[side][(int)kind];
            foreach(int target in sideLanes[side])
                foreach(var card in SpellFunctions.Expand(cards[target]))
                    if(card.Kind==kind) remaining--;
            return Mathf.Max(0,remaining);
        }

        private bool CanSpendCard(int side, CardKind kind, int count=1) =>
            !randomHandMode || AvailableCardCount(side,kind)>=count;

        private bool CanSpendCard(int side,Card card)
        {
            if(!randomHandMode)return true;
            if(!SpellFunctions.TryExpand(new[]{card},out var leaves))return false;
            foreach(var kind in Shelf)
            {
                int count=0;foreach(var leaf in leaves)if(leaf.Kind==kind)count++;
                if(!CanSpendCard(side,kind,count))return false;
            }
            return true;
        }

        // Candidate replacement (AI or submitted online rows) is checked against
        // the TOTAL stock, not against the stock left after the existing layout.
        private bool CanUseScenarioCards(int side,IEnumerable<Lane> lanes)
        {
            if(!randomHandMode)return true;
            if(dealtHands==null||side<0||side>=dealtHands.Length||dealtHands[side]==null)return false;
            return CardHandRules.FitsStock(System.Linq.Enumerable.Where(lanes,l=>l.Side==(side==0?-1:1)),dealtHands[side]);
        }

        private int HandRemaining(int side)
        {
            int remaining=0;
            foreach(var kind in Shelf) remaining+=AvailableCardCount(side,kind);
            return remaining;
        }

        private void RejectHandDrop()
        {
            rejectedMessage="Нет такой карты в руке";
            rejectedUntil=Time.unscaledTime+1.6f;
        }

        private LocalTurn localTurn;
        private float turnBannerUntil;
        private const float TurnBannerDuration=1.5f;
        private void AnnounceLocalTurn() => turnBannerUntil=Time.unscaledTime+TurnBannerDuration;
        internal static bool TurnBannerVisible(float now,float until) => now<until;
        private string ActiveSideName() => onlineMode ? (OnlineOwnTurn?"Собери заклинание":"Твои ряды отправлены") : aiMode ? localTurn.Side==0?"Твой ход":"Ход ИИ" :
            localTurn.Side==0?"Ход синих":"Ход янтарных";
        private void DrawTurnIndicator(float width)
        {
            var color=localTurn.Side==0?Blue:Gold;
            var pill=new Rect(width*.5f-112,29,224,34);
            if(onlineMode&&onlineState?.status=="waiting"&&!onlineLost)
            {
                if(Button(pill,TurnLabel()+" · копировать",new Color(.10f,.075f,.052f,.97f),color,true))
                    CopyOnlineRoomCode();
            }
            else
            {
                DrawStatusPill(width,Icon.Clock,TurnLabel(),color);
                if(!onlineMode&&!TurnBannerVisible(Time.unscaledTime,turnBannerUntil))DrawForecast(width,68);
            }
            float noticeY=DrawOnlineAiInvite(width);
            if(onlineMode&&!string.IsNullOrEmpty(onlineNotice))
            {
                var notice=new Rect(width*.5f-176,noticeY,352,26);
                Panel(notice,new Color(.12f,.07f,.04f,.95f),Muted);
                Label(notice,onlineNotice,12,Parchment,TextAnchor.MiddleCenter);
                return;
            }
            if(onlineMode&&onlineState?.status!="planning")return;
            if(!TurnBannerVisible(Time.unscaledTime,turnBannerUntil))return;
            var banner=new Rect(width*.5f-165,106,330,67);
            Window(banner,color);
            Label(new Rect(banner.x+7,banner.y+5,banner.width-14,36),ActiveSideName(),24,color,TextAnchor.MiddleCenter,true);
            Label(new Rect(banner.x+7,banner.y+40,banner.width-14,20),$"Ход {localTurn.Number} · 60 секунд",
                12,Parchment,TextAnchor.MiddleCenter);
        }
        private SandboxPresets.Scenario sandboxBeforeHotseat;
        private string turnToken;
        private bool CanEditSide(int side) => side>=0 && side<2 && (lessonOpen ? side==0 : onlineMode ? OnlineCanEdit(side) : !hotseatMode || localTurn.CanEdit(side) && !(aiMode && side==1));
        private bool CanEditLane(int target) => target>=0 && target<cards.Count && CanEditSide(laneSides[target]);

        private bool OpponentPanelDrop(Vector2 pointer)
        {
            if (!hotseatMode || !showFlatCards) return false;
            return FlatPanelRect(Screen.width / HudScale, 1-localTurn.Side).Contains(pointer);
        }

        private string TurnLabel()
        {
            if(onlineMode)return OnlineTurnLabel();
            int remaining=Mathf.Clamp(Mathf.CeilToInt(localTurn.Remaining),0,60);
            return $"{ActiveSideName()} · {remaining/60:00}:{remaining%60:00}";
        }

        private void StartHotseat(bool artificial = false, bool randomHand = false, bool externalAi = false)
        {
            if (hotseatMode || lessonOpen) return;
            SaveLastSession();
            // The live lists will be replaced; take a deep immutable copy first.
            var snapshot=Lanes();
            var copy=new Lane[snapshot.Length];
            for(int i=0;i<copy.Length;i++)
                copy[i]=new Lane(snapshot[i].Side,snapshot[i].Slot,
                    System.Linq.Enumerable.ToArray(snapshot[i].Whites));
            var previous=CurrentScenario("Песочница");
            sandboxBeforeHotseat=new SandboxPresets.Scenario(previous.Title,copy,previous.Tick);
            hotseatMode=true;
            aiMode=artificial;
            builtinAi=artificial&&!externalAi;
            randomHandMode=randomHand;
            matchArchiveSeed=randomHandMode?Guid.NewGuid().GetHashCode():0;
            handRandom=randomHandMode?new System.Random(matchArchiveSeed):null;
            dealtHands=randomHandMode?new[]{DealStartingHand(handRandom),DealStartingHand(handRandom)}:null;
            localTurn=LocalTurn.Start;
            AnnounceLocalTurn();
            turnToken=Guid.NewGuid().ToString("N");
            loadingPreset=true;
            try
            {
                ApplySavedRows(new[]{new Lane(-1,0,Array.Empty<Card>()), new Lane(1,0,Array.Empty<Card>())});
                Refresh();
                PreservePreviewTick(0);
                UpdateReplayFrame();
            }
            finally{loadingPreset=false;}
            BeginMatchArchive();
            resumeAfterMenu=false;
            ClosePauseMenu();
            PublishAiTurn();
        }

        private void ReturnToSandbox()
        {
            if (!hotseatMode || sandboxBeforeHotseat==null) return;
            var saved=sandboxBeforeHotseat;
            if(onlineMode)StopOnlineSession();
            EndAiExchange();
            aiMode=false;
            hotseatMode=false;
            randomHandMode=false;
            dealtHands=null;
            handRandom=null;
            turnToken=null;
            sandboxBeforeHotseat=null;
            loadingPreset=true;
            try
            {
                ApplySavedRows(saved.Lanes);
                Refresh();
                PreservePreviewTick(saved.Tick);
                UpdateReplayFrame();
            }
            finally{loadingPreset=false;}
            resumeAfterMenu=false;
            ClosePauseMenu();
        }

        private void TickLocalTurn(float delta)
        {
            if (onlineMode || !hotseatMode || MenuIsOpen || !Application.isFocused) return;
            if(builtinAi?PollBuiltinAi():PollAiResponse())return;
            LocalTurn advanced=localTurn.Advance(delta);
            if(advanced.Number!=localTurn.Number) HandoffTurn(advanced);
            else localTurn=advanced;
        }

        private void EndLocalTurn()
        {
            if(hotseatMode)HandoffTurn(localTurn.Next());
        }

        private void HandoffTurn(LocalTurn next)
        {
            ReleasePushPlanningForSubmission();
            CancelCardDrag();
            CancelFlatScroll();
            CancelParameterDrag();
            ResetParameterEditor();
            bodyClickPending=false;
            clearMenuFocus=true;
            functionClipboard=null;CancelFunctionRange();
            CaptureMatchArchiveTurn();
            localTurn=next;
            editHistory.Reset(Lanes());
            AnnounceLocalTurn();
            if(randomHandMode&&next.Number>2)
                dealtHands[next.Side][(int)Shelf[handRandom.Next(Shelf.Length)]]++;
            turnToken=Guid.NewGuid().ToString("N");
            SelectLane(sideLanes[localTurn.Side][0]);
            lazyPreview=true;
            SeekReplay(CurrentReplay==null?0:DisplayedReplayTime(replaySeconds,CurrentReplay));
            PublishAiTurn();
        }

        internal bool VerifyRandomHands()
        {
            var original=Lanes();
            StartHotseat(randomHand:true);
            int blue=sideLanes[0][0],amber=sideLanes[1][0];
            bool valid=HandRemaining(0)==7&&HandRemaining(1)==7&&randomHandMode&&
                AvailableCardCount(0,CardKind.CreateCube)+AvailableCardCount(0,CardKind.CreateSphere)>=1;
            var kind=AvailableCardCount(0,CardKind.CreateCube)>0?CardKind.CreateCube:CardKind.CreateSphere;
            var card=new Card(kind);
            int stock=AvailableCardCount(0,kind);
            valid &= InsertAt(blue,0,card) && AvailableCardCount(0,kind)==stock-1 &&
                !InsertAt(amber,0,card);
            int another=AddLane(0);
            valid &= MovePlacedCard(blue,0,another,0)&&AvailableCardCount(0,kind)==stock-1;
            cards[another].RemoveAt(0); // identical inventory derivation to release/remove
            valid &= AvailableCardCount(0,kind)==stock;
            int pushStock=AvailableCardCount(0,CardKind.Push);
            for(int i=0;i<pushStock;i++) valid &= InsertAt(blue,cards[blue].Count,new Card(CardKind.Push));
            valid &= !InsertAt(blue,cards[blue].Count,new Card(CardKind.Push)) &&
                HandRemaining(0)==7-pushStock;
            EndLocalTurn();
            valid &= HandRemaining(1)==7&&!CanEditLane(blue);
            var amberKind=AvailableCardCount(1,CardKind.CreateCube)>0?CardKind.CreateCube:CardKind.CreateSphere;
            valid &= InsertPaletteAt(amber,0,new Card(amberKind)) && HandRemaining(1)==6 &&
                !MovePlacedCard(amber,0,blue,0);
            EndLocalTurn();
            valid &= HandRemaining(0)==8-pushStock&&HandRemaining(1)==6;
            ReturnToSandbox();
            return valid&&!randomHandMode&&SameLanes(original,Lanes());
        }

        internal bool VerifyUnifiedCardModes()
        {
            var original=Lanes();
            try
            {
                StartHotseat(artificial:true,randomHand:true);
                if(!randomHandMode||!aiMode||HandRemaining(0)!=StartingHandSize||
                    HandRemaining(1)!=StartingHandSize)return false;
                int push=dealtHands[1][(int)CardKind.Push];
                var over=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(new Card(CardKind.Push),push+1));
                if(CanUseScenarioCards(1,new[]{new Lane(1,0,over)}))return false;
                ReturnToSandbox();
                StartHotseat(artificial:true);
                if(randomHandMode||!CanUseScenarioCards(1,new[]{new Lane(1,0,over)}))return false;
                ReturnToSandbox();
                foreach(int seat in new[]{-1,1})
                {
                    StartHotseat();
                    onlineMode=true;onlineSide=seat;onlineRandomRequested=true;
                    var hand=new[]{"CreateCube","CreateSphere","Push","Pause","Grow","Shrink","CreateIce"};
                    var state=new OnlineRoomState{code="ABC123DEF0",status="planning",revision=2,cardMode="random",hand=hand,deadlineUnixMs=60000};
                    ApplyOnlineState(state);
                    int side=seat<0?0:1, own=sideLanes[side][0];
                    if(onlineLost||!randomHandMode||HandRemaining(side)!=StartingHandSize||
                        HandRemaining(1-side)!=0||!InsertAt(own,0,new Card(CardKind.CreateCube))||
                        !InsertAt(own,1,new Card(CardKind.Push))||
                        InsertAt(own,2,new Card(CardKind.Push))||HandRemaining(side)!=5)return false;
                    // Repeating a composite must not spend an undealt leaf, and
                    // the final enum kind (ice) is not outside the hand budget.
                    if(!CollapseFunction(own,1,1,"Толчок")||EditFunction("Толчок",2)||
                        HandRemaining(side)!=5)return false;
                    int iceLane=AddLane(side);
                    if(!InsertAt(iceLane,0,new Card(CardKind.CreateIce))||HandRemaining(side)!=4)return false;
                    int extra=AddLane(side);
                    if(ValidateProposedRows(extra,new[]{new Card(CardKind.CreateIce)}))return false;
                    ApplyOnlineState(new OnlineRoomState{code=state.code,status="planning",revision=3,cardMode="random",hand=hand,deadlineUnixMs=60000});
                    if(onlineLost||HandRemaining(side)!=4)return false;
                    var changed=(string[])hand.Clone();changed[6]="Freeze";
                    ApplyOnlineState(new OnlineRoomState{code=state.code,status="planning",revision=4,cardMode="random",hand=changed});
                    if(!onlineLost||HandRemaining(side)!=4)return false;
                    ReturnToSandbox();
                }
                return SameLanes(original,Lanes());
            }
            finally{if(hotseatMode)ReturnToSandbox();}
        }

        internal bool VerifyHotseatOwnership()
        {
            var original=Lanes();
            var trace=CurrentReplay;
            StartHotseat();
            int left=sideLanes[0][0],right=sideLanes[1][0];
            bool valid=hotseatMode && localTurn.Side==0 && CanEditLane(left) && !CanEditLane(right) &&
                InsertAt(left,0,new Card(CardKind.CreateCube)) &&
                !InsertAt(right,0,new Card(CardKind.CreateSphere)) &&
                AddLane(1)<0;
            var shared=CurrentReplay;
            valid &= !MovePlacedCard(left,0,right,0) && !ReleasePlacedCard(right,0,true,Vector2.zero) &&
                cards[left].Count==1 && cards[right].Count==0 && ReferenceEquals(shared,CurrentReplay);
            EndLocalTurn();
            valid &= localTurn.Side==1 && localTurn.Number==2 && !replayPlaying &&
                TurnBannerVisible(Time.unscaledTime,turnBannerUntil)&&ActiveSideName()=="Ход янтарных" &&
                !InsertPaletteAt(left,1,new Card(CardKind.Push)) &&
                InsertAt(right,0,new Card(CardKind.CreateSphere)) &&
                !MovePlacedCard(right,0,left,0) && cards[left].Count==1 && cards[right].Count==1;
            selected=0;lane=left;var before=cards[left][0];
            CommitParameterCard(before.WithAim(new Unity.Mathematics.float3(-1,1,1),before.Strength),0);
            valid &= cards[left][0].Equals(before); // mutation guard even if stale selected lane
            valid &= !ReleasePlacedCard(left,0,true,Vector2.zero) && cards[left].Count==1;
            HandoffTurn(localTurn.Advance(60));
            valid &= localTurn.Side==0 && localTurn.Number==3 && selected==-1;
            ReturnToSandbox();
            return valid && !hotseatMode && SameLanes(original,Lanes());
        }
    }
}
