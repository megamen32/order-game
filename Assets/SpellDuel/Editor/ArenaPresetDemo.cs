using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal static class ArenaPresetDemo
    {
        private static Card Spawn(CardKind kind, int side, int slot, float x, float y, float z)
        {
            var basePoint = SpellModel.SpawnPoint(new SpellContext(side, slot));
            return new Card(kind, aimOffset: new float3(x,y,z) - basePoint);
        }
        private static Card Wait(float seconds) => new(CardKind.Pause, strength: seconds);
        private static Card Aim(float strength, float x, float y, float z) =>
            new(CardKind.Push, Modifier.AimAtVial, new float3(x,y,z), strength);
        private static Card Scale(float factor) => new(CardKind.Grow, strength: factor);
        private static Card Mass(float factor) => new(CardKind.Heavier, strength: factor);
        private static Card Spin(float factor) => new(CardKind.Spin, strength: factor);

        private static Lane[] CreateBastion(float firstWait, float secondWait, float returnForce, float secondZ = 0)
        {
            var rows = new List<Lane>();
            for (int i = 0; i < 3; i++)
            {
                rows.Add(new Lane(-1, i, new[] {
                    Spawn(CardKind.CreateCube,-1,i,-2.25f,.42f,(i-1)*1.12f),
                    Scale(1.25f), Mass(2.5f)
                }));
            }
            rows.Add(new Lane(-1, 3, new[] {
                Spawn(CardKind.CreateCube,-1,3,-3.04f,.42f,0),
                Scale(2), new Card(CardKind.Compress,Modifier.AxisX,strength:.25f),
                new Card(CardKind.Compress,Modifier.AxisY,strength:.60f), Mass(4), Mass(2)
            }));
            rows.Add(new Lane(1,0,new[] {
                Spawn(CardKind.CreateCube,1,0,2.1f,.42f,0), Scale(1.15f), Mass(1.5f),
                Wait(.30f), new Card(CardKind.Push,strength:1.55f)
            }));
            rows.Add(new Lane(1,1,new[] {
                Spawn(CardKind.CreateSphere,1,1,2.10f,.70f,1.10f), Scale(1.12f), Spin(.40f),
                Wait(.15f), Aim(.55f,3,-1.05f,2.8f),
                Wait(firstWait), Aim(.70f,-.2f,-1.05f,secondZ),
                Wait(secondWait), Spin(.45f), Aim(returnForce,3,-1.5f,.5f),
                Wait(.30f), new Card(CardKind.Compress,Modifier.AxisY,strength:.8f), Wait(.25f), Spin(.3f)
            }));
            return rows.ToArray();
        }

        private static BodyState Find(IReadOnlyList<BodyState> frame, int id) => frame.First(b => b.Id == id);
        private static string At(RoundTrace trace, int id, int tick)
        {
            var b=Find(trace.Frames[Mathf.Min(trace.Frames.Count-1,tick)],id);
            return $"{tick/120f:0.00}:p({b.Position.x:F2},{b.Position.y:F2},{b.Position.z:F2})v({b.Velocity.x:F1},{b.Velocity.y:F1},{b.Velocity.z:F1})";
        }
        private static Lane[] StrikeLayout(float delay,float power,float vertical)
        {
            var layout = CreateBastion(.45f,.45f,1.20f);
            var prior = layout[layout.Length-1];
            layout[layout.Length-1]=new Lane(prior.Side,prior.Slot,
                prior.Whites.Concat(new[]{Wait(delay),Aim(power,0,vertical,0)}).ToArray());
            return layout;
        }
        internal static void ExploreStrike()
        {
            foreach(var p in new[]{(.9f,.55f,.15f),(1.4f,.55f,.15f),(1.4f,.75f,.15f),(1.9f,.50f,.15f)})
            {
                var layout=StrikeLayout(p.Item1,p.Item2,p.Item3);
                var fire=SpellModel.ScheduledEndTick(layout[layout.Length-1].Whites,120);
                var trace=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),layout);
                var vial=Find(trace.Frames[0],-2);
                float close=999,shift=0;
                for(int t=fire;t<trace.Frames.Count;t++)
                {
                    var sphere=Find(trace.Frames[t],3);
                    var glass=Find(trace.Frames[t],-2);
                    close=math.min(close,math.distance(sphere.Position,glass.Position));
                    shift=math.max(shift,math.distance(vial.Position,glass.Position));
                }
                Debug.Log($"BASTION STRIKE delay={p.Item1},power={p.Item2},Y={p.Item3} fire={fire/120f:F2} frames={trace.Frames.Count}, break={trace.BrokenVials}, nearest={close:F2}, shift={shift:F2}, {At(trace,3,fire-1)} | {At(trace,3,fire+1)} | {At(trace,3,fire+45)}");
            }
        }

        internal static void SaveStrike()
        {
            var layout = StrikeLayout(1.4f,.55f,.15f);
            var scenario = new SandboxPresets.Scenario("Бастион и бумеранг: прорыв",layout,0);
            var trace=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),layout);
            int fire=SpellModel.ScheduledEndTick(layout[layout.Length-1].Whites,120);
            var left=Find(trace.Frames[0],-2);
            float shiftBefore=math.distance(left.Position,Find(trace.Frames[fire-1],-2).Position);
            float nearest=999,shift=0;
            for (int tick=fire;tick<trace.Frames.Count;tick++)
            {
                var glass=Find(trace.Frames[tick],-2);
                nearest=math.min(nearest,math.distance(glass.Position,Find(trace.Frames[tick],3).Position));
                shift=math.max(shift,math.distance(left.Position,glass.Position));
            }
            if (trace.BrokenVials!=1 || shiftBefore>.05f || shift<1.5f || nearest>.85f)
                throw new InvalidOperationException("The final curved striker must genuinely break the left vial after the last launch.");
            string output=Environment.GetEnvironmentVariable("ORDER_PRESET_OUTPUT");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Explicit output path required.");
            SandboxPresets.Write(output,scenario,replace:false);
            if (!SandboxPresets.TryRead(output,out var saved) || !DuelPrototype.SameLanes(saved.Lanes,layout))
                throw new InvalidOperationException("Saved scenario failed readback.");
            Debug.Log($"ORDER_BASTION_STRIKE_OK frames={trace.Frames.Count}, fire={fire/120f:F2}s, nearest={nearest:F2}, motion={shift:F2}, broken={trace.BrokenVials}, file={output}");
        }

        internal static void SaveBastion()
        {
            var layout = CreateBastion(.45f, .45f, 1.20f);
            var scenario = new SandboxPresets.Scenario("Бастион и бумеранг",layout,0);
            if (!SandboxPresets.TryDecode(SandboxPresets.Encode(scenario),out var copy) ||
                !DuelPrototype.SameLanes(copy.Lanes,layout)) throw new InvalidOperationException("Scenario roundtrip failed.");
            var trace=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),layout);
            var start=Find(trace.Frames[0],2); var beamStart=Find(trace.Frames[0],6);
            float wall=0,beam=0,maxZ=-999,minX=999;
            for (int tick=0;tick<trace.Frames.Count;tick++)
            {
                var sphere=Find(trace.Frames[tick],3);
                maxZ=math.max(maxZ,sphere.Position.z); minX=math.min(minX,sphere.Position.x);
                wall=math.max(wall,math.distance(Find(trace.Frames[tick],2).Position,start.Position));
                beam=math.max(beam,math.distance(Find(trace.Frames[tick],6).Position,beamStart.Position));
            }
            int turning = 126;
            var before=Find(trace.Frames[turning-1],3); var after=Find(trace.Frames[turning+1],3);
            var settled=Find(trace.Frames[trace.Frames.Count-1],3);
            float earlyWall=math.distance(Find(trace.Frames[35],2).Position,start.Position);
            if (wall<.08f || beam<.06f || earlyWall>.035f || maxZ<2.2f || minX>-3.8f ||
                before.Velocity.x>-5f || after.Velocity.x<2f ||
                trace.Frames.Count>=12*ArenaSimulation.TickRate || math.length(settled.Velocity)>.08f)
                throw new InvalidOperationException("Bastion must absorb a real impact, turn and settle naturally.");
            string output=Environment.GetEnvironmentVariable("ORDER_PRESET_OUTPUT");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Explicit output path required.");
            SandboxPresets.Write(output,scenario,replace:false);
            if (!SandboxPresets.TryRead(output,out var saved) || !DuelPrototype.SameLanes(saved.Lanes,layout))
                throw new InvalidOperationException("Saved scenario failed readback.");
            Debug.Log($"ORDER_BASTION_PRESET_OK frames={trace.Frames.Count} duration={(trace.Frames.Count-1)/120f:F2}s wall={wall:F2} beam={beam:F2} maxZ={maxZ:F2} minX={minX:F2} turnVX={before.Velocity.x:F2}->{after.Velocity.x:F2} broken={trace.BrokenVials} file={output}");
        }

        internal static void Explore()
        {
            foreach(var first in new[]{.45f})
            foreach(var second in new[]{.40f,.45f})
            {
                var layout=CreateBastion(first,second,1.20f);
                var trace=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),layout);
                var start=Find(trace.Frames[0],2);
                float wall=0,beam=0,maxZ=-999,minX=999, minV=999,maxReturn=-999;
                for(int t=0;t<trace.Frames.Count;t++)
                {
                    var sphere=Find(trace.Frames[t],3);
                    maxZ=math.max(maxZ,sphere.Position.z); minX=math.min(minX,sphere.Position.x);
                    minV=math.min(minV,sphere.Velocity.x);
                    if(t>120*(.15f+first+second)) maxReturn=math.max(maxReturn,sphere.Velocity.x);
                    wall=math.max(wall,math.distance(Find(trace.Frames[t],2).Position,start.Position));
                    beam=math.max(beam,math.distance(Find(trace.Frames[t],6).Position,Find(trace.Frames[0],6).Position));
                }
                int t1=18+(int)math.round(first*120), t2=t1+(int)math.round(second*120);
                var last=Find(trace.Frames[trace.Frames.Count-1],3);
                Debug.Log($"BASTION LAST p={last.Position}, speed={math.length(last.Velocity)}");
                Debug.Log($"BASTION first={first} second={second} frames={trace.Frames.Count} break={trace.BrokenVials} wall={wall:F2} beam={beam:F2} z={maxZ:F2} minx={minX:F2} minvx={minV:F2} return={maxReturn:F2} {At(trace,3,t1-1)} | {At(trace,3,t2-1)} | {At(trace,3,t2+1)} | {At(trace,3,t2+36)}");
            }
        }
    }
}
