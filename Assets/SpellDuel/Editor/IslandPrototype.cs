using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    // Editor-only experiment. Never called by the player.
    internal static class IslandPrototype
    {
        private const int Ticks=120;
        private static float Radius(BodyState b)=> b.Id<0?1.1f: math.length(b.Aspect*(SpellModel.BaseSize*b.Scale*.5f));
        private static RoundTrace Prefix(IReadOnlyList<BodyState> opening,Lane[] rows,out double ms)
        {
            var watch=Stopwatch.StartNew();
            using var c=ArenaSimulation.Begin(opening,rows,captureContacts:true);
            while(!c.Trace.Complete&&c.Trace.Frames.Count<=Ticks)
                c.AdvanceTo(Ticks,24);
            ms=watch.Elapsed.TotalMilliseconds;
            return c.Trace;
        }
        private static Lane[] Rows(float z)
        {
            Card Box(float3 offset)=>new(CardKind.CreateCube,aimOffset:offset);
            return new[]{
                new Lane(-1,0,new[]{Box(new float3(-.8f,0,1.1f)),new Card(CardKind.Push,strength:.08f,direction:new float3(-1,0,0))}),
                new Lane(-1,1,new[]{Box(new float3(-1.65f,0,-.4f))}),
                new Lane(1,0,new[]{Box(new float3(5f,0,z)),new Card(CardKind.Pause,strength:1f),new Card(CardKind.Push,strength:0)})};
        }
        private static bool Cross(CollisionSample hit,int dirty)=>(hit.BodyA==dirty&&hit.BodyB!=dirty&&hit.BodyB>=-2)||
            (hit.BodyB==dirty&&hit.BodyA!=dirty&&hit.BodyA>=-2);
        private static float3 Min(float3 a,float3 b)=>math.min(a,b);
        private static float3 Max(float3 a,float3 b)=>math.max(a,b);
        private static bool SweptDisjoint(BodyState a,BodyState nextA,BodyState b,BodyState nextB)
        {
            // Endpoint interpolation alone isn't a proof: inflate with both
            // maximum surface radius and one tick's observed velocity plus
            // gravity. This is an intentionally narrow, contact-free bound;
            // production must also validate all native internal substeps.
            float dt=1f/ArenaSimulation.TickRate;
            float ra=Radius(a)+math.max(math.length(a.Velocity),math.length(nextA.Velocity))*dt+9.81f*dt*dt;
            float rb=Radius(b)+math.max(math.length(b.Velocity),math.length(nextB.Velocity))*dt+9.81f*dt*dt;
            var loA=Min(a.Position,nextA.Position)-ra;var hiA=Max(a.Position,nextA.Position)+ra;
            var loB=Min(b.Position,nextB.Position)-rb;var hiB=Max(b.Position,nextB.Position)+rb;
            return math.any(hiA<loB|hiB<loA);
        }
        public static void Probe()
        {
            var opening=ArenaSimulation.OpeningSnapshot();
            var oldRows=Rows(1.9f);var newRows=Rows(2.5f);
            int dirty=new SpellContext(1,0).ObjectId;
            var old=Prefix(opening,oldRows,out double oldMs);
            var full=Prefix(opening,newRows,out double fullMs);
            var isolated=Prefix(Array.Empty<BodyState>(),new[]{newRows[2]},out double islandMs);
            int count=math.min(old.Frames.Count,math.min(full.Frames.Count,isolated.Frames.Count));
            bool disjoint=true,uniform=true,framesExact=true;int firstMismatch=-1;
            for(int tick=0;tick<count;tick++)
            {
                var changed=isolated.Frames[tick].Single(b=>b.Id==dirty);
                var combined=old.Frames[tick].Where(b=>b.Id!=dirty).Append(changed).OrderBy(b=>b.Id).ToArray();
                if(!combined.SequenceEqual(full.Frames[tick])&&firstMismatch<0){firstMismatch=tick;framesExact=false;}
                if(tick+1>=count)continue;
                var nextChanged=isolated.Frames[tick+1].Single(b=>b.Id==dirty);
                foreach(var body in old.Frames[tick].Where(b=>b.Id!=dirty))
                    disjoint &= SweptDisjoint(changed,nextChanged,body,old.Frames[tick+1].Single(b=>b.Id==body.Id));
                uniform &= ArenaSimulation.SubstepBound(combined,1f/ArenaSimulation.TickRate).Required==1;
            }
            int horizon=count-1;
            var candidate=old.Contacts.Where(c=>c.Tick<=horizon&&c.BodyA!=dirty&&c.BodyB!=dirty)
                .Concat(isolated.Contacts.Where(c=>c.Tick<=horizon)).ToArray();
            var fullHits=full.Contacts.Where(c=>c.Tick<=horizon).ToArray();
            var sortedCandidate=candidate.OrderBy(c=>c.Tick).ThenBy(c=>c.BodyA).ThenBy(c=>c.BodyB).ThenBy(c=>c.ClosingSpeed);
            var sortedFull=fullHits.OrderBy(c=>c.Tick).ThenBy(c=>c.BodyA).ThenBy(c=>c.BodyB).ThenBy(c=>c.ClosingSpeed);
            bool semanticContacts=sortedCandidate.SequenceEqual(sortedFull);
            bool exactContacts=candidate.OrderBy(c=>c.Tick).SequenceEqual(fullHits);
            bool noCross=!fullHits.Any(c=>Cross(c,dirty))&&!old.Contacts.Any(c=>Cross(c,dirty));
            bool equalStep=old.MaxSubstepsUsed==1&&full.MaxSubstepsUsed==1&&isolated.MaxSubstepsUsed==1&&uniform;
            int interactions=fullHits.Count(c=>c.BodyA>=0&&c.BodyB>=0);
            UnityEngine.Debug.Log($"ORDER_ISLAND_PROBE frames={count} dirty={dirty} old_ms={oldMs:F1} full_ms={fullMs:F1} dirty_ms={islandMs:F1} swept_disjoint={disjoint} global_one_step={equalStep} no_cross={noCross} bitwise_frames={framesExact} first_mismatch={firstMismatch} contacts_set={semanticContacts} contacts_order={exactContacts} interactions={interactions} full_contacts={fullHits.Length} candidate_contacts={candidate.Length}");
            if(!disjoint||!equalStep||!noCross||!framesExact||!semanticContacts||!exactContacts||count!=Ticks+1||full.DecisionTick>=0||old.DecisionTick>=0)
                UnityEngine.Debug.Log("ORDER_ISLAND_PROBE_FALLBACK: insufficient evidence for selective reuse.");
            else UnityEngine.Debug.Log("ORDER_ISLAND_PROBE_EXACT_FIXTURE: narrow fixture only; no player integration.");
        }
    }
}
