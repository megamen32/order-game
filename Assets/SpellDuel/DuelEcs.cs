using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SpellDuel
{
    internal struct ArenaBody : IComponentData
    {
        public int Id;
        public float3 Position, Velocity, AngularVelocity;
        public quaternion Rotation;
        public float Scale, Mass;
        public float3 Aspect;
        public BodyShape Shape;
        public int CutAxes, PositiveCuts;
        public BodyEffects Effects;
        public MaterialCondition Condition;

        public ArenaBody(BodyState cube)
        {
            Id = cube.Id; Position = cube.Position; Velocity = cube.Velocity;
            AngularVelocity = cube.AngularVelocity; Rotation = cube.Rotation; Scale = cube.Scale; Mass = cube.Mass; Aspect = cube.Aspect; Shape = cube.Shape; CutAxes = cube.CutAxes; PositiveCuts = cube.PositiveCuts; Effects=cube.Effects; Condition=cube.Condition;
        }

        public BodyState ToValue() => new BodyState(Id, Position, Velocity, Rotation, AngularVelocity, Scale, Mass, Aspect, Shape, CutAxes, PositiveCuts,Effects,Condition);
    }

    internal struct SpellLane : IComponentData
    {
        public int Side, Slot;
    }

    [InternalBufferCapacity(4)]
    internal struct SpellCardElement : IBufferElementData
    {
        public CardKind Kind;
        public Modifier Black;
        public float3 AimOffset;
        public float Strength,Duration,Radius;
        public int LinkSlot;
        public float3 Direction;
        public bool HasDirection,HasLinkRestLength,HasWaveCenter;
        public float3 WaveCenter;
        public float LinkRestLength;
    }

    // The local ECS world stores the input only. The physics runs in a fresh
    // Unity Physics world when this system is explicitly evaluated.
    [DisableAutoCreation]
    internal partial class DuelEvaluationSystem : SystemBase
    {
        private EntityQuery bodyQuery, laneQuery;
        internal RoundTrace Result { get; private set; }

        protected override void OnCreate()
        {
            bodyQuery = GetEntityQuery(ComponentType.ReadOnly<ArenaBody>());
            laneQuery = GetEntityQuery(ComponentType.ReadOnly<SpellLane>(), ComponentType.ReadOnly<SpellCardElement>());
        }

        protected override void OnUpdate()
        {
            using var objects = bodyQuery.ToComponentDataArray<ArenaBody>(Allocator.Temp);
            using var layout = laneQuery.ToEntityArray(Allocator.Temp);
            var bodies = new BodyState[objects.Length];
            for (int i = 0; i < bodies.Length; i++) bodies[i] = objects[i].ToValue();
            Array.Sort(bodies, (a, b) => a.Id.CompareTo(b.Id));

            var lanes = new Lane[layout.Length];
            for (int i = 0; i < lanes.Length; i++)
            {
                var lane = EntityManager.GetComponentData<SpellLane>(layout[i]);
                var buffer = EntityManager.GetBuffer<SpellCardElement>(layout[i], true);
                var whiteCards = new Card[buffer.Length];
                for (int j = 0; j < whiteCards.Length; j++) whiteCards[j] = new Card(buffer[j].Kind, buffer[j].Black, buffer[j].AimOffset,buffer[j].Strength,buffer[j].Duration,buffer[j].Radius,buffer[j].LinkSlot,
                    buffer[j].HasDirection?buffer[j].Direction:(float3?)null,buffer[j].HasLinkRestLength?buffer[j].LinkRestLength:(float?)null,waveCenter:buffer[j].HasWaveCenter?buffer[j].WaveCenter:(float3?)null);
                lanes[i] = new Lane(lane.Side, lane.Slot, whiteCards);
            }
            Array.Sort(lanes, (a, b) => a.Side == b.Side ? a.Slot.CompareTo(b.Slot) : a.Side.CompareTo(b.Side));

            Result = ArenaSimulation.Evaluate(bodies, lanes);
        }
    }

    internal sealed class DuelEcs : IDisposable
    {
        private readonly World world = new World("Order: match inputs");
        private readonly DuelEvaluationSystem runner;
        private readonly Dictionary<(int Side, int Slot), Entity> lanes = new();

        public DuelEcs(IReadOnlyList<BodyState> snapshot)
        {
            foreach (var cube in snapshot)
            {
                var entity = world.EntityManager.CreateEntity(typeof(ArenaBody));
                world.EntityManager.SetComponentData(entity, new ArenaBody(cube));
            }
            runner = world.GetOrCreateSystemManaged<DuelEvaluationSystem>();
        }

        public RoundTrace Evaluate(IReadOnlyList<Lane> layout)
        {
            var manager = world.EntityManager;
            var present = new HashSet<(int, int)>();
            foreach (var lane in layout)
            {
                var key = (lane.Side, lane.Slot);
                if (!present.Add(key)) throw new ArgumentException("Duplicate lane ID.", nameof(layout));
                if (!lanes.TryGetValue(key, out Entity node))
                {
                    node = manager.CreateEntity(typeof(SpellLane));
                    manager.SetComponentData(node, new SpellLane { Side = lane.Side, Slot = lane.Slot });
                    manager.AddBuffer<SpellCardElement>(node);
                    lanes.Add(key, node);
                }
                var buffer = manager.GetBuffer<SpellCardElement>(node);
                buffer.Clear();
                foreach (var card in SpellFunctions.Expand(lane.Whites))
                    buffer.Add(new SpellCardElement { Kind = card.Kind, Black = card.Black, AimOffset=card.AimOffset,Strength=card.Strength,Duration=card.Duration,Radius=card.Radius,
                        LinkSlot=card.LinkSlot,Direction=card.Direction,HasDirection=card.HasDirection,HasLinkRestLength=card.HasLinkRestLength,LinkRestLength=card.LinkRestLength,HasWaveCenter=card.HasWaveCenter,WaveCenter=card.WaveCenter });
            }

            // Deleting a lane from the layout cannot leave its old spell in the next evaluation.
            var removed = new List<(int, int)>();
            foreach (var pair in lanes)
                if (!present.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (var key in removed)
            {
                manager.DestroyEntity(lanes[key]);
                lanes.Remove(key);
            }
            runner.Update();
            return runner.Result;
        }

        public void Dispose()
        {
            if (world.IsCreated) world.Dispose();
        }
    }
}
