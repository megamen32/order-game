using UnityEngine;
using System.Collections.Generic;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private readonly List<TimelineContact> selectedCollisionMarks=new();
        private RoundTrace selectedCollisionTrace;
        private int selectedCollisionRoot=-1,selectedCollisionCount=-1;
        private float selectedCollisionNext;
        private bool pauseTimelineDragging;
        private int pauseTimelineControl,pauseEditLane,pauseEditIndex,pauseEditTick,pauseOriginalTicks,pauseDraftTicks,pauseStartTick;
        private Card pauseOriginal;
        private float pauseStartPointer,pauseFrozenExtent;

        // One strongest collision in a small time cluster; selecting a lineage
        // includes any split fragment. The finish flag already communicates a
        // decisive collision, so never duplicate that exact marker.
        internal static void CollectCollisionMarks(RoundTrace trace,int root,List<TimelineContact> output)
        {
            output.Clear();
            if(trace==null||root<0)return;
            foreach(var hit in trace.TimelineContacts)
            {
                if(!hit.HasRoot(root)||hit.Tick==trace.DecisionTick)continue;
                if(output.Count>0&&hit.Tick-output[^1].Tick<=3)
                {
                    if(hit.Closing>output[^1].Closing)output[^1]=hit;
                    continue;
                }
                if(output.Count>=160)break;
                output.Add(hit);
            }
        }
        private void DrawSelectedCollisionMarkers(RoundTrace trace,Rect track,float extent)
        {
            if(!SelectedCard)return;
            var card=cards[lane][selected];
            if(!SpellFunctions.ContainsCreator(card)&&card.Kind!=CardKind.Push)return;
            int root=SelectedContext().ObjectId;
            bool changed=!ReferenceEquals(selectedCollisionTrace,trace)||selectedCollisionRoot!=root;
            if(changed||(selectedCollisionCount!=trace.TimelineContacts.Count&&Time.unscaledTime>=selectedCollisionNext))
            {
                CollectCollisionMarks(trace,root,selectedCollisionMarks);
                selectedCollisionTrace=trace;selectedCollisionRoot=root;selectedCollisionCount=trace.TimelineContacts.Count;
                selectedCollisionNext=Time.unscaledTime+.1f;
            }
            foreach(var hit in selectedCollisionMarks)
            {
                if(!TryMarkerFraction(hit.Tick,extent,out float at))continue;
                float x=track.x+at*track.width;
                var indicator=new Rect(x-1,track.center.y+2,2,5);
                Fill(indicator,new Color(.72f,.76f,.78f,.85f));
                RequestHudTooltip(new Rect(x-5,track.center.y,10,13),
                    $"Контакт · {ContactObjectLabel(hit.OtherRoot(root))} · {hit.Tick/(float)ArenaSimulation.TickRate:0.###} с · кадр {hit.Tick} · {hit.Closing:0.##} м/с");
            }
        }
        private string ContactObjectLabel(int root)
        {
            if(root==SpellModel.VialId(-1))return "синяя склянка";
            if(root==SpellModel.VialId(1))return "янтарная склянка";
            if(GlassShards.IsShard(root))return "осколок";
            if(root==-10)return "стол";if(root==-11)return "пол";
            if(root==-12||root==-13)return "пьедестал";
            for(int row=0;row<cards.Count;row++)
            {
                var context=new SpellContext(laneSides[row]==0?-1:1,laneSlots[row]);
                if(context.ObjectId!=root)continue;
                foreach(var item in cards[row])
                    if(SpellFunctions.ContainsCreator(item))return CardLabel(FirstCreatorKind(cards[row]));
            }
            return "объект";
        }
        internal static int PauseTicksFromDrag(int original,float deltaX,float trackWidth,float extent)=>
            Mathf.Clamp(original+Mathf.RoundToInt(deltaX/Mathf.Max(1,trackWidth)*Mathf.Max(1f/ArenaSimulation.TickRate,extent)*ArenaSimulation.TickRate),1,5*ArenaSimulation.TickRate);
        private static Rect PauseEndHandle(Rect track,float extent,int endTick)
        {
            float x=track.x+track.width*Mathf.Clamp01(endTick/(float)ArenaSimulation.TickRate/Mathf.Max(1f/ArenaSimulation.TickRate,extent));
            return new Rect(x-5,track.center.y-12,10,15);
        }
        private bool IsSelectedPause=>SelectedCard&&cards[lane][selected].Kind==CardKind.Pause;
        private void CancelPauseTimeline()
        {
            if(pauseTimelineControl!=0&&GUIUtility.hotControl==pauseTimelineControl)GUIUtility.hotControl=0;
            pauseTimelineDragging=false;pauseTimelineControl=0;
        }
        private void HandlePauseTimeline(RoundTrace trace,Rect track,float extent)
        {
            if(!IsSelectedPause||pauseTimelineDragging&&(lane!=pauseEditLane||selected!=pauseEditIndex||!cards[lane][selected].Equals(pauseOriginal)))
            {CancelPauseTimeline();return;}
            var e=Event.current;
            var card=cards[lane][selected];
            var (start,end)=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate);
            if(start<0)return;
            var handle=PauseEndHandle(track,extent,end);
            int control=GUIUtility.GetControlID(FocusType.Passive,track);
            if(!pauseTimelineDragging&&!DraggingCard&&!replayScrubbing&&!gizmoDragging&&e.type==EventType.MouseDown&&e.button==0&&handle.Contains(e.mousePosition))
            {
                pauseEditTick=CaptureParameterTick();SeekReplay(replaySeconds);
                pauseOriginal=card;pauseEditLane=lane;pauseEditIndex=selected;pauseStartTick=start;
                pauseOriginalTicks=pauseDraftTicks=SpellModel.PauseTicks(card,ArenaSimulation.TickRate);
                pauseStartPointer=e.mousePosition.x;pauseFrozenExtent=extent;
                pauseTimelineControl=control;GUIUtility.hotControl=pauseTimelineControl;
                pauseTimelineDragging=true;bodyClickPending=false;mouseOrbit=false;e.Use();return;
            }
            if(!pauseTimelineDragging)return;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){CancelPauseTimeline();e.Use();return;}
            if(GUIUtility.hotControl!=pauseTimelineControl)return;
            if(e.type==EventType.MouseDrag||e.rawType==EventType.MouseUp&&e.button==0)
            {
                pauseDraftTicks=PauseTicksFromDrag(pauseOriginalTicks,e.mousePosition.x-pauseStartPointer,track.width,pauseFrozenExtent);
                if(e.rawType==EventType.MouseUp)
                {
                    var replacement=pauseOriginal.WithAim(pauseOriginal.AimOffset,pauseDraftTicks/(float)ArenaSimulation.TickRate);
                    int tick=pauseEditTick;CancelPauseTimeline();
                    CommitParameterCard(replacement,tick);ResetParameterEditor();
                }
                e.Use();
            }
        }
        private void DrawPauseInterval(RoundTrace trace,Rect track,float extent,int start,int end,Color tint)
        {
            if(pauseTimelineDragging){start=pauseStartTick;end=start+pauseDraftTicks;extent=pauseFrozenExtent;}
            float denominator=Mathf.Max(1f/ArenaSimulation.TickRate,extent);
            float startX=track.x+track.width*Mathf.Clamp01(start/(float)ArenaSimulation.TickRate/denominator);
            float endX=track.x+track.width*Mathf.Clamp01(end/(float)ArenaSimulation.TickRate/denominator);
            float availableX=track.x+track.width*Mathf.Clamp01(RecordedReplayEnd(trace)/denominator);
            float y=track.center.y-9;
            Fill(new Rect(startX,y,Mathf.Max(1,endX-startX),3),Muted);
            if(availableX>startX)Fill(new Rect(startX,y,Mathf.Max(1,Mathf.Min(endX,availableX)-startX),3),tint);
            Fill(new Rect(startX-1,y-3,2,8),tint);
            var handle=PauseEndHandle(track,extent,end);
            Panel(handle,pauseTimelineDragging?Gold:new Color(tint.r,tint.g,tint.b,.82f),Parchment);
            RequestHudTooltip(handle,$"Перетащить конец паузы · {(end-start)/(float)ArenaSimulation.TickRate:0.###} с · {end-start} кадров");
            if(pauseTimelineDragging)
                Label(new Rect(track.x,track.y-18,track.width,13),$"Пауза: {pauseDraftTicks/(float)ArenaSimulation.TickRate:0.###} с · {pauseDraftTicks} кадров",10,Gold,TextAnchor.MiddleCenter,true);
        }
    }
}
