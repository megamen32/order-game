using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// Eight short lessons played with the real rules and the real physics. Every lesson sets its own rows,
    /// offers only the cards it needs and keeps the sandbox untouched.
    /// </summary>
    internal sealed partial class DuelPrototype
    {
        internal enum LessonGoal { Watch, BreakAmber, KeepBlue }

        /// <summary>What the pointer shows while a step is waiting.</summary>
        internal enum LessonHint { None, PlayButton, HandToRow, PushLast, SelectPush, AimButton }

        internal readonly struct LessonStep
        {
            public readonly string Brief, Text;
            public readonly LessonHint Hint;
            public readonly CardKind Card;
            public readonly Func<IReadOnlyList<Card>, bool> Done;
            public LessonStep(string brief, string text, LessonHint hint, Func<IReadOnlyList<Card>, bool> done, CardKind card = CardKind.Function)
            { Brief = brief; Text = text; Hint = hint; Done = done; Card = card; }
        }

        internal sealed class Lesson
        {
            public string Title, Success;
            public LessonGoal Goal;
            public CardKind[] Hand = Array.Empty<CardKind>();
            public Lane[] Rows;
            public Card[] Answer;              // a blue row that reaches the goal; checked by the editor smoke test
            public LessonStep[] Steps;
            public bool Vials, Free;
        }

        private static readonly Card AimedPush = new(CardKind.Push, Modifier.AimAtVial);
        // A cube hanging in the path of a shot at the vial behind it.
        private static Card Guard(int side) => new(CardKind.CreateCube, aimOffset: new float3(side * 1.25f, 1.30f, 0f));

        private static int IndexOf(IReadOnlyList<Card> row, Func<Card, bool> match)
        {
            for (int i = 0; i < row.Count; i++) if (match(row[i])) return i;
            return -1;
        }
        private static int ItemAt(IReadOnlyList<Card> row) => IndexOf(row, c => Card.IsCreation(c.Kind));
        private static int KindAt(IReadOnlyList<Card> row, CardKind kind) => IndexOf(row, c => c.Kind == kind);
        private static bool After(IReadOnlyList<Card> row, CardKind kind) => ItemAt(row) >= 0 && KindAt(row, kind) > ItemAt(row);
        // Historical answers keep their original modifier. New suggestions are ordinary explicit vectors.
        private static bool Aimed(IReadOnlyList<Card> row) => IndexOf(row, c => c.Kind == CardKind.Push &&
            (c.Black == Modifier.AimAtVial || c.HasDirection && math.lengthsq(c.Direction) > 1e-8f &&
                !RoundStory.IsDefaultPushDirection(c, -1))) >= 0;

        internal static bool LessonAimComplete(IReadOnlyList<Card> row, RoundTrace trace) =>
            Aimed(row) && RoundStory.Known(trace) && LessonGoalReached(LessonGoal.BreakAmber, trace);

        private static Lane[] LessonRows(Card[] blue, params Card[][] amber)
        {
            var rows = new Lane[1 + Mathf.Max(1, amber.Length)];
            rows[0] = new Lane(-1, 0, blue);
            for (int i = 1; i < rows.Length; i++) rows[i] = new Lane(1, i - 1, amber.Length > 0 ? amber[i - 1] : Array.Empty<Card>());
            return rows;
        }

        private static Lesson[] lessons;
        internal static Lesson[] Lessons => lessons ??= new[]
        {
            new Lesson
            {
                Title = "Цель дуэли", Goal = LessonGoal.BreakAmber, Vials = true,
                Rows = LessonRows(new[] { new Card(CardKind.CreateSphere), AimedPush }),
                Answer = new[] { new Card(CardKind.CreateSphere), AimedPush },
                Steps = new[]
                {
                    new LessonStep("Запусти готовый ряд", "На столе две склянки. Синяя твоя, янтарная чужая. Побеждает тот, кто разобьёт чужую и сбережёт свою.\n\nТвой ряд из двух карт уже собран. Нажми «Разыграть».",
                        LessonHint.PlayButton, null)
                },
                Success = "Шар попал в янтарную склянку, и она разбилась. Это победа. Дальше соберёшь такой ряд своими руками."
            },
            new Lesson
            {
                Title = "Первый предмет", Goal = LessonGoal.Watch,
                Hand = new[] { CardKind.CreateSphere },
                Rows = LessonRows(Array.Empty<Card>()),
                Answer = new[] { new Card(CardKind.CreateSphere) },
                Steps = new[]
                {
                    new LessonStep("Положи «Шар» в ряд", "Любой ряд начинается с предмета. Перетащи карту «Шар» из руки внизу в свой синий ряд. Можно и просто нажать на неё.",
                        LessonHint.HandToRow, row => KindAt(row, CardKind.CreateSphere) >= 0, CardKind.CreateSphere),
                    new LessonStep("Нажми «Разыграть»", "Предмет на месте. Посмотри, что он сделает сам по себе.", LessonHint.PlayButton, null)
                },
                Success = "Шар появился на столе и остался лежать. Предмет сам никуда не летит, его нужно толкнуть."
            },
            new Lesson
            {
                Title = "Толчок", Goal = LessonGoal.Watch,
                Hand = new[] { CardKind.Push },
                Rows = LessonRows(new[] { new Card(CardKind.CreateSphere) }),
                Answer = new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Push) },
                Steps = new[]
                {
                    new LessonStep("Добавь «Толкнуть» после «Шара»", "Карты действуют на предмет своего ряда. Перетащи «Толкнуть» в ряд правее «Шара».",
                        LessonHint.HandToRow, row => After(row, CardKind.Push), CardKind.Push),
                    new LessonStep("Нажми «Разыграть»", "Посмотри, куда полетит шар.", LessonHint.PlayButton, null)
                },
                Success = "Шар поехал, но склянка цела. Обычный толчок идёт прямо вперёд, а склянка стоит на высокой подставке. Нужен прицел."
            },
            new Lesson
            {
                Title = "Прицел", Goal = LessonGoal.BreakAmber,
                Rows = LessonRows(new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Push) }),
                Answer = new[] { new Card(CardKind.CreateSphere), AimedPush },
                Steps = new[]
                {
                    new LessonStep("Нажми на «Толкнуть» в ряду", "У карт в ряду есть настройки. Нажми на «Толкнуть» в своём ряду, и они откроются слева вверху.",
                        LessonHint.SelectPush, null),
                    new LessonStep("Нажми «В цель»", "Теперь нажми «В цель»: карта подберёт вектор толчка к чужой склянке, не меняя силу. Его координаты видны в настройках и на стрелке.",
                        LessonHint.AimButton, Aimed),
                    new LessonStep("Нажми «Разыграть»", "Вектор подобран, пробный расчёт попадает в склянку. Проверь выстрел.", LessonHint.PlayButton, null)
                },
                Success = "Точное попадание! Так собирается простая атака: «Шар», затем «Толкнуть» с рассчитанным вектором."
            },
            new Lesson
            {
                Title = "Порядок карт", Goal = LessonGoal.BreakAmber,
                Rows = LessonRows(new[] { AimedPush, new Card(CardKind.CreateSphere) }),
                Answer = new[] { new Card(CardKind.CreateSphere), AimedPush },
                Steps = new[]
                {
                    new LessonStep("Перенеси «Толкнуть» за «Шар»", "Карты срабатывают слева направо, это показывают номера на них. Сейчас толчок первый, и толкать ещё нечего. Перетащи «Толкнуть» правее «Шара».",
                        LessonHint.PushLast, row => After(row, CardKind.Push)),
                    new LessonStep("Нажми «Разыграть»", "Теперь сначала появится шар, а потом сработает толчок.", LessonHint.PlayButton, null)
                },
                Success = "Порядок решает всё. Одни и те же карты в другой очереди дают другой результат."
            },
            new Lesson
            {
                Title = "Нужный момент", Goal = LessonGoal.BreakAmber,
                Hand = new[] { CardKind.Pause },
                Rows = LessonRows(new[] { new Card(CardKind.CreateSphere), AimedPush },
                    new[] { Guard(1), new Card(CardKind.Anchor, duration: .8f) }),
                Answer = new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Pause), AimedPush },
                Steps = new[]
                {
                    new LessonStep("Вставь «Паузу» перед «Толкнуть»", "Соперник повесил перед склянкой куб, но удержит его меньше секунды. Положи «Паузу» между «Шаром» и «Толкнуть», чтобы выстрелить, когда куб упадёт.",
                        LessonHint.HandToRow, row => After(row, CardKind.Pause) && KindAt(row, CardKind.Push) > KindAt(row, CardKind.Pause), CardKind.Pause),
                    new LessonStep("Нажми «Разыграть»", "Выстрел подождёт одну секунду. Смотри, как освобождается путь.", LessonHint.PlayButton, null)
                },
                Success = "«Пауза» задерживает все карты справа от неё. Время ожидания можно поменять в настройках карты."
            },
            new Lesson
            {
                Title = "Защита", Goal = LessonGoal.KeepBlue,
                Hand = new[] { CardKind.Anchor },
                Rows = LessonRows(new[] { Guard(-1) },
                    new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Pause, strength: .35f), AimedPush }),
                Answer = new[] { Guard(-1), new Card(CardKind.Anchor) },
                Steps = new[]
                {
                    new LessonStep("Добавь «Якорь» после «Куба»", "Теперь стреляет соперник. Твой куб появится перед синей склянкой, но сразу упадёт. «Якорь» удержит его в воздухе. Положи его после «Куба».",
                        LessonHint.HandToRow, row => After(row, CardKind.Anchor), CardKind.Anchor),
                    new LessonStep("Нажми «Разыграть»", "Проверь, выдержит ли щит.", LessonHint.PlayButton, null)
                },
                Success = "Куб принял удар, твоя склянка цела. Место любого предмета меняется цветными стрелками на столе."
            },
            new Lesson
            {
                Title = "Первая дуэль", Goal = LessonGoal.BreakAmber, Free = true,
                Hand = new[] { CardKind.CreateSphere, CardKind.CreateCube, CardKind.Push, CardKind.Pause, CardKind.Anchor, CardKind.Heavier, CardKind.Grow },
                Rows = LessonRows(Array.Empty<Card>(),
                    new[] { Guard(1), new Card(CardKind.Anchor, duration: .8f) },
                    new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Pause, strength: 2.5f), AimedPush }),
                Answer = new[] { new Card(CardKind.CreateSphere), new Card(CardKind.Pause), AimedPush },
                Steps = new[]
                {
                    new LessonStep("Собери атаку", "Соперник прикрыт кубом меньше секунды, а через две с половиной выстрелит сам. Выбери момент и разбей его склянку первым.",
                        LessonHint.None, row => After(row, CardKind.Push)),
                    new LessonStep("Нажми «Разыграть»", "Проверь свой ряд. Не вышло с первого раза? Поменяй карты и попробуй ещё.", LessonHint.PlayButton, null)
                },
                Success = "Ты прошёл обучение и выиграл первую дуэль. Остальные карты описаны в справочнике, а потренироваться можно против компьютера."
            }
        };

        internal static bool LessonGoalReached(LessonGoal goal, RoundTrace trace) => goal switch
        {
            LessonGoal.BreakAmber => trace.BrokenVials == 2,
            LessonGoal.KeepBlue => (trace.BrokenVials & 1) == 0 && RoundStory.Known(trace),
            _ => true
        };

        private const string LessonKey = "Order.Lessons.v1.Finished";
        private bool lessonOpen;
        private int lessonIndex, lessonFails;
        private Rect lessonRect;
        private float lessonSince;
        private bool lessonCounted;
        private SandboxPresets.Scenario sandboxBeforeLessons;

        private static int LessonsFinished
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(LessonKey, 0), 0, Lessons.Length);
            set { PlayerPrefs.SetInt(LessonKey, value); PlayerPrefs.Save(); }
        }

        private Lesson CurrentLesson => Lessons[lessonIndex];

        private void StartLesson(int index)
        {
            if (hotseatMode || index < 0 || index >= Lessons.Length) return;
            if (!lessonOpen)
            {
                SaveLastSession();
                var previous = CurrentScenario("Песочница");
                sandboxBeforeLessons = new SandboxPresets.Scenario(previous.Title, EditHistory.Copy(previous.Lanes), previous.Tick);
            }
            lessonOpen = true;
            lessonIndex = index;
            lessonFails = 0;
            showFlatCards = true;
            palettePage = 0;
            ResetOrbit();
            SetLessonRows(CurrentLesson.Rows);
            resumeAfterMenu = false;
            if (MenuIsOpen) ClosePauseMenu();
            replayPlaying = false;
        }

        private void SetLessonRows(IReadOnlyList<Lane> rows, int tick = 0)
        {
            cast = null;
            lessonCounted = false;
            lessonSince = Time.unscaledTime;
            loadingPreset = true;
            try
            {
                ApplySavedRows(EditHistory.Copy(rows));
                Refresh();
                PreservePreviewTick(tick);
                UpdateReplayFrame();
            }
            finally { loadingPreset = false; }
        }

        private void LeaveLessons()
        {
            if (!lessonOpen) return;
            var saved = sandboxBeforeLessons;
            lessonOpen = false;
            lessonRect = default;
            sandboxBeforeLessons = null;
            SetLessonRows(saved.Lanes, saved.Tick);
            resumeAfterMenu = false;
            if (MenuIsOpen) ClosePauseMenu();
        }

        private void ShowLessonAnswer()
        {
            var rows = EditHistory.Copy(CurrentLesson.Rows);
            rows[0] = new Lane(-1, 0, CurrentLesson.Answer);
            SetLessonRows(rows);
        }

        private bool LessonCardOffered(CardKind kind) => Array.IndexOf(CurrentLesson.Hand, kind) >= 0;

        private IReadOnlyList<Card> LessonBlueRow
        {
            get
            {
                // With several own rows the last lesson accepts whichever is ready.
                foreach (int target in sideLanes[0]) if (After(cards[target], CardKind.Push)) return cards[target];
                return cards[sideLanes[0][0]];
            }
        }

        /// <summary>The first step that is not fulfilled yet; the last step always waits for the round itself.</summary>
        private int LessonStepNow()
        {
            var steps = CurrentLesson.Steps;
            var row = LessonBlueRow;
            for (int i = 0; i < steps.Length - 1; i++)
            {
                bool done = steps[i].Hint switch
                {
                    LessonHint.SelectPush => LessonAimComplete(row, shadow) || SelectedCard && laneSides[lane] == 0 && cards[lane][selected].Kind == CardKind.Push,
                    LessonHint.AimButton => LessonAimComplete(row, shadow),
                    _ => steps[i].Done(row)
                };
                if (!done) return i;
            }
            return steps.Length - 1;
        }

        private bool LessonReadyToPlay => LessonStepNow() == CurrentLesson.Steps.Length - 1;

