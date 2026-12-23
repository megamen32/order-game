using Unity.Mathematics;

namespace SpellDuel
{
    // Dimensionless experimental gameplay units. Heat and integrity are recorded
    // values, never derived from presentation time or a particle system.
    internal readonly struct MaterialCondition
    {
        public readonly float Heat, Integrity;
        public MaterialCondition(float heat, float integrity)
        {
            Heat = math.clamp(heat, -2f, 4f);
            Integrity = math.saturate(integrity);
        }
        public static MaterialCondition Intact => new MaterialCondition(0f, 1f);
        public bool Broken => Integrity <= 0f;
        public MaterialCondition Damage(float amount) =>
            new MaterialCondition(Heat, Integrity - math.max(0f, amount));
    }

    internal enum ArenaMaterial { Wood, Stone, Glass, Water, Ice }

    internal static class MaterialDamage
    {
        internal static ArenaMaterial Of(BodyState body) =>
            ArenaSimulation.IsVial(body.Id) || GlassShards.IsShard(body.Id) ? ArenaMaterial.Glass :
            body.Shape==BodyShape.WaterDroplet?ArenaMaterial.Water:body.Shape==BodyShape.IceDroplet?ArenaMaterial.Ice:
            body.Shape == BodyShape.Box ? ArenaMaterial.Wood : ArenaMaterial.Stone;
        internal static float Ignition(ArenaMaterial material) =>
            material == ArenaMaterial.Wood ? 1f : float.PositiveInfinity;

        internal static bool Burning(ArenaMaterial material, MaterialCondition value) =>
            !value.Broken && value.Heat >= Ignition(material);

        // Symmetric reduced-mass normal collision energy, in game units. A
        // glancing or resting contact must not consume structural integrity.
        internal static float Impact(ArenaMaterial material, float ownMass,
            float otherMass, float normalClosingSpeed)
        {
            if (normalClosingSpeed <= 1.5f || ownMass <= 0f || otherMass <= 0f)
                return 0f;
            float reduced = float.IsPositiveInfinity(otherMass) ? ownMass :
                ownMass * otherMass / (ownMass + otherMass);
            float energy = .5f * reduced * (normalClosingSpeed * normalClosingSpeed - 2.25f);
            float resistance = material switch
            {
                ArenaMaterial.Glass => 12f,
                ArenaMaterial.Wood => 80f,
                ArenaMaterial.Stone => 160f,
                ArenaMaterial.Ice => 35f,
                _ => float.PositiveInfinity
            };
            return math.saturate(energy / (resistance * math.max(.125f, ownMass)));
        }

        // Heat is accumulated in a fixed simulation step. A burning wooden
        // object supplies further heat to neighbors, even after the spell ends.
        // Water cooling and ordinary cooling use the same path.
        internal static MaterialCondition Advance(ArenaMaterial material,
            MaterialCondition prior, float heating, float cooling, float impact, float dt)
        {
            if (prior.Broken) return prior;
            float self = Burning(material, prior) ? .65f : 0f;
            float heat = math.clamp(prior.Heat + (math.max(0f, heating) + self -
                math.max(0f, cooling)) * math.max(0f, dt), -2f, 4f);
            float relax = .2f * math.max(0f, dt);
            heat = math.abs(heat) <= relax ? 0f : heat - math.sign(heat) * relax;
            float thermal = material switch
            {
                ArenaMaterial.Wood => heat >= Ignition(material) ? .26f : 0f,
                ArenaMaterial.Glass => heat > 1.8f ? .35f * (heat - 1.8f) : 0f,
                _ => 0f
            };
            return new MaterialCondition(heat, prior.Integrity)
                .Damage(math.max(0f, impact) + math.max(0f, dt) * thermal);
        }

        // Every target is updated from the same immutable prior tick. Newly
        // ignited wood contributes heat only from the next tick.
        internal static void AdvanceFrame(BodyState[] prior, BodyState[] frame,
            float[] impacts, int tick, float dt)
        {
            bool anySource=false;
            foreach(var body in prior)
                anySource |= body.Effects.FireUntil>tick || body.Effects.ChillUntil>tick ||
                    Burning(Of(body),body.Condition)||body.Condition.Heat!=0f;
            for (int i = 0; i < frame.Length; i++)
            {
                if (GlassShards.IsShard(frame[i].Id)) continue;
                if(!anySource && prior[i].Condition.Heat==0f && impacts[i]==0f) continue;
                float heating = 0f, cooling = 0f;
                for (int j = 0; anySource && j < prior.Length; j++)
                {
                    if (prior[j].Condition.Broken || GlassShards.IsShard(prior[j].Id)) continue;
                    float distance = math.distance(frame[i].Position, prior[j].Position);
                    var e = prior[j].Effects;
                    if (e.FireUntil > tick) heating += Field(e.FirePower, 1.6f, distance);
                    if (e.ChillUntil > tick) cooling += Field(e.ChillPower, 1.6f, distance);
                    if (j != i && Burning(Of(prior[j]), prior[j].Condition))
                        heating += Field(.8f, 1.35f, distance);
                    // Water/ice exchange heat with nearby material, reducing
                    // the target's heat while warming the liquid or ice.
                    if(j!=i && (WaterPhysics.IsDroplet(prior[j].Shape)||WaterPhysics.IsDroplet(prior[i].Shape)))
                    {
                        float exchange=Field(.65f,.7f,distance)*(prior[j].Condition.Heat-prior[i].Condition.Heat);
                        if(exchange>0)heating+=exchange;else cooling-=exchange;
                    }
                }
                var condition=Advance(Of(frame[i]), prior[i].Condition,heating,cooling,impacts[i],dt);
                frame[i]=frame[i].With(condition:condition,
                    shape:WaterPhysics.Phase(frame[i].Shape,condition.Heat));
            }
        }

        internal static float Field(float strength, float radius, float distance)
        {
            if (radius <= 0f || distance >= radius) return 0f;
            return math.max(0f, strength) * (1f - math.saturate(distance / radius));
        }
    }
}
