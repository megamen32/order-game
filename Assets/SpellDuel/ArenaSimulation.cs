using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    internal sealed class RoundTrace
    {
        public readonly IReadOnlyList<IReadOnlyList<Cube>> Frames;
        public readonly int BrokenVials; // bit 0 = left, bit 1 = right
        public RoundTrace(Cube[][] frames, int brokenVials)
        {
            var views = new IReadOnlyList<Cube>[frames.Length];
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
        private const float BreakSpeed = 7f;
        public static float3 FloorSize => new float3(11f, .5f, 6f);
        public static float3 FloorCenter => new float3(0, -.25f, .6f);
        public static float3 VialSize => new float3(.48f, 1.04f, .48f);
        public const float CubeSize = .84f;

        // Both preview and commit call this entry point. The world and context are local to the call.
        public static RoundTrace Evaluate(IReadOnlyList<Cube> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = SpellModel.Compose(snapshot, lanes);
            if (bodies.Length == 0) return new RoundTrace(new[] { bodies }, 0);

            int n = bodies.Length, broken = 0;
            var cubeShape = Shape(new float3(CubeSize), .25f);
            var floorShape = Shape(FloorSize, .25f);
            var vialShape = Shape(VialSize, .25f);
            var world = new PhysicsWorld(3, n, 0);
            var context = new SimulationContext();
            var frames = new List<Cube[]>(Horizon + 1) { bodies };
            try
            {
                var rigid = world.Bodies;
                var motion = world.MotionDatas;
                var velocity = world.MotionVelocities;
                var unitMass = cubeShape.Value.MassProperties;
                for (int i = 0; i < n; i++)
                {
                    var pose = new RigidTransform(bodies[i].Rotation, bodies[i].Position);
                    rigid[i] = Body(cubeShape, pose, i, bodies[i].Scale);
                    var mass = unitMass;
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
                        InverseMass = 1f,
                        InverseInertia = math.rcp(mass.MassDistribution.InertiaTensor),
                        AngularExpansionFactor = mass.AngularExpansionFactor,
                        LinearVelocity = bodies[i].Velocity,
                        AngularVelocity = bodies[i].AngularVelocity,
                        GravityFactor = 1f
                    };
                }
                rigid[n] = Body(floorShape, new RigidTransform(quaternion.identity, FloorCenter), n);
                rigid[n + 1] = Body(vialShape, new RigidTransform(quaternion.identity, SpellModel.Vial(-1)), n + 1);
                rigid[n + 2] = Body(vialShape, new RigidTransform(quaternion.identity, SpellModel.Vial(1)), n + 2);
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
                        int vial = a < n ? b : a;
                        int cube = a < n ? a : b;
                        if (cube < 0 || cube >= n || vial < n + 1 || vial > n + 2) continue;
                        if (math.abs(math.dot(before[cube], hit.Normal)) >= BreakSpeed)
                            broken |= 1 << (vial - n - 1);
                    }

                    var next = new Cube[n];
                    for (int i = 0; i < n; i++)
                    {
                        var pose = motion[i].WorldFromMotion;
                        next[i] = new Cube(bodies[i].Id, pose.pos, velocity[i].LinearVelocity, pose.rot,
                            velocity[i].AngularVelocity, bodies[i].Scale);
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
                vialShape.Dispose();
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