#if UNITY_EDITOR
        // The real lesson editor interaction, confined to a disposable preset directory.
        internal bool VerifyLessonAimAndRestore(string testFolder, Camera camera)
        {
            if (orbitCamera == null) PrepareArenaCamera(camera);
            presetTestFolder = testFolder;
            try
            {
                var original = LessonRows(new[] { new Card(CardKind.CreateSphere),
                    new Card(CardKind.Push, direction: new float3(1, .2f, .1f)) });
                SetLessonRows(original, 12);
                var saved = CurrentScenario("temporary lesson check");
                StartLesson(3);
                if (!lessonOpen || LessonStepNow() != 0) return false;
                lane = sideLanes[0][0]; selected = KindAt(cards[lane], CardKind.Push);
                if (selected < 0 || LessonStepNow() != 1) return false;
                var before = cards[lane][selected];
                AimSelectedPush();
                var after = cards[lane][selected];
                bool aimed = after.Black == Modifier.None && after.HasDirection && after.Strength == before.Strength &&
                    LessonAimComplete(cards[lane], shadow) && LessonReadyToPlay;
                LeaveLessons();
                var restored = CurrentScenario("temporary lesson check");
                return aimed && !lessonOpen && SameLanes(restored.Lanes, saved.Lanes) && restored.Tick == saved.Tick;
            }
            finally
            {
                if (lessonOpen) LeaveLessons();
                presetReady = false;
                presetTestFolder = null;
            }
        }
