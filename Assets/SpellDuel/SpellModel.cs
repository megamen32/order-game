using System.Collections.Generic;
using Unity.Mathematics;

namespace SpellDuel
{
    internal enum CardKind { CreateCube, Push, Shrink, Spin, CreateSphere, Grow, Compress, Heavier, Lighter, Split }
    internal enum Modifier { None, AimAtVial, AxisX, AxisY, AxisZ }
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

    internal enum BodyShape { Box, Sphere, SphereSegment }

    internal readonly struct BodyState
    {
        public readonly int Id;
        public readonly float3 Position, Velocity, AngularVelocity;
        public readonly quaternion Rotation;
        public readonly float Scale, Mass;
        public readonly float3 Aspect;
        public readonly BodyShape Shape;
        public readonly int CutAxes, PositiveCuts;
        public BodyState(int id, float3 position, float3 velocity, quaternion rotation, float3 angularVelocity = default, float scale = 1f, float mass = 1f, float3? aspect = null, BodyShape shape = BodyShape.Box, int cutAxes = 0, int positiveCuts = 0)
        {
            Id = id; Position = position; Velocity = velocity; AngularVelocity = angularVelocity; Rotation = rotation; Scale = scale; Mass = mass; Aspect = aspect ?? new float3(1f); Shape = shape; CutAxes = cutAxes; PositiveCuts = positiveCuts;
        }

        public BodyState With(int? id = null, float3? position = null, float3? velocity = null,
            quaternion? rotation = null, float3? angular = null, float? scale = null, float? mass = null,
            float3? aspect = null, BodyShape? shape = null, int? cutAxes = null, int? positiveCuts = null) => new BodyState(id ?? Id, position ?? Position,
                velocity ?? Velocity, rotation ?? Rotation, angular ?? AngularVelocity, scale ?? Scale,
                mass ?? Mass, aspect ?? Aspect, shape ?? Shape, cutAxes ?? CutAxes, positiveCuts ?? PositiveCuts);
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
        public readonly int Axis;
        public SpellContext(int side, int slot, bool aimAtVial = false, int axis = 0)
        {
            Side = side; Slot = slot; ObjectId = side < 0 ? 2 * slot : 2 * slot + 1; AimAtVial = aimAtVial; Axis = axis;
        }
        public SpellContext WithAim() => new SpellContext(Side, Slot, true, Axis);
        public SpellContext WithAxis(int axis) => new SpellContext(Side, Slot, AimAtVial, axis);
    }

    // White cards are rules over a lane's object; a black card transforms a rule.
    internal delegate IReadOnlyList<BodyState> SpellRule(SpellContext context, IReadOnlyList<BodyState> current);

    internal static class SpellModel
    {
        public static int VialId(int side) => side < 0 ? -2 : -1;
        public const float PedestalHeight = 1.35f;
        public static float3 Vial(int side) => new float3(side * 4f, PedestalHeight + .34f, 0);
        public static bool IsLeftObject(int id) => (id & 1) == 0;

        public static SpellRule Then(SpellRule first, SpellRule second) =>
            (context, current) => second(context, first(context, current));


        public const float BaseSize = .84f;
        private const int FragmentBit = 1 << 22;
        private static int RootId(int id) => id < 0 ? id : id & (FragmentBit - 1);

        private static SpellRule Map(System.Func<SpellContext, BodyState, BodyState> effect) =>
            (context, current) =>
            {
                var result = new BodyState[current.Count];
                for (int i = 0; i < result.Length; i++) result[i] = effect(context, current[i]);
                return result;
            };

        // A lane's placement is stable as more lanes are added. Fill the nearest columns,
        // then use higher rows rather than spawning many bodies at exactly the same point.
        private static float3 SpawnPoint(SpellContext context)
        {
            int column = context.Slot / 4 % 5;
            float x = column switch { 0 => 1.65f, 1 => 2.8f, 2 => 5.2f, 3 => 6.35f, _ => 7.30f };
            float z = (context.Slot % 4) switch { 0 => 0f, 1 => 1.5f, 2 => -1.5f, _ => 2.85f };
            return new float3(context.Side * x, .42f + context.Slot / 20 * .94f, z);
        }

        private static SpellRule Create(BodyShape shape) => (context, current) =>
            current.Count != 0 ? current : new[]
            {
                new BodyState(context.ObjectId, SpawnPoint(context),
                    float3.zero, quaternion.identity, shape: shape)
            };

        private static BodyState Push(SpellContext context, BodyState cube)
        {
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
            return cube.With(velocity: cube.Velocity + impulse / cube.Mass);
        }

