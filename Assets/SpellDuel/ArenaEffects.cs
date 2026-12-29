using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    // Value state belongs to a recorded body, not the presentation or wall-clock.
    internal struct BodyEffects
    {
        public int HoldUntil, AttractUntil, LinkUntil, ReflectUntil, FireUntil, ChillUntil;
        public float FirePower, ChillPower;
        public bool RestoreMotion;
        public float3 SavedVelocity, SavedAngular, AttractPoint;
        public float AttractForce, LinkStrength, LinkDistance;
        public int LinkRoot;
        public bool Active(int tick) => HoldUntil>tick||AttractUntil>tick||LinkUntil>tick||ReflectUntil>tick||FireUntil>tick||ChillUntil>tick;
        public bool HasAny => HoldUntil>0||AttractUntil>0||LinkUntil>0||ReflectUntil>0||FireUntil>0||ChillUntil>0;
    }

    internal static class ArenaEffects
    {
        private static bool RequiresSpecialBatch(BodyState[] snapshot,IReadOnlyList<Lane> lanes,int tick)
        {
            bool special=false;
            foreach(var lane in lanes)
                foreach(var card in lane.Whites)
                    special |= Card.IsEffect(card.Kind);
            foreach(var body in snapshot)special|=body.Effects.HoldUntil>tick;
            return special;
        }

        internal static BodyState[] ApplyBatch(BodyState[] snapshot,IReadOnlyList<Lane> lanes,int tick)=>
            ApplyBatch(snapshot,lanes,tick,RequiresSpecialBatch(snapshot,lanes,tick));

        // Prefix must follow the exact path of the full batch, including when a
        // later card (not yet executed in this preview) selects the effects path.
        internal static BodyState[] ApplyBatchPrefix(BodyState[] snapshot,IReadOnlyList<Lane> batch,
            IReadOnlyList<Lane> prefix,int tick)=>
            ApplyBatch(snapshot,prefix,tick,RequiresSpecialBatch(snapshot,batch,tick));

        private static BodyState[] ApplyBatch(BodyState[] snapshot,IReadOnlyList<Lane> lanes,int tick,bool special)
        {
            if(!special)return SpellModel.Compose(snapshot,lanes);
            var bodies=snapshot;
            foreach(var lane in lanes)
            {
                int root=new SpellContext(lane.Side,lane.Slot).ObjectId;
                foreach(var card in lane.Whites)
                {
                    if(!Card.IsEffect(card.Kind))
                    {
                        bodies=SpellModel.Compose(bodies,new[]{new Lane(lane.Side,lane.Slot,new[]{card})});
                        continue;
                    }
                    int until=tick+Card.EffectTicks(card,ArenaSimulation.TickRate);
                    if(card.Kind==CardKind.RepulseArea)
                    {
                        if(!Group(bodies,root,out var center,out _,out _))
                            center=SpellModel.WaveEmitterCenter(new SpellContext(lane.Side,lane.Slot),card);
                        var next=(BodyState[])bodies.Clone();
                        for(int i=0;i<next.Length;i++)
                        {
                            var b=bodies[i];
                            if(SpellModel.RootId(b.Id)==root||b.Effects.HoldUntil>tick)continue;
                            float3 d=ArenaSimulation.WorldCenterOfMass(b)-center;
                            float distance=math.length(d);
                            if(distance<.001f||distance>=card.Radius)continue;
                            float impulse=card.Strength*(1-distance/card.Radius);
                            next[i]=b.With(velocity:b.Velocity+math.normalizesafe(d)*impulse/b.Mass);
                        }
                        bodies=next;
                        continue;
                    }
                    var result=(BodyState[])bodies.Clone();
                    for(int i=0;i<result.Length;i++)
                    {
                        var b=bodies[i];
                        if(b.Id<0||SpellModel.RootId(b.Id)!=root)continue;
                        var e=b.Effects;
                        switch(card.Kind)
                        {
                            case CardKind.Attract:
                            case CardKind.Repel:
                                e.AttractUntil=until;e.AttractPoint=card.AimOffset;e.AttractForce=card.Kind==CardKind.Repel?-card.Strength:card.Strength;break;
                            case CardKind.Freeze:
                            case CardKind.Anchor:
                                bool restore=card.Kind==CardKind.Freeze;
                                if(e.HoldUntil<=tick)
                                {e.SavedVelocity=b.Velocity;e.SavedAngular=b.AngularVelocity;}
                                if(!restore){e.SavedVelocity=float3.zero;e.SavedAngular=float3.zero;}
                                e.HoldUntil=until;e.RestoreMotion=restore;
                                b=b.With(velocity:float3.zero,angular:float3.zero);
                                break;
                            case CardKind.Link:
                                if(card.LinkSlot<0||card.LinkSlot==lane.Slot)continue;
                                e.LinkUntil=until;e.LinkRoot=new SpellContext(lane.Side,card.LinkSlot).ObjectId;
                                e.LinkStrength=card.Strength;e.LinkDistance=card.HasLinkRestLength?card.LinkRestLength:-1;
                                break;
                            case CardKind.Reflect:e.ReflectUntil=until;break;
                            case CardKind.Fire:e.FireUntil=until;e.FirePower=card.Strength;break;
                            case CardKind.Chill:e.ChillUntil=until;e.ChillPower=card.Strength;break;
                        }
                        result[i]=b.With(effects:e);
                    }
                    bodies=result;
                }
            }
            if(ReferenceEquals(bodies,snapshot))bodies=(BodyState[])snapshot.Clone();
            for(int i=0;i<bodies.Length;i++)
                if(bodies[i].Effects.HoldUntil>tick)
                    bodies[i]=bodies[i].With(velocity:float3.zero,angular:float3.zero);
            return bodies;
        }

        // Links use the mass-weighted centre and velocity of all surviving fragments.
        internal static bool Group(IReadOnlyList<BodyState> bodies,int root,out float3 center,out float3 speed,out float mass)
        {
            center=speed=float3.zero;mass=0;
            foreach(var b in bodies)
                if(SpellModel.RootId(b.Id)==root)
                {center+=ArenaSimulation.WorldCenterOfMass(b)*b.Mass;speed+=b.Velocity*b.Mass;mass+=b.Mass;}
            if(mass<=0)return false;
            center/=mass;speed/=mass;return true;
        }

        internal static void BeforeStep(BodyState[] bodies,BodyEffects[] effects,NativeArray<MotionVelocity> velocity,
            NativeArray<MotionData> motion,MotionVelocity[] baseline,int tick,float dt)
        {
            int n=bodies.Length;
            for(int i=0;i<n;i++)
            {
                var e=effects[i];var v=velocity[i];
                bool held=e.HoldUntil>tick;
                v.InverseMass=held?0:baseline[i].InverseMass;
                v.InverseInertia=held?float3.zero:baseline[i].InverseInertia;
                v.GravityFactor=held?0:baseline[i].GravityFactor;
                if(held){v.LinearVelocity=float3.zero;v.AngularVelocity=float3.zero;}
                else if(e.AttractUntil>tick)
                {
                    float3 delta=e.AttractPoint-motion[i].WorldFromMotion.pos;
                    // Softened near the point, bounded force and no singularity.
                    v.LinearVelocity+=math.normalizesafe(delta)*math.min(1f,math.length(delta))*e.AttractForce*v.InverseMass*dt;
                }
                velocity[i]=v;
            }
            WaterPhysics.BeforeStep(bodies,effects,velocity,motion,tick,dt);
            var linked=new HashSet<int>();
            for(int i=0;i<n;i++)
            {
                var e=effects[i];int source=SpellModel.RootId(bodies[i].Id);
                if(e.LinkUntil<=tick||!linked.Add(source))continue;
                if(!Group(bodies,source,out var a,out var va,out var ma)||
                    !Group(bodies,e.LinkRoot,out var b,out var vb,out var mb))continue;
                float3 d=b-a;float distance=math.length(d);
                if(e.LinkDistance<0)
                {
                    e.LinkDistance=distance;
                    for(int j=0;j<n;j++)
                        if(SpellModel.RootId(bodies[j].Id)==source)
                        {var other=effects[j];other.LinkDistance=distance;effects[j]=other;}
                }
                float3 direction=math.normalizesafe(d);
                float force=math.clamp((distance-e.LinkDistance)*e.LinkStrength+
                    math.dot(vb-va,direction)*2f,-30f,30f);
                for(int j=0;j<n;j++)
                {
                    int root=SpellModel.RootId(bodies[j].Id);
                    if(root!=source&&root!=e.LinkRoot||effects[j].HoldUntil>tick)continue;
                    var v=velocity[j];
                    v.LinearVelocity+=direction*force*dt*(root==source?1f/ma:-1f/mb);
                    velocity[j]=v;
                }
            }
        }

        internal static void ReflectContact(BodyEffects[] effects,NativeArray<MotionVelocity> velocity,
            int a,int b,float3 normal,float closing,int tick)
        {
            if(a>=effects.Length||b>=effects.Length||closing<.1f)return;
            bool ra=effects[a].ReflectUntil>tick,rb=effects[b].ReflectUntil>tick;
            if(!ra&&!rb)return;
            var va=velocity[a];var vb=velocity[b];
            float inverse=va.InverseMass+vb.InverseMass;
            if(inverse<1e-6f)return;
            // Real approaching contact only. Raise outgoing separation to the
            // approaching normal speed via equal/opposite reflected momentum.
            float separating=math.dot(va.LinearVelocity-vb.LinearVelocity,normal);
            float impulse=math.max(0,closing-separating)/inverse;
            va.LinearVelocity+=normal*impulse*va.InverseMass;
            vb.LinearVelocity-=normal*impulse*vb.InverseMass;
            velocity[a]=va;velocity[b]=vb;
            if(ra){var e=effects[a];e.ReflectUntil=0;effects[a]=e;}
            if(rb){var e=effects[b];e.ReflectUntil=0;effects[b]=e;}
        }

        internal static void EndStep(BodyEffects[] effects,NativeArray<MotionVelocity> velocity,
            NativeArray<MotionData> motion,int index,int nextTick)
        {
            var e=effects[index];
            if(e.HoldUntil>0&&e.HoldUntil<=nextTick)
            {
                var v=velocity[index];
                v.LinearVelocity=e.RestoreMotion?e.SavedVelocity:float3.zero;
                v.AngularVelocity=e.RestoreMotion?math.rotate(math.inverse(motion[index].BodyFromMotion.rot),e.SavedAngular):float3.zero;
                velocity[index]=v;e.HoldUntil=0;
            }
            if(e.AttractUntil<=nextTick)e.AttractUntil=0;
            if(e.LinkUntil<=nextTick)e.LinkUntil=0;
            if(e.ReflectUntil<=nextTick)e.ReflectUntil=0;
            if(e.FireUntil<=nextTick)e.FireUntil=0;
            if(e.ChillUntil<=nextTick)e.ChillUntil=0;
            effects[index]=e;
        }
    }
}
