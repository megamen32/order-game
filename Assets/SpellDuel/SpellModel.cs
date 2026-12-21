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

    internal readonly struct Cube
    {
        public readonly int Id;
        public readonly float3 Position, Velocity, AngularVelocity;
        public readonly quaternion Rotation;
        public readonly float Scale;
        public Cube(int id, float3 position, float3 velocity, quaternion rotation, float3 angularVelocity = default, float scale = 1f)
        {
            Id = id; Position = position; Velocity = velocity; AngularVelocity = angularVelocity; Rotation = rotation; Scale = scale;
        }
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
    internal delegate Cube? SpellRule(SpellContext context, Cube? current);

    internal static class SpellModel
    {
        public static float3 Vial(int side) => new float3(side * 4f, .52f, 0);
        public static bool IsLeftObject(int id) => (id & 1) == 0;

        public static SpellRule Then(SpellRule first, SpellRule second) =>
            (context, current) => second(context, first(context, current));

        private static SpellRule Aim(SpellRule action) =>
            (context, current) => action(context.WithAim(), current);

        private static Cube? Create(SpellContext context, Cube? current) =>
            current ?? new Cube(context.ObjectId, new float3(context.Side * 2.4f, .42f, context.Slot * 1.5f),
                float3.zero, quaternion.identity);

        private static Cube? Push(SpellContext context, Cube? current)
        {
            if (!current.HasValue) return null;
            var cube = current.Value;
            var direction = new float3(-context.Side, 0, 0);
            if (context.AimAtVial)
            {
                var delta = Vial(-context.Side) - cube.Position;
                delta.y = 0;
                direction = math.normalizesafe(delta, direction);
            }
            return new Cube(cube.Id, cube.Position, cube.Velocity + direction * 11f, cube.Rotation, cube.AngularVelocity, cube.Scale);
        }

        private static Cube? Shrink(SpellContext context, Cube? current)
        {
            if (!current.HasValue) return null;
            var cube = current.Value;
            return new Cube(cube.Id, cube.Position, cube.Velocity, cube.Rotation, cube.AngularVelocity,
                math.max(.25f, cube.Scale * .5f));
        }

        private static Cube? Spin(SpellContext context, Cube? current)
        {
            if (!current.HasValue) return null;
            var cube = current.Value;
            return new Cube(cube.Id, cube.Position, cube.Velocity, cube.Rotation,
                cube.AngularVelocity + new float3(2f, context.Side * 5f, 0), cube.Scale);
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
        public static Cube[] Compose(IReadOnlyList<Cube> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = new SortedDictionary<int, Cube>();
            foreach (var cube in snapshot) bodies.Add(cube.Id, cube);
            foreach (var lane in lanes)
            {
                var context = new SpellContext(lane.Side, lane.Slot);
                Cube? current = bodies.TryGetValue(context.ObjectId, out var previous) ? previous : null;
                var next = Compile(lane.Whites)(context, current);
                if (next.HasValue) bodies[context.ObjectId] = next.Value;
            }
            var result = new Cube[bodies.Count];
            bodies.Values.CopyTo(result, 0);
            return result;
        }
    }
}
