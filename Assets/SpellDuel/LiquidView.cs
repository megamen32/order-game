using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpellDuel
{
    /// <summary>
    /// Living water: the recorded drops that are near one another are drawn as one flowing body.
    /// Only a picture; the drops, their contacts and their phase stay as the recording has them.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        private const int LiquidDrops = 24, LiquidPools = 16;

        private sealed class LiquidPool
        {
            internal GameObject Holder;
            internal MeshRenderer View;
            internal readonly MaterialPropertyBlock Values = new();
            internal readonly Vector4[] Heads = new Vector4[LiquidDrops], Tails = new Vector4[LiquidDrops];
        }

        private readonly List<LiquidPool> liquidPools = new();
        private readonly List<(Vector3 At, Vector3 Speed, float Radius)> liquidDrops = new();
        private readonly List<int> liquidGroup = new();
        private readonly Vector4[] liquidLights = new Vector4[2];
        private Shader liquidShader;
        private bool liquidMissing;
        private int liquidShown;

        internal int LiquidPoolsShown => liquidShown;

        private void RenderLiquid(RoundTrace trace, int frame, float fraction)
        {
            liquidShown = 0;
            liquidDrops.Clear();
            foreach (var body in trace.Frames[frame])
            {
                if (!WaterPhysics.IsLiquid(body.Shape) || FrozenStiff(body, frame)) continue;
                TryInterpolatedPose(trace, frame, body, fraction, out var at, out _);
                liquidDrops.Add((at, Point(body.Velocity), WaterPhysics.Radius(body)));
            }
            if (liquidDrops.Count > 0 && LiquidReady(trace, frame))
            {
                TellCandles();
                float moment = (frame + fraction) / ArenaSimulation.TickRate;
                while (liquidDrops.Count > 0 && liquidShown < LiquidPools) ShowPool(NextPool(), moment);
            }
            for (int i = liquidShown; i < liquidPools.Count; i++)
                if (liquidPools[i].Holder.activeSelf) liquidPools[i].Holder.SetActive(false);
        }

        /// <summary>Water held by a freezing spell is shown as lumps of ice for as long as the spell lasts.</summary>
        private bool FrozenStiff(BodyState body, int frame) =>
            combatEffects && body.Effects.HoldUntil > frame && body.Effects.RestoreMotion && IceReady();

        private Shader iceShader;
        private bool IceReady()
        {
            iceShader ??= Resources.Load<Shader>("OrderIce");
            return iceShader != null && iceShader.isSupported;
        }

        /// <summary>Without the shader the older surface built from triangles is shown.</summary>
        private bool LiquidReady(RoundTrace trace, int frame)
        {
            if (liquidShader == null && !liquidMissing)
            {
                liquidShader = Resources.Load<Shader>("OrderLiquid");
                liquidMissing = liquidShader == null || !liquidShader.isSupported;
            }
            if (liquidMissing) RenderFluid(trace.Frames[frame]);
            return !liquidMissing;
        }

        /// <summary>Water and ice glitter by the two candles over the table.</summary>
        private void TellCandles()
        {
            for (int light = 0; light < 2; light++)
            {
                bool lit = light < candleLights.Count && candleLights[light] != null;
                var place = lit ? candleLights[light].transform.position : new Vector3(light == 0 ? -4f : 4f, 3f, 0f);
                liquidLights[light] = new Vector4(place.x, place.y, place.z, lit && candleLighting ? 1f : .55f);
            }
            Shader.SetGlobalVectorArray("_OrderCandles", liquidLights);
        }

        private readonly Mesh[] iceChunks = new Mesh[6];
        private readonly List<(GameObject Holder, MeshRenderer View, MeshFilter Mesh, MaterialPropertyBlock Values)> iceShells = new();
        private int iceShellsShown;
        private const int IceBlock = 5;             // the last mesh is a rough cube, the others are lumps

        private Mesh IceMesh(int kind) => iceChunks[kind] ??= Keep(IceChunk(kind, kind == IceBlock));

        /// <summary>A frozen drop is a rough lump of ice with flat faces; its collider stays the ball the rules know.</summary>
        private void DressAsIce(GameObject model, int id, Color side)
        {
            if (!IceReady()) return;
            TellCandles();
            model.GetComponent<MeshFilter>().sharedMesh = IceMesh(Mathf.Abs(id) % IceBlock);
            var material = new UnityEngine.Material(iceShader);
            material.SetColor("_BaseColor", Color.Lerp(new Color(.70f, .90f, 1f), side, .14f));
            materials.Add(material);
            model.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void HideIceShells()
        {
            for (int i = iceShellsShown; i < iceShells.Count; i++)
                if (iceShells[i].Holder.activeSelf) iceShells[i].Holder.SetActive(false);
        }

        /// <summary>Clear ice around an object. The object is seen through it, bent and cooled.</summary>
        private void ShowIceShell(Vector3 at, Quaternion turn, Vector3 size, int kind, float fade, float clear)
        {
            if (iceShellsShown >= 64 || fade <= .01f || !IceReady()) return;
            if (iceShellsShown == iceShells.Count)
            {
                var holder = Visual("Ice shell", float3.zero, new float3(1f), new Color(.70f, .90f, 1f), PrimitiveType.Cube, "OrderIce");
                var made = holder.GetComponent<MeshRenderer>();
                made.shadowCastingMode = ShadowCastingMode.Off;
                made.receiveShadows = false;
                iceShells.Add((holder, made, holder.GetComponent<MeshFilter>(), new MaterialPropertyBlock()));
            }
            if (iceShellsShown == 0) TellCandles();
            var shell = iceShells[iceShellsShown++];
            shell.Mesh.sharedMesh = IceMesh(kind);
            shell.Holder.transform.SetPositionAndRotation(at, turn);
            shell.Holder.transform.localScale = size;
            shell.Values.SetFloat("_Fade", fade);
            shell.Values.SetFloat("_Clear", clear);
            shell.View.SetPropertyBlock(shell.Values);
            if (!shell.Holder.activeSelf) shell.Holder.SetActive(true);
        }

        /// <summary>
        /// A solid cut by flat planes, like ice broken with a pick. Every corner knows how far it is from the nearest edge
        /// of its face, so the edges can be drawn worn and bright.
        /// </summary>
        internal static Mesh IceChunk(int seed, bool block)
        {
            var planes = new List<(Vector3 Way, float Far)>();
            if (block)
            {
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                {
                    int sides = Mathf.Abs(x) + Mathf.Abs(y) + Mathf.Abs(z);
                    if (sides == 0) continue;
                    int n = planes.Count;
                    var way = new Vector3(x, y, z).normalized;
                    if (sides > 1) way = (way + new Vector3(Seed(seed, n) - .5f, Seed(seed + 1, n) - .5f, Seed(seed + 2, n) - .5f) * .40f).normalized;
                    planes.Add((way, sides == 1 ? .5f : (sides == 2 ? .640f : .745f) + .045f * Seed(seed + 3, n)));
                }
            }
            else
                for (int i = 0; i < 15; i++)
                {
                    // Directions spread over the ball, then shaken: some faces grow broad and some stay slivers.
                    float up = 1f - 2f * (i + .5f) / 15f, turn = i * 2.39996f + seed * 1.3f, flat = Mathf.Sqrt(1f - up * up);
                    var way = new Vector3(Mathf.Cos(turn) * flat, up, Mathf.Sin(turn) * flat) + new Vector3(Seed(seed + 11, i) - .5f, Seed(seed + 12, i) - .5f, Seed(seed + 13, i) - .5f) * .75f;
                    planes.Add((way.normalized, Mathf.Lerp(.40f, .52f, Seed(seed + 14, i))));
                }
            var places = new List<Vector3>();
            var normals = new List<Vector3>();
            var sidesOf = new List<Vector3>();
            var order = new List<int>();
            var face = new List<Vector3>();
            var cut = new List<Vector3>();
            for (int i = 0; i < planes.Count; i++)
            {
                var (way, far) = planes[i];
                var right = Vector3.Cross(way, Mathf.Abs(way.y) < .9f ? Vector3.up : Vector3.right).normalized;
                var top = Vector3.Cross(way, right);
                face.Clear();
                face.Add(way * far + (right + top) * 3f); face.Add(way * far + (top - right) * 3f);
                face.Add(way * far - (right + top) * 3f); face.Add(way * far + (right - top) * 3f);
                for (int k = 0; k < planes.Count && face.Count > 2; k++)
                {
                    if (k == i) continue;
                    cut.Clear();
                    for (int c = 0; c < face.Count; c++)
                    {
                        Vector3 one = face[c], two = face[(c + 1) % face.Count];
                        float a = Vector3.Dot(one, planes[k].Way) - planes[k].Far, b = Vector3.Dot(two, planes[k].Way) - planes[k].Far;
                        if (a <= 0f) cut.Add(one);
                        if (a <= 0f != b <= 0f) cut.Add(Vector3.Lerp(one, two, a / (a - b)));
                    }
                    (face, cut) = (cut, face);
                }
                for (int c = face.Count - 1; c >= 0 && face.Count > 2; c--)
                    if ((face[c] - face[(c + 1) % face.Count]).sqrMagnitude < 1e-6f) face.RemoveAt(c);
                if (face.Count < 3) continue;
                var middle = Vector3.zero;
                foreach (var corner in face) middle += corner / face.Count;
                for (int c = 0; c < face.Count; c++)
                {
                    Vector3 one = face[c], two = face[(c + 1) % face.Count];
                    float inside = Vector3.Cross(two - one, middle - one).magnitude / (two - one).magnitude;
                    if (Vector3.Dot(Vector3.Cross(one - middle, two - middle), way) < 0f) (one, two) = (two, one);
                    order.Add(places.Count); order.Add(places.Count + 1); order.Add(places.Count + 2);
                    places.Add(middle); places.Add(one); places.Add(two);
                    normals.Add(way); normals.Add(way); normals.Add(way);
                    float tone = Seed(seed + 20, i);
                    sidesOf.Add(new Vector3(inside, tone, 0f)); sidesOf.Add(new Vector3(0f, tone, 0f)); sidesOf.Add(new Vector3(0f, tone, 0f));
                }
            }
            var mesh = new Mesh { name = block ? "Block of ice" : "Lump of ice " + seed };
            mesh.SetVertices(places); mesh.SetNormals(normals); mesh.SetUVs(0, sidesOf); mesh.SetTriangles(order, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Takes one drop and everything that touches it, directly or through others.</summary>
        private List<int> NextPool()
        {
            liquidGroup.Clear();
            liquidGroup.Add(0);
            for (int next = 0; next < liquidGroup.Count; next++)
            {
                var from = liquidDrops[liquidGroup[next]];
                for (int i = 1; i < liquidDrops.Count && liquidGroup.Count < LiquidDrops; i++)
                {
                    var other = liquidDrops[i];
                    float near = (from.Radius + other.Radius) * 2.3f;
                    if ((other.At - from.At).sqrMagnitude < near * near && !liquidGroup.Contains(i)) liquidGroup.Add(i);
                }
            }
            return liquidGroup;
        }

        /// <summary>How closely a drop is surrounded: flowing together makes water thicker, so crowded drops are drawn a little smaller.</summary>
        private float Crowd(List<int> group, int own)
        {
            var drop = liquidDrops[group[own]];
            float crowd = 0f;
            for (int i = 0; i < group.Count; i++)
                if (i != own) crowd += Mathf.Clamp01((1.7f - Vector3.Distance(drop.At, liquidDrops[group[i]].At) / (drop.Radius + liquidDrops[group[i]].Radius)) / .8f);
            return crowd;
        }

        private void ShowPool(List<int> group, float moment)
        {
            if (liquidShown == liquidPools.Count)
            {
                var holder = Visual("Living water", float3.zero, new float3(1f), new Color(.11f, .52f, .68f), PrimitiveType.Cube, "OrderLiquid");
                var view = holder.GetComponent<MeshRenderer>();
                view.shadowCastingMode = ShadowCastingMode.Off;
                view.receiveShadows = false;
                liquidPools.Add(new LiquidPool { Holder = holder, View = view });
            }
            var pool = liquidPools[liquidShown++];
            var course = Vector3.zero;
            var bounds = new Bounds(liquidDrops[group[0]].At, Vector3.zero);
            float radius = 0f, speed = 0f, height = 0f;
            bool table = false;
            for (int i = 0; i < group.Count; i++)
            {
                var drop = liquidDrops[group[i]];
                // A flying drop pulls a thinner tail behind it.
                var back = Vector3.ClampMagnitude(drop.Speed * -.045f, drop.Radius * 2.4f);
                float stretch = back.magnitude / (drop.Radius * 2.4f), wide = drop.Radius * (.98f - .22f * Mathf.Clamp01(Crowd(group, i) / 2.6f)) * (1f - .10f * stretch);
                course += drop.Speed;
                pool.Heads[i] = new Vector4(drop.At.x, drop.At.y, drop.At.z, wide);
                var tail = drop.At + back;
                pool.Tails[i] = new Vector4(tail.x, tail.y, tail.z, wide * Mathf.Lerp(1f, .30f, stretch));
                bounds.Encapsulate(drop.At); bounds.Encapsulate(tail);
                radius = Mathf.Max(radius, drop.Radius); speed += drop.Speed.magnitude / group.Count; height += drop.At.y / group.Count;
                table |= drop.At.y > -.2f && Mathf.Abs(drop.At.x) < ArenaSimulation.FloorSize.x * .5f && Mathf.Abs(drop.At.z - ArenaSimulation.FloorCenter.z) < ArenaSimulation.FloorSize.z * .5f;
            }
            float ground = table ? 0f : ArenaSimulation.GroundY;
            bounds.Expand(radius * 4.2f);
            var low = bounds.min;
            low.y = Mathf.Max(low.y, ground - .02f);
            bounds.SetMinMax(low, Vector3.Max(bounds.max, low + Vector3.one * .1f));
            pool.Holder.transform.SetPositionAndRotation(bounds.center, Quaternion.identity);
            pool.Holder.transform.localScale = bounds.size;
            pool.Values.SetVectorArray("_Heads", pool.Heads);
            pool.Values.SetVectorArray("_Tails", pool.Tails);
            pool.Values.SetVector("_Flow", new Vector4(group.Count, 1.35f / Mathf.Max(radius, .02f), ground, Mathf.InverseLerp(2.5f, 9f, speed)));
            pool.Values.SetVector("_Course", course.sqrMagnitude > .01f ? (Vector4)course.normalized : Vector4.zero);
            pool.Values.SetFloat("_Moment", moment);
            pool.View.SetPropertyBlock(pool.Values);
            if (!pool.Holder.activeSelf) pool.Holder.SetActive(true);
            group.Sort();
            for (int i = group.Count - 1; i >= 0; i--) liquidDrops.RemoveAt(group[i]);
        }
    }
}
