using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal sealed class DuelPrototype : MonoBehaviour
    {
        private readonly List<Card>[] cards = { new(), new(), new(), new() };
        private readonly Dictionary<int, GameObject> cubes = new();
        private readonly List<GameObject> trails = new();
        private readonly List<UnityEngine.Material> materials = new();
        private readonly GameObject[] vials = new GameObject[2];
        private readonly UnityEngine.Material[] mana = new UnityEngine.Material[2];
        private static BodyState[] StartSnapshot() => ArenaSimulation.OpeningSnapshot();
        private static readonly Color Blue = new(.23f, .8f, .95f);
        private static readonly Color Gold = new(1f, .63f, .24f);
        private RoundTrace shadow, cast;
        private DuelEcs match;
        private int lane, selected = -1;
        private float castStart;
        private bool reveal;
        private MatchScore score;
        private Vector2 scroll;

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
            cam.transform.position = new Vector3(0, 10.1f, -11.2f);
            cam.transform.LookAt(new Vector3(0, 0, .35f));
            cam.orthographic = true;
            cam.orthographicSize = 5.8f;
            cam.backgroundColor = new Color(.035f, .06f, .11f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            var sun = new GameObject("Key light").AddComponent<Light>();
            sun.transform.SetParent(transform);
            sun.type = LightType.Directional;
            sun.intensity = 1.4f;
            sun.transform.rotation = Quaternion.Euler(49, -32, 0);

            Visual("Lower arena floor", ArenaSimulation.LowerFloorCenter, ArenaSimulation.LowerFloorSize,
                new Color(.035f, .055f, .081f));
            Visual("Arena", ArenaSimulation.FloorCenter, ArenaSimulation.FloorSize, new Color(.11f, .19f, .29f));
            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                Color color = i == 0 ? Blue : Gold;
                var pos = SpellModel.Vial(side);
                Visual("Cube pedestal", ArenaSimulation.Pedestal(side), ArenaSimulation.PedestalSize,
                    new Color(.26f, .32f, .45f));
                var glass = new GameObject("Glass mana vial");
                glass.transform.SetParent(transform);
                glass.transform.position = Point(pos);
                vials[i] = glass;

                var shell = Visual("Glass shell", pos, ArenaSimulation.VialSize,
                    new Color(color.r, color.g, color.b, .15f), PrimitiveType.Cylinder, "OrderGlass");
                shell.transform.SetParent(glass.transform);
                var stopper = Visual("Cork", pos + new float3(0, .37f, 0), new float3(.19f, .12f, .19f),
                    new Color(.55f, .39f, .27f), PrimitiveType.Cylinder);
                stopper.transform.SetParent(glass.transform);
                var meniscus = Visual("Mana plane", pos + new float3(0, -.03f, 0),
                    new float3(.46f, .035f, .46f), new Color(color.r, color.g, color.b, .91f),
                    PrimitiveType.Cylinder, "OrderMana");
                meniscus.transform.SetParent(glass.transform);
                mana[i] = meniscus.GetComponent<MeshRenderer>().sharedMaterial;
            }
            for (int i = -4; i <= 4; i++)
                Visual("Floor mark", new float3(i, .006f, 0), new float3(.035f, .01f, 1.1f),
                    new Color(.23f, .35f, .49f));

            cards[2].Add(new Card(CardKind.CreateCube));
            cards[2].Add(new Card(CardKind.Push, Modifier.AimAtVial));
            Refresh();
            return cam;
        }

        private Lane[] Lanes() => new[]
        {
            new Lane(-1, 0, cards[0]), new Lane(-1, 1, cards[1]),
            new Lane(1, 0, cards[2]), new Lane(1, 1, cards[3])
        };

        private void Refresh()
        {
            cast = null;
            reveal = false;
            shadow = match.Evaluate(Lanes());
            BuildTrails(shadow);
            RenderFrame(shadow, 0, 0);
        }

        private void Cast()
        {
            if (cast != null || shadow == null) return;
            foreach (var t in trails) t.SetActive(false);
            cast = shadow;
            castStart = Time.unscaledTime;
            reveal = false;
        }

        private void Update()
        {
            if (cast == null) return;
            int frame = Mathf.Min(cast.Frames.Count - 1, (int)((Time.unscaledTime - castStart) * ArenaSimulation.TickRate));
            if (!reveal && frame == cast.Frames.Count - 1)
            {
                reveal = true;
                score = score.After(cast.BrokenVials);
            }
            RenderFrame(cast, frame, reveal ? cast.BrokenVials : 0);
        }

        private void BuildTrails(RoundTrace trace)
        {
            foreach (var t in trails) Release(t);
            trails.Clear();
            if (trace.Frames.Count < 2) return;
            for (int i = 0; i < trace.Frames[0].Count; i++)
            {
                var obj = new GameObject("Shadow trajectory");
                obj.transform.SetParent(transform);
                trails.Add(obj);
                var line = obj.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.sharedMaterial = TrailMaterial();
                Color color = SpellModel.IsLeftObject(trace.Frames[0][i].Id) ? Blue : Gold;
                line.startColor = color;
                line.endColor = new Color(color.r, color.g, color.b, .12f);
                line.startWidth = trace.Frames[0][i].Id < 0 ? .026f : .045f;
                line.endWidth = .016f;
                int count = trace.Frames.Count;
                line.positionCount = count;
                for (int sample = 0; sample < count; sample++)
                    line.SetPosition(sample, Point(trace.Frames[sample][i].Position));
            }
        }

        private UnityEngine.Material trail;
        private UnityEngine.Material TrailMaterial()
        {
            if (trail != null) return trail;
            trail = new UnityEngine.Material(Resources.Load<Shader>("OrderTrail"));
            materials.Add(trail);
            return trail;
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
                    vials[vial].SetActive((broken & (1 << vial)) == 0);
                    var tilt = ManaTilt(trace, frame, i, rotation);
                    mana[vial].SetVector("_Tilt", new Vector4(tilt.x, tilt.y, 0, 0));
                    continue;
                }
                if (!cubes.TryGetValue(body.Id, out var model))
                {
                    model = Visual("Cube " + body.Id, body.Position, new float3(ArenaSimulation.CubeSize),
                        SpellModel.IsLeftObject(body.Id) ? Blue : Gold);
                    cubes.Add(body.Id, model);
                }
                model.SetActive(true);
                model.transform.localScale = Vector3.one * (ArenaSimulation.CubeSize * body.Scale);
                model.transform.SetPositionAndRotation(Point(body.Position), rotation);
            }
        }

        private static Vector2 ManaTilt(RoundTrace trace, int frame, int body, Quaternion rotation)
        {
            var impulse = Vector3.zero;
            for (int lag = 0; lag < Mathf.Min(frame, 42); lag++)
            {
                var v0 = trace.Frames[frame - lag - 1][body].Velocity;
                var v1 = trace.Frames[frame - lag][body].Velocity;
                var weight = Mathf.Cos(lag * .24f) * Mathf.Exp(-lag * .065f);
                impulse += Point(v1 - v0) * weight;
            }
            var inverse = Quaternion.Inverse(rotation);
            var up = inverse * Vector3.up;
            var slope = inverse * impulse * .085f - up * .55f;
            return Vector2.ClampMagnitude(new Vector2(slope.x, slope.z), .7f);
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
        }

        private static void Release(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        private void OnGUI()
        {
            if (shadow == null) return;
            var rect = new Rect(16, 16, Mathf.Min(510, Screen.width - 32), Mathf.Min(350, Screen.height - 32));
            GUILayout.BeginArea(rect, GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label($"ORDER   /   СИНИЕ {score.Left} : {score.Right} ЯНТАРНЫЕ");
            bool build = cast == null;
            GUI.enabled = build;
            GUILayout.Label("Выбери дорожку, затем белую карту. Чёрная крепится к выбранному толчку.");
            for (int i = 0; i < cards.Length; i++)
            {
                int row = i;
                GUILayout.BeginHorizontal();
                string title = (row < 2 ? "Синие" : "Янтарные") + (row % 2 == 0 ? " · центр" : " · фланг");
                if (GUILayout.Button((lane == row ? "▶ " : "") + title, GUILayout.Width(130))) { lane = row; selected = -1; }
                for (int k = 0; k < cards[row].Count; k++)
                {
                    var c = cards[row][k];
                    string label = c.Kind switch
                    {
                        CardKind.CreateCube => "Создать куб",
                        CardKind.Push => "Толкнуть",
                        CardKind.Shrink => "Уменьшить",
                        CardKind.Spin => "Закрутить",
                        _ => "?"
                    };
                    if (c.Black == Modifier.AimAtVial) label += " ♠";
                    if (lane == row && selected == k) label = "[" + label + "]";
                    if (GUILayout.Button(label)) { lane = row; selected = k; }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(selected < 0 ? "Позиция вставки: в конец" : "Позиция вставки: перед выбранной картой");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Создать куб")) Insert(new Card(CardKind.CreateCube));
            if (GUILayout.Button("+ Толкнуть")) Insert(new Card(CardKind.Push));
            if (GUILayout.Button("+ Уменьшить")) Insert(new Card(CardKind.Shrink));
            if (GUILayout.Button("+ Закрутить")) Insert(new Card(CardKind.Spin));
            if (GUILayout.Button("В конец")) selected = -1;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = build && selected >= 0;
            if (GUILayout.Button("Убрать карту") && selected >= 0)
            {
                cards[lane].RemoveAt(selected); selected = -1; Refresh();
            }
            GUI.enabled = build && selected >= 0 && cards[lane][selected].Kind == CardKind.Push;
            if (GUILayout.Button("♠ Цель: склянка") && selected >= 0)
            {
                var card = cards[lane][selected];
                cards[lane][selected] = new Card(CardKind.Push,
                    card.Black == Modifier.AimAtVial ? Modifier.None : Modifier.AimAtVial);
                Refresh();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = build;
            if (GUILayout.Button("▶ Засчитать")) Cast();
            GUI.enabled = !build && reveal;
            if (GUILayout.Button("Новый раунд")) Refresh();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label(cast == null ? "ТЕНЬ · траектории выложенных карт" : !reveal ? "РОЗЫГРЫШ" :
                cast.BrokenVials switch { 1 => "Янтарные разбили склянку", 2 => "Синие разбили склянку",
                    3 => "Обе склянки разбиты", _ => "Обе склянки целы" });
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void Insert(Card card)
        {
            if (cast != null || cards[lane].Count >= 3) return;
            cards[lane].Insert(selected < 0 ? cards[lane].Count : selected, card);
            if (selected >= 0) selected++;
            Refresh();
        }
    }
}
