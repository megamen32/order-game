using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    // Stable offline editor entry. No scenes, player menus, autosaves, or graphics are involved.
    internal static class ScenarioRunner
    {
        [Serializable] private sealed class Header
        {
            public string record="header", scenario, positionUnit="m", timeUnit="s", velocityUnit="m/s",
                angularVelocityUnit="rad/s (body coordinates)", rotation="quaternion xyzw",
                collisionNormal="unit vector from body B toward body A";
            public int schemaVersion=1, tickRate=ArenaSimulation.TickRate;
            public string engineVersion=SandboxPresets.EngineVersion,physicsVersion=SandboxPresets.PhysicsVersion;
            public float directBreakSpeed=ArenaSimulation.DirectBreakSpeed;
            public StaticBody[] staticBodies;
            public ActionEvent[] schedule;
        }
        [Serializable] private sealed class StaticBody
        {
            public int id;
            public string name;
            public float[] center,size;
        }
        [Serializable] private sealed class ActionEvent
        {
            public int side,slot,rowCard,startTick,endTick;
            public string kind,modifier;
            public float[] offset,direction,waveCenter;
            public float strength,duration,radius;
            public int linkSlot;
            public bool hasLinkRestLength;
            public float linkRestLength;
        }
        [Serializable] private sealed class Body
        {
            public int id,rootId,cutAxes,positiveCuts,holdUntil,attractUntil,linkUntil,reflectUntil,linkRoot;
            public string shape;
            public float scale,mass;
            public float[] position,rotation,velocity,angularVelocity,aspect;
        }
        [Serializable] private sealed class Contact
        {
            public int a,b,brokenMask;
            public float[] normal;
            public float closingSpeed;
            public string breakKind;
        }
        [Serializable] private sealed class Frame
        {
            public string record="frame";
            public int tick;
            public float seconds;
            public Body[] bodies;
            public Contact[] contacts;
            public ActionEvent[] actions;
        }
        [Serializable] private sealed class BodySummary
        {
            public int id,rootId,firstTick,lastTick;
            public float distance,peakSpeed;
            public float[] min,max,start,end;
        }
        [Serializable] private sealed class Summary
        {
            public string record="summary",verdict;
            public int frames,brokenVials,directBreakMask,contactCount,subdividedTicks,saturatedTicks,maxSubstepsUsed,maxSubstepsRequired,peakSpellBodies,peakRootFragments,peakSideBodies;
            public bool bodyBudgetSaturated;
            public float maxPredictedRelativeStep;
            public float durationSeconds;
            public BodySummary[] bodies;
        }

        private static float[] V(float3 v) => new[] {v.x,v.y,v.z};
        private static float[] Q(quaternion q) => new[] {q.value.x,q.value.y,q.value.z,q.value.w};
        private static StaticBody Static(int index,string name,float3 center,float3 size) =>
            new() {id=ArenaSimulation.StaticBodyId(index),name=name,center=V(center),size=V(size)};
        private static Body MapBody(BodyState b) => new()
        {
            id=b.Id,rootId=SpellModel.RootId(b.Id),shape=b.Shape.ToString(),
            position=V(b.Position),rotation=Q(b.Rotation),velocity=V(b.Velocity),
            angularVelocity=V(b.AngularVelocity),scale=b.Scale,mass=b.Mass,aspect=V(b.Aspect),
            cutAxes=b.CutAxes,positiveCuts=b.PositiveCuts,
            holdUntil=b.Effects.HoldUntil,attractUntil=b.Effects.AttractUntil,linkUntil=b.Effects.LinkUntil,
            reflectUntil=b.Effects.ReflectUntil,linkRoot=b.Effects.LinkRoot
        };
        private static Contact MapContact(CollisionSample hit) => new()
        {
            a=hit.BodyA,b=hit.BodyB,normal=V(hit.Normal),closingSpeed=hit.ClosingSpeed,
            brokenMask=hit.BrokenMask,breakKind=hit.BreakKind
        };
        private static ActionEvent[] Schedule(Lane[] lanes)
        {
            var scheduled=new List<ActionEvent>();
            foreach(var lane in lanes.OrderBy(l=>l.Side).ThenBy(l=>l.Slot))
            {
                int tick=0;
                var expanded=SpellFunctions.Expand(lane.Whites);
                for(int i=0;i<expanded.Length;i++)
                {
                    var c=expanded[i];int wait=SpellModel.PauseTicks(c,ArenaSimulation.TickRate);
                    int end=tick+math.max(wait,Card.EffectTicks(c,ArenaSimulation.TickRate));
                    scheduled.Add(new ActionEvent{side=lane.Side,slot=lane.Slot,rowCard=i,
                        startTick=tick,endTick=end,kind=c.Kind.ToString(),modifier=c.Black.ToString(),
                        offset=V(c.AimOffset),strength=c.Strength,duration=c.Duration,radius=c.Radius,linkSlot=c.LinkSlot,hasLinkRestLength=c.HasLinkRestLength,linkRestLength=c.LinkRestLength,
                        waveCenter=c.Kind==CardKind.RepulseArea?V(SpellModel.WaveEmitterCenter(new SpellContext(lane.Side,lane.Slot),c)):Array.Empty<float>(),
                        direction=c.Kind==CardKind.Push?V(c.DirectionForSide(lane.Side)):Array.Empty<float>()});
                    tick+=wait;
                }
            }
            return scheduled.OrderBy(a=>a.startTick).ThenBy(a=>a.side).ThenBy(a=>a.slot).ThenBy(a=>a.rowCard).ToArray();
        }

        internal static RoundTrace Export(string input,string output,int substepCap=ArenaSimulation.DefaultSubstepCap,BodyState[] openingOverride=null)
        {
            if(string.IsNullOrWhiteSpace(input)||string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Explicit ORDER_SCENARIO_INPUT and ORDER_TRACE_OUTPUT are required.");
            string inPath=Path.GetFullPath(input),outPath=Path.GetFullPath(output);
            if(string.Equals(inPath,outPath,StringComparison.OrdinalIgnoreCase)||
                !string.Equals(Path.GetExtension(outPath),".jsonl",StringComparison.OrdinalIgnoreCase)||
                File.Exists(outPath))
                throw new IOException("Output must be a new .jsonl path distinct from the scenario.");
            if(!SandboxPresets.TryRead(inPath,out var saved)) throw new InvalidDataException("Invalid or unsupported scenario JSON.");
            using var calculation=ArenaSimulation.Begin(openingOverride??ArenaSimulation.OpeningSnapshot(),saved.Lanes,captureContacts:true,substepCap:substepCap);
            while(!calculation.Trace.Complete) calculation.Advance(240);
            var trace=calculation.Trace;
            var schedule=Schedule(saved.Lanes);
            var byTick=schedule.ToLookup(a=>a.startTick);
            var contacts=trace.Contacts.ToLookup(c=>c.Tick);
            var stats=new Dictionary<int,BodySummary>();
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            string temp=outPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var writer=new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None),
                    new UTF8Encoding(false)))
                {
                    writer.WriteLine(JsonUtility.ToJson(new Header{scenario=saved.Title,schedule=schedule,
                        staticBodies=new[]{
                            Static(0,"tabletop",ArenaSimulation.FloorCenter,ArenaSimulation.FloorSize),
                            Static(1,"room_floor",ArenaSimulation.LowerFloorCenter,ArenaSimulation.LowerFloorSize),
                            Static(2,"left_pedestal",ArenaSimulation.PedestalBoundsCenter(-1),ArenaSimulation.PedestalSize),
                            Static(3,"right_pedestal",ArenaSimulation.PedestalBoundsCenter(1),ArenaSimulation.PedestalSize)
                        }}));
                    for(int t=0;t<trace.Frames.Count;t++)
                    {
                        var frame=trace.Frames[t];
                        foreach(var b in frame)
                        {
                            if(!stats.TryGetValue(b.Id,out var stat))
                            {
                                stat=new BodySummary{id=b.Id,rootId=SpellModel.RootId(b.Id),firstTick=t,
                                    start=V(b.Position),end=V(b.Position),min=V(b.Position),max=V(b.Position)};
                                stats.Add(b.Id,stat);
                            }
                            stat.distance+=math.distance(b.Position,new float3(stat.end[0],stat.end[1],stat.end[2]));
                            stat.end=V(b.Position);stat.lastTick=t;
                            stat.peakSpeed=math.max(stat.peakSpeed,math.length(b.Velocity));
                            for(int axis=0;axis<3;axis++)
                            {
                                stat.min[axis]=math.min(stat.min[axis],b.Position[axis]);
                                stat.max[axis]=math.max(stat.max[axis],b.Position[axis]);
                            }
                        }
                        // A break can terminate a step before the scheduled batch at that exact tick.
                        bool preActionBreak=trace.DecisionTick>=0&&t>=trace.DecisionTick;
                        writer.WriteLine(JsonUtility.ToJson(new Frame{tick=t,seconds=t/(float)ArenaSimulation.TickRate,
                            bodies=frame.Select(MapBody).ToArray(),
                            contacts=contacts[t].Select(MapContact).ToArray(),
                            actions=preActionBreak?Array.Empty<ActionEvent>():byTick[t].ToArray()}));
                    }
                    writer.WriteLine(JsonUtility.ToJson(new Summary{frames=trace.Frames.Count,
                        durationSeconds=(trace.Frames.Count-1)/(float)ArenaSimulation.TickRate,
                        verdict=RoundPlayback.Verdict(trace.BrokenVials).ToString(),
                        brokenVials=trace.BrokenVials,directBreakMask=trace.DirectBreakMask,
                        contactCount=trace.Contacts.Count,subdividedTicks=trace.SubdividedTicks,saturatedTicks=trace.SaturatedTicks,
                        maxSubstepsUsed=trace.MaxSubstepsUsed,maxSubstepsRequired=trace.MaxSubstepsRequired,
                        maxPredictedRelativeStep=trace.MaxPredictedRelativeStep,peakSpellBodies=trace.PeakSpellBodies,peakRootFragments=trace.PeakRootFragments,peakSideBodies=trace.PeakSideBodies,bodyBudgetSaturated=trace.BodyBudgetSaturated,bodies=stats.Values.OrderBy(b=>b.id).ToArray()}));
                }
                File.Move(temp,outPath);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
            return trace;
        }

        internal static void CompareSubsteps()
        {
            string input=Environment.GetEnvironmentVariable("ORDER_SCENARIO_INPUT");
            string output=Environment.GetEnvironmentVariable("ORDER_TRACE_OUTPUT");
            foreach(int cap in new[]{1,8,16,32})
            {
                string file=output+"-cap"+cap+".jsonl";
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var trace=Export(input,file,cap);
                Debug.Log($"ORDER_SUBSTEP_COMPARE cap={cap} frames={trace.Frames.Count} result={trace.BrokenVials} subdivided={trace.SubdividedTicks} saturated={trace.SaturatedTicks} required={trace.MaxSubstepsRequired} used={trace.MaxSubstepsUsed} max_step={trace.MaxPredictedRelativeStep:F4} elapsed_ms={timer.Elapsed.TotalMilliseconds:F1}");
            }
        }

        internal static void Run()
        {
            var trace=Export(Environment.GetEnvironmentVariable("ORDER_SCENARIO_INPUT"),
                Environment.GetEnvironmentVariable("ORDER_TRACE_OUTPUT"));
            Debug.Log($"ORDER_SCENARIO_TRACE_OK frames={trace.Frames.Count}, break={trace.BrokenVials}, contacts={trace.Contacts.Count}");
        }
    }
}
