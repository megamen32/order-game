using System.Collections.Generic;
using Unity.Mathematics;

namespace SpellDuel
{
    internal enum CardKind { CreateCube, Push }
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
        public Cube(int id, float3 position, float3 velocity, quaternion rotation, float3 angularVelocity = default)
        {
            Id = id; Position = position; Velocity = velocity; AngularVelocity = angularVelocity; Rotation = rotation;
        }
    }

    internal static class SpellModel
    {
        public static float3 Vial(int side) => new float3(side * 4f, .52f, 0);
        // This slice supports one output object per lane and no cross-lane card references.
        public static Cube[] Compose(IReadOnlyList<Cube> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = new SortedDictionary<int, Cube>();
            foreach (var cube in snapshot) bodies.Add(cube.Id, cube);
            foreach (var lane in lanes)
            {
                int id = (lane.Side == -1 ? 0 : 1000) + lane.Slot;
                foreach (var card in lane.Whites)
                {
                    if (card.Kind == CardKind.CreateCube && !bodies.ContainsKey(id))
                    {
                        bodies.Add(id, new Cube(id, new float3(lane.Side * 2.4f, .42f, lane.Slot * 1.5f),
                            float3.zero, quaternion.identity));
                    }
                    else if (card.Kind == CardKind.Push && bodies.TryGetValue(id, out var cube))
                    {
                        var direction = new float3(-lane.Side, 0, 0);
                        if (card.Black == Modifier.AimAtVial)
                        {
                            var delta = Vial(-lane.Side) - cube.Position;
                            delta.y = 0;
                            direction = math.normalizesafe(delta, direction);
                        }
                        bodies[id] = new Cube(id, cube.Position, cube.Velocity + direction * 11f, cube.Rotation, cube.AngularVelocity);
                    }
                }
            }
            var result = new Cube[bodies.Count];
            bodies.Values.CopyTo(result, 0);
            return result;
        }
    }
}
