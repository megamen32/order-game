using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    // A small bounded aggregate of real colliding particles. The smooth
    // rendered surface is derived from these centres, not an extra body.
    internal static class WaterPhysics
    {
        internal const int InitialCount=7;
        internal const float InitialHalfExtent=.70f;
        internal const float FreezeHeat=-1f, MeltHeat=.02f;
        internal static bool IsDroplet(BodyShape shape) =>
            shape is BodyShape.WaterDroplet or BodyShape.IceDroplet;
        internal static bool IsLiquid(BodyShape shape)=>shape==BodyShape.WaterDroplet;
        internal static float Radius(BodyState b) =>
            SpellModel.BaseSize*.5f*b.Scale*math.cmax(b.Aspect);

        internal static float ScaleForCount(int count) =>
            math.pow(math.rcp(math.max(1,count)),1f/3f);

        internal static float3 Offset(int index,int count)
        {
            if(index==0)return float3.zero;
            int axis=(index-1)/2;
            var offset=float3.zero;
            offset[axis]=(index%2==1?-1f:1f)*(SpellModel.BaseSize*ScaleForCount(count)+.008f);
            return offset;
        }

        internal static BodyShape Phase(BodyShape old, float heat)
        {
            if(old==BodyShape.WaterDroplet&&heat<=FreezeHeat)return BodyShape.IceDroplet;
            if(old==BodyShape.IceDroplet&&heat>=MeltHeat)return BodyShape.WaterDroplet;
            return old;
        }

        // A bounded damped spring, equal/opposite between two nearby particles
        // of the same original spell. Separated drops are not teleported together.
        internal static float3 Cohesion(float3 a,float3 b,float3 va,float3 vb,
            float radiusA,float radiusB,bool frozen,float massA,float massB)
        {
            var delta=b-a;
            float distance=math.length(delta), rest=radiusA+radiusB;
            if(distance<.0001f||distance>rest*(frozen?3f:2.6f))return float3.zero;
            float3 direction=delta/distance;
            float reduced=massA*massB/math.max(.0001f,massA+massB);
            float strength=frozen?42f:7f;
            float damp=frozen?8f:1.6f;
            return direction*reduced*math.clamp((distance-rest)*strength+
                math.dot(vb-va,direction)*damp,-45f,45f);
        }

        internal static void BeforeStep(BodyState[] bodies,BodyEffects[] effects,
            NativeArray<MotionVelocity> velocity,NativeArray<MotionData> motion,int tick,float dt)
        {
            for(int i=0;i<bodies.Length;i++)
            {
                if(!IsDroplet(bodies[i].Shape))continue;
                int root=SpellModel.RootId(bodies[i].Id);
                for(int j=i+1;j<bodies.Length;j++)
                {
                    if(!IsDroplet(bodies[j].Shape)||SpellModel.RootId(bodies[j].Id)!=root)continue;
                    var va=velocity[i];var vb=velocity[j];
                    var force=Cohesion(motion[i].WorldFromMotion.pos,motion[j].WorldFromMotion.pos,
                        va.LinearVelocity,vb.LinearVelocity,Radius(bodies[i]),Radius(bodies[j]),
                        bodies[i].Shape==BodyShape.IceDroplet&&bodies[j].Shape==BodyShape.IceDroplet,
                        bodies[i].Mass,bodies[j].Mass);
                    if(effects[i].HoldUntil<=tick) va.LinearVelocity+=force*va.InverseMass*dt;
                    if(effects[j].HoldUntil<=tick) vb.LinearVelocity-=force*vb.InverseMass*dt;
                    velocity[i]=va;velocity[j]=vb;
                }
            }
        }
    }
}
