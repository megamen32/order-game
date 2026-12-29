using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    internal readonly struct CollisionSample
    {
        public readonly int Tick, BodyA, BodyB, BrokenMask;
        public readonly float3 Normal;
        public readonly float ClosingSpeed;
        public readonly string BreakKind;
        public CollisionSample(int tick, int a, int b, float3 normal, float speed, int broken, string kind)
        { Tick=tick; BodyA=a; BodyB=b; Normal=normal; ClosingSpeed=speed; BrokenMask=broken; BreakKind=kind; }
    }

    internal readonly struct TimelineContact
    {
        public readonly int Tick,BodyA,BodyB,RootA,RootB;
        public readonly float Closing;
        public TimelineContact(int tick,int a,int b,float closing)
        {Tick=tick;BodyA=a;BodyB=b;RootA=SpellModel.RootId(a);RootB=SpellModel.RootId(b);Closing=closing;}
        public bool HasRoot(int root)=>RootA==root||RootB==root;
        public int OtherRoot(int root)=>RootA==root?RootB:RootA;
    }

    internal sealed class RoundTrace
    {
        private readonly List<IReadOnlyList<BodyState>> frames = new();
        public readonly IReadOnlyList<IReadOnlyList<BodyState>> Frames;
        // The first decisive tick fixes the result; later breaks are visual only.
        public int BrokenVials { get; private set; }
        public int DecisionTick { get; private set; } = -1;
        private readonly int[] breakTicks = {-1,-1};
        public int BreakTick(int vial) => breakTicks[vial];
        public int VisualBrokenMaskAt(int tick) =>
            (breakTicks[0]>=0&&tick>=breakTicks[0]?1:0) |
            (breakTicks[1]>=0&&tick>=breakTicks[1]?2:0);
        internal void LockDecision(int tick,int broken)
        {
            if(DecisionTick>=0||broken==0)return;
            DecisionTick=tick;BrokenVials=broken;
        }
        public int DirectBreakMask { get; private set; }
        public bool Complete { get; private set; }
        public int PeakSpellBodies {get;private set;}
        public int PeakRootFragments {get;private set;}
        public int PeakSideBodies {get;private set;}
        public bool BodyBudgetSaturated=>PeakSpellBodies>=SpellModel.MaxSpellBodies||PeakRootFragments>=SpellModel.MaxRootFragments||PeakSideBodies>=SpellModel.MaxSideBodies;
        public int MaxSubstepsUsed {get;private set;}=1;
        public int MaxSubstepsRequired {get;private set;}=1;
        public int SubdividedTicks {get;private set;}
        public int SaturatedTicks {get;private set;}
        public float MaxPredictedRelativeStep {get;private set;}
        internal void RecordSubsteps(int used,int required,bool saturated,float maxPredicted)
        {
            MaxSubstepsUsed=math.max(MaxSubstepsUsed,used);
            MaxSubstepsRequired=math.max(MaxSubstepsRequired,required);
            if(used>1)SubdividedTicks++;
            if(saturated)SaturatedTicks++;
            MaxPredictedRelativeStep=math.max(MaxPredictedRelativeStep,maxPredicted);
        }
        private readonly List<CollisionSample> contacts = new();
        private readonly List<TimelineContact> timelineContacts=new();
        private readonly Dictionary<(int,int),int> contactAtTick=new();
        private int contactTick=-1;
        internal const float TimelineContactSpeed=.45f;
        internal const int TimelineContactCap=32768;
        internal IReadOnlyList<TimelineContact> TimelineContacts=>timelineContacts;
        internal void RecordTimelineContact(int tick,int a,int b,float closing)
        {
            if(closing<TimelineContactSpeed||!math.isfinite(closing))return;
            var value=new TimelineContact(tick,a,b,closing);
            if(value.RootA==value.RootB||value.RootA<0&&value.RootB<0)return;
            if(contactTick!=tick){contactAtTick.Clear();contactTick=tick;}
            var pair=(math.min(value.RootA,value.RootB),math.max(value.RootA,value.RootB));
            if(contactAtTick.TryGetValue(pair,out int existing))
            {if(closing>timelineContacts[existing].Closing)timelineContacts[existing]=value;return;}
            if(timelineContacts.Count>=TimelineContactCap)return;
            contactAtTick.Add(pair,timelineContacts.Count);timelineContacts.Add(value);
        }
        private readonly HashSet<(int Tick,int Root)> actionBoundaries=new();
        private readonly HashSet<int> globalActionBoundaries=new();
        internal void MarkActionBoundary(int tick,IReadOnlyList<Lane> lanes)
        {
            foreach(var lane in lanes)
            {
                actionBoundaries.Add((tick,new SpellContext(lane.Side,lane.Slot).ObjectId));
                foreach(var card in lane.Whites)
                    if(card.Kind==CardKind.RepulseArea)globalActionBoundaries.Add(tick);
            }
        }
        internal bool HasPoseBoundary(int tick,int bodyId) =>
            globalActionBoundaries.Contains(tick)||actionBoundaries.Contains((tick,SpellModel.RootId(bodyId)))||
            VisualBrokenMaskAt(tick)!=VisualBrokenMaskAt(tick-1);
        public readonly IReadOnlyList<CollisionSample> Contacts;
        internal readonly bool CaptureContacts;
        public RoundTrace(bool captureContacts = false)
        {
            Frames = frames.AsReadOnly();
            Contacts = contacts.AsReadOnly();
            CaptureContacts = captureContacts;
        }
        internal void RecordContact(CollisionSample hit)
        {
            for(int vial=0;vial<2;vial++)
                if((hit.BrokenMask&(1<<vial))!=0&&breakTicks[vial]<0)breakTicks[vial]=hit.Tick;
            if (hit.BreakKind == "direct") DirectBreakMask |= hit.BrokenMask;
            if (CaptureContacts || hit.BrokenMask != 0) contacts.Add(hit);
        }
        public RoundTrace(BodyState[][] frames, int brokenVials) : this()
        {
            foreach (var frame in frames) Add(frame);
            Finish(brokenVials);
        }
        private void RecordBodyBudget(BodyState[] frame)
        {
            if(frames.Count>0&&frames[frames.Count-1].Count==frame.Length)return;
            int count=0,left=0;
            var roots=new Dictionary<int,int>();
            foreach(var body in frame)if(body.Id>=0)
            {
                count++;if(SpellModel.IsLeftObject(body.Id))left++;int root=SpellModel.RootId(body.Id);
                roots.TryGetValue(root,out int prior);roots[root]=prior+1;
                PeakRootFragments=math.max(PeakRootFragments,prior+1);
            }
            PeakSpellBodies=math.max(PeakSpellBodies,count);
            PeakSideBodies=math.max(PeakSideBodies,math.max(left,count-left));
        }
        internal void Add(BodyState[] frame){RecordBodyBudget(frame);frames.Add(System.Array.AsReadOnly(frame));}
        internal void Replace(BodyState[] frame){RecordBodyBudget(frame);frames[frames.Count-1]=System.Array.AsReadOnly(frame);}
        // Checkpoints exist only where the full solver already rebuilds its
        // world. Resuming inside a native segment would lose solver context.
        internal sealed class Checkpoint
        {
            public int Tick, ContactCount, TimelineCount, PeakBodies, PeakRoot, PeakSide, MaxUsed, MaxRequired, Subdivided, Saturated, DirectMask;
            public float MaxPredicted;
            public BodyState[] Bodies;
        }
        internal readonly SortedDictionary<int,Checkpoint> Checkpoints=new();
        internal BodyState[] Opening;
        internal SortedDictionary<int,List<Lane>> Schedule;
        internal int SubstepCap;
        internal int ReusedTicks;
        internal void RecordCheckpoint(int tick,BodyState[] bodies)
        {
            if(tick<=0||DecisionTick>=0)return;
            // Frames at an action boundary are post-action, so keep the exact
            // pre-action state separately, along with prefix diagnostic counters.
            Checkpoints[tick]=new Checkpoint{Tick=tick,Bodies=(BodyState[])bodies.Clone(),
                ContactCount=contacts.Count,TimelineCount=timelineContacts.Count,
                PeakBodies=PeakSpellBodies,PeakRoot=PeakRootFragments,PeakSide=PeakSideBodies,
                MaxUsed=MaxSubstepsUsed,MaxRequired=MaxSubstepsRequired,Subdivided=SubdividedTicks,
                Saturated=SaturatedTicks,MaxPredicted=MaxPredictedRelativeStep,DirectMask=DirectBreakMask};
        }
        internal void RestorePrefix(RoundTrace previous,Checkpoint at)
        {
            for(int i=0;i<at.Tick;i++)frames.Add(previous.frames[i]);
            for(int i=0;i<at.ContactCount;i++)contacts.Add(previous.contacts[i]);
            for(int i=0;i<at.TimelineCount;i++)timelineContacts.Add(previous.timelineContacts[i]);
            foreach(var boundary in previous.actionBoundaries)if(boundary.Tick<at.Tick)actionBoundaries.Add(boundary);
            foreach(int tick in previous.globalActionBoundaries)if(tick<at.Tick)globalActionBoundaries.Add(tick);
            foreach(var checkpoint in previous.Checkpoints)
                if(checkpoint.Key<at.Tick)Checkpoints.Add(checkpoint.Key,checkpoint.Value);
            PeakSpellBodies=at.PeakBodies;PeakRootFragments=at.PeakRoot;PeakSideBodies=at.PeakSide;
            MaxSubstepsUsed=at.MaxUsed;MaxSubstepsRequired=at.MaxRequired;SubdividedTicks=at.Subdivided;
            SaturatedTicks=at.Saturated;MaxPredictedRelativeStep=at.MaxPredicted;DirectBreakMask=at.DirectMask;
            ReusedTicks=at.Tick;
        }
        internal void Finish(int broken)
        {
            LockDecision(frames.Count-1,broken);
            for(int vial=0;vial<2;vial++)
                if((broken&(1<<vial))!=0&&breakTicks[vial]<0)breakTicks[vial]=DecisionTick;
            Complete=true;
        }
    }

    // Main thread owns all published frames and the job handle. A cancelled
    // generation is never resumed; its outstanding native jobs are retired only
    // after completion, before world/context/collider memory is disposed.
    internal sealed class PhysicsFence
    {
        private JobHandle handle;
        public bool Pending {get;private set;}
        public bool UseWorker {get;set;}=true;
        public int JobsStarted {get;private set;}
        public int MainSteps {get;private set;}
        public int BatchLimit {get;set;}=1;
        public int MaxBatch {get;set;}=4;
        public int BatchesStarted {get;private set;}
        public void RecordMainStep()=>MainSteps++;
        public bool IsCompleted=>!Pending||handle.IsCompleted;
        public void Start(JobHandle next,int jobs=1){handle=next;Pending=true;JobsStarted+=jobs;BatchesStarted++;JobHandle.ScheduleBatchedJobs();}
        public void Complete(){if(!Pending)return;handle.Complete();Pending=false;}
    }

    // One deterministic solver iterator; callers choose how many steps to consume per GUI frame.
    internal sealed class RoundCalculation : System.IDisposable
    {
        public readonly RoundTrace Trace;
        private IEnumerator<int> steps;
        private readonly PhysicsFence fence;
        internal bool PendingJob => fence?.Pending==true;
        internal bool JobReady => fence==null||fence.IsCompleted;
        internal int WorkerJobs=>fence?.JobsStarted??0;
        internal int MainSteps=>fence?.MainSteps??0;
        internal int WorkerBatches=>fence?.BatchesStarted??0;
        internal void SetWorker(bool useWorker){if(fence!=null)fence.UseWorker=useWorker;}
        internal void SetMaxBatch(int max){if(fence!=null)fence.MaxBatch=math.clamp(max,1,4);}
        internal RoundCalculation(IReadOnlyList<BodyState> snapshot,IReadOnlyList<Lane> lanes,bool captureContacts=false,
            bool scheduledPhysics=false,bool asynchronous=false,int substepCap=ArenaSimulation.DefaultSubstepCap,RoundTrace previous=null)
        {
            Trace = new RoundTrace(captureContacts);
            Trace.Opening=System.Linq.Enumerable.ToArray(snapshot);
            Trace.Schedule=SpellModel.Schedule(lanes,ArenaSimulation.TickRate);
            Trace.SubstepCap=substepCap;
            var resume=ArenaSimulation.FindCheckpoint(previous,Trace);
            if(resume!=null)Trace.RestorePrefix(previous,resume);
            fence=scheduledPhysics&&asynchronous?new PhysicsFence():null;
            steps = ArenaSimulation.Generate(snapshot,lanes,Trace,scheduledPhysics,fence,substepCap,resume).GetEnumerator();
            Advance(1);
        }
        internal void Advance(int limit, double milliseconds = double.PositiveInfinity)
        {
            if (steps == null) return;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            int initial=Trace.Frames.Count;
            for (int i = 0; i < limit; i++)
            {
                if(fence!=null)fence.BatchLimit=math.clamp(limit-(Trace.Frames.Count-initial),1,fence.MaxBatch);
                if (!steps.MoveNext() || Trace.Complete) { Dispose(); break; }
                // A waiting sentinel does not publish a frame and immediately
                // returns control to the player rather than spinning or blocking.
                if(steps.Current<0||timer.Elapsed.TotalMilliseconds>=milliseconds)break;
            }
        }
        // A paused preview requests an absolute recorded tick, not a new simulation.
        // Count includes tick zero. Never consume a physics step beyond the requested frame.
        internal void AdvanceTo(int targetTick, int limit, double milliseconds = double.PositiveInfinity)
        {
            int remaining = math.max(0, targetTick - (Trace.Frames.Count - 1));
            if (remaining > 0) Advance(math.min(limit, remaining), milliseconds);
        }

        internal bool TryRetire()
        {
            if(!JobReady)return false;
            Dispose();return true;
        }
        public void Dispose()
        {
            steps?.Dispose();
            steps = null;
        }
    }

    // Same immediate solver as the synchronous path, but with context and
    // persistent event buffers allocated on the main thread ahead of scheduling.
    // Unity Physics explicitly supports passing this initialized context to a job.
    internal struct ImmediatePhysicsJob : IJob
    {
        public SimulationStepInput Input;
        public SimulationContext Context;
        public bool BuildStatic;
        public void Execute()
        {
            Input.World.CollisionWorld.BuildBroadphase(ref Input.World,Input.TimeStep,Input.Gravity,BuildStatic);
            Simulation.StepImmediate(Input,ref Context);
        }
    }

    internal static class ArenaSimulation
    {
        public const int TickRate = 120;
        public const int DefaultSubstepCap=8;
        private const float Step = 1f / TickRate;
        public const int ReplaySeconds = 30;
        public const int PostRollTicks = TickRate;
        public const int MaxRecordedTick = TickRate * ReplaySeconds + PostRollTicks;
        private const int Horizon = TickRate * ReplaySeconds;
        internal const float BreakSpeed = 2.35f;
        internal const float DirectBreakSpeed = 4.5f;
        private const float RestLinearSpeed = .035f;
        private const float RestAngularSpeed = .08f;
        private const int RestTicks = TickRate / 2;
        public static float3 FloorSize => new float3(16f, .5f, 6f);
        public static float3 FloorCenter => new float3(0, -.25f, .6f);
        public static float3 LowerFloorSize => new float3(64f, .5f, 48f);
        public static float3 LowerFloorCenter => new float3(0, -1.05f, .6f);
        public static float GroundY => LowerFloorCenter.y + LowerFloorSize.y * .5f;
        public static float3 VialSize => new float3(.58f, .68f, .58f);
        public static float3 PedestalSize=>PedestalGeometry.BoundsSize;
        public static float3 PedestalBoundsCenter(int side)=>new float3(side*4f,PedestalGeometry.SupportHeight*.5f,0);
        public static float3 Pedestal(int side) => new float3(side * 4f, SpellModel.PedestalHeight / 2f, 0);
        public static BodyState[] OpeningSnapshot() => new[] { OpeningVial(-1), OpeningVial(1) };
        private static BodyState OpeningVial(int side)
        {
            var rotation=quaternion.RotateZ(math.radians(2f*side));
            float lowest=float.PositiveInfinity;
            foreach(var profile in RoundGeometry.VialProfile)
                for(int i=0;i<16;i++)
                {
                    float angle=2f*math.PI*i/16;
                    var point=new float3(math.cos(angle)*profile.y*VialSize.x,profile.x*VialSize.y,math.sin(angle)*profile.y*VialSize.x);
                    lowest=math.min(lowest,math.rotate(rotation,point).y);
                }
            var pos=SpellModel.Vial(side);
            pos.y=PedestalGeometry.SupportHeight-lowest;
            return new BodyState(SpellModel.VialId(side),pos,float3.zero,rotation,mass:.24f);
        }
        internal static bool IsVial(int id)=>id==SpellModel.VialId(-1)||id==SpellModel.VialId(1);
        public const float CubeSize = SpellModel.BaseSize;

        // Both preview and commit call this entry point. The world and context are local to the call.
        public static RoundTrace Evaluate(IReadOnlyList<BodyState> snapshot,IReadOnlyList<Lane> lanes,bool captureContacts=false,bool scheduledPhysics=false,int substepCap=DefaultSubstepCap)
        {
            using var calculation=Begin(snapshot,lanes,captureContacts,scheduledPhysics,false,substepCap);
            while (!calculation.Trace.Complete) calculation.Advance(int.MaxValue);
            return calculation.Trace;
        }

        public static RoundCalculation Begin(IReadOnlyList<BodyState> snapshot,IReadOnlyList<Lane> lanes,bool captureContacts=false,
            bool scheduledPhysics=false,bool asynchronous=false,int substepCap=DefaultSubstepCap,RoundTrace previous=null)
        {
            if(!SpellFunctions.ValidLayout(lanes))throw new System.ArgumentException("Spell composition exceeds limits.");
            return new RoundCalculation(System.Linq.Enumerable.ToArray(snapshot), OrderAndExpandLanes(lanes),captureContacts,scheduledPhysics,asynchronous,substepCap,previous);
        }

        private static Lane[] OrderAndExpandLanes(IReadOnlyList<Lane> lanes)
        {
            // Copy the layout into immutable batches before it can be edited in another UI event.
            var ordered = new Lane[lanes.Count];
            for (int i = 0; i < lanes.Count; i++)
                ordered[i] = new Lane(lanes[i].Side, lanes[i].Slot,
                    SpellFunctions.Expand(lanes[i].Whites));
            System.Array.Sort(ordered, (a, b) => a.Side == b.Side ? a.Slot.CompareTo(b.Slot) : a.Side.CompareTo(b.Side));
            return ordered;
        }

        internal static RoundTrace.Checkpoint FindCheckpoint(RoundTrace previous,RoundTrace next)
        {
            if(previous?.Schedule==null||previous.Opening==null||previous.SubstepCap!=next.SubstepCap||
                previous.CaptureContacts!=next.CaptureContacts||!System.Linq.Enumerable.SequenceEqual(previous.Opening,next.Opening))return null;
            var keys=new SortedSet<int>(previous.Schedule.Keys);keys.UnionWith(next.Schedule.Keys);
            RoundTrace.Checkpoint best=null;
            foreach(int tick in keys)
            {
                bool oldHas=previous.Schedule.TryGetValue(tick,out var old);
                bool newHas=next.Schedule.TryGetValue(tick,out var upcoming);
                // A newly inserted/removed boundary changes native segment
                // construction. Use only a checkpoint that both schedules had.
                if(oldHas&&newHas&&previous.Checkpoints.TryGetValue(tick,out var candidate)&&
                    previous.Frames.Count>=tick)best=candidate;
                if(!oldHas||!newHas||!DuelPrototype.SameLanes(old,upcoming))break;
            }
            return best;
        }
        // CurrentReplay.Frames[tick] is after every same-tick action. The editor
        // uses the retained exact pre-batch checkpoint plus canonical batch prefix.
        internal static bool TryResolvePlannedPush(RoundTrace trace,IReadOnlyList<BodyState> currentOpening,
            IReadOnlyList<Lane> lanes,int side,int slot,int cardIndex,out Card replacement)
        {
            replacement=default;
            if(trace?.Schedule==null || trace.Opening==null || currentOpening==null || lanes==null ||
                (side!=-1 && side!=1) || !SpellFunctions.ValidLayout(lanes))return false;
            Lane selected=default;bool found=false;
            foreach(var lane in lanes)if(lane.Side==side && lane.Slot==slot)
            {if(found)return false;selected=lane;found=true;}
            if(!found || cardIndex<0 || cardIndex>=selected.Whites.Count)return false;
            var card=selected.Whites[cardIndex];replacement=card;
            if(card.Kind!=CardKind.Push || !System.Linq.Enumerable.SequenceEqual(trace.Opening,currentOpening))return false;
            var current=SpellModel.Schedule(OrderAndExpandLanes(lanes),TickRate);
            if(current.Count!=trace.Schedule.Count)return false;
            foreach(var entry in current)
                if(!trace.Schedule.TryGetValue(entry.Key,out var old) || !DuelPrototype.SameLanes(entry.Value,old))return false;
            int tick=0,index=0;
            for(int i=0;i<cardIndex;i++)
                foreach(var prior in SpellFunctions.Expand(new[]{selected.Whites[i]}))
                {
                    if(prior.Kind==CardKind.Pause){tick+=SpellModel.PauseTicks(prior,TickRate);index=0;}
                    else index++;
                }
            if(tick>=Horizon || trace.Frames.Count<=tick || trace.DecisionTick>=0 && trace.DecisionTick<=tick ||
                !trace.Schedule.TryGetValue(tick,out var batch))return false;
            BodyState[] before;
            if(tick==0)before=SpellModel.Compose(trace.Opening,System.Array.Empty<Lane>());
            else if(trace.Checkpoints.TryGetValue(tick,out var checkpoint))before=(BodyState[])checkpoint.Bodies.Clone();
            else return false;
            var prefix=new List<Lane>();bool matched=false;
            foreach(var lane in batch)
            {
                if(lane.Side!=side || lane.Slot!=slot){prefix.Add(lane);continue;}
                if(index>=lane.Whites.Count || !lane.Whites[index].Equals(card))return false;
                if(index>0)
                {
                    var cards=new Card[index];for(int i=0;i<index;i++)cards[i]=lane.Whites[i];
                    prefix.Add(new Lane(side,slot,cards));
                }
                matched=true;break;
            }
            if(!matched)return false;
            before=ArenaEffects.ApplyBatchPrefix(before,batch,prefix,tick);
            var root=new SpellContext(side,slot).ObjectId;
            BodyState actor=default,vial=default;int actors=0,targets=0;
            foreach(var body in before)
            {
                if(body.Id>=0 && SpellModel.RootId(body.Id)==root){actor=body;actors++;}
                if(body.Id==SpellModel.VialId(-side)){vial=body;targets++;}
            }
            // A single editable direction cannot meaningfully promise a target
            // for fragments, liquids, or a temporarily immobilized piece.
            return actors==1 && targets==1 && actor.Effects.HoldUntil<=tick &&
                SpellModel.TryResolvePushVector(card,actor,vial.Position,out replacement,Horizon-tick);
        }

        internal static IEnumerable<int> Generate(IReadOnlyList<BodyState> snapshot,IReadOnlyList<Lane> lanes,RoundTrace trace,bool scheduledPhysics=false,PhysicsFence fence=null,int substepCap=DefaultSubstepCap,RoundTrace.Checkpoint resume=null)
        {
            var schedule = trace.Schedule ?? SpellModel.Schedule(lanes, TickRate);
            var bodies = resume==null?SpellModel.Compose(snapshot, System.Array.Empty<Lane>()):(BodyState[])resume.Bodies.Clone();
            int elapsed = resume?.Tick??0;
            trace.RecordCheckpoint(elapsed,bodies);
            if (schedule.TryGetValue(elapsed, out var initial))
            { trace.MarkActionBoundary(elapsed,initial); bodies = ArenaEffects.ApplyBatch(bodies,initial,elapsed); }
            trace.Add(bodies);
            yield return elapsed;
            bool pendingBeyondHorizon = false;
            foreach (var entry in schedule)
            {
                if (entry.Key <= elapsed) continue;
                if (entry.Key > Horizon) { pendingBeyondHorizon = true; break; }
                foreach (var step in SimulateWithRebuild(bodies, entry.Key - elapsed,trace,elapsed,scheduledPhysics:scheduledPhysics,fence:fence,substepCap:substepCap))
                {
                    if(step.Frame==null){yield return -1;continue;}
                    bodies = step.Frame;
                    elapsed++;
                    // At action boundaries publish the post-action frame only, unless a
                    // decisive collision occurs on that tick before the next action.
                    if (elapsed < entry.Key || step.Broken != 0)
                    {
                        if(step.Broken!=0)bodies=GlassShards.ReplaceBroken(bodies,step.Broken);
                        trace.Add(bodies);
                        trace.LockDecision(elapsed,step.Broken);
                        yield return elapsed;
                    }
                    if (trace.DecisionTick >= 0) break;
                }
                if (trace.DecisionTick >= 0) break;
                trace.RecordCheckpoint(elapsed,bodies);
                trace.MarkActionBoundary(elapsed,entry.Value);
                bodies = ArenaEffects.ApplyBatch(bodies,entry.Value,elapsed);
                trace.Add(bodies);
                yield return elapsed;
            }
            if (trace.DecisionTick < 0)
            {
                foreach (var step in SimulateWithRebuild(bodies, Horizon - elapsed, trace, elapsed, allowRestStop:!pendingBeyondHorizon,scheduledPhysics:scheduledPhysics,fence:fence,substepCap:substepCap))
                {
                    if(step.Frame==null){yield return -1;continue;}
                    bodies=step.Broken!=0?GlassShards.ReplaceBroken(step.Frame,step.Broken):step.Frame;
                    trace.Add(bodies);
                    elapsed++;
                    trace.LockDecision(elapsed,step.Broken);
                    yield return elapsed;
                    if(trace.DecisionTick>=0)break;
                }
            }
            // One real second of recorded physical motion, no additional spells or
            // changes to the first outcome. No artificial frozen-frame hold.
            if(trace.DecisionTick>=0)
            {
                int end=trace.DecisionTick+PostRollTicks,broken=trace.BrokenVials;
                while(elapsed<end)
                {
                    bool rebuild=false;
                    foreach(var step in SimulateWithRebuild(bodies,end-elapsed,trace,elapsed,alreadyBroken:broken,scheduledPhysics:scheduledPhysics,fence:fence,substepCap:substepCap))
                    {
                        if(step.Frame==null){yield return -1;continue;}
                        rebuild=(step.Broken&~broken)!=0;
                        bodies=rebuild?GlassShards.ReplaceBroken(step.Frame,step.Broken&~broken):step.Frame;
                        broken=step.Broken;
                        trace.Add(bodies);elapsed++;
                        yield return elapsed;
                        if(rebuild)break;
                    }
                    if(!rebuild)break;
                }
            }
            trace.Finish(trace.BrokenVials);
        }

        // A non-vial body that loses all integrity is removed from the next
        // physical world, never merely hidden by the view.
        private static bool MaterialWorldChanged(BodyState[] prior,BodyState[] next)
        {
            if(prior.Length!=next.Length)return true;
            for(int i=0;i<prior.Length;i++)if(prior[i].Shape!=next[i].Shape)return true;
            return false;
        }
        private static IEnumerable<(BodyState[] Frame, int Broken)> SimulateWithRebuild(
            BodyState[] bodies,int duration,RoundTrace trace,int startTick,bool allowRestStop=false,
            int alreadyBroken=0,bool scheduledPhysics=false,PhysicsFence fence=null,int substepCap=DefaultSubstepCap)
        {
            int elapsed=0;
            while(elapsed<duration)
            {
                bool rebuild=false;
                foreach(var step in SimulateSegment(bodies,duration-elapsed,trace,startTick+elapsed,
                    allowRestStop,alreadyBroken,scheduledPhysics,fence,substepCap))
                {
                    if(step.Frame==null){yield return step;continue;}
                    rebuild=MaterialWorldChanged(bodies,step.Frame);
                    bodies=step.Frame;elapsed++;
                    yield return step;
                    if(step.Broken!=alreadyBroken)yield break;
                    if(rebuild)break;
                }
                if(!rebuild)yield break;
            }
        }

        // Every allocation retained across yields is persistent or a managed value. The
        // iterator's finally disposes the solver even when the player edits/cancels a preview.
        private static IEnumerable<(BodyState[] Frame, int Broken)> SimulateSegment(BodyState[] bodies, int duration,
            RoundTrace trace,int startTick,bool allowRestStop=false,int alreadyBroken=0,bool scheduledPhysics=false,PhysicsFence fence=null,int substepCap=DefaultSubstepCap)
        {
            if (duration == 0) yield break;
            if (bodies.Length == 0)
            {
                for (int tick = 0; tick < duration && (!allowRestStop || tick < RestTicks); tick++)
                    yield return (bodies, 0);
                yield break;
            }

            int n = bodies.Length, broken = alreadyBroken;
            var bodyShapes = new BlobAssetReference<Collider>[n];
            var floorShape = Shape(FloorSize, .84f);
            var lowerFloorShape = Shape(LowerFloorSize, .71f);
            var vialShape = VialCollider();
            var pedestalShape = PedestalCollider();
            var world = new PhysicsWorld(4, n, 0);
            var context = new SimulationContext();
            var buildStatic=scheduledPhysics?new NativeReference<int>(Allocator.Persistent):default;
            JobHandle stepHandle=default;
            SimulationContext[] batchContexts=null;
            NativeArray<float> batchRadii=default;
            NativeArray<float3> batchBefore=default;
            NativeArray<OuterTickResult> batchResults=default;
            NativeArray<MotionData> batchOutMotion=default;
            NativeArray<MotionVelocity> batchOutVelocity=default;
            const int maxBatch=4;
            int batchCap=1;
            int vial0=-1,vial1=-1;
            double batchMsPerTick=8,prepareMsPerTick=1;
            float batchTolerance=0;
            bool batchingAllowed=System.Environment.GetEnvironmentVariable("ORDER_DISABLE_BATCH_WORKER")!="1";
            try
            {
                var rigid = world.Bodies;
                var motion = world.MotionDatas;
                var velocity = world.MotionVelocities;

                for (int i = 0; i < n; i++)
                {
                    var pose = new RigidTransform(bodies[i].Rotation, bodies[i].Position);
                    bool isVial = IsVial(bodies[i].Id);
                    var shape = isVial ? vialShape : DynamicShape(bodies[i]);
                    if (!isVial) bodyShapes[i] = shape;
                    rigid[i] = Body(shape, pose, i, bodies[i].Scale);
                    var mass = shape.Value.MassProperties;
                    var physicalMass = bodies[i].Mass;
                    mass.Scale(bodies[i].Scale);
                    var bodyFromMotion = mass.MassDistribution.Transform;
                    motion[i] = new MotionData
                    {
                        WorldFromMotion = math.mul(pose, bodyFromMotion),
                        BodyFromMotion = bodyFromMotion,
                        LinearDamping = .025f,
                        AngularDamping = .08f
                    };
                    velocity[i] = new MotionVelocity
                    {
                        InverseMass = math.rcp(physicalMass),
                        InverseInertia = math.rcp(mass.MassDistribution.InertiaTensor * physicalMass),
                        AngularExpansionFactor = mass.AngularExpansionFactor,
                        LinearVelocity = bodies[i].Velocity,
                        AngularVelocity = math.rotate(math.inverse(bodyFromMotion.rot), bodies[i].AngularVelocity),
                        GravityFactor = 1f
                    };
                }
                rigid[n] = Body(floorShape, new RigidTransform(quaternion.identity, FloorCenter), n);
                rigid[n + 1] = Body(lowerFloorShape, new RigidTransform(quaternion.identity, LowerFloorCenter), n + 1);
                rigid[n + 2] = Body(pedestalShape, new RigidTransform(quaternion.identity, Pedestal(-1)), n + 2);
                rigid[n + 3] = Body(pedestalShape, new RigidTransform(quaternion.identity, Pedestal(1)), n + 3);
                world.UpdateIndexMaps();

                var gravity = new float3(0, -9.81f, 0);
                var input = new SimulationStepInput
                {
                    World = world, TimeStep = Step, Gravity = gravity, NumSolverIterations = 6,
                    NumSubsteps = 1, SynchronizeCollisionWorld = false
                };
                bool special=false;
                foreach(var actor in bodies)special|=actor.Effects.HasAny||WaterPhysics.IsDroplet(actor.Shape);
                var effects=special?new BodyEffects[n]:null;
                var baseline=special?new MotionVelocity[n]:null;
                if(special)
                    for(int i=0;i<n;i++){effects[i]=bodies[i].Effects;baseline[i]=velocity[i];}
                // First prototype only batches continuous ordinary motion.
                // Long-lived managed spell effects use the proven single-step job,
                // never the synchronous main-thread solver.
                if(batchingAllowed&&!special&&scheduledPhysics&&fence!=null&&substepCap<=8)
                {
                    batchCap=n>64?1:n>32?2:maxBatch;
                    if(System.Environment.GetEnvironmentVariable("ORDER_SINGLE_OUTER_JOB")=="1")batchCap=1;
                    batchContexts=new SimulationContext[8*batchCap];
                    batchRadii=new NativeArray<float>(n,Allocator.Persistent);
                    batchBefore=new NativeArray<float3>(n*8*batchCap,Allocator.Persistent);
                    batchResults=new NativeArray<OuterTickResult>(batchCap,Allocator.Persistent);
                    batchOutMotion=new NativeArray<MotionData>(n*batchCap,Allocator.Persistent);
                    batchOutVelocity=new NativeArray<MotionVelocity>(n*batchCap,Allocator.Persistent);
                    for(int i=0;i<n;i++){if(bodies[i].Id==SpellModel.VialId(-1))vial0=i;if(bodies[i].Id==SpellModel.VialId(1))vial1=i;}
                    float min=float.PositiveInfinity;
                    for(int i=0;i<n;i++){var d=SubstepGeometry(bodies[i]);batchRadii[i]=d.Radius;min=math.min(min,d.MinDimension);}
                    batchTolerance=math.max(.005f,math.min(.05f,min*.125f));
                }
                var impacts = new float[n];
                var before = new float3[n];
                var supports = new int[n + 4];
                int resting = 0;
                BodyState[] scratchA=null,scratchB=null;

                void RecordContacts(CollisionEvents events,int contactTick,System.Func<int,float3> priorVelocity)
                {
                    foreach (var hit in events)
                    {
                        int a = hit.BodyIndexA, b = hit.BodyIndexB;
                        if (allowRestStop) JoinSupports(supports, a, b);
                        // Unity's contact normal points from B toward A; only approaching
                        // normal velocity can break glass, not a fast tangential slide.
                        float closing = NormalClosingSpeed(a < n ? priorVelocity(a) : float3.zero,
                            b < n ? priorVelocity(b) : float3.zero, hit.Normal);
                        if(special)ArenaEffects.ReflectContact(effects,velocity,a,b,hit.Normal,closing,startTick+contactTick);
                        // Accumulate the largest normal impact per body per
                        // outer tick; additional solver substeps cannot multiply damage.
                        if(a<n && !IsVial(bodies[a].Id) && !GlassShards.IsShard(bodies[a].Id))
                            impacts[a]=math.max(impacts[a],MaterialDamage.Impact(MaterialDamage.Of(bodies[a]),bodies[a].Mass,
                                b<n?bodies[b].Mass:float.PositiveInfinity,closing));
                        if(b<n && !IsVial(bodies[b].Id) && !GlassShards.IsShard(bodies[b].Id))
                            impacts[b]=math.max(impacts[b],MaterialDamage.Impact(MaterialDamage.Of(bodies[b]),bodies[b].Mass,
                                a<n?bodies[a].Mass:float.PositiveInfinity,closing));
                        int mask = 0;
                        string kind = null;
                        int floorVial = a == n || a == n + 1 ? b : b == n || b == n + 1 ? a : -1;
                        if (floorVial >= 0 && floorVial < n && IsVial(bodies[floorVial].Id) &&
                            priorVelocity(floorVial).y <= -BreakSpeed)
                        {
                            mask = VialMask(bodies[floorVial].Id);
                            kind = "floor";
                        }
                        else if (a < n && b < n && closing >= DirectBreakSpeed)
                        {
                            mask = VialMask(bodies[a].Id) | VialMask(bodies[b].Id);
                            if (mask != 0) kind = "direct";
                        }
                        // Preserve the established floor/direct glass threshold
                        // as a one-hit loss of integrity in the common damage model.
                        if(a<n && (mask&VialMask(bodies[a].Id))!=0)impacts[a]=1f;
                        if(b<n && (mask&VialMask(bodies[b].Id))!=0)impacts[b]=1f;
                        // Mark each first break only once; still preserve simultaneous bits.
                        int newBreak = mask & ~broken;
                        broken |= mask;
                        trace.RecordTimelineContact(startTick+contactTick+1,a<n?bodies[a].Id:StaticBodyId(a-n),
                            b<n?bodies[b].Id:StaticBodyId(b-n),closing);
                        if (trace.CaptureContacts || newBreak != 0)
                            trace.RecordContact(new CollisionSample(startTick + contactTick + 1,
                                a < n ? bodies[a].Id : StaticBodyId(a-n),
                                b < n ? bodies[b].Id : StaticBodyId(b-n),
                                hit.Normal, closing, newBreak, newBreak != 0 ? kind : null));
                    }

                }
                BodyState[] ApplyMaterialFrame(BodyState[] prior,BodyState[] frame,int tick)
                {
                    MaterialDamage.AdvanceFrame(prior,frame,impacts,startTick+tick,Step);
                    var removed=0;
                    for(int i=0;i<frame.Length;i++)
                    {
                        if(!frame[i].Condition.Broken)continue;
                        if(IsVial(frame[i].Id))broken|=VialMask(frame[i].Id);
                        else if(!GlassShards.IsShard(frame[i].Id))removed++;
                    }
                    if(removed==0)return frame;
                    var surviving=new BodyState[frame.Length-removed];
                    for(int i=0,j=0;i<frame.Length;i++)
                        if(!frame[i].Condition.Broken||IsVial(frame[i].Id)||GlassShards.IsShard(frame[i].Id))
                            surviving[j++]=frame[i];
                    return surviving;
                }
                for (int tick = 0; tick < duration; tick++)
                {
                    System.Array.Clear(impacts,0,n);
                    var tickPrior=bodies;
                    if(allowRestStop)
                    {
                        for(int i=0;i<n;i++)supports[i]=i;
                        for(int i=n;i<supports.Length;i++)supports[i]=n;
                    }
                    float remaining=Step,maxPredicted=0;
                    int substeps=0,maxRequired=1;
                    bool saturated=false;
                    int cap=math.clamp(substepCap,1,32);
                    BodyState[] next=bodies;
                    if(batchContexts!=null&&fence.UseWorker)
                    {
                        // No chunk crosses a scheduled card boundary. Limit in-flight
                        // work independently of physics, not as a simulation parameter.
                        int requested=math.min(math.min(duration-tick,batchCap),fence.BatchLimit);
                        int count=math.clamp((int)math.floor(System.Math.Min(40/System.Math.Max(1,batchMsPerTick),3/System.Math.Max(.1,prepareMsPerTick))),1,requested);
                        var preparation=System.Diagnostics.Stopwatch.StartNew();
                        input.World=world;input.TimeStep=Step;buildStatic.Value=tick==0?1:0;
                        input.HaveStaticBodiesChanged=buildStatic.AsReadOnly();
                        for(int j=0;j<8*count;j++)batchContexts[j].Reset(input);
                        var timer=System.Diagnostics.Stopwatch.StartNew();
                        JobHandle chain=default;
                        for(int batch=0;batch<count;batch++)
                        {
                            int j=batch*8;
                            var job=new OuterTickJob{Input=input,
                                C0=batchContexts[j],C1=batchContexts[j+1],C2=batchContexts[j+2],C3=batchContexts[j+3],
                                C4=batchContexts[j+4],C5=batchContexts[j+5],C6=batchContexts[j+6],C7=batchContexts[j+7],
                                Radii=batchRadii,Before=batchBefore,Results=batchResults,
                                OutputMotion=batchOutMotion,OutputVelocity=batchOutVelocity,
                                BatchIndex=batch,Vial0=vial0,Vial1=vial1,ExistingBroken=broken,
                                Tolerance=batchTolerance,Duration=Step,Cap=cap,BuildStatic=tick==0&&batch==0};
                            chain=job.Schedule(chain);
                        }
                        stepHandle=chain;fence.Start(stepHandle,count);
                        prepareMsPerTick=.5*prepareMsPerTick+.5*preparation.Elapsed.TotalMilliseconds/count;
                        while(!fence.IsCompleted)yield return (null,broken);
                        fence.Complete();
                        // Poll latency is included conservatively in the duration estimate.
                        batchMsPerTick=.5*batchMsPerTick+.5*timer.Elapsed.TotalMilliseconds/count;
                        int published=0;
                        for(int batch=0;batch<count;batch++)
                        {
                            var result=batchResults[batch];
                            if(result.Used==0)break; // a prior tick broke a vial
                            if(allowRestStop)
                            {
                                for(int i=0;i<n;i++)supports[i]=i;
                                for(int i=n;i<supports.Length;i++)supports[i]=n;
                            }
                            System.Array.Clear(impacts,0,n);
                            var batchPrior=bodies;
                            for(int i=0;i<result.Used;i++)
                            {
                                int offset=(batch*8+i)*n;
                                RecordContacts(batchContexts[batch*8+i].CollisionEvents,tick+batch,j=>batchBefore[offset+j]);
                            }
                            next=new BodyState[n];
                            for(int i=0;i<n;i++)
                            {
                                var m=batchOutMotion[batch*n+i];var v=batchOutVelocity[batch*n+i];
                                var pose=math.mul(m.WorldFromMotion,math.inverse(m.BodyFromMotion));
                                next[i]=bodies[i].With(position:pose.pos,velocity:v.LinearVelocity,rotation:pose.rot,
                                    angular:math.rotate(m.BodyFromMotion.rot,v.AngularVelocity));
                            }
                            trace.RecordSubsteps(result.Used,result.Required,result.Saturated,result.MaxPredicted);
                            next=ApplyMaterialFrame(batchPrior,next,tick+batch);
                            if(MaterialWorldChanged(batchPrior,next)){yield return (next,broken);yield break;}
                            if(allowRestStop)
                            {
                                bool settled=true;int ground=SupportRoot(supports,n);
                                for(int i=0;i<n&&settled;i++)
                                    settled=SupportRoot(supports,i)==ground&&
                                        math.lengthsq(next[i].Velocity)<=RestLinearSpeed*RestLinearSpeed&&
                                        math.lengthsq(next[i].AngularVelocity)<=RestAngularSpeed*RestAngularSpeed&&
                                        !next[i].Effects.Active(startTick+tick+batch+1)&&math.abs(next[i].Condition.Heat)<.001f;
                                resting=settled?resting+1:0;
                            }
                            bodies=next;published++;
                            yield return (next,broken);
                            if(allowRestStop&&resting>=RestTicks)yield break;
                            if(result.Stop||broken!=alreadyBroken)break;
                        }
                        tick+=published-1;
                        continue;
                    }
                    else
                    while(remaining>0&&substeps<cap)
                    {
                    var bound=SubstepBound(bodies,remaining);
                    int planned=math.min(bound.Required,cap-substeps);
                    float dt=remaining/planned;
                    maxRequired=math.max(maxRequired,substeps+bound.Required);
                    saturated|=bound.Required>cap-substeps;
                    maxPredicted=math.max(maxPredicted,bound.RelativeSpeed*dt);
                    bool last=planned==1;
                    input.TimeStep=dt;
                    if(special)ArenaEffects.BeforeStep(bodies,effects,velocity,motion,baseline,startTick+tick,dt);
                    for (int i = 0; i < n; i++)
                    {
                        before[i] = velocity[i].LinearVelocity;
                        var rb = rigid[i];
                        rb.WorldFromBody = math.mul(motion[i].WorldFromMotion, math.inverse(motion[i].BodyFromMotion));
                        rigid[i] = rb;
                    }
                    if(scheduledPhysics&&(fence==null||fence.UseWorker))
                    {
                        input.World=world;
                        buildStatic.Value=tick==0&&substeps==0?1:0;
                        input.HaveStaticBodiesChanged=buildStatic.AsReadOnly();
                        context.Reset(input);
                        stepHandle=new ImmediatePhysicsJob{Input=input,Context=context,BuildStatic=tick==0&&substeps==0}.Schedule();
                        if(fence!=null)
                        {
                            fence.Start(stepHandle);
                            while(!fence.IsCompleted)yield return (null,broken);
                            fence.Complete();
                        }
                        else stepHandle.Complete();
                    }
                    else
                    {
                        fence?.RecordMainStep();
                        world.CollisionWorld.BuildBroadphase(ref world,dt,gravity,tick==0&&substeps==0);
                        input.World=world;
                        context.Reset(input);
                        Simulation.StepImmediate(input,ref context);
                    }

                    RecordContacts(context.CollisionEvents,tick,i=>before[i]);

                    // Only the outer tick's final immutable frame is retained.
                    // Intermediate scratch buffers are never published to replay.
                    if(last)next=new BodyState[n];
                    else if(ReferenceEquals(bodies,scratchA))next=scratchB??=new BodyState[n];
                    else next=scratchA??=new BodyState[n];
                    for (int i = 0; i < n; i++)
                    {
                        if(special&&last)ArenaEffects.EndStep(effects,velocity,motion,i,startTick+tick+1);
                        var pose = math.mul(motion[i].WorldFromMotion, math.inverse(motion[i].BodyFromMotion));
                        next[i] = bodies[i].With(position: pose.pos, velocity: velocity[i].LinearVelocity, rotation: pose.rot,
                            angular: math.rotate(motion[i].BodyFromMotion.rot, velocity[i].AngularVelocity),
                            effects:special?effects[i]:bodies[i].Effects);
                    }
                    bodies=next;
                    substeps++;
                    remaining=last?0f:math.max(0f,remaining-dt);
                    }
                    trace.RecordSubsteps(substeps,maxRequired,saturated,maxPredicted);
                    next=ApplyMaterialFrame(tickPrior,next,tick);
                    if(MaterialWorldChanged(tickPrior,next)){yield return (next,broken);yield break;}
                    if (allowRestStop)
                    {
                        bool settled = true;
                        int ground = SupportRoot(supports, n);
                        for (int i = 0; i < n && settled; i++)
                            settled = SupportRoot(supports, i) == ground &&
                                math.lengthsq(next[i].Velocity) <= RestLinearSpeed * RestLinearSpeed &&
                                math.lengthsq(next[i].AngularVelocity) <= RestAngularSpeed * RestAngularSpeed &&
                                !next[i].Effects.Active(startTick+tick+1)&&math.abs(next[i].Condition.Heat)<.001f;
                        resting = settled ? resting + 1 : 0;
                    }
                    bodies=next;
                    yield return (next, broken);
                    if (allowRestStop && resting >= RestTicks) yield break;
                }
            }
            finally
            {
                if(scheduledPhysics){fence?.Complete();stepHandle.Complete();buildStatic.Dispose();}
                if(batchContexts!=null)
                {
                    foreach(var c in batchContexts)c.Dispose();
                    batchRadii.Dispose();batchBefore.Dispose();batchResults.Dispose();batchOutMotion.Dispose();batchOutVelocity.Dispose();
                }
                context.Dispose();
                world.Dispose();
                foreach (var shape in bodyShapes) if (shape.IsCreated) shape.Dispose();
                floorShape.Dispose();
                lowerFloorShape.Dispose();
                vialShape.Dispose();
                pedestalShape.Dispose();
            }
        }

        private static (float MinDimension,float Radius) SubstepGeometry(BodyState body)
        {
            float3 dims=IsVial(body.Id)?VialSize:GlassShards.IsShard(body.Id)?GlassShards.Dimensions(body.Id):body.Aspect*(CubeSize*body.Scale);
            float3 minDims=dims;
            if(body.Shape==BodyShape.SphereSegment)
                for(int axis=0;axis<3;axis++)
                    if((body.CutAxes&(1<<axis))!=0)minDims[axis]*=.5f;
            return (math.cmin(minDims),math.length(dims*.5f)+math.length(LocalCenterOfMass(body)));
        }
        internal static (int Required,float RelativeSpeed,float Tolerance) SubstepBound(IReadOnlyList<BodyState> bodies,float remaining)
        {
            float first=0,second=0,minDimension=float.PositiveInfinity;
            foreach(var body in bodies)
            {
                var dimensions=SubstepGeometry(body);
                minDimension=math.min(minDimension,dimensions.MinDimension);
                float radius=dimensions.Radius;
                float surfaceSpeed=math.length(body.Velocity)+math.length(body.AngularVelocity)*radius;
                // Predict gravity and continuous attraction before the step; an
                // impulse from a collision is reconsidered before the next substep.
                if(body.Effects.AttractUntil>0)surfaceSpeed+=math.abs(body.Effects.AttractForce)/body.Mass*remaining;
                if(body.Effects.LinkUntil>0)surfaceSpeed+=30f/body.Mass*remaining;
                if(surfaceSpeed>first){second=first;first=surfaceSpeed;}
                else second=math.max(second,surfaceSpeed);
            }
            float tolerance=math.max(.005f,math.min(.05f,minDimension*.125f));
            float relative=first+second+(bodies.Count>0?19.62f*remaining:0f);
            int required=math.isfinite(relative)?math.max(1,(int)math.ceil(math.min(1000000f,relative*remaining/tolerance))):1000000;
            return (required,relative,tolerance);
        }

        internal static float NormalClosingSpeed(float3 velocityA, float3 velocityB, float3 normalBToA) =>
            math.max(0f,-math.dot(velocityA-velocityB,normalBToA));

        private static int VialMask(int id) => id == SpellModel.VialId(-1) ? 1 :
            id == SpellModel.VialId(1) ? 2 : 0;
        internal static int StaticBodyId(int index) => -10-index;

        // Union collision contacts; a pile is supported if each body is connected by
        // actual solver contacts to some static floor or pedestal. A slow airborne apex
        // and a body outside the room cannot qualify as a resting pile.
        private static int SupportRoot(int[] parents, int index)
        {
            while (parents[index] != index)
            {
                parents[index] = parents[parents[index]];
                index = parents[index];
            }
            return index;
        }

        private static void JoinSupports(int[] parents, int a, int b)
        {
            if (a < 0 || a >= parents.Length || b < 0 || b >= parents.Length) return;
            int first = SupportRoot(parents, a), second = SupportRoot(parents, b);
            if (first != second) parents[first] = second;
        }

        private static RigidBody Body(BlobAssetReference<Collider> shape, RigidTransform pose, int index, float scale = 1f) =>
            new RigidBody
            {
                Collider = shape, WorldFromBody = pose, Scale = scale,
                Entity = new Entity { Index = index + 1, Version = 1 }
            };

        private static readonly Dictionary<(int Axes,int Signs,float3 Aspect),float3> sectionCenters=new();

        // The solver stores translation at the mass centre, while BodyState.Position
        // is the rendered shape origin. Use the same convex hull mass properties:
        // the octant mesh's origin is not generally its centre of mass.
        internal static float3 LocalCenterOfMass(BodyState body)
        {
            if(GlassShards.IsShard(body.Id))return GlassShards.CenterOfMass(body.Id);
            if(body.Shape!=BodyShape.SphereSegment)return float3.zero;
            var key=(body.CutAxes,body.PositiveCuts,body.Aspect);
            if(!sectionCenters.TryGetValue(key,out var center))
            {
                if(sectionCenters.Count>=256)sectionCenters.Clear();
                using var shape=DynamicShape(body);
                center=shape.Value.MassProperties.MassDistribution.Transform.pos;
                sectionCenters.Add(key,center);
            }
            return center*body.Scale;
        }

        internal static float3 WorldCenterOfMass(BodyState body)=>
            body.Position+math.rotate(body.Rotation,LocalCenterOfMass(body));

        internal static Aabb DynamicBounds(BodyState body)
        {
            using var shape=DynamicShape(body);
            return shape.Value.CalculateAabb(RigidTransform.identity,body.Scale);
        }

        private static BlobAssetReference<Collider> DynamicShape(BodyState body)
        {
            if(GlassShards.IsShard(body.Id))return GlassShards.Collider(body.Id);
            if (body.Shape == BodyShape.Box) return Shape(body.Aspect * CubeSize, .84f);
            var material = Material.Default;
            material.Friction = body.Shape==BodyShape.WaterDroplet?.04f:body.Shape==BodyShape.IceDroplet?.3f:.84f;
            material.Restitution = .02f;
            material.CollisionResponse = CollisionResponsePolicy.CollideRaiseCollisionEvents;
            if ((body.Shape == BodyShape.Sphere||WaterPhysics.IsDroplet(body.Shape)) && body.Aspect.x == body.Aspect.y && body.Aspect.y == body.Aspect.z)
            {
                return SphereCollider.Create(new SphereGeometry
                    { Center = float3.zero, Radius = CubeSize * body.Aspect.x * .5f }, CollisionFilter.Default, material);
            }
            var (points, _) = RoundGeometry.SphereSection(body.CutAxes, body.PositiveCuts, cap: false);
            for (int i = 0; i < points.Length; i++)
                points[i] = points[i] * body.Aspect * CubeSize;
            var hull = ConvexHullGenerationParameters.Default;
            hull.BevelRadius = .005f;
            hull.SimplificationTolerance = .004f;
            using var vertices = new NativeArray<float3>(points, Allocator.Temp);
            return ConvexCollider.Create(vertices, hull, CollisionFilter.Default, material);
        }

        // An inexpensive two-part lathed hull follows the real rounded body and narrow
        // neck/cork. A full-size box made invisible corners hit spell objects prematurely.
        internal static BlobAssetReference<Collider> VialCollider()
        {
            const int sides = 16;
            var profile = RoundGeometry.VialProfile;
            var material = Material.Default;
            material.Friction = .18f;
            material.Restitution = .02f;
            material.CollisionResponse = CollisionResponsePolicy.CollideRaiseCollisionEvents;
            var hull = ConvexHullGenerationParameters.Default;
            hull.BevelRadius = .002f;
            hull.SimplificationTolerance = .002f;
            BlobAssetReference<Collider> body = default, neck = default;
            try
            {
                body = Part(0, 7, false);
                neck = Part(7, 8, true);
                var parts = new NativeArray<CompoundCollider.ColliderBlobInstance>(2, Allocator.Temp);
                try
                {
                    parts[0] = new CompoundCollider.ColliderBlobInstance { Collider = body, CompoundFromChild = RigidTransform.identity };
                    parts[1] = new CompoundCollider.ColliderBlobInstance { Collider = neck, CompoundFromChild = RigidTransform.identity };
                    return CompoundCollider.Create(parts);
                }
                finally { parts.Dispose(); }
            }
            finally
            {
                if (body.IsCreated) body.Dispose();
                if (neck.IsCreated) neck.Dispose();
            }

            BlobAssetReference<Collider> Part(int first, int last, bool cork)
            {
                var points = new NativeArray<float3>((last - first + 1 + (cork ? 1 : 0)) * sides, Allocator.Temp);
                int p = 0;
                try
                {
                    for (int ring = first; ring <= last; ring++)
                        AddRing(profile[ring].x * VialSize.y, profile[ring].y * VialSize.x);
                    if (cork) AddRing(.335f + .105f * .5f, .216f * .5f);
                    return ConvexCollider.Create(points, hull, CollisionFilter.Default, material);
                }
                finally { points.Dispose(); }

                void AddRing(float y, float radius)
                {
                    for (int i = 0; i < sides; i++)
                    {
                        float a = 2f * math.PI * i / sides;
                        points[p++] = new float3(math.cos(a) * radius, y, math.sin(a) * radius);
                    }
                }
            }
        }

        internal static BlobAssetReference<Collider> PedestalCollider()
        {
            var parts=PedestalGeometry.Parts;
            var children=new NativeArray<CompoundCollider.ColliderBlobInstance>(parts.Length,Allocator.Temp);
            var blobs=new BlobAssetReference<Collider>[parts.Length];
            var material=Material.Default;material.Friction=.22f;material.Restitution=.02f;
            material.CollisionResponse=CollisionResponsePolicy.CollideRaiseCollisionEvents;
            try
            {
                for(int i=0;i<parts.Length;i++)
                {
                    var part=parts[i];
                    blobs[i]=BoxCollider.Create(new BoxGeometry{Center=float3.zero,Size=part.Size,BevelRadius=0,
                        Orientation=quaternion.identity},CollisionFilter.Default,material);
                    children[i]=new CompoundCollider.ColliderBlobInstance{Collider=blobs[i],
                        CompoundFromChild=new RigidTransform(quaternion.identity,part.Offset)};
                }
                return CompoundCollider.Create(children);
            }
            finally{children.Dispose();foreach(var blob in blobs)if(blob.IsCreated)blob.Dispose();}
        }

        private static BlobAssetReference<Collider> Shape(float3 size, float friction)
        {
            var material = Material.Default;
            material.Friction = friction;
            material.Restitution = .02f;
            material.CollisionResponse = CollisionResponsePolicy.CollideRaiseCollisionEvents;
            return BoxCollider.Create(new BoxGeometry
            {
                Center = float3.zero, Size = size, BevelRadius = math.min(.025f,math.cmin(size)*.2f), Orientation = quaternion.identity
            }, CollisionFilter.Default, material);
        }
    }
}
