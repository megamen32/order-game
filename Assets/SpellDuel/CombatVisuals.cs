using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpellDuel
{
    /// <summary>
    /// Pushes, hits, trails and lasting spells drawn from the recorded round. Everything is a function of
    /// the recording and its time: rewinding hides it again, pausing freezes it, physics never sees it.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private const int MaxCombatQuads = 2000, TrailBodies = 24, ContactBursts = 20;
        private const float ContactSeconds = .50f, BreakSeconds = 1.35f, CastSeconds = .55f, WaveSeconds = .62f, DebrisSeconds = 1.9f;
        private const float LoudContact = 1.4f;

        private enum Glow { Disc, Ring, Streak, Star, Puff, Rune, Shield, Flame, Chip, Blaze, Frost, Hex, Spike, Drop, Whirl, Chain, Burst, Rime }

        private bool combatEffects = true;
        private MeshRenderer combatRenderer;
        private Mesh combatMesh;
        private RoundTrace combatTrace;
        private int combatFrame = -1;
        private float combatFraction = -1f;
        private bool combatShown, combatLinear;
        private readonly List<Vector3> combatCentres = new();
        private readonly List<Color> combatColors = new();
        private readonly List<Vector4> combatShapes = new(), combatSizes = new(), combatAxes = new();
        // Glow, smoke and shadows lie under the objects: they are drawn before them, so no face cuts them in two.
        private readonly List<int> combatTriangles = new(), combatUnderTriangles = new();
        private bool combatUnder;
        private Vector3 combatEye = Vector3.back, combatShownEye;
        private const int UnderQueue = 2455, BodyQueue = 2460;
        private readonly List<(int Tick, BodyState Body)> combatLosses = new();
        private RoundTrace combatLossTrace;
        private int combatLossFrames;
        private readonly Dictionary<(int, int), int> combatPairs = new();
        private readonly HashSet<int> combatRoots = new();

        internal int CombatQuads => combatCentres.Count / 4;

        private static float Seed(int a, int b)
        {
            unchecked
            {
                uint h = (uint)(a * 374761393 + b * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xffffff) / 16777216f;
            }
        }

        private void Quad(Vector3 centre, Vector2 half, int facing, float angle, Vector3 axis, Glow shape, float parameter, Color color, float add)
        {
            if (color.a <= .004f || combatCentres.Count >= MaxCombatQuads * 4) return;
            if (combatLinear) color = color.linear;
            int first = combatCentres.Count;
            for (int i = 0; i < 4; i++)
            {
                combatCentres.Add(centre);
                combatColors.Add(color);
                combatShapes.Add(new Vector4(i % 2 * 2 - 1, i / 2 * 2 - 1, (int)shape, parameter));
                combatSizes.Add(new Vector4(half.x, half.y, facing, angle));
                combatAxes.Add(new Vector4(axis.x, axis.y, axis.z, add));
            }
            var list = combatUnder ? combatUnderTriangles : combatTriangles;
            list.Add(first); list.Add(first + 2); list.Add(first + 1);
            list.Add(first + 1); list.Add(first + 2); list.Add(first + 3);
        }

        /// <summary>A picture that looks at the camera; pull moves it towards the eye without changing its size.</summary>
        private void Facing(Vector3 at, float size, Glow shape, float parameter, Color color, float add = .8f, float angle = 0f, float pull = 0f) =>
            Quad(at, new Vector2(size, size), 0, angle, new Vector3(pull, 0f, 0f), shape, parameter, color, add);
        private void Flat(Vector3 at, float size, Glow shape, float parameter, Color color, float add = .8f, float angle = 0f) =>
            Quad(at, new Vector2(size, size), 1, angle, Vector3.zero, shape, parameter, color, add);
        /// <summary>A shape with a second parameter of its own: the time of the ice, the near half of a blaze.</summary>
        private void Shape(Vector3 at, Vector2 half, Glow shape, float parameter, float more, Color color, float add, float angle = 0f, float pull = 0f) =>
            Quad(at, half, 0, angle, new Vector3(pull, more, 0f), shape, parameter, color, add);
        /// <summary>A drop in the air: the faster it flies, the longer it is.</summary>
        private void Drip(Vector3 at, Vector3 velocity, float size, Color color)
        {
            float speed = velocity.magnitude, longer = Mathf.Clamp(speed * .22f, 0f, 1.6f);
            if (speed < .1f) Facing(at, size, Glow.Drop, 0f, color, .25f);
            else Quad(at, new Vector2(size * (1f + longer), size * (1f - .22f * longer)), 2, 0f, velocity / speed, Glow.Drop, 0f, color, .25f);
        }
        /// <summary>The surface below a point: the table top, or the floor beside it.</summary>
        private static float GroundUnder(Vector3 at) =>
            at.y > -.3f && Mathf.Abs(at.x) < ArenaSimulation.FloorSize.x * .5f && Mathf.Abs(at.z - ArenaSimulation.FloorCenter.z) < ArenaSimulation.FloorSize.z * .5f ? 0f : ArenaSimulation.GroundY;
        private void Streak(Vector3 at, Vector3 direction, float length, float width, Color color, float add = .85f) =>
            Quad(at, new Vector2(length, width), 2, 0f, direction.normalized, Glow.Streak, 0f, color, add);

        private static Color Alpha(Color color, float alpha) => new(color.r, color.g, color.b, alpha);
        private static Vector3 Around(int root, int i, float lift)
        {
            float turn = Seed(root, i * 3) * Mathf.PI * 2f, up = Mathf.Lerp(-.25f, 1f, Seed(root, i * 3 + 1)) + lift;
            return new Vector3(Mathf.Cos(turn), up, Mathf.Sin(turn)).normalized;
        }

        private void RenderCombat(RoundTrace trace, int frame, float fraction)
        {
            if (orbitCamera != null) combatEye = -orbitCamera.transform.forward;
            if (ReferenceEquals(trace, combatTrace) && frame == combatFrame && fraction == combatFraction && combatShown == combatEffects &&
                Vector3.Dot(combatEye, combatShownEye) > .9999f) return;
            combatShownEye = combatEye;
            combatTrace = trace; combatFrame = frame; combatFraction = fraction; combatShown = combatEffects;
            ClearCombatQuads();
            iceShellsShown = 0;
            if (combatRenderer == null && !PrepareCombat()) { HideIceShells(); return; }
            if (combatEffects && trace != null && frame >= 0 && frame < trace.Frames.Count)
            {
                float now = frame + fraction;
                CombatShadows(trace, frame, fraction);
                CombatTrails(trace, frame, fraction);
                CombatStates(trace, frame, now);
                CombatCasts(trace, now);
                CombatContacts(trace, frame, now);
                CombatDebris(trace, now);
                for (int vial = 0; vial < 2; vial++) CombatBreak(trace, vial, now);
            }
            HideIceShells();
            FillCombatMesh(combatMesh, true);
            combatRenderer.enabled = combatCentres.Count > 0;
        }

        private void ClearCombatQuads()
        {
            combatCentres.Clear(); combatColors.Clear(); combatShapes.Clear(); combatSizes.Clear(); combatAxes.Clear(); combatTriangles.Clear(); combatUnderTriangles.Clear();
            combatUnder = false;
        }

        private void FillCombatMesh(Mesh mesh, bool layers = false)
        {
            mesh.Clear();
            if (combatCentres.Count == 0) return;
            mesh.SetVertices(combatCentres);
            mesh.SetColors(combatColors);
            mesh.SetUVs(0, combatShapes);
            mesh.SetUVs(1, combatSizes);
            mesh.SetUVs(2, combatAxes);
            mesh.subMeshCount = layers ? 2 : 1;
            if (layers) mesh.SetTriangles(combatUnderTriangles, 0, false);
            mesh.SetTriangles(combatTriangles, layers ? 1 : 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 60f);
        }

        /// <summary>A soft spot under every object: it shows how high it hangs and where it will land.</summary>
        private void CombatShadows(RoundTrace trace, int frame, float fraction)
        {
            int drawn = 0;
            combatUnder = true;
            foreach (var body in trace.Frames[frame])
            {
                if (body.Id < 0 || GlassShards.IsShard(body.Id) || drawn >= 64) continue;
                bool water = WaterPhysics.IsLiquid(body.Shape);
                var at = Point(body.Position + body.Velocity * (fraction / ArenaSimulation.TickRate));
                float edge = Mathf.Min(ArenaSimulation.FloorSize.x * .5f - Mathf.Abs(at.x), ArenaSimulation.FloorSize.z * .5f - Mathf.Abs(at.z - ArenaSimulation.FloorCenter.z));
                bool over = edge > -1f && at.y > 0f, inside = edge > 1f && at.y > 0f;
                float half = ArenaSimulation.CubeSize * body.Scale * math.cmax(body.Aspect) * .5f;
                drawn++;
                // On the edge one shadow lies on the table and the other on the floor, so nothing jumps.
                for (int level = over ? 0 : 1; level < (inside ? 1 : 2); level++)
                {
                    float ground = level == 0 ? 0f : ArenaSimulation.GroundY, lift = Mathf.Max(0f, at.y - half * .9f - ground);
                    Flat(new Vector3(at.x, ground + .016f, at.z), half * (1.75f + .35f * lift), Glow.Disc, 0f, new Color(0f, 0f, 0f, Mathf.Lerp(.92f, .42f, lift / 1.8f) * (water ? .38f : 1f)), 0f);
                    // Water gathers the candle light into a spot below itself.
                    if (water) Flat(new Vector3(at.x + at.x * .02f, ground + .018f, at.z), half * (.75f + .3f * lift), Glow.Disc, 0f, new Color(.16f, .62f, .66f, .34f * Mathf.Clamp01(1f - lift / 1.6f)), 1f);
                }
            }
            combatUnder = false;
        }

        private bool PrepareCombat()
        {
            var shader = Resources.Load<Shader>("OrderCombat");
            if (shader == null) return false;
            var material = new UnityEngine.Material(shader);
            var under = new UnityEngine.Material(shader) { renderQueue = UnderQueue };
            materials.Add(material);
            materials.Add(under);
            combatLinear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            combatMesh = Keep(new Mesh { name = "Recorded combat effects", indexFormat = IndexFormat.UInt16 });
            combatMesh.MarkDynamic();
            var holder = new GameObject("Recorded combat effects");
            holder.transform.SetParent(transform, false);
            holder.AddComponent<MeshFilter>().sharedMesh = combatMesh;
            combatRenderer = holder.AddComponent<MeshRenderer>();
            combatRenderer.sharedMaterials = new[] { under, material };
            combatRenderer.shadowCastingMode = ShadowCastingMode.Off;
            combatRenderer.receiveShadows = false;
            return true;
        }

        private static Color SideTint(int root) => SpellModel.IsLeftObject(root) ? new Color(.42f, .82f, 1f) : new Color(1f, .70f, .34f);

        /// <summary>A soft comet tail behind everything that flies fast.</summary>
        private void CombatTrails(RoundTrace trace, int frame, float fraction)
        {
            var bodies = trace.Frames[frame];
            int drawn = 0;
            for (int i = 0; i < bodies.Count && drawn < TrailBodies; i++)
            {
                var body = bodies[i];
                if (body.Id < 0 || GlassShards.IsShard(body.Id)) continue;
                float speed = math.length(body.Velocity), strength = Mathf.InverseLerp(2.4f, 8.5f, speed);
                if (strength <= 0f) continue;
                drawn++;
                float size = ArenaSimulation.CubeSize * body.Scale * math.cmax(body.Aspect) * .52f;
                var tint = SideTint(body.Id);
                if (WaterPhysics.IsLiquid(body.Shape))
                {
                    for (int line = 0; line < 4; line++)
                    {
                        int lag = 5 + line * 5;
                        if (frame - lag < 0 || !FindRecordedBody(trace.Frames[frame - lag], body.Id, out var shed)) break;
                        float old = (lag + fraction) / ArenaSimulation.TickRate, born = Seed(body.Id, (frame - lag) / 3 + line * 7);
                        var spill = Point(shed.Position + shed.Velocity * (fraction / ArenaSimulation.TickRate)) + Around(body.Id, line + 11, 0f) * size * .8f + Vector3.down * (3.2f * old * old);
                        if (spill.y > GroundUnder(spill) + .03f)
                            Facing(spill, Mathf.Lerp(.030f, .060f, Seed(body.Id, line + 31)), Glow.Drop, born, Alpha(new Color(.30f, .72f, .86f), .85f * strength * (1f - line * .2f)), .25f);
                    }
                    continue;
                }
                combatUnder = true;
                for (int lag = 2; lag <= 26; lag += 2)
                {
                    int at = frame - lag;
                    if (at < 0 || !FindRecordedBody(trace.Frames[at], body.Id, out var prior)) break;
                    // Between two recorded steps the tail moves on together with the body.
                    float k = lag / 28f;
                    Facing(Point(prior.Position + prior.Velocity * (fraction / ArenaSimulation.TickRate)), size * Mathf.Lerp(1.05f, .30f, k), Glow.Disc, 0f,
                        Alpha(tint, .40f * strength * (1f - k) * (1f - k)), .9f, 0f, size * .6f);
                }
                combatUnder = false;
                var way = Point(body.Velocity);
                var head = Point(body.Position + body.Velocity * (fraction / ArenaSimulation.TickRate));
                for (int line = 0; line < 5; line++)
                {
                    // Thin lines of air beside the body make the direction readable in a still picture.
                    var side = Vector3.Cross(way, Around(body.Id, line, .2f)).normalized * size * Mathf.Lerp(.55f, 1.05f, Seed(body.Id, line + 5));
                    Streak(head + side - way.normalized * size * Mathf.Lerp(1.2f, 2.3f, Seed(body.Id, line + 9)), way, size * Mathf.Lerp(.7f, 1.3f, Seed(body.Id, line)), .020f, Alpha(Color.Lerp(tint, Color.white, .4f), .55f * strength));
                }
            }
        }

        private static bool Extent(IReadOnlyList<BodyState> bodies, int root, out Vector3 centre, out float radius, out BodyState sample)
        {
            sample = default; centre = default; radius = 0f;
            if (!ArenaEffects.Group(bodies, root, out var middle, out _, out _)) return false;
            centre = Point(middle);
            foreach (var body in bodies)
            {
                if (SpellModel.RootId(body.Id) != root) continue;
                sample = body;
                radius = Mathf.Max(radius, Vector3.Distance(centre, Point(body.Position)) + ArenaSimulation.CubeSize * body.Scale * math.cmax(body.Aspect) * .5f);
            }
            radius = Mathf.Min(radius, 1.6f);
            return true;
        }

        /// <summary>The same between two recorded steps, so everything tied to an object moves as evenly as the object.</summary>
        private static bool Extent(RoundTrace trace, int frame, float fraction, int root, out Vector3 centre, out float radius, out BodyState sample)
        {
            if (!Extent(trace.Frames[frame], root, out centre, out radius, out sample)) return false;
            if (fraction <= 0f || frame + 1 >= trace.Frames.Count || trace.HasPoseBoundary(frame + 1, sample.Id) ||
                !Extent(trace.Frames[frame + 1], root, out var next, out float wide, out _) || (next - centre).sqrMagnitude > .25f) return true;
            centre = Vector3.Lerp(centre, next, fraction);
            radius = Mathf.Lerp(radius, wide, fraction);
            return true;
        }

        /// <summary>Spells that last: anchor, freeze, reflection, pull, fire and cold.</summary>
        private void CombatStates(RoundTrace trace, int frame, float now)
        {
            float seconds = now / ArenaSimulation.TickRate;
            var bodies = trace.Frames[frame];
            combatRoots.Clear();
            foreach (var body in bodies)
            {
                if (body.Id < 0 || GlassShards.IsShard(body.Id) || !body.Effects.Active(frame) || combatRoots.Count >= 16) continue;
                int root = SpellModel.RootId(body.Id);
                if (!combatRoots.Add(root) || !Extent(trace, frame, now - frame, root, out var centre, out float radius, out var sample)) continue;
                var effects = body.Effects;
                float Left(System.Func<BodyEffects, int> until) => Smooth01((until(effects) - now) / 14f) * Rise(trace, frame, now - frame, root, until);
                bool Front(Vector3 offset) => Vector3.Dot(offset, combatEye) > 0f;
                float bubble = sample.Shape == BodyShape.Box ? radius * 1.30f : radius;     // a cube needs room for its corners
                float step = radius * 1.75f;            // enough to pass the nearest corner of a cube

                float ground = GroundUnder(centre), hang = centre.y - radius - ground;     // how high the object hangs
                var foot = new Vector3(centre.x, ground + .026f, centre.z);
                if (effects.HoldUntil > frame && !effects.RestoreMotion)
                {
                    var gold = new Color(1f, .78f, .36f);
                    float seen = Left(e => e.HoldUntil);
                    combatUnder = true;
                    Flat(hang < 2.4f ? foot : centre + Vector3.down * radius, radius * 2.05f, Glow.Rune, seconds * .35f, Alpha(gold, .52f * seen), .55f, seconds * .3f);
                    Facing(centre, radius * 1.9f, Glow.Disc, 0f, Alpha(gold, .20f * seen), .9f, 0f, radius);
                    combatUnder = false;
                    // Four chains run from the ground and hold the object where it is.
                    for (int i = 0; i < 4 && hang < 2.4f; i++)
                    {
                        float turn = i * Mathf.PI * .5f + .62f;
                        var side = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
                        Vector3 low = foot + side * radius * 2.35f, high = centre + side * radius * (sample.Shape == BodyShape.Box ? 1.16f : .92f) + Vector3.up * radius * .38f;
                        high = Vector3.Lerp(low, high, seen);
                        var link = high - low;
                        if (link.magnitude < .05f) continue;
                        combatUnder = !Front(side);
                        Quad((low + high) * .5f, new Vector2(link.magnitude * .5f, radius * .115f), 2, 0f, link.normalized, Glow.Chain, Mathf.Max(5f, Mathf.Round(link.magnitude / (radius * .20f))),
                            Alpha(new Color(.93f, .70f, .36f), .98f * Mathf.Clamp01(seen * 3f)), 0f);
                        Flat(low, radius * .26f, Glow.Ring, .16f, Alpha(gold, .95f * seen), .4f);
                        Facing(low + Vector3.up * .02f, radius * .11f, Glow.Drop, 0f, Alpha(new Color(.80f, .56f, .26f), seen), 0f);
                    }
                    combatUnder = false;
                }
                else if (effects.HoldUntil > frame)
                {
                    var ice = new Color(.58f, .86f, 1f);
                    float seen = Left(e => e.HoldUntil);
                    combatUnder = true;
                    Facing(centre, bubble * 1.75f, Glow.Disc, 0f, Alpha(ice, .22f * seen), .8f, 0f, radius);
                    if (hang < .5f) Flat(foot, radius * 2.35f * Mathf.Lerp(.5f, 1f, seen), Glow.Rime, Seed(root, 3), Alpha(ice, .80f * seen), .35f);
                    combatUnder = false;
                    FreezeShells(trace, frame, now - frame, root, sample, 1.12f, seen);
                    if (hang < .5f) CombatSpikes(root, foot, radius, seen, ice);
                    for (int i = 0; i < 5; i++)
                    {
                        float t = Mathf.Repeat(seconds * .30f + i / 5f, 1f), turn = i * 2.513f + t * .8f;
                        var side = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)) * radius * (1.0f + .7f * t);
                        combatUnder = !Front(side);
                        Facing(centre + side + Vector3.down * radius * (.55f - .2f * t), radius * (.40f + .35f * t), Glow.Puff, i * 1.3f, Alpha(new Color(.72f, .90f, 1f), .20f * seen * Mathf.Sin(t * Mathf.PI)), .25f, 0f, step);
                    }
                    combatUnder = false;
                }
                if (effects.ReflectUntil > frame)
                {
                    float seen = Left(e => e.ReflectUntil);
                    combatUnder = true;
                    Facing(centre, bubble * 1.9f, Glow.Disc, 0f, Alpha(new Color(.50f, .40f, 1f), .13f * seen), .9f, 0f, radius);
                    combatUnder = false;
                    Facing(centre, bubble * 1.46f * Mathf.Lerp(.8f, 1f, seen), Glow.Hex, seconds, Alpha(new Color(.64f, .66f, 1f), .95f * seen), .75f, 0f, step);
                    Facing(centre, bubble * 1.50f, Glow.Shield, -seconds * 1.7f, Alpha(new Color(.80f, .52f, 1f), .20f * seen), .70f, 0f, step * 1.02f);
                }
                if (effects.AttractUntil > frame)
                {
                    bool pull = effects.AttractForce >= 0f;
                    var tint = pull ? new Color(.68f, .50f, 1f) : new Color(1f, .56f, .34f);
                    var point = Point(effects.AttractPoint);
                    float seen = Left(e => e.AttractUntil);
                    var level = new Vector3(point.x, Mathf.Max(point.y, GroundUnder(point) + .05f), point.z);
                    if (pull)
                    {
                        Flat(level, 1.05f, Glow.Whirl, seconds * 7f, Alpha(tint, .85f * seen), .8f);
                        Flat(level + Vector3.up * .03f, .55f, Glow.Whirl, seconds * 11f, Alpha(Color.Lerp(tint, Color.white, .5f), .60f * seen), .9f, 1f);
                    }
                    else
                    {
                        Facing(point, .40f, Glow.Burst, Mathf.Floor(seconds * 14f), Alpha(tint, .70f * seen), .95f, seconds * .7f, .3f);
                        for (int i = 0; i < 3; i++)
                        {
                            float t = Mathf.Repeat(seconds * 1.15f + i / 3f, 1f);
                            Flat(level, .15f + 1.15f * t, Glow.Ring, .09f, Alpha(tint, .75f * seen * Mathf.Sin(t * Mathf.PI) * (1f - t * .5f)), .8f);
                        }
                    }
                    Facing(point, .30f, Glow.Disc, 0f, Alpha(tint, .80f * seen));
                    for (int i = 0; i < 18; i++)
                    {
                        float t = Mathf.Repeat(seconds * .75f + i / 18f, 1f), far = pull ? 1f - t : t;
                        float turn = i * 2.399f + (1f - far) * 4.4f, reach = .15f + far * 1.25f, next = turn + (pull ? .22f : .06f);
                        var spot = point + new Vector3(Mathf.Cos(turn) * reach, (Seed(root, i) - .5f) * 1.2f * far, Mathf.Sin(turn) * reach);
                        var ahead = new Vector3(Mathf.Cos(next) * (reach + (pull ? -.12f : .12f)), 0f, Mathf.Sin(next) * (reach + (pull ? -.12f : .12f))) - new Vector3(Mathf.Cos(turn) * reach, 0f, Mathf.Sin(turn) * reach);
                        Streak(spot, ahead, .09f + .10f * far, .024f, Alpha(tint, .90f * seen * Mathf.Sin(t * Mathf.PI)));
                    }
                    var path = point - centre;
                    for (int i = 0; i < 7 && path.magnitude > radius; i++)
                    {
                        float t = Mathf.Repeat(seconds * .9f + i / 7f, 1f);
                        Streak(centre + path * (pull ? t : 1f - t), pull ? path : -path, .18f, .035f, Alpha(tint, .55f * seen * Mathf.Sin(t * Mathf.PI)));
                    }
                }
                if (effects.FireUntil > frame)
                {
                    float seen = Left(e => e.FireUntil), flicker = .86f + .09f * Mathf.Sin(seconds * 23f + root) + .05f * Mathf.Sin(seconds * 41f), own = seconds + Seed(root, 2) * 9f;
                    bool wet = WaterPhysics.IsDroplet(sample.Shape);
                    float body3 = radius * (sample.Shape == BodyShape.Box ? 1.16f : wet ? .72f : 1f);
                    var size = new Vector2(body3 * 1.75f, body3 * 2.55f * Mathf.Lerp(.55f, 1f, seen));
                    var heart = centre + CombatUp * (size.y * .294f);
                    combatUnder = true;
                    if (hang < 1.6f) Flat(foot, radius * 3.1f, Glow.Disc, 0f, Alpha(new Color(1f, .40f, .09f), .36f * seen * flicker), 1f);
                    Facing(centre + Vector3.up * radius * .4f, radius * 2.5f, Glow.Disc, 0f, Alpha(new Color(1f, .40f, .10f), .26f * seen * flicker), .95f, 0f, radius);
                    Shape(heart, size * 1.08f, Glow.Blaze, own + 3.7f, 0f, Alpha(new Color(1f, .90f, .86f), .92f * seen), .45f, 0f, radius * .3f);
                    // Dark smoke is born where the tongues end.
                    for (int i = 0; i < 6; i++)
                    {
                        float t = Mathf.Repeat(seconds * .42f + i / 6f, 1f), sway = Mathf.Sin(t * 5f + i * 2.1f) * .28f;
                        Facing(centre + new Vector3(sway * radius + (Seed(root, i + 5) - .5f) * radius, radius * (1.5f + 3.0f * t), 0f), radius * (.42f + .85f * t), Glow.Puff, i * 2.3f + own * .2f,
                            Alpha(new Color(.20f, .17f, .16f), .42f * seen * Mathf.Sin(t * Mathf.PI) * (1f - t * .4f)), .04f, 0f, radius * .5f);
                    }
                    combatUnder = false;
                    Shape(heart, size, Glow.Blaze, own, wet ? 1.35f : 1f, Alpha(Color.white, .88f * seen), .50f, 0f, step);
                    for (int i = 0; i < 13; i++)
                    {
                        float t = Mathf.Repeat(seconds * (.55f + .5f * Seed(root, i + 80)) + Seed(root, i + 60), 1f), turn = i * 1.7f + t * 2.2f;
                        var side = new Vector3(Mathf.Cos(turn) * radius * (.75f - .2f * t), (.2f + t * 3.4f) * radius, Mathf.Sin(turn) * radius * (.75f - .2f * t));
                        var drift = new Vector3(-Mathf.Sin(turn) * .7f, 2.2f, Mathf.Cos(turn) * .7f);
                        combatUnder = !Front(side);
                        Quad(centre + side, new Vector2(.055f * (1f - .5f * t), .020f), 2, 0f, drift.normalized, Glow.Streak, 0f,
                            Alpha(Color.Lerp(new Color(1f, .86f, .48f), new Color(1f, .34f, .08f), t), seen * (1f - t) * Mathf.Clamp01(t * 8f)), .9f);
                    }
                    combatUnder = false;
                }
                if (effects.ChillUntil > frame)
                {
                    float seen = Left(e => e.ChillUntil);
                    var cold = new Color(.60f, .86f, 1f);
                    combatUnder = true;
                    if (hang < .9f) Flat(foot, radius * 2.2f * Mathf.Lerp(.4f, 1f, seen), Glow.Rime, Seed(root, 4), Alpha(cold, .60f * seen), .35f);
                    combatUnder = false;
                    if (sample.Shape == BodyShape.Sphere) Shape(centre, Vector2.one * (radius * 1.03f), Glow.Frost, Seed(root, 6), seconds, Alpha(cold, .40f * seen), .45f, 0f, step);
                    else if (!WaterPhysics.IsDroplet(sample.Shape)) FreezeShells(trace, frame, now - frame, root, sample, 1.03f, .55f * seen);
                    for (int i = 0; i < 9; i++)
                    {
                        float t = Mathf.Repeat(seconds * .35f + i / 9f, 1f), turn = i * 2.399f + t;
                        var side = new Vector3(Mathf.Cos(turn) * radius * (.7f + .8f * t), -radius * .3f - .15f * t, Mathf.Sin(turn) * radius * (.7f + .8f * t));
                        combatUnder = !Front(side);
                        Facing(centre + side, radius * (.45f + .50f * t), Glow.Puff, i * 1.3f, Alpha(new Color(.70f, .90f, 1f), .30f * seen * Mathf.Sin(t * Mathf.PI)), .25f, 0f, step);
                        // Snow falls slowly around the object.
                        var flake = new Vector3(Mathf.Cos(turn * 1.7f) * radius * 1.35f, radius * (1.5f - 2.3f * t), Mathf.Sin(turn * 1.7f) * radius * 1.35f);
                        combatUnder = !Front(flake);
                        Facing(centre + flake, .045f + .03f * Seed(root, i + 8), Glow.Star, 6f, Alpha(Color.white, .85f * seen * Mathf.Sin(t * Mathf.PI)), .6f, i + t * 2f, step);
                    }
                    combatUnder = false;
                }
            }
        }

        /// <summary>Ice around everything that belongs to one object; frozen water turns into lumps of ice for a while.</summary>
        private void FreezeShells(RoundTrace trace, int frame, float fraction, int root, BodyState sample, float wider, float seen)
        {
            foreach (var body in trace.Frames[frame])
            {
                if (SpellModel.RootId(body.Id) != root || GlassShards.IsShard(body.Id)) continue;
                TryInterpolatedPose(trace, frame, body, fraction, out var at, out var turn);
                var size = Point(ShownSize(trace, frame, body, fraction) * ArenaSimulation.CubeSize);
                bool block = body.Shape == BodyShape.Box, drop = WaterPhysics.IsDroplet(body.Shape);
                // The water itself is not drawn meanwhile, so its ice is whole from the first moment and only swells a little.
                bool water = FrozenStiff(body, frame) && WaterPhysics.IsLiquid(body.Shape);
                ShowIceShell(at, turn, size * (block ? wider : water ? Mathf.Lerp(1.05f, 1.34f, seen) : drop ? 1.22f : wider * 1.20f), block ? IceBlock : Mathf.Abs(body.Id) % IceBlock, water ? 1f : seen, water ? 0f : drop ? .25f : 1f);
            }
        }

        private Vector3 CombatUp => orbitCamera != null ? orbitCamera.transform.up : Vector3.up;

        /// <summary>Ice grows out of the ground around a frozen object, far spikes behind it and near ones in front.</summary>
        private void CombatSpikes(int root, Vector3 foot, float radius, float seen, Color tint)
        {
            var right = orbitCamera != null ? orbitCamera.transform.right : Vector3.right;
            for (int i = 0; i < 12; i++)
            {
                float turn = i * .5236f + Seed(root, i + 200) * .4f, late = Mathf.Clamp01(seen * 1.8f - Seed(root, i + 210) * .8f);
                var side = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
                bool near = Vector3.Dot(side, combatEye) > 0f;
                float tall = radius * Mathf.Lerp(.22f, .60f, Seed(root, i + 220)) * (near ? .72f : 1.15f) * Smooth01(late);
                if (tall < .01f) continue;
                combatUnder = !near;
                Quad(foot + side * radius * Mathf.Lerp(1.08f, 1.40f, Seed(root, i + 230)) + CombatUp * tall * .86f, new Vector2(tall * .27f, tall), 0, -Vector3.Dot(side, right) * .55f,
                    new Vector3(.02f, 0f, 0f), Glow.Spike, Seed(root, i + 240), Alpha(Color.Lerp(tint, Color.white, .22f) * .92f, .95f), .12f);
            }
            combatUnder = false;
        }

        /// <summary>The moment a card fires.</summary>
        private void CombatCasts(RoundTrace trace, float now)
        {
            if (trace.Schedule == null) return;
            foreach (var batch in trace.Schedule)
            {
                float age = (now - batch.Key) / ArenaSimulation.TickRate;
                if (age < 0f) break;
                if (age > WaveSeconds || batch.Key >= trace.Frames.Count || trace.DecisionTick >= 0 && batch.Key >= trace.DecisionTick) continue;
                foreach (var row in batch.Value)
                {
                    int root = new SpellContext(row.Side, row.Slot).ObjectId;
                    var tint = SideTint(root);
                    bool present = Extent(trace.Frames[batch.Key], root, out var centre, out float radius, out var body);
                    foreach (var card in row.Whites)
                    {
                        if (card.Kind == CardKind.RepulseArea)
                        {
                            var from = present ? centre : Point(SpellModel.WaveEmitterCenter(new SpellContext(row.Side, row.Slot), card));
                            float k = age / WaveSeconds, reach = Mathf.Lerp(.2f, card.Radius, 1f - (1f - k) * (1f - k));
                            Flat(from, reach, Glow.Ring, .07f, Alpha(tint, .85f * (1f - k)), .7f);
                            Flat(from + Vector3.up * .25f, reach * .86f, Glow.Ring, .05f, Alpha(Color.white, .35f * (1f - k)), .8f);
                            Facing(from, reach * .8f, Glow.Ring, .06f, Alpha(tint, .30f * (1f - k)), .8f);
                            if (age < .20f) Facing(from, Mathf.Min(1.5f, card.Radius), Glow.Burst, root * .37f, Alpha(Color.Lerp(tint, Color.white, .5f), .9f * (1f - age / .20f)), .95f);
                            float level = GroundUnder(from);
                            for (int i = 0; i < 16 && from.y - level < 1.6f; i++)
                            {
                                float turn = i * .3927f + Seed(root, i + 400) * .3f, out1 = reach * Mathf.Lerp(.80f, .98f, Seed(root, i + 410));
                                var spot = new Vector3(from.x + Mathf.Cos(turn) * out1, level + .08f + .22f * k, from.z + Mathf.Sin(turn) * out1);
                                if (GroundUnder(new Vector3(spot.x, from.y, spot.z)) != level) continue;
                                Facing(spot, Mathf.Lerp(.16f, .42f, k), Glow.Puff, i * 1.7f, Alpha(new Color(.80f, .70f, .58f), .34f * (1f - k)), .06f);
                            }
                            continue;
                        }
                        if (!present || age > CastSeconds) continue;
                        float t = age / CastSeconds, fade = (1f - t) * (1f - t);
                        switch (card.Kind)
                        {
                            case CardKind.Push:
                                var way = Point(body.Velocity);
                                if (way.sqrMagnitude < .05f) way = Point(card.DirectionForSide(row.Side));
                                if (way.sqrMagnitude < .05f) break;
                                way.Normalize();
                                var back = centre - way * radius * .95f;
                                // The blast comes from behind the object, so the object covers it.
                                combatUnder = true;
                                Facing(back, radius * Mathf.Lerp(.5f, 2.0f, Smooth01(t)), Glow.Ring, .06f, Alpha(tint, .85f * fade), .8f, 0f, radius);
                                if (age < .16f) Facing(back, radius * 2.5f, Glow.Burst, root * .71f, Alpha(Color.Lerp(tint, Color.white, .6f), 1f - age / .16f), .95f, .3f, radius);
                                for (int i = 0; i < 12; i++)
                                {
                                    var spray = (-way + Around(root, i, 0f) * .55f).normalized;
                                    float travel = Mathf.Lerp(1.2f, 3.0f, Seed(root, i + 90)) * (1f - Mathf.Exp(-4f * age)) * .55f;
                                    Streak(back + spray * travel, spray, .26f * (1f - t), .045f, Alpha(tint, .95f * fade));
                                }
                                for (int i = 0; i < 4; i++)
                                    Facing(back - way * (.2f + age * .9f) + Around(root, i + 20, 0f) * .22f, radius * Mathf.Lerp(.35f, .95f, t), Glow.Puff, i * 2.1f, Alpha(new Color(.92f, .86f, .76f), .24f * fade), .1f, 0f, radius * .5f);
                                combatUnder = false;
                                break;
                            case CardKind.Spin:
                                combatUnder = true;
                                Flat(new Vector3(centre.x, centre.y > -.3f ? Mathf.Max(.03f, centre.y - radius * .8f) : centre.y, centre.z), radius * Mathf.Lerp(1.2f, 2.0f, t), Glow.Rune, age * 3f, Alpha(tint, .85f * fade), .7f, age * 9f * row.Side);
                                combatUnder = false;
                                break;
                            case CardKind.Grow:
                            case CardKind.Lighter:
                                Facing(centre, radius * (body.Shape == BodyShape.Box ? 1.3f : 1f) * Mathf.Lerp(.95f, 1.9f, Smooth01(t)), Glow.Ring, .05f, Alpha(new Color(1f, .86f, .46f), .85f * fade), .8f, 0f, radius * 1.9f);
                                CastMotes(root, centre, radius, t, fade, 1f, new Color(1f, .88f, .52f));
                                break;
                            case CardKind.Shrink:
                            case CardKind.Compress:
                                Facing(centre, radius * (body.Shape == BodyShape.Box ? 1.3f : 1f) * Mathf.Lerp(2.2f, 1f, Smooth01(t)), Glow.Ring, .05f, Alpha(new Color(1f, .74f, .36f), .85f * fade), .8f, 0f, radius * 1.9f);
                                break;
                            case CardKind.Heavier:
                                Flat(centre + Vector3.down * radius * .9f, radius * Mathf.Lerp(.9f, 2.2f, Smooth01(t)), Glow.Ring, .10f, Alpha(new Color(.95f, .66f, .34f), .90f * fade), .55f);
                                CastMotes(root, centre + Vector3.up * radius * 1.5f, radius, t, fade, -1f, new Color(.98f, .74f, .42f));
                                break;
                            case CardKind.Split:
                                Facing(centre, radius * 2.6f, Glow.Burst, root * .53f, Alpha(new Color(1f, .95f, .82f), .95f * fade * (1f - t)), .95f, 1.1f, radius * 1.9f);
                                for (int i = 0; i < 12; i++)
                                    Streak(centre + Around(root, i, 0f) * (radius + age * 2.6f), Around(root, i, 0f), .20f * (1f - t), .035f, Alpha(new Color(1f, .92f, .70f), fade));
                                break;
                            case CardKind.Attract: case CardKind.Repel: case CardKind.Freeze: case CardKind.Anchor: case CardKind.Reflect:
                            case CardKind.Link: case CardKind.Fire: case CardKind.Chill:
                                Facing(centre, radius * (body.Shape == BodyShape.Box ? 1.3f : 1f) * Mathf.Lerp(1f, 1.8f, Smooth01(t)), Glow.Ring, .045f, Alpha(card.Kind == CardKind.Chill ? new Color(.56f, .82f, 1f) : CardNotes.Tint(CardNotes.Of(card.Kind).Family), .80f * fade), .8f, 0f, radius * 1.9f);
                                break;
                            default:
                                if (Card.IsCreation(card.Kind)) CastMotes(root, centre, radius, t, fade, 1f, tint);
                                break;
                        }
                    }
                }
            }
        }

        private void CastMotes(int root, Vector3 centre, float radius, float t, float fade, float up, Color tint)
        {
            for (int i = 0; i < 10; i++)
            {
                float turn = i * 2.399f + Seed(root, i) + t * 1.4f, wide = radius * Mathf.Lerp(.8f, 1.25f, Seed(root, i + 11));
                var side = new Vector3(Mathf.Cos(turn) * wide, (Seed(root, i + 23) - .4f + up * t * 1.3f) * radius, Mathf.Sin(turn) * wide);
                combatUnder = Vector3.Dot(side, combatEye) < 0f;
                Facing(centre + side, .05f, Glow.Disc, 0f, Alpha(tint, fade), .8f, 0f, radius * 1.75f);
            }
            combatUnder = false;
        }

        /// <summary>Sparks and dust where bodies hit each other, scaled by the recorded speed.</summary>
        private void CombatContacts(RoundTrace trace, int frame, float now)
        {
            var contacts = trace.TimelineContacts;
            int low = 0, high = contacts.Count;
            while (low < high) { int middle = (low + high) / 2; if (contacts[middle].Tick <= now) low = middle + 1; else high = middle; }
            int window = (int)(ContactSeconds * ArenaSimulation.TickRate), drawn = 0;
            combatPairs.Clear();
            int first = low;
            while (first > 0 && contacts[first - 1].Tick >= now - window) first--;
            for (int i = first; i < low && drawn < ContactBursts; i++)
            {
                var hit = contacts[i];
                if (hit.Closing < LoudContact || hit.Tick >= trace.Frames.Count) continue;
                var pair = (hit.RootA, hit.RootB);
                // Rolling and resting contacts repeat; one burst per meeting is enough.
                if (combatPairs.TryGetValue(pair, out int before) && hit.Tick - before < 16) { combatPairs[pair] = hit.Tick; continue; }
                combatPairs[pair] = hit.Tick;
                var bodies = trace.Frames[Mathf.Max(0, hit.Tick - 1)];
                bool a = FindRecordedBody(bodies, hit.BodyA, out var one), b = FindRecordedBody(bodies, hit.BodyB, out var two);
                if (!a && !b) continue;
                drawn++;
                var moving = a ? one : two;
                Vector3 at, normal;
                bool table = !(a && b);
                if (table)
                {
                    var speed = Point(moving.Velocity);
                    float half = ArenaSimulation.IsVial(moving.Id) ? .3f : ArenaSimulation.CubeSize * moving.Scale * .5f;
                    bool floor = Mathf.Abs(speed.y) > new Vector2(speed.x, speed.z).magnitude * .8f || speed.sqrMagnitude < .01f;
                    normal = floor ? Vector3.up : -new Vector3(speed.x, 0f, speed.z).normalized;
                    at = Point(moving.Position) - normal * half;
                }
                else
                {
                    var gap = Point(one.Position - two.Position);
                    normal = gap.sqrMagnitude > 1e-4f ? gap.normalized : Vector3.up;
                    at = Point(one.Position + two.Position) * .5f;
                }
                int burst = hit.Tick * 31 + hit.RootA * 7 + hit.RootB;
                float since = (now - hit.Tick) / ArenaSimulation.TickRate;
                bool wet = a && WaterPhysics.IsLiquid(one.Shape) || b && WaterPhysics.IsLiquid(two.Shape);
                if (wet) CombatSplash(burst, at, normal, hit.Closing, since, table);
                else CombatBurst(burst, at, normal, hit.Closing, since, table);
            }
        }

        /// <summary>Water answers a hit with a crown of drops and a ripple, not with sparks and dust.</summary>
        private void CombatSplash(int seed, Vector3 at, Vector3 normal, float speed, float age, bool table)
        {
            float power = Mathf.InverseLerp(LoudContact, 8f, speed), t = age / ContactSeconds, fade = 1f - t * t;
            if (t < 0f || t >= 1f) return;
            var water = new Color(.30f, .72f, .86f);
            float level = GroundUnder(at);
            if (table && normal.y > .7f)
                Flat(new Vector3(at.x, level + .03f, at.z), Mathf.Lerp(.12f, .45f + .75f * power, Smooth01(t)), Glow.Ring, .07f, Alpha(Color.Lerp(water, Color.white, .3f), .50f * (1f - t)), .7f);
            int count = 6 + (int)(16 * power);
            for (int i = 0; i < count; i++)
            {
                var way = (Around(seed, i, .35f) + normal * .8f).normalized;
                var velocity = way * Mathf.Lerp(1.1f, 4.0f, Seed(seed, i + 50)) * (.40f + .70f * power);
                var spot = at + velocity * age + Vector3.down * (4.4f * age * age);
                if (spot.y < level + .02f) continue;
                float size = Mathf.Lerp(.022f, .058f, Seed(seed, i + 90)) * (1f - .4f * t);
                if (i % 3 == 0) Streak(spot, velocity + Vector3.down * 8.8f * age, size * 3.2f, size * .55f, Alpha(new Color(.62f, .88f, .95f), .75f * fade), .55f);
                else Drip(spot, velocity + Vector3.down * 8.8f * age, size, Alpha(water, .95f * fade));
            }
            for (int i = 0; i < 3; i++)
                Facing(at + Around(seed, i + 30, .2f) * (.15f + .45f * t), Mathf.Lerp(.14f, .40f + .3f * power, t), Glow.Puff, i * 2.7f, Alpha(new Color(.70f, .88f, .95f), .20f * (1f - t)), .3f);
        }

        private void CombatBurst(int seed, Vector3 at, Vector3 normal, float speed, float age, bool table)
        {
            float power = Mathf.InverseLerp(LoudContact, 9f, speed), t = age / ContactSeconds, fade = (1f - t) * (1f - t);
            if (t < 0f || t >= 1f) return;
            var spark = Color.Lerp(new Color(1f, .74f, .38f), new Color(1f, .95f, .80f), power);
            if (!table || power > .35f)
            {
                if (age < .13f) Facing(at, Mathf.Lerp(.45f, 1.5f, power), Glow.Burst, Seed(seed, 2) * 9f, Alpha(spark, (1f - age / .13f) * (.36f + .34f * power)), .9f, Seed(seed, 1) * 3f, 1.1f);
                Facing(at, Mathf.Lerp(.2f, .5f + 1.1f * power, Smooth01(t)), Glow.Ring, .06f, Alpha(spark, .55f * fade * (.35f + power)), .85f, 0f, 1.1f);
                int count = 4 + (int)(11 * power);
                for (int i = 0; i < count; i++)
                {
                    var way = (Around(seed, i, .15f) + normal * .55f).normalized;
                    var velocity = way * Mathf.Lerp(1.6f, 5.2f, Seed(seed, i + 50)) * (.45f + .75f * power);
                    var spot = at + velocity * age + Vector3.down * (3.6f * age * age);
                    if (spot.y < 0f) continue;
                    Streak(spot, velocity + Vector3.down * 7.2f * age, .05f + .14f * power * (1f - t), .022f, Alpha(spark, fade * Mathf.Clamp01(spot.y / .08f)));
                }
            }
            int puffs = table ? 3 + (int)(4 * power) : 2;
            for (int i = 0; i < puffs; i++)
            {
                float turn = Seed(seed, i + 70) * Mathf.PI * 2f, far = Mathf.Lerp(.12f, .5f + .8f * power, 1f - (1f - t) * (1f - t));
                Facing(at + new Vector3(Mathf.Cos(turn) * far, .06f + .22f * t, Mathf.Sin(turn) * far * .8f), Mathf.Lerp(.12f, .28f + .26f * power, t), Glow.Puff, Seed(seed, i) * 9f,
                    Alpha(new Color(.86f, .76f, .62f), .30f * fade * (.35f + .65f * power)), .05f);
            }
        }

        /// <summary>The end of a vial: flash, rings, drops of its colour and rising vapour.</summary>
        private void CombatBreak(RoundTrace trace, int vial, float now)
        {
            int tick = trace.BreakTick(vial);
            float age = (now - tick) / ArenaSimulation.TickRate;
            if (tick < 0 || age < 0f || age >= BreakSeconds) return;
            int id = SpellModel.VialId(vial == 0 ? -1 : 1);
            var at = Point(SpellModel.Vial(vial == 0 ? -1 : 1));
            if (FindRecordedBody(trace.Frames[Mathf.Clamp(tick - 1, 0, trace.Frames.Count - 1)], id, out var body)) at = Point(body.Position);
            var tint = vial == 0 ? new Color(.30f, .80f, 1f) : new Color(1f, .62f, .20f);
            float t = age / BreakSeconds, fade = (1f - t) * (1f - t);
            if (age < .22f)
            {
                float flash = 1f - age / .22f;
                Facing(at, 2.8f, Glow.Burst, 3.3f + vial, Alpha(Color.Lerp(tint, Color.white, .45f), .80f * flash), .9f, .2f);
                Facing(at, 1.6f, Glow.Disc, 0f, Alpha(tint, .42f * flash), .9f, 0f, .9f);
            }
            float open = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / .75f), 3f), ring = 1f - Mathf.Clamp01(age / .75f);
            Facing(at, Mathf.Lerp(.3f, 2.2f, open), Glow.Ring, .04f, Alpha(tint, .62f * ring), .8f);
            Flat(at + Vector3.down * .3f, Mathf.Lerp(.3f, 2.7f, open), Glow.Ring, .035f, Alpha(Color.Lerp(tint, Color.white, .6f), .36f * ring), .8f);
            Facing(at, 1.5f, Glow.Disc, 0f, Alpha(tint, .24f * fade), .9f, 0f, .9f);
            // The liquid runs over the top of the pedestal and pools below it.
            float low = GroundUnder(at);
            Flat(new Vector3(at.x, low + .022f, at.z), Mathf.Lerp(.2f, 1.25f, Smooth01(Mathf.Clamp01((age - .15f) / .6f))), Glow.Puff, 2.1f + vial, Alpha(tint * .75f, .55f * Mathf.Clamp01((age - .15f) * 5f) * Mathf.Clamp01((1f - t) * 3f)), .35f);
            for (int i = 0; i < 46; i++)
            {
                var velocity = Around(vial + 5, i, .45f) * Mathf.Lerp(1.5f, 5.4f, Seed(vial + 9, i));
                var spot = at + velocity * age * .8f + Vector3.down * (4.4f * age * age);
                if (spot.y < .04f) spot.y = .04f;
                bool drop = i % 3 != 0;
                var flight = velocity * .8f + Vector3.down * 8.8f * age;
                if (drop) Drip(spot, spot.y > .05f ? flight : Vector3.zero, Mathf.Lerp(.022f, .062f, Seed(vial, i + 7)), Alpha(tint, Mathf.Min(1f, 1.6f * fade)));
                else Streak(spot, velocity + Vector3.down * 8.8f * age, .22f * (1f - t), .028f, Alpha(Color.white, .9f * fade));
            }
            for (int i = 0; i < 9; i++)
            {
                float turn = i * 2.399f, wide = .25f + .75f * t;
                Facing(at + new Vector3(Mathf.Cos(turn) * wide, .15f + 1.15f * t * (.5f + Seed(vial, i)), Mathf.Sin(turn) * wide * .7f), Mathf.Lerp(.30f, .85f, t), Glow.Puff, i * 1.7f,
                    Alpha(Color.Lerp(tint, new Color(.9f, .9f, .95f), .45f), .30f * Mathf.Sin(Mathf.Clamp01(t * 1.1f) * Mathf.PI)), .25f, 0f, .7f);
            }
        }

        /// <summary>A lasting spell appears over a few steps instead of popping up in one.</summary>
        private static float Rise(RoundTrace trace, int frame, float fraction, int root, System.Func<BodyEffects, int> until)
        {
            const int steps = 10;
            for (int k = 1; k <= steps; k++)
            {
                if (frame - k < 0) return 1f;
                bool active = false;
                foreach (var body in trace.Frames[frame - k])
                    if (body.Id >= 0 && !GlassShards.IsShard(body.Id) && SpellModel.RootId(body.Id) == root && until(body.Effects) > frame - k) { active = true; break; }
                if (!active) return Smooth01((k - 1 + fraction) / steps);
            }
            return 1f;
        }

        /// <summary>Growing, shrinking and squeezing take a moment on the screen; the recording changes at once.</summary>
        private static float3 ShownSize(RoundTrace trace, int frame, BodyState body, float fraction = 0f)
        {
            const int steps = 11;
            var size = body.Aspect * body.Scale;
            for (int k = 1; k < steps && frame - k >= 0; k++)
            {
                if (!FindRecordedBody(trace.Frames[frame - k], body.Id, out var prior)) break;
                var was = prior.Aspect * prior.Scale;
                if (math.cmax(math.abs(was - size)) > .001f) return math.lerp(was, size, Smooth01((k + fraction) / steps));
            }
            return size;
        }

        /// <summary>Remembers where the recording loses an object that broke; parts of a split object are not losses.</summary>
        private void CollectLosses(RoundTrace trace)
        {
            if (!ReferenceEquals(trace, combatLossTrace) || combatLossFrames > trace.Frames.Count)
            {
                combatLossTrace = trace;
                combatLossFrames = 1;
                combatLosses.Clear();
            }
            for (; combatLossFrames < trace.Frames.Count; combatLossFrames++)
            {
                var before = trace.Frames[combatLossFrames - 1];
                var after = trace.Frames[combatLossFrames];
                foreach (var body in before)
                {
                    if (body.Id < 0 || GlassShards.IsShard(body.Id) || body.Shape == BodyShape.WaterDroplet || body.Position.y < ArenaSimulation.GroundY - .5f) continue;
                    if (FindRecordedBody(after, body.Id, out _)) continue;
                    int root = SpellModel.RootId(body.Id);
                    bool parts = false;
                    foreach (var next in after)
                        if (next.Id >= 0 && !GlassShards.IsShard(next.Id) && SpellModel.RootId(next.Id) == root && !FindRecordedBody(before, next.Id, out _)) { parts = true; break; }
                    if (!parts) combatLosses.Add((combatLossFrames, body));
                }
            }
        }

        internal int CountLosses(RoundTrace trace) { CollectLosses(trace); return combatLosses.Count; }

        /// <summary>Wood bursts into splinters, stone into grit, ice into flakes; the pieces fall, slide and fade.</summary>
        private void CombatDebris(RoundTrace trace, float now)
        {
            CollectLosses(trace);
            int shown = 0;
            foreach (var (tick, body) in combatLosses)
            {
                float age = (now - tick) / ArenaSimulation.TickRate;
                if (age < 0f || age >= DebrisSeconds || shown++ >= 12) continue;
                bool wood = body.Shape == BodyShape.Box, ice = body.Shape == BodyShape.IceDroplet, burnt = wood && body.Condition.Heat >= 1f;
                var tint = burnt ? new Color(.16f, .11f, .09f) : wood ? new Color(.52f, .33f, .18f) : ice ? new Color(.55f, .78f, .88f) : new Color(.50f, .47f, .42f);
                float half = ArenaSimulation.CubeSize * body.Scale * math.cmax(body.Aspect) * .5f, fade = 1f - Smooth01((age - DebrisSeconds + .55f) / .55f);
                var centre = Point(body.Position);
                var push = Point(body.Velocity) * .22f;
                bool table = Mathf.Abs(centre.x) < ArenaSimulation.FloorSize.x * .5f && Mathf.Abs(centre.z - ArenaSimulation.FloorCenter.z) < ArenaSimulation.FloorSize.z * .5f;
                int seed = body.Id * 97 + tick, chips = ice ? 9 : 22;
                for (int i = 0; i < chips; i++)
                {
                    var way = Around(seed, i, .35f);
                    var from = centre + way * half * .7f;
                    var speed = push + way * Mathf.Lerp(.9f, 3.4f, Seed(seed, i + 100));
                    float size = Mathf.Lerp(.035f, .13f, Mathf.Pow(Seed(seed, i + 140), 2f)) * Mathf.Clamp(half / .42f, .5f, 1.6f);
                    float ground = (table ? 0f : ArenaSimulation.GroundY) + size * .55f, high = Mathf.Max(0f, from.y - ground);
                    float landing = (speed.y + Mathf.Sqrt(speed.y * speed.y + 16f * high)) / 8f, air = Mathf.Min(age, landing), slide = (1f - Mathf.Exp(-7f * (age - air))) / 7f;
                    var spot = from + new Vector3(speed.x, 0f, speed.z) * (air + slide * .6f);
                    spot.y = Mathf.Max(ground, from.y + speed.y * air - 4f * air * air);
                    if (table)
                    {
                        spot.x = Mathf.Clamp(spot.x, -ArenaSimulation.FloorSize.x * .49f, ArenaSimulation.FloorSize.x * .49f);
                        spot.z = Mathf.Clamp(spot.z, ArenaSimulation.FloorCenter.z - ArenaSimulation.FloorSize.z * .49f, ArenaSimulation.FloorCenter.z + ArenaSimulation.FloorSize.z * .49f);
                    }
                    float turn = Seed(seed, i + 180) * 6f + (Seed(seed, i + 220) - .5f) * 26f * (air + slide * .5f);
                    var tone = tint * Mathf.Lerp(.65f, 1.15f, Seed(seed, i + 260));
                    Quad(spot, wood ? new Vector2(size * 1.25f, size * .42f) : new Vector2(size, size * .8f), 0, turn, new Vector3(.05f, 0f, 0f), Glow.Chip, Seed(seed, i + 300) * 9f, Alpha(tone, fade), ice ? .35f : 0f);
                }
                float dust = Mathf.Clamp01(age / .9f);
                for (int i = 0; i < 7 && dust < 1f; i++)
                {
                    var way = Around(seed, i + 40, .1f);
                    Facing(centre + way * half * Mathf.Lerp(.5f, 1.9f, 1f - (1f - dust) * (1f - dust)) + Vector3.up * dust * .25f, half * Mathf.Lerp(.7f, 1.5f, dust), Glow.Puff, i * 1.9f,
                        Alpha(ice ? new Color(.75f, .90f, 1f) : burnt ? new Color(.30f, .26f, .24f) : new Color(.70f, .60f, .48f), .34f * (1f - dust) * (1f - dust)), .08f, 0f, .3f);
                }
                for (int i = 0; i < 14 && burnt; i++)
                {
                    var way = Around(seed, i + 60, .5f);
                    float glow = Mathf.Clamp01(1f - age / Mathf.Lerp(.6f, 1.5f, Seed(seed, i + 340)));
                    Facing(centre + way * (half * .6f + age * 1.1f) + Vector3.up * (age * .55f), .032f, Glow.Disc, 0f, Alpha(new Color(1f, .55f, .18f), glow));
                }
            }
        }

        /// <summary>The effects depend on nothing but the recording: same time, same picture; before an event, nothing.</summary>
        internal bool VerifyCombatVisuals()
        {
            var rows = new[]
            {
                new Lane(-1, 0, new[] { new Card(CardKind.Pause, strength: .5f), new Card(CardKind.CreateSphere), new Card(CardKind.Push, Modifier.AimAtVial) }),
                new Lane(1, 0, new[] { new Card(CardKind.CreateCube), new Card(CardKind.Anchor), new Card(CardKind.Fire) })
            };
            var trace = ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(), rows);
            int total = trace.Frames.Count;
            bool kept = combatEffects;
            try
            {
                combatEffects = true;
                RenderCombat(trace, 62, 0f);
                int pushed = CombatQuads;
                var centres = combatCentres.ToArray();
                RenderCombat(trace, 10, 0f);
                int early = CombatQuads;
                RenderCombat(trace, 62, 0f);
                bool same = pushed == CombatQuads && System.Linq.Enumerable.SequenceEqual(centres, combatCentres);
                int breaking = trace.BreakTick(1);
                bool broke = breaking > 0;
                if (broke)
                {
                    RenderCombat(trace, Mathf.Min(breaking + 6, total - 1), 0f);
                    broke = CombatQuads > 40 && CombatQuads <= MaxCombatQuads;
                }
                foreach (var c in combatCentres) if (float.IsNaN(c.x + c.y + c.z)) return false;
                combatEffects = false;
                RenderCombat(trace, 62, 0f);
                bool off = CombatQuads == 0 && !combatRenderer.enabled;
                return same && pushed > early && early > 0 && broke && off && trace.Frames.Count == total;
            }
            finally { combatEffects = kept; combatTrace = null; }
        }
    }
}
