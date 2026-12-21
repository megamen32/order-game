using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype : MonoBehaviour
    {
        private readonly List<List<Card>> cards = new() { new(), new() };
        private readonly List<int>[] sideLanes = { new() { 0 }, new() { 1 } };
        private readonly List<int> laneSides = new() { 0, 1 };
        private readonly List<int> laneSlots = new() { 0, 0 };
        private readonly Dictionary<int, GameObject> cubes = new();
        private readonly Dictionary<int, (BodyShape Shape, int Axes, int Signs)> drawnShapes = new();
        private readonly Dictionary<(int Axes, int Signs), Mesh> sections = new();
        private readonly List<UnityEngine.Material> materials = new();
        private readonly GameObject[] vials = new GameObject[2];
        private readonly GameObject[] vialFragments = new GameObject[2];
        private const int BreakHoldTicks = 54;
        private readonly UnityEngine.Material[] mana = new UnityEngine.Material[2];
        private static BodyState[] StartSnapshot() => ArenaSimulation.OpeningSnapshot();
        private static readonly Color Blue = new(.23f, .8f, .95f);
        private static readonly Color Gold = new(1f, .63f, .24f);
        private RoundTrace shadow, cast;
        private DuelEcs match;
        private int lane, selected = -1;
        private float playbackStart;
        private bool reveal;
        private RoundVerdict verdict;


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartArena()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Arena")
                new GameObject("Spell Duel").AddComponent<DuelPrototype>();
        }

        private void Awake() => InitializeArena();

        internal Camera InitializeArena()
        {
            if (match != null) return GetComponentInChildren<Camera>();
            match = new DuelEcs(StartSnapshot());
            var cam = new GameObject("Arena Camera").AddComponent<Camera>();
            cam.transform.SetParent(transform);
            cam.transform.position = new Vector3(3.3f, 8.1f, -11.3f);
            cam.transform.LookAt(new Vector3(0, .45f, .48f));
            cam.orthographic = true;
            cam.orthographicSize = 4.75f;
            cam.backgroundColor = new Color(.055f, .035f, .021f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            var sun = new GameObject("Key light").AddComponent<Light>();
            sun.transform.SetParent(transform);
            sun.type = LightType.Directional;
            sun.intensity = 1.42f;
            sun.color = new Color(1f, .88f, .72f);
            sun.transform.rotation = Quaternion.Euler(49, -28, 0);

            BuildArenaArt();
            if (Application.isPlaying) PrepareHud(cam);

            cards[1].Add(new Card(CardKind.CreateCube));
            cards[1].Add(new Card(CardKind.Push, Modifier.AimAtVial));
            Refresh();
            return cam;
        }

        private Lane[] Lanes()
        {
            var output = new Lane[cards.Count];
            int i = 0;
            for (int side = 0; side < sideLanes.Length; side++)
                for (int slot = 0; slot < sideLanes[side].Count; slot++)
                    {
                    int laneId = sideLanes[side][slot];
                    output[i++] = new Lane(side == 0 ? -1 : 1, laneSlots[laneId], cards[laneId]);
                }
            return output;
        }

        private int AddLane(int side, bool before = false)
        {
            int index = cards.Count;
            cards.Add(new List<Card>());
            laneSides.Add(side);
            // Presentation order is independent of the stable physical spawn slot.
            laneSlots.Add(sideLanes[side].Count);
            sideLanes[side].Insert(before ? 0 : sideLanes[side].Count, index);
            SelectLane(index);
            return index;
        }

        private void SelectLane(int index)
        {
            lane = index;
            selected = -1;
        }

        private void Refresh()
        {
            cast = null;
            reveal = false;
            verdict = RoundVerdict.Pending;
            shadow = match.Evaluate(Lanes());
            playbackStart = Time.unscaledTime;
            RenderFrame(shadow, 0, 0);
        }

        private void Cast()
        {
            if (cast != null || shadow == null) return;
            cast = shadow;
            playbackStart = Time.unscaledTime;
        }

        private void Update()
        {
            UpdateArenaCamera();
            if (shadow == null) return;
            var trace = cast ?? shadow;
            int ticks = Mathf.Max(0, (int)((Time.unscaledTime - playbackStart) * ArenaSimulation.TickRate));
            int hold = trace.BrokenVials == 0 ? 0 : BreakHoldTicks;
            int frame = cast == null && hold > 0
                ? Mathf.Min(ticks % (trace.Frames.Count + hold), trace.Frames.Count - 1)
                : RoundPlayback.Frame(ticks, trace.Frames.Count, cast != null);
            if (cast != null && !reveal && frame == trace.Frames.Count - 1)
            {
                reveal = true;
                verdict = RoundPlayback.Verdict(trace.BrokenVials);
            }
            // The broken vial is also visible during the uncounted loop.
            RenderFrame(trace, frame, frame == trace.Frames.Count - 1 ? trace.BrokenVials : 0);
        }

        private void RenderFrame(RoundTrace trace, int frame, int broken)
        {
            foreach (var model in cubes.Values) model.SetActive(false);
            var bodies = trace.Frames[frame];
            for (int i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                var rotation = QuaternionOf(body.Rotation);
                if (body.Id < 0)
                {
                    int vial = body.Id == SpellModel.VialId(-1) ? 0 : 1;
                    vials[vial].transform.SetPositionAndRotation(Point(body.Position), rotation);
                    bool shattered = (broken & (1 << vial)) != 0;
                    vials[vial].SetActive(!shattered);
                    vialFragments[vial].SetActive(shattered);
                    if (shattered)
                    {
                        var impact = Point(body.Position);
                        impact.y = impact.y > -.12f ? 0 : ArenaSimulation.LowerFloorCenter.y +
                            ArenaSimulation.LowerFloorSize.y * .5f;
                        vialFragments[vial].transform.position = impact;
                    }
                    var tilt = ManaTilt(trace, frame, i, rotation);
                    mana[vial].SetVector("_Tilt", new Vector4(tilt.x, tilt.y, ManaDanger(math.length(body.Velocity)), 0));
                    continue;
                }
                var renderedShape = (body.Shape, body.CutAxes, body.PositiveCuts);
                if (!cubes.TryGetValue(body.Id, out var model) || drawnShapes[body.Id] != renderedShape)
                {
                    if (model != null) Release(model);
                    var kind = body.Shape == BodyShape.Box ? PrimitiveType.Cube : PrimitiveType.Sphere;
                    var color = SpellModel.IsLeftObject(body.Id) ? Blue : Gold;
                    bool wooden = body.Shape == BodyShape.Box;
                    Color finish = wooden
                        ? Color.Lerp(new Color(.65f, .43f, .25f), color, .17f)
                        : Color.Lerp(DarkAlloy, color, .72f);
                    model = Visual("Body " + body.Id, body.Position, new float3(ArenaSimulation.CubeSize),
                        finish, kind);
                    var surface = model.GetComponent<MeshRenderer>();
                    surface.sharedMaterial.SetFloat("_Metal", wooden ? .09f : .52f);
                    surface.sharedMaterial.SetFloat("_Glow", wooden ? 0f : .12f);
                    surface.sharedMaterial.SetFloat("_OrientationMark", wooden ? 0f : 1f);
                    if (wooden)
                    {
                        model.GetComponent<MeshFilter>().sharedMesh = BeveledBlock();
                        surface.sharedMaterial.SetFloat("_WoodBlock", 1f);
                        surface.sharedMaterial.SetColor("_TeamInk", color);
                    }
                    if (body.Shape == BodyShape.SphereSegment)
                        model.GetComponent<MeshFilter>().sharedMesh = SectionMesh(body.CutAxes, body.PositiveCuts);
                    cubes[body.Id] = model;
                    drawnShapes[body.Id] = renderedShape;
                }
                model.SetActive(true);
                model.transform.localScale = Point(body.Aspect * (ArenaSimulation.CubeSize * body.Scale));
                model.transform.SetPositionAndRotation(Point(body.Position), rotation);
            }
        }

        private Mesh SectionMesh(int axes, int signs)
        {
            if (sections.TryGetValue((axes, signs), out var mesh)) return mesh;
            var (points, faces) = RoundGeometry.SphereSection(axes, signs);
            var vertices = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++) vertices[i] = Point(points[i]);
            mesh = new Mesh { name = "Cut sphere segment", vertices = vertices, triangles = faces };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            sections.Add((axes, signs), mesh);
            return mesh;
        }

        internal static float ManaDanger(float speed) => Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(2.2f, 2.7f, speed));

        // A visual-only response to the same recorded motion used by the replay.
        internal static Vector2 ManaTilt(RoundTrace trace, int frame, int body, Quaternion rotation)
        {
            var surge = Vector3.zero;
            for (int lag = 0; lag < Mathf.Min(frame, 72); lag++)
            {
                var current = trace.Frames[frame - lag][body].Velocity;
                var previous = trace.Frames[frame - lag - 1][body].Velocity;
                var delta = Point(current - previous);
                delta.y = 0; // Gravity alone does not send the surface sideways.
                float seconds = lag / (float)ArenaSimulation.TickRate;
                float response = Mathf.Cos(seconds * 19f) * Mathf.Exp(-seconds * 8f) *
                    (1f - .35f * Mathf.Exp(-seconds * 75f));
                surge -= delta * response;
            }
            var inverse = Quaternion.Inverse(rotation);
            var tilt = inverse * surge * .28f;
            var up = inverse * Vector3.up;
            return Vector2.ClampMagnitude(new Vector2(tilt.x - up.x * .58f, tilt.z - up.z * .58f), .86f);
        }

        private static Quaternion QuaternionOf(quaternion q) =>
            new Quaternion(q.value.x, q.value.y, q.value.z, q.value.w);

        private GameObject Visual(string label, float3 xyz, float3 dimension, Color color,
            PrimitiveType shape = PrimitiveType.Cube, string shader = "OrderArena")
        {
            var model = GameObject.CreatePrimitive(shape);
            model.name = label;
            model.transform.SetParent(transform);
            model.transform.position = Point(xyz);
            var collider = model.GetComponent<UnityEngine.Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Release(collider);
            }
            var scale = Point(dimension);
            if (shape == PrimitiveType.Cylinder) scale.y *= .5f;
            model.transform.localScale = scale;
            var material = new UnityEngine.Material(Resources.Load<Shader>(shader));
            material.SetColor("_BaseColor", color);
            model.GetComponent<MeshRenderer>().sharedMaterial = material;
            materials.Add(material);
            return model;
        }

        private static Vector3 Point(float3 p) => new Vector3(p.x, p.y, p.z);
        private void OnDestroy()
        {
            match?.Dispose();
            foreach (var m in materials) Release(m);
            foreach (var mesh in sections.Values) Release(mesh);
            foreach (var mesh in artMeshes) Release(mesh);
        }

        private static void Release(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        private static string CardLabel(CardKind kind) => kind switch
        {
            CardKind.CreateCube => "Куб",
            CardKind.CreateSphere => "Шар",
            CardKind.Push => "Толкнуть",
            CardKind.Split => "Разделить",
            CardKind.Shrink => "Уменьшить",
            CardKind.Grow => "Увеличить",
            CardKind.Compress => "Сжать",
            CardKind.Heavier => "Утяжелить",
            CardKind.Lighter => "Облегчить",
            CardKind.Spin => "Закрутить",
            _ => "?"
        };

        private bool InsertAt(int targetLane, int index, Card card)
        {
            if (cast != null || index < 0 || index > cards[targetLane].Count) return false;
            lane = targetLane;
            cards[lane].Insert(index, card);
            if (selected >= index) selected++;
            Refresh();
            return true;
        }
    }
}
