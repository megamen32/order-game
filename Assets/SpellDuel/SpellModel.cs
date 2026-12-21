using System.Collections.Generic;
using Unity.Mathematics;

namespace SpellDuel
{
    internal enum CardKind { CreateCube, Push, Shrink, Spin }
    internal enum Modifier { None, AimAtVial }
    internal readonly struct Card
    {
        public readonly CardKind Kind;
        public readonly Modifier Black;
        public Card(CardKind kind, Modifier black = Modifier.None) { Kind = kind; Black = black; }
    }

    internal readonly struct Lane
    {
        public readonly int Side, Slot;
        public readonly IReadOnlyList<Card> Whites;
        public Lane(int side, int slot, IReadOnlyList<Card> whites) { Side = side; Slot = slot; Whites = whites; }
    }

    internal readonly struct BodyState
    {
        public readonly int Id;
        public readonly float3 Position, Velocity, AngularVelocity;
        public readonly quaternion Rotation;
        public readonly float Scale, Mass;
        public BodyState(int id, float3 position, float3 velocity, quaternion rotation, float3 angularVelocity = default, float scale = 1f, float mass = 1f)
        {
            Id = id; Position = position; Velocity = velocity; AngularVelocity = angularVelocity; Rotation = rotation; Scale = scale; Mass = mass;
        }
    }


    internal enum RoundVerdict { Pending, LeftWins, RightWins }

    internal static class RoundPlayback
    {
        public static int Frame(int elapsedTicks, int frameCount, bool finalPass)
        {
            if (frameCount <= 1) return 0;
            int ticks = System.Math.Max(0, elapsedTicks);
            return finalPass ? System.Math.Min(ticks, frameCount - 1) : ticks % frameCount;
        }

        // Until a simultaneous-break rule is chosen, only a single broken vial settles the duel.
        public static RoundVerdict Verdict(int brokenVials) => brokenVials switch
        {
            1 => RoundVerdict.RightWins,
            2 => RoundVerdict.LeftWins,
            _ => RoundVerdict.Pending
        };
    }

    internal readonly struct SpellContext
    {
        public readonly int Side, Slot, ObjectId;
        public readonly bool AimAtVial;
        public SpellContext(int side, int slot, bool aimAtVial = false)
        {
            Side = side; Slot = slot; ObjectId = side < 0 ? 2 * slot : 2 * slot + 1; AimAtVial = aimAtVial;
        }
        public SpellContext WithAim() => new SpellContext(Side, Slot, true);
    }

    // White cards are rules over a lane's object; a black card transforms a rule.
    internal delegate BodyState? SpellRule(SpellContext context, BodyState? current);

    internal static class SpellModel
    {
        public static int VialId(int side) => side < 0 ? -2 : -1;
        public const float PedestalHeight = 1.35f;
        public static float3 Vial(int side) => new float3(side * 4f, PedestalHeight + .34f, 0);
        public static bool IsLeftObject(int id) => (id & 1) == 0;

        public static SpellRule Then(SpellRule first, SpellRule second) =>
            (context, current) => second(context, first(context, current));

        private static SpellRule Aim(SpellRule action) =>
            (context, current) => action(context.WithAim(), current);

        private static BodyState? Create(SpellContext context, BodyState? current) =>
            current ?? new BodyState(context.ObjectId, new float3(context.Side * 1.65f, .42f, context.Slot * 1.5f),
                float3.zero, quaternion.identity);

        private static BodyState? Push(SpellContext context, BodyState? current)
        {
            if (!current.HasValue) return null;
            var cube = current.Value;
            const float pushSpeed = 11f;
            var direction = new float3(-context.Side, 0, 0);
            var impulse = direction * pushSpeed;
            if (context.AimAtVial)
            {
                var delta = Vial(-context.Side) - cube.Position;
                var flat = new float3(delta.x, 0, delta.z);
                var travel = math.max(.12f, math.length(flat) / pushSpeed);
                impulse = math.normalizesafe(flat, direction) * pushSpeed;
                impulse.y = delta.y / travel + 4.905f * travel;
            }
            return new BodyState(cube.Id, cube.Position, cube.Velocity + impulse, cube.Rotation, cube.AngularVelocity, cube.Scale, cube.Mass);
        }

        private static BodyState? Shrink(SpellContext context, BodyState? current)
        {
            if (!current.HasValue) return null;
            var cube = current.Value;
            return new BodyState(cube.Id, cube.Position, cube.Velocity, cube.Rotation, cube.AngularVelocity,
                math.max(.25f, cube.Scale * .5f), cube.Mass);
        }

        private static BodyState? Spin(SpellContext context, BodyState? current)
        {
            if (!current.HasValue) return null;
            var cube = current.Value;
            return new BodyState(cube.Id, cube.Position, cube.Velocity, cube.Rotation,
                cube.AngularVelocity + new float3(2f, context.Side * 5f, 0), cube.Scale, cube.Mass);
        }

        public static SpellRule Compile(IReadOnlyList<Card> cards)
        {
            SpellRule chain = (_, current) => current;
            foreach (var card in cards)
            {
                SpellRule action = card.Kind switch
                {
                    CardKind.CreateCube => Create,
                    CardKind.Push => Push,
                    CardKind.Shrink => Shrink,
                    CardKind.Spin => Spin,
                    _ => throw new System.ArgumentException("Unknown white card.")
                };
                action = card.Black switch
                {
                    Modifier.None => action,
                    Modifier.AimAtVial when card.Kind == CardKind.Push => Aim(action),
                    _ => throw new System.ArgumentException("Modifier does not apply to this white card.")
                };
                chain = Then(chain, action);
            }
            return chain;
        }

        // This slice supports one output object per lane and no cross-lane card references.
        public static BodyState[] Compose(IReadOnlyList<BodyState> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = new SortedDictionary<int, BodyState>();
            foreach (var cube in snapshot) bodies.Add(cube.Id, cube);
            foreach (var lane in lanes)
            {
                var context = new SpellContext(lane.Side, lane.Slot);
                BodyState? current = bodies.TryGetValue(context.ObjectId, out var previous) ? previous : null;
                var next = Compile(lane.Whites)(context, current);
                if (next.HasValue) bodies[context.ObjectId] = next.Value;
            }
            var result = new BodyState[bodies.Count];
            bodies.Values.CopyTo(result, 0);
            return result;
        }
    }
}