        // A body on the arena needs enough initial angular speed to turn visibly
        // before friction arrests it. The card still acts once, not as a motor.
        private static BodyState Spin(SpellContext context, BodyState body) =>
            body.With(angular: body.AngularVelocity + new float3(4, context.Side * 18f, 0));

        private static BodyState Compress(SpellContext context, BodyState body)
        {
            var aspect = body.Aspect;
            aspect[context.Axis] = math.max(.25f, aspect[context.Axis] * .5f);
            return body.With(aspect: aspect);
        }

        private static IReadOnlyList<BodyState> Split(SpellContext context, IReadOnlyList<BodyState> current)
        {
            int axis = context.Axis;
            int cut = 1 << axis;
            var result = new List<BodyState>(current.Count * 2);
            foreach (var body in current)
            {
                int path = body.Id / FragmentBit;
                if (path == 0) path = 1;
                bool sphere = body.Shape != BodyShape.Box;
                // Bound the prototype to three cuts per piece. A centered plane already cut on a
                // spherical segment is its boundary, so repeating the same plane has no effect.
                if (path >= 8 || (sphere && (body.CutAxes & cut) != 0))
                {
                    result.Add(body);
                    continue;
                }
                var localOffset = float3.zero;
                float half = body.Mass * .5f;
                var aspect = body.Aspect;
                if (sphere)
                    localOffset[axis] = .004f;
                else
                {
                    localOffset[axis] = BaseSize * body.Scale * aspect[axis] * .25f + .004f;
                    aspect[axis] *= .5f;
                }
                var offset = math.rotate(body.Rotation, localOffset);
                int id = RootId(body.Id) | ((path * 2) * FragmentBit);
                var shape = sphere ? BodyShape.SphereSegment : body.Shape;
                int axes = sphere ? body.CutAxes | cut : 0;
                result.Add(body.With(id: id, position: body.Position - offset, mass: half,
                    aspect: aspect, shape: shape, cutAxes: axes, positiveCuts: body.PositiveCuts & ~cut));
                result.Add(body.With(id: id | FragmentBit, position: body.Position + offset, mass: half,
                    aspect: aspect, shape: shape, cutAxes: axes, positiveCuts: sphere ? body.PositiveCuts | cut : 0));
            }
            return result;
        }

        public static SpellRule Compile(IReadOnlyList<Card> cards)
        {
            SpellRule chain = (_, current) => current;
            foreach (var card in cards)
            {
                SpellRule action = card.Kind switch
                {
                    CardKind.CreateCube => Create(BodyShape.Box),
                    CardKind.CreateSphere => Create(BodyShape.Sphere),
                    CardKind.Push => Map(Push),
                    CardKind.Shrink => Map((_, b) => b.With(scale: math.max(.25f, b.Scale * .5f))),
                    CardKind.Grow => Map((_, b) => b.With(scale: math.min(2f, b.Scale * 1.5f))),
                    CardKind.Heavier => Map((_, b) => b.With(mass: math.min(8f, b.Mass * 2f))),
                    CardKind.Lighter => Map((_, b) => b.With(mass: math.max(.125f, b.Mass * .5f))),
                    CardKind.Compress => Map(Compress),
                    CardKind.Split => Split,
                    CardKind.Spin => Map(Spin),
                    _ => throw new System.ArgumentException("Unknown white card.")
                };
                var captured = action;
                action = card.Black switch
                {
                    Modifier.None => action,
                    Modifier.AimAtVial when card.Kind == CardKind.Push =>
                        (context, current) => captured(context.WithAim(), current),
                    Modifier.AxisX or Modifier.AxisY or Modifier.AxisZ when card.Kind is CardKind.Compress or CardKind.Split =>
                        (context, current) => captured(context.WithAxis((int)card.Black - (int)Modifier.AxisX), current),
                    _ => throw new System.ArgumentException("Modifier does not apply to this white card.")
                };
                chain = Then(chain, action);
            }
            return chain;
        }

        public static BodyState[] Compose(IReadOnlyList<BodyState> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = new SortedDictionary<int, BodyState>();
            foreach (var body in snapshot) bodies.Add(body.Id, body);
            foreach (var lane in lanes)
            {
                var context = new SpellContext(lane.Side, lane.Slot);
                var current = new List<BodyState>();
                foreach (var body in bodies.Values)
                    if (RootId(body.Id) == context.ObjectId) current.Add(body);
                var next = Compile(lane.Whites)(context, current);
                foreach (var body in current) bodies.Remove(body.Id);
                foreach (var body in next) bodies.Add(body.Id, body);
            }
            var result = new BodyState[bodies.Count];
            bodies.Values.CopyTo(result, 0);
            return result;
        }
    }
}
