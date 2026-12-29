using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>Lessons are played by the real simulation; every card must explain itself; battle effects follow the recording.</summary>
    internal static class InterfaceChecks
    {
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        public static void Run()
        {
            LessonsSmoke();
            LessonAimAndRestoreSmoke();
            PushPlanningSmoke();
            CameraAndGizmoProjectionSmoke();
            CardNotesSmoke();
            RoundStorySmoke();
            CombatVisualsSmoke();
            SolidCardSmoke();
            DebrisSmoke();
            RoundCuesSmoke();
            FontsSmoke();
            IceSmoke();
            Debug.Log("ORDER_INTERFACE_OK");
        }

        private static RoundTrace Play(DuelPrototype.Lesson lesson, IReadOnlyList<Card> blue)
        {
            var rows = (Lane[])lesson.Rows.Clone();
            if (blue != null) rows[0] = new Lane(-1, 0, blue);
            return ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(), rows);
        }

        /// <summary>Lists every lesson outcome before failing, so one run shows all rows that need tuning.</summary>
        public static void LessonsSmoke()
        {
            var problems = new List<string>();
            for (int i = 0; i < DuelPrototype.Lessons.Length; i++)
            {
                var lesson = DuelPrototype.Lessons[i];
                string name = $"{i + 1}. {lesson.Title}";
                var solved = Play(lesson, lesson.Answer);
                var start = Play(lesson, null);
                Debug.Log($"ORDER_LESSON {name}: start broken={start.BrokenVials} at {start.DecisionTick}; answer broken={solved.BrokenVials} at {solved.DecisionTick} | {RoundStory.Cause(solved, With(lesson), -1)}");
                if (!DuelPrototype.LessonGoalReached(lesson.Goal, solved)) problems.Add(name + ": the answer does not reach the goal");
                bool ready = lesson.Rows[0].Whites.SequenceEqual(lesson.Answer);
                if (lesson.Goal != DuelPrototype.LessonGoal.Watch && !ready && DuelPrototype.LessonGoalReached(lesson.Goal, start))
                    problems.Add(name + ": solved without the player");
                if (lesson.Goal == DuelPrototype.LessonGoal.Watch && solved.BrokenVials != 0) problems.Add(name + ": the text promises whole vials");
                foreach (var step in lesson.Steps)
                    if (step.Done != null && !step.Done(lesson.Answer)) problems.Add($"{name}: the answer skips the step \"{step.Brief}\"");
                if (lesson.Steps[^1].Hint != DuelPrototype.LessonHint.PlayButton) problems.Add(name + ": the last step must be the round");
                foreach (var card in lesson.Answer)
                    if (!lesson.Hand.Contains(card.Kind) && lesson.Rows[0].Whites.All(c => c.Kind != card.Kind)) problems.Add($"{name}: {card.Kind} is not offered");
            }
            Require(problems.Count == 0, "Lessons: " + string.Join("; ", problems));
            Debug.Log("ORDER_LESSONS_OK");

            static Lane[] With(DuelPrototype.Lesson lesson)
            {
                var rows = (Lane[])lesson.Rows.Clone();
                rows[0] = new Lane(-1, 0, lesson.Answer);
                return rows;
            }
        }

        public static void LessonAimAndRestoreSmoke()
        {
            var room = new GameObject("Lesson aim and restore check");
            string scratch = Path.Combine(Path.GetTempPath(), "order-lesson-smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                var arena = room.AddComponent<DuelPrototype>();
                var camera = arena.InitializeArena();
                Require(arena.VerifyLessonAimAndRestore(scratch, camera), "Lesson must accept the real explicit-vector target action and restore sandbox rows/tick.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(room);
                Directory.Delete(scratch, true);
            }
            Debug.Log("ORDER_LESSON_EXPLICIT_AIM_RESTORE_OK");
        }

        public static void PushPlanningSmoke()
        {
            var room = new GameObject("Push planning interaction check");
            try
            {
                var arena = room.AddComponent<DuelPrototype>();
                var camera = arena.InitializeArena();
                Require(arena.VerifyPushPlanning(camera), "One vector, aim suggestion, manual edits and lock state agree.");
            }
            finally { UnityEngine.Object.DestroyImmediate(room); }
            Debug.Log("ORDER_PUSH_PLANNING_INTERACTION_OK");
        }

        public static void CameraAndGizmoProjectionSmoke()
        {
            Require(ArenaGizmoSizing.VerifyProjectionSamples(), "Projected gizmo geometry and bounds must agree in both camera projections.");
            Debug.Log("ORDER_GIZMO_PROJECTION_MINIMUM_OK");
            var room = new GameObject("Compact camera menu interaction check");
            try
            {
                var arena = room.AddComponent<DuelPrototype>();
                var camera = arena.InitializeArena();
                Require(arena.VerifyCameraMenu(camera), "Camera menu reset, explicit perspective/orthographic, and pointer ownership must agree.");
            }
            finally { UnityEngine.Object.DestroyImmediate(room); }
            Debug.Log("ORDER_CAMERA_MENU_INTERACTION_OK");
        }

        public static void CardNotesSmoke()
        {
            foreach (CardKind kind in Enum.GetValues(typeof(CardKind)))
            {
                var note = CardNotes.Of(kind);
                Require(!string.IsNullOrWhiteSpace(note.What) && !string.IsNullOrWhiteSpace(note.Why), kind + " has no description");
                foreach (char c in note.What + note.Why + note.Tip)
                    Require(c != '—' && c != '\t', kind + " has a character the short texts avoid");
            }
            Debug.Log("ORDER_CARD_NOTES_OK");
        }

        public static void RoundStorySmoke()
        {
            Lane[] Rows(params Card[] blue) => new[] { new Lane(-1, 0, blue), new Lane(1, 0, Array.Empty<Card>()) };
            string Story(Lane[] rows) => RoundStory.Cause(ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(), rows), rows, -1);
            var ball = new Card(CardKind.CreateSphere);
            Require(Story(Rows()).Contains("Рядов ещё нет"), "An empty table suggests the first card.");
            Require(Story(Rows(ball)).Contains("никто не толкнул"), "An untouched item asks for a push.");
            Require(Story(Rows(new Card(CardKind.Push), ball)).Contains("раньше предмета"), "A push before its item is explained.");
            Require(Story(Rows(ball, new Card(CardKind.Push))).Contains("В цель"), "A straight push suggests aiming.");
            Require(Story(Rows(ball, new Card(CardKind.Push, direction: new Unity.Mathematics.float3(2, 0, 0)))).Contains("В цель"),
                "An explicit default direction is still straight.");
            Require(!Story(Rows(ball, new Card(CardKind.Push, direction: new Unity.Mathematics.float3(0, 0, 1)))).Contains("Обычный толчок"),
                "An explicit nondefault vector must not be described as a straight push.");
            Require(Story(Rows(ball, new Card(CardKind.Push, Modifier.AimAtVial))).Contains("попал в склянку"), "A hit names its item and speed.");
            Debug.Log("ORDER_ROUND_STORY_OK");
        }

        /// <summary>Every interface font is in the build, knows Russian and keeps the same line height.</summary>
        public static void FontsSmoke()
        {
            const string letters = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя0123456789«».,:!?";
            foreach (string name in new[] { "OrderLogo", "OrderTitle", "OrderText", "OrderTextBold" })
            {
                var font = Resources.Load<Font>("Fonts/" + name);
                Require(font != null, $"The font {name} is in the build.");
                foreach (char letter in letters) Require(font.HasCharacter(letter), $"The font {name} has the letter {letter}.");
                float line = font.lineHeight / (float)Mathf.Max(1, font.fontSize);
                Require(line > 1.05f && line < 1.30f, $"The font {name} keeps the line height: {line:0.00}.");
            }
            Debug.Log("ORDER_FONTS_OK");
        }

        /// <summary>Lumps of ice are closed, face outwards and stay close to the ball the rules know.</summary>
        public static void IceSmoke()
        {
            foreach (var name in new[] { "OrderLiquid", "OrderIce" })
                Require(Resources.Load<Shader>(name) != null, "The shader " + name + " is missing.");
            for (int kind = 0; kind < 6; kind++)
            {
                var mesh = DuelPrototype.IceChunk(kind, kind == 5);
                Vector3[] places = mesh.vertices, ways = mesh.normals;
                var order = mesh.triangles;
                float volume = 0f, far = 0f, near = 9f;
                for (int i = 0; i < order.Length; i += 3)
                {
                    Vector3 a = places[order[i]], b = places[order[i + 1]], c = places[order[i + 2]];
                    volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6f;
                    Require(Vector3.Dot(Vector3.Cross(b - a, c - a), ways[order[i]]) >= -1e-6f, "A face of the ice looks inwards.");
                    near = Mathf.Min(near, Vector3.Dot(a, ways[order[i]]));
                }
                foreach (var place in places) far = Mathf.Max(far, place.magnitude);
                Require(order.Length > 60 && volume > .40f && volume < 1.01f && near > .38f && far < .88f, $"Ice {kind}: volume {volume}, faces from {near}, corners to {far}.");
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            Debug.Log("ORDER_ICE_OK");
        }

        public static void RoundCuesSmoke()
        {
            var root = new GameObject("Round cues check");
            try
            {
                var arena = root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                string wrong = arena.VerifyRoundCues();
                Require(wrong.Length == 0, "Time bar and round cues: " + wrong);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            Debug.Log("ORDER_ROUND_CUES_OK");
        }

        public static void CombatVisualsSmoke()
        {
            var root = new GameObject("Combat visuals check");
            try
            {
                var arena = root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                Require(arena.VerifyCombatVisuals(), "Battle effects depend only on the recording and its time.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            Debug.Log("ORDER_COMBAT_VISUALS_OK");
        }

        public static void SolidCardSmoke()
        {
            // The card must come to rest the same way at any frame rate and never swing past the target from rest.
            float whole = 0f, wholeSpeed = 0f, parts = 0f, partSpeed = 0f, before = 0f;
            DuelPrototype.SpringTo(ref whole, ref wholeSpeed, Mathf.PI, 9f, .24f);
            for (int i = 0; i < 24; i++)
            {
                DuelPrototype.SpringTo(ref parts, ref partSpeed, Mathf.PI, 9f, .01f);
                Require(parts >= before && parts <= Mathf.PI, "A turning card does not swing back.");
                before = parts;
            }
            Require(Mathf.Abs(whole - parts) < .002f && Mathf.Abs(wholeSpeed - partSpeed) < .01f, "A card turns alike at any frame rate.");
            var slab = DuelPrototype.CardSlab();
            try
            {
                var at = slab.vertices;
                var normals = slab.normals;
                Require(slab.subMeshCount == 3 && Mathf.Abs(slab.bounds.size.x - 1f) < .001f && slab.bounds.size.z > .01f && slab.bounds.size.z < .03f, "A card has two faces, an edge and a thickness.");
                foreach (int i in slab.GetTriangles(0)) Require(at[i].z < 0f && normals[i].z < 0f, "The front of a card looks at the player.");
                foreach (int i in slab.GetTriangles(1)) Require(at[i].z > 0f && normals[i].z > 0f, "The back of a card looks away.");
            }
            finally { UnityEngine.Object.DestroyImmediate(slab); }
            Debug.Log("ORDER_SOLID_CARD_OK");
        }

        public static void DebrisSmoke()
        {
            var cube = new Card(CardKind.CreateCube);
            var root = new GameObject("Debris check");
            try
            {
                var arena = root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                var crash = ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(), new[] { new Lane(-1, 0, new[] { cube, new Card(CardKind.Push, Modifier.AimAtVial) }), new Lane(1, 0, new[] { cube, new Card(CardKind.Push) }) });
                var split = ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(), new[] { new Lane(-1, 0, new[] { cube, new Card(CardKind.Pause, strength: .2f), new Card(CardKind.Split) }), new Lane(1, 0, Array.Empty<Card>()) });
                Require(arena.CountLosses(crash) == 2, "Both cubes of a head-on crash leave debris.");
                Require(arena.CountLosses(split) == 0, "A split object is not a broken one.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            Debug.Log("ORDER_DEBRIS_OK");
        }
    }
}
