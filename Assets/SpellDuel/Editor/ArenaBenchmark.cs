using System;
using UnityEngine;

namespace SpellDuel
{
    internal static class ArenaBenchmark
    {
        internal static void OneSecond()
        {
            string file=Environment.GetEnvironmentVariable("ORDER_BENCH_SCENARIO");
            if(!SandboxPresets.TryRead(file,out var complex))throw new InvalidOperationException("Set ORDER_BENCH_SCENARIO to a valid scenario.");
            var simple=new[]{new Lane(-1,0,Array.Empty<Card>()),new Lane(1,0,new[]{
                new Card(CardKind.CreateCube),new Card(CardKind.Pause,strength:1.2f),
                new Card(CardKind.Push,Modifier.AimAtVial)})};
            var opening=ArenaSimulation.OpeningSnapshot();
            // A one-step warmup makes this a warm simulation timing, rather than cold
            // managed/native library setup or compilation. No repeated benchmark loops.
            using(var warm=ArenaSimulation.Begin(opening,simple))warm.Advance(1);
            Measure("simple-3-bodies",opening,simple);
            Measure("bastion-arc",opening,complex.Lanes);
        }
        private static void Measure(string name,BodyState[] opening,Lane[] lanes)
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            using var run=ArenaSimulation.Begin(opening,lanes);
            run.AdvanceTo(120,120);
            clock.Stop();
            if(run.Trace.Frames.Count!=121)throw new InvalidOperationException("Scenario ended before one second.");
            int cards=0;foreach(var row in lanes)cards+=row.Whites.Count;
            Debug.Log($"ORDER_BENCH_1S name={name} wall_ms={clock.Elapsed.TotalMilliseconds:F3} simulated_seconds=1.000 ticks=120 initial_bodies={run.Trace.Frames[0].Count} cards={cards}");
        }
    }
}