#endif

        private bool TryProject(Vector3 world, out Vector2 hud)
        {
            hud = default;
            if (orbitCamera == null) return false;
            var p = orbitCamera.WorldToScreenPoint(world);
            hud = new Vector2(p.x, Screen.height - p.y) / Mathf.Max(.001f, HudScale);
            return p.z > 0f;
        }

        private void DrawVialTag(int side, string text, Color tint)
        {
            if (Event.current.type != EventType.Repaint || !TryProject(Point(SpellModel.Vial(side)) + Vector3.up * .75f, out var at)) return;
            float words = LabelStyle(14, TextAnchor.MiddleCenter, true).CalcSize(new GUIContent(text)).x + 26f;
            float bob = Mathf.Sin(Time.unscaledTime * 3f) * 3f;
            var r = new Rect(at.x - words * .5f, at.y - 58f + bob, words, 27f);
            if (lessonRect.width > 0f) r.x = Mathf.Min(r.x, lessonRect.x - words - 10f);     // never over the words of the lesson
            Panel(r, side < 0 ? new Color(.07f, .16f, .24f, .95f) : new Color(.26f, .15f, .06f, .95f), Dim(tint, .8f));
            Label(r, text, 14, tint, TextAnchor.MiddleCenter, true);
            DrawIcon(new Rect(at.x - 12f, r.yMax - 1f, 24f, 24f), Icon.Down, tint, 23f);
        }

        private void DrawPulse(Rect r, float radius = 9f)
        {
            float wave = .5f + .5f * Mathf.Sin(Time.unscaledTime * 4.2f), grow = 3f + 3f * wave;
            var gold = new Color(1f, .83f, .42f);
            Outline(new Rect(r.x - grow, r.y - grow, r.width + 2 * grow, r.height + 2 * grow), Dim(gold, .95f - .35f * wave), 2.4f, radius + grow);
            Outline(new Rect(r.x - grow - 4f, r.y - grow - 4f, r.width + 2 * grow + 8f, r.height + 2 * grow + 8f), Dim(gold, .28f * (1f - wave)), 3f, radius + grow + 4f);
        }

        private static readonly Color HandTint = new(1f, .95f, .82f);

        private void DrawPressHint(Rect r)
        {
            DrawPulse(r);
            float tap = Mathf.Abs(Mathf.Sin(Time.unscaledTime * 2.6f));
            var at = new Rect(r.center.x + r.width * .22f, r.center.y + 2f + 9f * tap, 32f, 32f);
            DrawIcon(new Rect(at.x + 1.5f, at.y + 2f, 32f, 32f), Icon.Hand, new Color(0f, 0f, 0f, .55f), 32f);
            DrawIcon(at, Icon.Hand, HandTint, 32f);
        }

        /// <summary>A ghost of the card travels the way the player should drag it.</summary>
        private void DrawDragHint(Rect from, Rect to, Card card)
        {
            if (DraggingCard) { DrawPulse(to); return; }
            DrawPulse(from);
            float t = Mathf.Repeat((Time.unscaledTime - lessonSince) / 2.4f, 1f), way = Smooth01((t - .12f) / .62f);
            float seen = Mathf.Clamp01(t / .10f) * Mathf.Clamp01((1f - t) / .14f);
            var center = Vector2.Lerp(from.center, to.center, way) + Vector2.down * (Mathf.Sin(way * Mathf.PI) * 26f);
            const float wide = 58f, tall = wide * CardHeight / CardWidth;
            var saved = GUI.color;
            GUI.color = Dim(saved, .82f * seen);
            DrawSpellCard(new Rect(center.x - wide * .5f, center.y - tall * .5f, wide, tall), card, new Color(1f, .83f, .42f), 0, 0);
            GUI.color = Dim(saved, seen);
            DrawIcon(new Rect(center.x + 5f, center.y + 12f, 32f, 32f), Icon.Hand, HandTint, 32f);
            GUI.color = saved;
        }

        private void DrawLessonPointer(float width, float left, float wide, float height)
        {
            if (Event.current.type != EventType.Repaint || CardViewerOpen) return;
            var lesson = CurrentLesson;
            if (lesson.Vials && cast == null)
            {
                DrawVialTag(-1, "Твоя склянка", Blue);
                DrawVialTag(1, "Склянка соперника", Gold);
            }
            if (cast != null) return;
            var step = lesson.Steps[LessonStepNow()];
            int target = sideLanes[0][0];
            var row = cards[target];
            var strip = FlatRowRect(width, target);
            float scroll = FlatScroll(target, strip, row.Count);
            Rect CardAt(int index) => FlatCardRect(strip, row.Count, index, scroll);
            Rect Beside(int index, bool right)
            {
                var r = CardAt(index);
                return new Rect(right ? r.xMax - 4f : r.x - r.width * .5f, r.y, r.width, r.height);
            }
            switch (step.Hint)
            {
                case LessonHint.PlayButton:
                    DrawPressHint(MainButtonRect(left, wide, height));
                    break;
                case LessonHint.SelectPush when KindAt(row, CardKind.Push) >= 0:
                    DrawPressHint(CardAt(KindAt(row, CardKind.Push)));
                    break;
                case LessonHint.AimButton when SelectedCard && cards[lane][selected].Kind == CardKind.Push:
                    DrawPressHint(PushAimButtonRect(AimControlsRect(left), advancedHud));
                    break;
                case LessonHint.PushLast when KindAt(row, CardKind.Push) >= 0 && row.Count > 1:
                    int push = KindAt(row, CardKind.Push);
                    DrawDragHint(CardAt(push), Beside(row.Count - 1, true), row[push]);
                    break;
                case LessonHint.HandToRow:
                    int item = ItemAt(row);
                    var to = row.Count == 0 ? new Rect(strip.center.x - 34f, strip.center.y - 36f, 68f, 72f) :
                        step.Card == CardKind.Pause && KindAt(row, CardKind.Push) >= 0 ? Beside(KindAt(row, CardKind.Push), false) : Beside(Mathf.Max(0, item), true);
                    DrawDragHint(ShelfButton(shelfBounds, Array.IndexOf(Shelf, step.Card)), to, new Card(step.Card));
                    break;
            }
        }

        /// <summary>The result of a lesson may grow over the rival's rows; they step aside until the next try.</summary>
        private bool LessonHidesSide(int side, float width) =>
            lessonOpen && side == 1 && (sideLanes[1].TrueForAll(row => cards[row].Count == 0) || cast != null && reveal && lessonRect.yMax > FlatPanelRect(width, 1).y - 14f);

        private void DrawLessonPanel(float width, float left, float wide, float height)
        {
            lessonRect = default;
            if (!lessonOpen) return;
            var lesson = CurrentLesson;
            int now = LessonStepNow();
            bool playing = cast != null, finished = playing && reveal, won = finished && LessonGoalReached(lesson.Goal, cast);
            if (finished && !lessonCounted)
            {
                lessonCounted = true;
                lessonSince = Time.unscaledTime;
                if (won) LessonsFinished = Mathf.Max(LessonsFinished, lessonIndex + 1); else lessonFails++;
            }
            const float panelWide = 304f;
            string head = !playing ? lesson.Steps[now].Brief : !finished ? "Смотри на стол" : won ? "Получилось!" : "Пока не вышло";
            string body = !playing ? lesson.Steps[now].Text : !finished ? "Карты сейчас срабатывают по очереди." :
                won ? lesson.Success : RoundStory.Cause(cast, Lanes(), -1);
            float words = ParagraphHeight(body, panelWide - 34f, 14), brief = ParagraphHeight(head, panelWide - 62f, 16, true);
            bool last = lessonIndex == Lessons.Length - 1, answer = finished && !won && lessonFails > 1;
            float buttons = !finished ? 0f : won ? last ? 128f : 46f : answer ? 86f : 46f;
            float tall = 62f + brief + 10f + words + 14f + buttons + 40f;
            var r = lessonRect = new Rect(left + wide - panelWide, 66f, panelWide, tall);
            Window(r, finished ? won ? new Color(.62f, .78f, .42f) : DropDanger : Bronze);

            Label(new Rect(r.x + 17f, r.y + 10f, 150f, 18f), $"Урок {lessonIndex + 1} из {Lessons.Length}", 12, Muted);
            Carved(new Rect(r.x + 17f, r.y + 26f, panelWide - 34f, 24f), lesson.Title, CarvedSize(lesson.Title, 21, panelWide - 40f), Letter, TextAnchor.MiddleLeft);
            for (int i = 0; i < Lessons.Length; i++)
                Rounded(new Rect(r.xMax - 17f - (Lessons.Length - i) * 13f, r.y + 16f, 9f, 6f),
                    i < LessonsFinished ? new Color(.62f, .78f, .42f) : i == lessonIndex ? Gold : new Color(1f, .9f, .75f, .20f), 3f);
            Rule(new Rect(r.x + 14f, r.y + 50f, panelWide - 28f, 8f), Bronze);

            float y = r.y + 62f;
            DrawIcon(new Rect(r.x + 15f, y - 2f, 24f, 24f), !playing ? Icon.Right : !finished ? Icon.Eye : won ? Icon.Star : Icon.Undo,
                finished ? won ? new Color(.74f, .88f, .50f) : DropDanger : Gold, 22f);
            Paragraph(new Rect(r.x + 45f, y, panelWide - 62f, brief + 2f), head, 16, Letter, TextAnchor.UpperLeft, true);
            y += brief + 10f;
            Paragraph(new Rect(r.x + 17f, y, panelWide - 34f, words + 3f), body, 14, new Color(.93f, .87f, .77f));
            y += words + 14f;

            if (finished)
            {
                var button = new Rect(r.x + 17f, y, panelWide - 34f, 38f);
                if (!won)
                {
                    if (Button(button, Icon.Undo, "Изменить ряд", Lively, Letter, true, 15)) Refresh();
                    if (answer && Button(new Rect(button.x, y + 43f, button.width, 32f), Icon.Bulb, "Показать решение", Tile, Parchment, true, 13)) ShowLessonAnswer();
                }
                else if (!last)
                {
                    DrawPulse(button);
                    if (Button(button, Icon.Right, "Следующий урок", Lively, Letter, true, 15)) StartLesson(lessonIndex + 1);
                }
                else
                {
                    if (Button(button, Icon.Robot, "Сыграть против ИИ", Lively, Letter, true, 15)) { LeaveLessons(); StartHotseat(artificial: true); return; }
                    if (Button(new Rect(button.x, y + 43f, button.width, 34f), Icon.Cube, "В песочницу", Tile, Parchment, true)) { LeaveLessons(); return; }
                    if (Button(new Rect(button.x, y + 82f, button.width, 34f), Icon.Book, "Справочник карт", Tile, Parchment, true)) OpenCardGuide();
                }
                y += buttons;
            }

            float third = (panelWide - 34f - 12f) / 3f;
            var small = new Rect(r.x + 17f, r.yMax - 36f, third, 27f);
            if (Button(small, "Выйти", Tile, Muted, true)) { LeaveLessons(); return; }
            small.x += third + 6f;
            if (Button(small, "Сначала", Tile, Muted, true)) StartLesson(lessonIndex);
            small.x += third + 6f;
            if (lessonIndex > 0 && last) { if (Button(small, "Назад", Tile, Muted, true)) StartLesson(lessonIndex - 1); }
            else if (Button(small, "Пропустить", Tile, Muted, !last)) StartLesson(lessonIndex + 1);
        }
    }
}
