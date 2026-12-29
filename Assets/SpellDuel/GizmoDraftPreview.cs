using UnityEngine;
using System.Collections.Generic;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool liveGizmoPreview=true;
        private RoundCalculation gizmoDraftCalculation;
        private RoundTrace gizmoDraftVisible;
        private Card gizmoDraftRequested,gizmoDraftInFlight,gizmoDraftShown;
        private bool gizmoDraftRequestedValid;
        private float gizmoDraftChangedAt,gizmoDraftNextStart;
        private const float DraftCadence=.22f;

        internal static Lane[] DraftLanes(IReadOnlyList<Lane> original,int side,int slot,int cardIndex,Card replacement)
        {
            var copy=new Lane[original.Count];
            for(int i=0;i<copy.Length;i++)
            {
                var row=original[i];var cards=new Card[row.Whites.Count];
                for(int j=0;j<cards.Length;j++)cards[j]=row.Whites[j];
                if(row.Side==side&&row.Slot==slot&&cardIndex>=0&&cardIndex<cards.Length)cards[cardIndex]=replacement;
                copy[i]=new Lane(row.Side,row.Slot,cards);
            }
            return copy;
        }
        internal static bool DraftStartAllowed(float now,float next,float changedAt,bool busy)=>
            !busy&&now>=next;
        private Card CurrentGizmoDraftCard()=>gizmoAxis>=RotationHandleFirst?gizmoOriginal.WithSpawnEuler(gizmoEuler):gizmoAxis==RadiusHandleAxis?gizmoOriginal.WithEffect(radius:gizmoRadius):
            IsVectorPush(gizmoOriginal)?gizmoOriginal.WithModifier(Modifier.None).WithDirection(gizmoOffset):
            WaveIsEmitter(gizmoOriginal)?gizmoOriginal.WithWaveCenter(gizmoOffset):
            gizmoOriginal.WithAim(gizmoOffset,gizmoOriginal.Strength);
        private void ObserveGizmoDraft()
        {
            if(!liveGizmoPreview||!gizmoDragging)return;
            var card=CurrentGizmoDraftCard();
            if(gizmoDraftRequestedValid&&card.Equals(gizmoDraftRequested))return;
            gizmoDraftRequested=card;gizmoDraftRequestedValid=true;gizmoDraftChangedAt=Time.unscaledTime;
            if(card.Equals(gizmoOriginal)){RetireGizmoDraft();gizmoDraftVisible=null;}
        }
        private void RetireGizmoDraft()
        {
            if(gizmoDraftCalculation!=null&&!gizmoDraftCalculation.TryRetire())retiredCalculations.Add(gizmoDraftCalculation);
            gizmoDraftCalculation=null;
        }
        private void ClearGizmoDraft()
        {
            RetireGizmoDraft();gizmoDraftVisible=null;gizmoDraftRequestedValid=false;gizmoDraftNextStart=0;
        }
        internal static int DraftPreviewGoal(Card card,int scheduled,int tick)=>
            Card.IsCreation(card.Kind)?Mathf.Min(ArenaSimulation.MaxRecordedTick,Mathf.Max(tick,scheduled)+ArenaSimulation.TickRate/2):tick;
        private int DraftPreviewTarget()
        {
            int scheduled=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start;
            return DraftPreviewGoal(gizmoOriginal,scheduled,gizmoTick);
        }
        private bool DraftIsIntermediate => gizmoDragging&&gizmoDraftVisible!=null&&
            gizmoDraftRequestedValid&&!gizmoDraftShown.Equals(gizmoDraftRequested);
        private int PumpGizmoDraft(float? probeTime=null)
        {
            if(!gizmoDragging||!liveGizmoPreview||cast!=null)return 0;
            ObserveGizmoDraft();
            if(!gizmoDraftRequestedValid||gizmoDraftRequested.Equals(gizmoOriginal))return 0;
            float now=probeTime??Time.unscaledTime;
            int goal=DraftPreviewTarget();
            if(gizmoDraftCalculation!=null)
            {
                int before=gizmoDraftCalculation.Trace.Frames.Count;
                gizmoDraftCalculation.SetMaxBatch(Mathf.Min(2,preferredWorkerBatch));
                gizmoDraftCalculation.AdvanceTo(goal,16,2);
                var trace=gizmoDraftCalculation.Trace;
                // Publish the actual candidate (even if the handle moved again)
                // with an explicit intermediate indicator. The body's local
                // render-only delta still follows the actual cursor immediately.
                if(trace.Complete||trace.Frames.Count>gizmoTick)
                {gizmoDraftVisible=trace;gizmoDraftShown=gizmoDraftInFlight;}
                int generated=Mathf.Max(0,trace.Frames.Count-before);
                if((trace.Complete||trace.Frames.Count>goal)&&!gizmoDraftInFlight.Equals(gizmoDraftRequested))
                    RetireGizmoDraft(); // only after a viable update, not each pointer pixel
                return generated;
            }
            if(retiredCalculations.Count>0||calculation!=null&&calculation.PendingJob&&!calculation.JobReady||
                !DraftStartAllowed(now,gizmoDraftNextStart,gizmoDraftChangedAt,false))return 0;
            if(gizmoDraftVisible!=null&&gizmoDraftShown.Equals(gizmoDraftRequested))return 0;
            var context=SelectedContext();
            var candidate=DraftLanes(Lanes(),context.Side,context.Slot,gizmoIndex,gizmoDraftRequested);
            gizmoDraftInFlight=gizmoDraftRequested;
            gizmoDraftNextStart=now+DraftCadence;
            gizmoDraftCalculation=ArenaSimulation.Begin(StartSnapshot(),candidate,scheduledPhysics:true,asynchronous:true,previous:shadow);
            if(gizmoDraftCalculation.Trace.Frames.Count>gizmoTick||gizmoDraftCalculation.Trace.Complete)
            {gizmoDraftVisible=gizmoDraftCalculation.Trace;gizmoDraftShown=gizmoDraftInFlight;}
            return gizmoDraftCalculation.Trace.Frames.Count;
        }
        private bool TryCommitGizmoDraft(Card replacement,int tick)
        {
            if(gizmoDraftCalculation==null||!gizmoDraftInFlight.Equals(replacement)||
                !SelectedCard||lane!=gizmoLane||selected!=gizmoIndex||replacement.Equals(gizmoOriginal))return false;
            // Promote a matching partially generated draft instead of re-running
            // it. Only this deliberate release changes the authoritative cards.
            float previousExtent=shadow==null?0:ViewportExtent(shadow);
            var promoted=gizmoDraftCalculation;gizmoDraftCalculation=null;
            gizmoDraftVisible=null;gizmoDraftRequestedValid=false;
            ApplyGizmoBodyPreview(false);gizmoDragging=false;gizmoLane=gizmoIndex=-1;scalarDragging=false;
            RetireCalculation();calculation=promoted;shadow=promoted.Trace;
            cards[lane][selected]=replacement;editorCard=replacement;
            DirtyPushPlanning();BindPushPlanningTrace();
            RecordEditHistory();
            reveal=false;verdict=RoundVerdict.Pending;StartReplay(previousExtent);PreservePreviewTick(tick);
            UpdateReplayFrame();SaveLastSession(committedEdit:true);ResetParameterEditor();
            return true;
        }
        internal bool VerifyHeldGizmoPreview()
        {
            ApplySavedRows(new[]{
                new Lane(-1,0,new[]{new Card(CardKind.CreateCube)}),
                new Lane(1,0,new Card[0])});
            SelectLane(sideLanes[0][0]);selected=0;Refresh();SeekReplay(0);UpdateReplayFrame();
            gizmoDragging=true;gizmoLane=lane;gizmoIndex=selected;gizmoAxis=0;
            gizmoOriginal=cards[lane][selected];gizmoOffset=gizmoOriginal.AimOffset;gizmoTick=0;
            var context=SelectedContext();Unity.Mathematics.float3 initial=gizmoOffset;
            try
            {
                gizmoOffset=initial+new Unity.Mathematics.float3(-.2f,0,0);
                ApplyGizmoBodyPreview();
                if(!cubes.TryGetValue(context.ObjectId,out var model)||
                    Vector3.Distance(model.transform.position,Point(SpellModel.SpawnPoint(context,gizmoOffset)))>.001f)return false;
                float clock=1;PumpGizmoDraft(clock);
                var first=gizmoDraftCalculation;
                if(first==null)return false;
                gizmoOffset=initial+new Unity.Mathematics.float3(-.4f,0,0);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while(first.Trace.Frames.Count<=60&&!first.Trace.Complete)
                {
                    PumpGizmoDraft(clock+=.02f);
                    if(timer.Elapsed.TotalSeconds>8)return false;
                    System.Threading.Thread.Sleep(1);
                }
                if(!DraftIsIntermediate||gizmoDraftVisible==null||
                    gizmoDraftVisible.Frames.Count<2||!cards[lane][selected].Equals(gizmoOriginal)||CaptureParameterTick()!=0)return false;
                UpdateReplayFrame();ApplyGizmoBodyPreview();DrawSelectedTrajectory();
                if(pathBranches.Count==0||!trajectoryLines.Exists(line=>line.gameObject.activeSelf)||
                    Vector3.Distance(model.transform.position,Point(SpellModel.SpawnPoint(context,gizmoOffset)))>.001f)return false;
                while(DraftIsIntermediate||gizmoDraftCalculation==null)
                {
                    PumpGizmoDraft(clock+=.02f);
                    if(timer.Elapsed.TotalSeconds>8)return false;
                    System.Threading.Thread.Sleep(1);
                }
                return gizmoDraftShown.Equals(CurrentGizmoDraftCard())&&cards[lane][selected].Equals(gizmoOriginal)&&CaptureParameterTick()==0;
            }
            finally{CancelParameterDrag();}
        }
        private void DrawGizmoDraftNotice(float left)
        {
            if(!gizmoDragging||!liveGizmoPreview||!SelectedCard||
                !gizmoDraftRequestedValid||gizmoDraftRequested.Equals(gizmoOriginal))return;
            string text=DraftIsIntermediate?"Траектория уточняется":gizmoDraftVisible!=null?"Предпросмотр · готов":"Предпросмотр · расчёт";
            var r=AimControlsRect(left);
            Label(new Rect(r.x,r.y-20,r.width,19),text,11,gizmoDraftVisible!=null&&!DraftIsIntermediate?Gold:Muted,TextAnchor.MiddleCenter);
        }
    }
}
