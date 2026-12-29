using UnityEngine;

namespace SpellDuel
{
    // Display clock only. The solver publishes immutable frames at its own
    // tick rate; no missing frame is ever invented, skipped or extrapolated.
    internal static class AdaptiveReplayClock
    {
        internal const float TargetBufferSeconds=.2f;
        private const float MaximumLiveDelta=.05f, RecoverySeconds=.3f;
        internal readonly struct State
        {
            public readonly float Rate;
            public readonly bool Started;
            internal State(float rate,bool started){Rate=rate;Started=started;}
        }
        internal readonly struct Sample
        {
            public readonly float Advance;
            public readonly State State;
            public readonly bool Buffering;
            internal Sample(float advance,State state,bool buffering){Advance=advance;State=state;Buffering=buffering;}
        }
        // Speed is the requested replay multiplier. Rate is an additional
        // [0,1] display multiplier. The setting controls upward recovery only;
        // starvation always slows playback and discards any wall-time debt.
        internal static Sample Step(State current,float wallDeltaSeconds,float speed,float leadSeconds,
            bool complete,bool smoothRecovery,float pace=1f)
        {
            float dt=float.IsFinite(wallDeltaSeconds)?Mathf.Max(0,wallDeltaSeconds):0;
            float selected=float.IsFinite(speed)?Mathf.Clamp(speed,DuelPrototype.MinReplaySpeed,DuelPrototype.MaxReplaySpeed):1;
            float cuePace=float.IsFinite(pace)?Mathf.Clamp01(pace):1;
            float requested=selected*cuePace;
            float lead=float.IsFinite(leadSeconds)?Mathf.Max(0,leadSeconds):0;
            // Roughly .2 wall seconds at the actual requested cinematic pace.
            // One real future tick is the minimum useful interpolation horizon;
            // very slow selections do not need a large simulation-time preload.
            float target=Mathf.Max(1f/ArenaSimulation.TickRate,TargetBufferSeconds*requested);
            if(!complete&&!current.Started&&lead<target)return new Sample(0,default,true);
            float desired=complete?1:Mathf.Clamp01(lead/target);
            float rate=current.Started&&float.IsFinite(current.Rate)?Mathf.Clamp01(current.Rate):desired;
            float limitedDt=Mathf.Min(dt,MaximumLiveDelta);
            // Proportional deceleration prevents a drain/rebuffer sawtooth:
            // on a continuous frontier the lead can fall only by our bounded
            // prior advance. Never use a smoothed rate above the safe demand.
            // Recovery may be immediate or ramped, per the display setting.
            rate=desired<=rate||!smoothRecovery?desired:Mathf.MoveTowards(rate,desired,limitedDt/RecoverySeconds);
            // The hitch cap and recovery use wall time, before the cinematic
            // multiplier. Fully recorded playback retains its ordinary clock.
            float advance=Mathf.Min(lead,(complete?dt:limitedDt)*requested*rate);
            return new Sample(advance,new State(rate,true),!complete&&rate<.999f);
        }

        // Deterministic fake frontier; no Unity physics, clock, network or scene.
        internal static bool VerifySamples()
        {
            const float dt=1f/60f;
            var waiting=Step(default,dt,1,.1f,false,true);
            if(waiting.Advance!=0||waiting.State.Started||!waiting.Buffering)return false;
            var start=Step(waiting.State,dt,1,.22f,false,true);
            if(!start.State.Started||start.State.Rate!=1||start.Advance<=0)return false;
            float frontier=.22f,cursor=start.Advance;
            var state=start.State;
            // A permanently slower producer must converge to steady slow motion,
            // rather than stop for a refill and burst forward every few frames.
            for(int frame=0;frame<240;frame++)
            {
                frontier+=dt*.3f;
                var sample=Step(state,dt,1,frontier-cursor,false,true);
                if(sample.Advance<=0||sample.Advance>dt||cursor+sample.Advance>frontier+1e-6f)return false;
                cursor+=sample.Advance;state=sample.State;
            }
            if(state.Rate<.28f||state.Rate>.32f)return false;
            var slowRecovery=Step(state,dt,1,.3f,false,true);
            var quickRecovery=Step(state,dt,1,.3f,false,false);
            if(slowRecovery.State.Rate<=state.Rate||slowRecovery.State.Rate>=1||quickRecovery.State.Rate!=1)return false;
            state=slowRecovery.State;
            for(int i=0;i<60;i++)state=Step(state,dt,1,.3f,false,true).State;
            if(state.Rate!=1)return false;
            var empty=Step(state,dt,1,0,false,true);
            var small=Step(empty.State,dt,1,.01f,false,true);
            if(empty.Advance!=0||!empty.State.Started||small.Advance<=0||small.Advance>.01f)return false;
            var spike=Step(state,1f,1,.04f,false,false);
            if(spike.Advance>.04f||spike.Advance>.05f)return false;
            var completed=Step(default,dt,1,.3f,true,true);
            var completedRecovery=Step(empty.State,dt,1,.3f,true,true);
            var immediate=Step(empty.State,dt,1,.3f,true,false);
            if(completed.Advance!=dt||completedRecovery.State.Rate<=0||completedRecovery.State.Rate>=1||immediate.Advance!=dt)return false;
            var terminal=Step(state,dt,1,.003f,true,true);
            if(terminal.Advance!=.003f)return false;
            var fast=Step(default,dt,2,.41f,false,true);
            if(Mathf.Abs(fast.Advance-2*dt)>1e-6f||fast.State.Rate!=1)return false;
            // A 200ms render hitch while cinematic pace is .25 consumes only
            // 50ms of wall time times .25, not 50ms of simulation time.
            var pacedHitch=Step(state,.2f,1,.3f,false,true,.25f);
            if(Mathf.Abs(pacedHitch.Advance-.0125f)>1e-6f)return false;
            var pacedRecovery=Step(empty.State,.05f,1,.3f,false,true,.25f);
            var unpacedRecovery=Step(empty.State,.05f,1,.3f,false,true,1f);
            if(pacedRecovery.State.Rate!=unpacedRecovery.State.Rate||pacedRecovery.State.Rate<=0)return false;
            var lowestSpeed=Step(default,dt,.01f,1f/ArenaSimulation.TickRate,false,true);
            if(!lowestSpeed.State.Started||Mathf.Abs(lowestSpeed.Advance-.01f*dt)>1e-6f)return false;
            var recordedHitch=Step(default,.2f,1,.3f,true,true,.25f);
            return Mathf.Abs(recordedHitch.Advance-.05f)<1e-6f;
        }
    }
}
