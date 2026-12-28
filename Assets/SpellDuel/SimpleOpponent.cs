using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    // Bounded, deterministic opponent for the local visible-board mode.
    // It uses legal cards and the same physics as the player's preview.
    internal static class SimpleOpponent
    {
        internal readonly struct Threat
        {
            internal readonly int Tick;
            internal readonly float3 Position;
            internal Threat(int tick,float3 position){Tick=tick;Position=position;}
        }

        internal static Lane Attack(int side,int variant=0)
        {
            var context=new SpellContext(side,0);
            var position=variant switch
            {
                1=>new float3(side*1.65f,.85f,1.5f),
                2=>new float3(side*2.15f,1.35f,0),
                3=>new float3(side*2.3f,2.1f,-.5f),
                _=>new float3(side*1.65f,.85f,-1.5f)
            };
            float strength=variant==2?1.35f:variant==3?1.65f:1f;
            return new Lane(side,0,new[]{
                new Card(CardKind.CreateSphere,aimOffset:SpellModel.CreatorWorldOffset(context,position)),
                new Card(CardKind.Push,Modifier.AimAtVial,strength:strength)
            });
        }

        // Find an enemy body actually approaching the defended half, near the
        // vial's corridor. Static scenery, friendly bodies, and retreating
        // projectiles cannot trigger a shield.
        internal static bool Incoming(IReadOnlyList<BodyState> frame,int tick,int side,out Threat threat)
        {
            foreach(var body in frame)
            {
                if(body.Id<0||SpellModel.IsLeftObject(body.Id)==(side<0)||body.Condition.Broken)continue;
                var p=body.Position;var v=body.Velocity;
                if(p.x*side<1.8f||p.x*side>3.1f||v.x*side<.5f||p.y<.25f||p.y>3.5f||math.abs(p.z)>1.6f)continue;
                // Ignore sideways trajectories that would miss the vial/pedestal.
                float travel=(side*4f-p.x)/v.x;
                if(travel<=0||math.abs(p.z+v.z*travel)>1.6f)continue;
                threat=new Threat(tick,p);return true;
            }
            threat=default;return false;
        }

        internal static Lane Shield(int side,Threat threat)
        {
            var context=new SpellContext(side,1);
            // Put a reflecting anchored cube in the projectile's path,
            // not overlapping the vial itself. A late attack schedules the
            // shield shortly before impact, with ordinary pause cards.
            var p=threat.Position;
            p.x=side*math.clamp(side*p.x,1.8f,2.65f);
            p.y=math.clamp(p.y,.62f,3.15f);
            p.z=math.clamp(p.z,-1.5f,1.5f);
            var cards=new List<Card>();
            int delay=math.max(0,threat.Tick-ArenaSimulation.TickRate/2);
            while(delay>0){int part=math.min(delay,5*ArenaSimulation.TickRate);
                cards.Add(new Card(CardKind.Pause,strength:part/(float)ArenaSimulation.TickRate));delay-=part;}
            cards.Add(new Card(CardKind.CreateCube,aimOffset:SpellModel.CreatorWorldOffset(context,p)));
            cards.Add(new Card(CardKind.Grow,strength:1.35f));
            cards.Add(new Card(CardKind.Heavier,strength:4f));
            cards.Add(new Card(CardKind.Anchor,duration:5f));
            cards.Add(new Card(CardKind.Reflect,duration:5f));
            return new Lane(side,1,cards.ToArray());
        }

        internal static Lane[] Plan(int side,Threat? threat,int variant=0) =>
            threat.HasValue?new[]{Attack(side,variant),Shield(side,threat.Value)}:new[]{Attack(side,variant)};

        // The outcome is authoritative only after the combined simulation has finished.
        internal static bool Protected(RoundTrace trace,int side) =>
            trace!=null&&trace.Complete&&(trace.BrokenVials&(side<0?1:2))==0;

        internal static bool Wins(RoundTrace trace,int side) =>
            Protected(trace,side)&&(trace.BrokenVials&(side<0?2:1))!=0;

        // A non-winning but safe attack is ranked by how near an approaching
        // friendly projectile actually gets to the opposing vial.
        internal static float AttackDistance(IReadOnlyList<BodyState> frame,int side)
        {
            float3 target=SpellModel.Vial(-side);
            foreach(var body in frame)
                if(body.Id==SpellModel.VialId(-side)){target=body.Position;break;}
            float nearest=float.PositiveInfinity;
            foreach(var body in frame)
            {
                if(body.Id<0||SpellModel.IsLeftObject(body.Id)!=(side<0)||body.Condition.Broken)continue;
                var delta=target-body.Position;
                if(math.dot(delta,body.Velocity)<=0||math.lengthsq(body.Velocity)<.04f)continue;
                nearest=math.min(nearest,math.lengthsq(delta));
            }
            return nearest;
        }

        internal static bool CandidateFitsStock(IEnumerable<Lane> own,int[] stock)
        {
            if(stock==null)return true;
            var remaining=(int[])stock.Clone();
            foreach(var lane in own)
            {
                if(!SpellFunctions.TryExpand(lane.Whites,out var leaves))return false;
                foreach(var card in leaves)
                {
                    int kind=(int)card.Kind;
                    if(kind<0||kind>=remaining.Length||--remaining[kind]<0)return false;
                }
            }
            return true;
        }

        // Tactical templates must also work in random-hand mode. Reserve only
        // cards actually present in the stock, choosing either ordinary creator
        // when the template's preferred creator was not dealt.
        internal static Lane[] FitTemplateToStock(Lane[] template,int[] stock)
        {
            if(stock==null||template.Length==0)return template;
            var remaining=(int[])stock.Clone();
            var rows=new List<Lane>();
            foreach(var lane in template)
            {
                var before=(int[])remaining.Clone();
                var cards=new List<Card>();
                foreach(var original in lane.Whites)
                {
                    var card=original;
                    int kind=(int)card.Kind;
                    if(kind<0||kind>=remaining.Length)continue;
                    if(Card.IsCreation(card.Kind)&&remaining[kind]<=0)
                    {
                        var alternative=card.Kind==CardKind.CreateSphere?CardKind.CreateCube:CardKind.CreateSphere;
                        kind=(int)alternative;
                        if(kind>=remaining.Length||remaining[kind]<=0)continue;
                        card=new Card(alternative,aimOffset:card.AimOffset,spawnEuler:card.SpawnEuler);
                    }
                    if(kind<0||kind>=remaining.Length||remaining[kind]<=0)continue;
                    remaining[kind]--;cards.Add(card);
                }
                if(cards.Any(c=>Card.IsCreation(c.Kind)))
                    rows.Add(new Lane(lane.Side,lane.Slot,cards.ToArray()));
                else remaining=before;
            }
            return rows.Count>0?rows.ToArray():new[]{new Lane(template[0].Side,0,Array.Empty<Card>())};
        }
    }

    internal sealed partial class DuelPrototype
    {
        private bool builtinAi;
        private RoundCalculation builtinPreview;
        private int builtinScanned;
        private bool builtinStarted,builtinCheckingFinal,builtinExhausted;
        private float builtinReadyAt;
        private string builtinTurn;
        private Lane[] builtinBoard,builtinCandidate,builtinBest;
        private SimpleOpponent.Threat? builtinThreat;
        private readonly List<Lane[]> builtinPlans=new List<Lane[]>();
        private readonly HashSet<string> builtinPlanKeys=new HashSet<string>();
        private int builtinEvaluated,builtinBestBreak;
        private bool builtinBestSafe;
        private float builtinAttackDistance,builtinBestAttackDistance;
        private const int BuiltinMaxEvaluations=7;

        private void ResetBuiltinAi()
        {
            builtinPreview?.Dispose();builtinPreview=null;
            builtinScanned=0;builtinStarted=false;builtinCheckingFinal=false;builtinExhausted=false;
            builtinTurn=null;builtinBoard=null;builtinCandidate=null;builtinBest=null;
            builtinThreat=null;builtinPlans.Clear();builtinPlanKeys.Clear();
            builtinEvaluated=0;builtinBestBreak=-1;builtinBestSafe=false;
            builtinAttackDistance=builtinBestAttackDistance=float.PositiveInfinity;
            builtinReadyAt=Time.unscaledTime+.25f;
        }

        private static bool SameBuiltinBoard(IReadOnlyList<Lane> first,IReadOnlyList<Lane> second)
        {
            if(first==null||second==null||first.Count!=second.Count)return false;
            for(int i=0;i<first.Count;i++)
                if(first[i].Side!=second[i].Side||first[i].Slot!=second[i].Slot||
                    !first[i].Whites.SequenceEqual(second[i].Whites))return false;
            return true;
        }

        private bool BuiltinBoardStillCurrent()=>builtinTurn==turnToken&&SameBuiltinBoard(builtinBoard,Lanes());

        private void QueueBuiltinPlan(Lane[] own,bool priority=false,bool adaptStock=true)
        {
            var stock=randomHandMode?dealtHands[1]:null;
            if(adaptStock)own=SimpleOpponent.FitTemplateToStock(own,stock);
            if(!SimpleOpponent.CandidateFitsStock(own,stock))return;
            string key=SandboxPresets.Encode(new SandboxPresets.Scenario("Локальный ИИ",own,0));
            if(!builtinPlanKeys.Add(key))return;
            if(priority)builtinPlans.Insert(0,own);else builtinPlans.Add(own);
        }

        private void ObserveBuiltinThreat()
        {
            if(builtinPreview==null)return;
            var frames=builtinPreview.Trace.Frames;
            while(builtinScanned<frames.Count)
            {
                int i=builtinScanned++;
                if(!builtinThreat.HasValue&&SimpleOpponent.Incoming(frames[i],i,1,out var incoming))
                    builtinThreat=incoming;
                if(builtinCheckingFinal)
                    builtinAttackDistance=math.min(builtinAttackDistance,SimpleOpponent.AttackDistance(frames[i],1));
                else if(builtinThreat.HasValue)break;
            }
        }

        private bool StartBuiltinFinalCandidate()
        {
            builtinPreview?.Dispose();builtinPreview=null;
            if(!BuiltinBoardStillCurrent()){ResetBuiltinAi();return false;}
            while(builtinPlans.Count>0&&builtinEvaluated<BuiltinMaxEvaluations)
            {
                var own=builtinPlans[0];builtinPlans.RemoveAt(0);
                if(!SimpleOpponent.CandidateFitsStock(own,randomHandMode?dealtHands[1]:null))continue;
                var scenario=SandboxPresets.Encode(new SandboxPresets.Scenario("Локальный ИИ",own,0));
                var response=JsonUtility.ToJson(new AiTurnExchange.Response{version=AiTurnExchange.Version,
                    side=1,turnId=builtinTurn,ownScenarioJson=scenario});
                if(!AiTurnExchange.TryApply(response,builtinTurn,1,builtinBoard,out var merged,out _))continue;
                // Always start a new real simulation of BOTH sides. No previous
                // success, enemy-only forecast, or incomplete trace can certify it.
                builtinCandidate=merged;
                builtinPreview=ArenaSimulation.Begin(ArenaSimulation.OpeningSnapshot(),merged);
                builtinScanned=0;builtinThreat=null;builtinCheckingFinal=true;
                builtinAttackDistance=float.PositiveInfinity;
                return false;
            }
            // Keep the best tested plan. A safe draw may finish only after
            // bounded offensive search; a failed defense waits for the timer.
            builtinExhausted=true;
            if(builtinBest!=null&&BuiltinBoardStillCurrent())
            {
                if(!SameBuiltinBoard(builtinBoard,builtinBest))ApplyBuiltinCandidate(builtinBest);
                if(builtinBestSafe)
                {
                    ResetBuiltinAi();HandoffTurn(localTurn.Next());return true;
                }
            }
            return false;
        }

        private void ApplyBuiltinCandidate(Lane[] lanes)
        {
            loadingPreset=true;
            try{ApplySavedRows(lanes);Refresh();}
            finally{loadingPreset=false;}
        }

        private void PrepareBuiltinCandidates()
        {
            var threat=builtinThreat;
            QueueBuiltinPlan(SimpleOpponent.Plan(1,threat));
            // An intact enemy vial is not success. Try genuinely different
            // attack origins and impulses, not another copy of the old rows.
            for(int i=1;i<=3;i++)QueueBuiltinPlan(SimpleOpponent.Plan(1,threat,i));
            if(threat.HasValue)QueueBuiltinPlan(new[]{SimpleOpponent.Shield(1,threat.Value)});
            // The existing board may already be the best defense, but it must
            // pass this turn's real combined evaluation too.
            var current=builtinBoard.Where(l=>l.Side==1).ToArray();
            if(current.Length>0)QueueBuiltinPlan(current,adaptStock:false);
            var fallback=new SimpleOpponent.Threat(0,new float3(2.2f,1.0f,0));
            QueueBuiltinPlan(SimpleOpponent.Plan(1,fallback));
            QueueBuiltinPlan(new[]{SimpleOpponent.Shield(1,fallback)});
            StartBuiltinFinalCandidate();
        }

        private bool PollBuiltinAi()
        {
            if(!builtinAi||!aiMode||localTurn.Side!=1||Time.unscaledTime<builtinReadyAt||builtinExhausted)return false;
            if(!builtinStarted)
            {
                builtinStarted=true;builtinTurn=turnToken;
                builtinBoard=Lanes().Select(l=>new Lane(l.Side,l.Slot,l.Whites.ToArray())).ToArray();
                var enemy=builtinBoard.Where(l=>l.Side==-1).ToArray();
                // This preliminary threat forecast merely proposes a tactic;
                // even an empty enemy board still requires final evaluation.
                if(enemy.Any(l=>SpellFunctions.Expand(l.Whites).Any(c=>Card.IsCreation(c.Kind))))
                    builtinPreview=ArenaSimulation.Begin(ArenaSimulation.OpeningSnapshot(),enemy);
                else PrepareBuiltinCandidates();
                return false;
            }
            if(builtinPreview==null)return false;
            // Keep the same bounded GUI budget for every forecast/evaluation.
            builtinPreview.Advance(96,2);
            ObserveBuiltinThreat();
            var trace=builtinPreview.Trace;
            if(!builtinCheckingFinal)
            {
                if(!builtinThreat.HasValue&&!trace.Complete&&localTurn.Remaining>3f)return false;
                PrepareBuiltinCandidates();
                return false;
            }
            if(!trace.Complete)return false;
            if(!BuiltinBoardStillCurrent()){ResetBuiltinAi();return false;}
            builtinEvaluated++;
            if(SimpleOpponent.Wins(trace,1))
            {
                ApplyBuiltinCandidate(builtinCandidate);
                ResetBuiltinAi();
                HandoffTurn(localTurn.Next());
                return true;
            }

            // Prefer a safe candidate, then actual outgoing projectile progress.
            // If all defenses fail, retain the one that survives longest.
            bool safe=SimpleOpponent.Protected(trace,1);
            int breakTick=trace.BreakTick(1);
            if(builtinBest==null||(safe&&!builtinBestSafe)||
                (safe&&builtinBestSafe&&builtinAttackDistance<builtinBestAttackDistance)||
                (!safe&&!builtinBestSafe&&breakTick>builtinBestBreak))
            {
                builtinBest=builtinCandidate;builtinBestSafe=safe;
                builtinBestBreak=breakTick;builtinBestAttackDistance=builtinAttackDistance;
            }

            // A legal-looking shield can fail when our attack is present.
            // Replan against a threat seen in the ACTUAL combined trajectory.
            if(!safe&&builtinThreat.HasValue)
            {
                var threat=builtinThreat.Value;
                QueueBuiltinPlan(new[]{SimpleOpponent.Shield(1,threat)},priority:true);
                QueueBuiltinPlan(SimpleOpponent.Plan(1,threat),priority:true);
            }
            return StartBuiltinFinalCandidate();
        }

        internal bool VerifyBuiltinAi()
        {
            var original=Lanes();
            try
            {
                StartHotseat(artificial:true);
                int human=sideLanes[0][0];
                var attack=SimpleOpponent.Attack(-1);
                foreach(var c in attack.Whites)if(!InsertAt(human,cards[human].Count,c))return false;
                EndLocalTurn();
                // An actual built-in turn with no external response file.
                for(int i=0;i<5000&&localTurn.Side==1;i++)
                {builtinReadyAt=0;PollBuiltinAi();}
                if(localTurn.Side!=0||localTurn.Number!=3||
                    !Lanes().Any(l=>l.Side==-1&&l.Whites.SequenceEqual(attack.Whites)))return false;
                var firstVerified=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),Lanes());
                if(!SimpleOpponent.Protected(firstVerified,1)||
                    (!SimpleOpponent.Wins(firstVerified,1)&&
                     !Lanes().Any(l=>l.Side==1&&l.Whites.Any(c=>c.Kind==CardKind.Push&&c.Black==Modifier.AimAtVial))))
                    return false;

                // Change the human board after a successful defense. A missing
                // enemy creator used to skip all simulation and hand off on
                // the very first poll, even though the bot changes its spells.
                var changed=new[]{new Lane(-1,0,Array.Empty<Card>())}
                    .Concat(Lanes().Where(l=>l.Side==1)).ToArray();
                loadingPreset=true;
                try{ApplySavedRows(changed);Refresh();}
                finally{loadingPreset=false;}
                EndLocalTurn();
                builtinReadyAt=0;
                if(PollBuiltinAi()||localTurn.Side!=1||localTurn.Number!=4)return false;
                for(int i=0;i<5000&&localTurn.Side==1;i++)
                {builtinReadyAt=0;PollBuiltinAi();}
                if(localTurn.Side!=0||localTurn.Number!=5)return false;
                var verified=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),Lanes());
                if(!SimpleOpponent.Protected(verified,1))return false;

                // Change the attack again, including a delayed second projectile.
                // If no safe composition exists, the normal timer—not the bot's
                // false success—must be what eventually switches the turn.
                var secondContext=new SpellContext(-1,1);
                var second=new Lane(-1,1,new[]{
                    new Card(CardKind.Pause,strength:.5f),
                    new Card(CardKind.CreateSphere,aimOffset:SpellModel.CreatorWorldOffset(secondContext,new float3(-2.2f,.85f,1.3f))),
                    new Card(CardKind.Push,Modifier.AimAtVial,strength:1f)
                });
                changed=new[]{attack,second}.Concat(Lanes().Where(l=>l.Side==1)).ToArray();
                loadingPreset=true;
                try{ApplySavedRows(changed);Refresh();}
                finally{loadingPreset=false;}
                EndLocalTurn();
                for(int i=0;i<5000&&localTurn.Side==1&&!builtinExhausted;i++)
                {builtinReadyAt=0;PollBuiltinAi();}
                if(localTurn.Side==1)return builtinExhausted&&builtinEvaluated<=BuiltinMaxEvaluations;
                verified=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),Lanes());
                return localTurn.Number==7&&SimpleOpponent.Protected(verified,1);
            }
            finally{if(hotseatMode)ReturnToSandbox();}
        }

        internal bool VerifyBuiltinAiSearchesOnDraw()
        {
            try
            {
                StartHotseat(artificial:true);
                // Synthetic restricted hand: two ordinary creators and no push.
                // The first complete joint result leaves both vials intact, but
                // another legal placement is available and must be tried.
                randomHandMode=true;handRandom=new System.Random(1);
                int kinds=Enum.GetValues(typeof(CardKind)).Length;
                dealtHands=new[]{new int[kinds],new int[kinds]};
                dealtHands[1][(int)CardKind.CreateCube]=2;
                EndLocalTurn();
                for(int i=0;i<5000&&localTurn.Side==1&&builtinEvaluated==0;i++)
                {builtinReadyAt=0;PollBuiltinAi();}
                return localTurn.Side==1&&localTurn.Number==2&&builtinEvaluated==1&&
                    builtinBestSafe&&builtinCheckingFinal&&!builtinExhausted&&builtinPreview!=null;
            }
            finally{if(hotseatMode)ReturnToSandbox();}
        }
    }
}
