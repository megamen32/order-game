using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    internal sealed class RoundTrace
    {
        public readonly IReadOnlyList<IReadOnlyList<BodyState>> Frames;
        public readonly int BrokenVials; // bit 0 = left, bit 1 = right
        public RoundTrace(BodyState[][] frames, int brokenVials)
        {
            var views = new IReadOnlyList<BodyState>[frames.Length];
            for (int i = 0; i < frames.Length; i++) views[i] = System.Array.AsReadOnly(frames[i]);
            Frames = System.Array.AsReadOnly(views);
            BrokenVials = brokenVials;
        }
    }

    internal static class ArenaSimulation
    {
        public const int TickRate = 120;
        private const float Step = 1f / TickRate;
        private const int Horizon = TickRate * 2;
        private const float BreakSpeed = 2.35f;
        public static float3 FloorSize => new float3(11f, .5f, 6f);
        public static float3 FloorCenter => new float3(0, -.25f, .6f);
        public static float3 LowerFloorSize => new float3(35f, .5f, 30f);
        public static float3 LowerFloorCenter => new float3(0, -1.05f, .6f);
        public static float3 VialSize => new float3(.58f, .68f, .58f);
        public static float3 PedestalSize => new float3(.48f, SpellModel.PedestalHeight, .48f);
        public static float3 Pedestal(int side) => new float3(side * 4f, SpellModel.PedestalHeight / 2f, 0);
        public static BodyState[] OpeningSnapshot() => new[]
        {
            new BodyState(SpellModel.VialId(-1), SpellModel.Vial(-1), float3.zero, quaternion.identity, mass: .24f),
            new BodyState(SpellModel.VialId(1), SpellModel.Vial(1), float3.zero, quaternion.identity, mass: .24f)
        };
        public const float CubeSize = .84f;

        // Both preview and commit call this entry point. The world and context are local to the call.
        public static RoundTrace Evaluate(IReadOnlyList<BodyState> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = SpellModel.Compose(snapshot, lanes);
            if (bodies.Length == 0) return new RoundTrace(new[] { bodies }, 0);

            int n = bodies.Length, broken = 0;
            var cubeShape = Shape(new float3(CubeSize), .84f);
            var floorShape = Shape(FloorSize, .84f);
            var lowerFloorShape = Shape(LowerFloorSize, .71f);
            var vialShape = Shape(VialSize, .18f);
            var pedestalShape = Shape(PedestalSize, .22f);
            var world = new PhysicsWorld(4, n, 0);
            var context = new SimulationContext();
            var frames = new List<BodyState[]>(Horizon + 1) { bodies };
            try
            {
                var rigid = world.Bodies;
                var motion = world.MotionDatas;
                var velocity = world.MotionVelocities;

                for (int i = 0; i < n; i++)
                {
                    var pose = new RigidTransform(bodies[i].Rotation, bodies[i].Position);
                    bool isVial = bodies[i].Id < 0;
                    var shape = isVial ? vialShape : cubeShape;
                    rigid[i] = Body(shape, pose, i, bodies[i].Scale);
                    var mass = shape.Value.MassProperties;
                    var physicalMass = bodies[i].Mass;
                    mass.Scale(bodies[i].Scale);
                    motion[i] = new MotionData
                    {
                        WorldFromMotion = pose,
                        BodyFromMotion = RigidTransform.identity,
                        LinearDamping = .025f,
                        AngularDamping = .08f
                    };
                    velocity[i] = new MotionVelocity
                    {
                        InverseMass = math.rcp(physicalMass),
                        InverseInertia = math.rcp(mass.MassDistribution.InertiaTensor * physicalMass),
                        AngularExpansionFactor = mass.AngularExpansionFactor,
                        LinearVelocity = bodies[i].Velocity,
                        AngularVelocity = bodies[i].AngularVelocity,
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
                var before = new float3[n];

                for (int tick = 0; tick < Horizon && broken == 0; tick++)
                {
                    for (int i = 0; i < n; i++)
                    {
                        before[i] = velocity[i].LinearVelocity;
                        var rb = rigid[i];
                        rb.WorldFromBody = motion[i].WorldFromMotion;
                        rigid[i] = rb;
                    }
                    world.CollisionWorld.BuildBroadphase(ref world, Step, gravity, tick == 0);
                    input.World = world;
                    context.Reset(input);
                    Simulation.StepImmediate(input, ref context);

                    foreach (var hit in context.CollisionEvents)
                    {
                        int a = hit.BodyIndexA, b = hit.BodyIndexB;
                        // Only a sufficiently hard contact with the arena floor shatters glass.
                        int vial = a == n || a == n + 1 ? b : b == n || b == n + 1 ? a : -1;
                        if (vial < 0 || vial >= n || bodies[vial].Id >= 0) continue;
                        if (before[vial].y <= -BreakSpeed)
                            broken |= bodies[vial].Id == SpellModel.VialId(-1) ? 1 : 2;
                    }

                    var next = new BodyState[n];
                    for (int i = 0; i < n; i++)
                    {
                        var pose = motion[i].WorldFromMotion;
                        next[i] = new BodyState(bodies[i].Id, pose.pos, velocity[i].LinearVelocity, pose.rot,
                            velocity[i].AngularVelocity, bodies[i].Scale, bodies[i].Mass);
                    }
                    frames.Add(next);
                }
                return new RoundTrace(frames.ToArray(), broken);
            }
            finally
            {
                context.Dispose();
                world.Dispose();
                cubeShape.Dispose();
                floorShape.Dispose();
                lowerFloorShape.Dispose();
                vialShape.Dispose();
                pedestalShape.Dispose();
            }
        }

        private static RigidBody Body(BlobAssetReference<Collider> shape, RigidTransform pose, int index, float scale = 1f) =>
            new RigidBody
            {
                Collider = shape, WorldFromBody = pose, Scale = scale,
                Entity = new Entity { Index = index + 1, Version = 1 }
            };

        private static BlobAssetReference<Collider> Shape(float3 size, float friction)
        {
            var material = Material.Default;
            material.Friction = friction;
            material.Restitution = .02f;
            material.CollisionResponse = CollisionResponsePolicy.CollideRaiseCollisionEvents;
            return BoxCollider.Create(new BoxGeometry
            {
                Center = float3.zero, Size = size, BevelRadius = .025f, Orientation = quaternion.identity
            }, CollisionFilter.Default, material);
        }
    }
}
