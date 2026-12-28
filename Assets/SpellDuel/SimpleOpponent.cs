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

        internal static Lane Attack(int side)
        {
            var context=new SpellContext(side,0);
            var position=new float3(side*1.65f,.85f,-1.5f);
            return new Lane(side,0,new[]{
                new Card(CardKind.CreateSphere,aimOffset:SpellModel.CreatorWorldOffset(context,position)),
                new Card(CardKind.Push,Modifier.AimAtVial,strength:1f)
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

        internal static Lane[] Plan(int side,Threat? threat) =>
            threat.HasValue?new[]{Attack(side),Shield(side,threat.Value)}:new[]{Attack(side)};
    }

    internal sealed partial class DuelPrototype
    {
        private bool builtinAi;
        private RoundCalculation builtinPreview;
        private int builtinScanned;
        private bool builtinStarted;
        private float builtinReadyAt;
        private void ResetBuiltinAi()
        {
            builtinPreview?.Dispose();builtinPreview=null;
            builtinScanned=0;builtinStarted=false;
            builtinReadyAt=Time.unscaledTime+.25f;
        }

        private bool PollBuiltinAi()
        {
            if(!builtinAi||!aiMode||localTurn.Side!=1||Time.unscaledTime<builtinReadyAt)return false;
            if(!builtinStarted)
            {
                builtinStarted=true;
                var enemy=Lanes().Where(l=>l.Side==-1).ToArray();
                // Only forecast when the visible board contains a creation.
                // No file exchange, model calls, privileged state or network.
                if(enemy.Any(l=>SpellFunctions.Expand(l.Whites).Any(c=>Card.IsCreation(c.Kind))))
                    builtinPreview=ArenaSimulation.Begin(ArenaSimulation.OpeningSnapshot(),enemy);
            }
            SimpleOpponent.Threat? threat=null;
            if(builtinPreview!=null)
            {
                // Yield each frame. Even long/delayed spells cannot freeze WebGL.
                builtinPreview.Advance(96,2);
                var frames=builtinPreview.Trace.Frames;
                while(builtinScanned<frames.Count)
                {
                    int i=builtinScanned++;
                    if(SimpleOpponent.Incoming(frames[i],i,1,out var incoming)){threat=incoming;break;}
                }
                if(!threat.HasValue&&!builtinPreview.Trace.Complete&&localTurn.Remaining>3f)return false;
            }
            var own=SimpleOpponent.Plan(1,threat);
            var scenario=SandboxPresets.Encode(new SandboxPresets.Scenario("Локальный ИИ",own,0));
            var response=JsonUtility.ToJson(new AiTurnExchange.Response{version=AiTurnExchange.Version,
                side=1,turnId=turnToken,ownScenarioJson=scenario});
            if(!AiTurnExchange.TryApply(response,turnToken,1,Lanes(),out var merged,out _))
            {ResetBuiltinAi();HandoffTurn(localTurn.Next());return true;}
            loadingPreset=true;
            try{ApplySavedRows(merged);Refresh();}
            finally{loadingPreset=false;}
            ResetBuiltinAi();
            HandoffTurn(localTurn.Next());
            return true;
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
                    !Lanes().Any(l=>l.Side==1&&l.Whites.Any(c=>c.Kind==CardKind.Push&&c.Black==Modifier.AimAtVial))||
                    !Lanes().Any(l=>l.Side==1&&l.Whites.Any(c=>c.Kind==CardKind.Reflect))||
                    !Lanes().Any(l=>l.Side==-1&&l.Whites.SequenceEqual(attack.Whites)))return false;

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
                return verified.Complete&&(verified.BrokenVials&2)==0;
            }
            finally{if(hotseatMode)ReturnToSandbox();}
        }
    }
}
