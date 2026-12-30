# Дуэль заклинаний · первый 3D-срез

Открыть папку проекта в версии Unity из `ProjectSettings/ProjectVersion.txt` (сейчас 7000.0.0b2). Меню **Spell Duel → Open Arena** создаёт
пустую стартовую сцену и открывает её; затем Play. Карты и правила хранятся в C#.
Используется только Unity Physics 7.0.0 (DOTS), напрямую через локальный PhysicsWorld.
Обычные GameObject нужны для камеры, интерфейса и отображения кадров; PhysX не участвует.

- Белая «Создать куб» создаёт обычное тело на дорожке. Куб без толчка заслоняет склянку.
- Белая «Толкнуть» действует на куб своей дорожки, если он уже существует.
- Чёрная «Цель: склянка» крепится к отдельному толчку и меняет направление.
- Две позиции вставки: перед выбранной картой или после цепочки. Цепочки читаются слева направо.
- Один снимок и текущая раскладка дают один результат. Одна камера повторяет её кадры без зачёта. Финальный показ того же
  результата определяет победителя, не запуская физику повторно. Счёта нет.
- Две дорожки на игрока в этой сцене. Это ограничение интерфейса прототипа, не правило игры.

Сценарии для первого запуска: прицельный куб справа без преграды разбивает левую склянку; после
добавления куба слева лобовой удар перекрывается; толчок до создания не движет куб;
боковой куб без прицеливания проходит мимо склянки, а с чёрной картой меняет курс.

## Слои

`ArenaBody` хранит снимок физических данных, `SpellLane` и буфер `SpellCardElement`
хранят дорожки и карты. `DuelEvaluationSystem` извлекает канонически упорядоченные
значения и вызывает общее ядро. Оно вычисляет действия над объектами, затем
прогоняет Unity Physics с нуля и возвращает кадры. Интерфейс не двигает физические
тела самостоятельно. Имя Order рабочее.

Команда проверки: `Unity -batchmode -nographics -projectPath "$PWD" -executeMethod SpellDuel.ArenaEditor.Smoke -quit -logFile -`.

Две дополнительные белые карты: «Уменьшить» меняет реальный коллайдер и
инерцию (масса в этом срезе не меняется), «Закрутить» добавляет угловую скорость.

Склянки теперь подвижные и стоят на высоких пьедесталах. В этом срезе стекло
разбивается при достаточно сильном контакте с полом. Мана отображается
шейдером наклонённой плоскости внутри колбы; у неё нет физического тела.

## Графика

Universal Render Pipeline 17.7.0 с Render Graph, штатные наборы настроек
Universal 3D. Отдельные URP-шейдеры арены, стекла, плоскости
маны. Переключение рендера не меняет правила, снимки или физический расчёт.

Первый набор различает куб и шар, равномерный размер и сжатие вдоль локальных
X/Y/Z, массу и осевой разрез. «Разрезать» делит вдоль выбранной локальной оси.
Комбинация X и Y даёт четыре части, а X/Y/Z на кубе даёт восемь.
Для сферических частей повтор уже открытой центральной плоскости ничего не меняет.
Последующие карты действуют на все части дорожки; срез прототипа ограничен
тремя разрезами на ветку. Форма хранится параметрами. Из них отдельно строятся
меш и коллайдер. Упругость как карта и условия касания остаются в roadmap.

## Обучение и интерфейс

При первом запуске в главном меню выделено «Обучение»: восемь коротких уроков на настоящих правилах и
настоящей физике (`Lessons.cs`). У каждого урока есть стартовые ряды, карты в руке, шаги с указателем и
проверенное решение `Answer`. Песочница на время уроков сохраняется и возвращается без изменений.

Описания карт лежат в одном месте, `CardNotes.cs`: их показывают подсказка при наведении, обратная сторона
карты (правая кнопка мыши или F) и «Справочник карт». Итог раунда словами составляет `RoundStory.cs`.
Точные координаты, темп, функции и ручки рядов включаются в настройках пунктом «Подробный интерфейс».

Эффекты боя (`CombatVisuals.cs`, `OrderCombat.shader`) вычисляются только из записи раунда и её времени:
не влияют на физику, замирают на паузе и исчезают при перемотке назад. Их можно выключить в настройках.

Виды эффектов перечислены в `Glow` и нарисованы в `OrderCombat.shader`: пламя, иней, щит, вихрь, цепь, вспышка,
капля и другие. Воду рисует `LiquidView.cs` с шейдером `OrderLiquid`: близкие капли записи собираются в одну
массу, поверхность находится для каждой точки экрана, сквозь неё видно преломлённый стол (нужна
`Opaque Texture` в URP). Старая поверхность из треугольников (`FluidSurface.cs`) остаётся запасной, если шейдер
не поддержан. Лёд (`OrderIce`) — выпуклые куски, срезанные плоскостями; тем же льдом покрываются замороженные
предметы. Коллайдеры и фазы воды берутся из записи и не меняются. На ПК включено MSAA 4x (`PC_RPAsset`).

Полоса времени и плашки сработавших карт живут в `RoundCues.cs`: синие карты над линией, янтарные под ней,
каждая в момент своего срабатывания. Там же замедление у решающего удара и дрожание камеры; запись раунда
они не меняют. Зал за столом (`HallArt.cs`) — только картинка без коллайдеров и света, нарочно тёмная.

Картинки карт, рамка и значки рисуются скриптами `Tools/draw_spell_art.py`, `Tools/draw_card_frame.py`,
`Tools/draw_order_icons.py`, стена и ковёр — `Tools/draw_hall.py`. Кнопки и панели рисует `UiPlates.cs` с
шейдером `OrderPlate`, объёмную карту — `CardStage.cs` с `OrderCardStage`. Шрифты собирает
`Tools/prepare_fonts.py` из Ruslan Display и Alegreya (OFL, лицензии лежат рядом с файлами). Проверка всего перечисленного входит в `Smoke` (`InterfaceChecks.cs`).

Сборка под Windows x64: `Unity -batchmode -quit -projectPath . -executeMethod SpellDuel.WindowsBuild.Build`,
папку задаёт переменная `ORDER_WINDOWS_BUILD`, по умолчанию `Builds/Windows/Order.exe`.

## Управление

Тап по карточке добавляет её в выбранную дорожку. Перетащите карточку
из нижнего лотка в слот, чтобы вставить её перед выбранной картой или в конец.
Мышь использует те же действия указателя. Нажмите на уже выложенную карту,
чтобы открыть удаление и, если применимо, выбор оси или цели. «Разыграть»
засчитывает уже рассчитанный исход. Лоток в этом прототипе общий, без раздачи.

### Headless sandbox scenario inspector

Use the editor's same fixed-step physics without opening the game or touching its saved session. Pass a **named scenario JSON** (created via the pause menu) and a new output file. The inspector refuses an existing output or invalid scenario.

```bash
UNITY_VERSION=$(awk '$1 == "m_EditorVersion:" {print $2}' ProjectSettings/ProjectVersion.txt)
ORDER_SCENARIO_INPUT="/path/to/scenario-example.json" \
ORDER_TRACE_OUTPUT="/tmp/order-example-trace.jsonl" \
"/Applications/Unity/Hub/Editor/$UNITY_VERSION/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics -projectPath "$PWD" \
  -executeMethod SpellDuel.ScenarioRunner.Run -quit -logFile /tmp/order-example.log
```

A JSONL record per line: the header describes units, static bodies and planned card schedule; one frame per recorded tick gives IDs and root IDs, position (metres), rotation (xyzw), linear velocity (m/s), angular velocity (body-coordinate rad/s), mass, shape, action events and solver contacts. Contact normals point from B towards A, closing speed is the pre-step relative centre velocity projected on that normal. The final summary includes actual duration, verdict, break mask, direct-impact break mask, per-body path length/range and peak speed. Planned events past a broken vial can remain in the header without appearing as executed events. Frame 0 is the post-action initial state, and tick rate is 120 Hz. IDs -2/-1 are the blue/amber vials; -10 through -13 are static tabletop, room floor, blue pedestal and amber pedestal. The runner never writes to the input JSON or to the game's autosave.

### Local AI opponent: CLI and MCP

Open **Esc → Главное меню → Против ИИ (локально)**. Human plays blue; the amber turn publishes a versioned request in the local application data folder. Each side has 60 seconds; the game remains the authority for the countdown, own-side ownership and exact turn ID. No model or online service is started automatically.

For a one-shot CLI:

```bash
python3 Tools/order_mcp.py --call get_turn </dev/null
# Feed {"turn_id":"the current token","rows":[...own rows...]} as JSON on stdin:
python3 Tools/order_mcp.py --call simulate_candidate < candidate.json
python3 Tools/order_mcp.py --call submit_turn < candidate.json
```

For a local MCP client, configure an ordinary **stdio** server (example; substitute your absolute checkout path):

```json
{
  "mcpServers": {
    "order-local": {
      "command": "python3",
      "args": ["/absolute/path/to/SpellDuel/Tools/order_mcp.py"]
    }
  }
}
```

Tools: `get_turn` returns the exact current token, visible scenario, allowed cards and parameter bounds; `simulate_candidate` runs the known local Unity headless entry with temporary files and returns a bounded summary/sample (it does not submit); `submit_turn` sends only own rows for the current token. The game independently rejects stale tokens, opponent rows, excess rows/cards, invalid modifiers/parameters, cross-half creator placement and duplicate creators. It applies a valid response once, then switches to the human. The adapter exposes no shell, arbitrary input paths, network or credentials to clients. Use one simulation at a time; it starts a local editor batch and can take several seconds. The named sandbox and its last-session autosave are separate from AI games.

The same stdio adapter exposes two **read-only sandbox observation tools**, independent of AI mode:

- `get_current_sandbox` reads only the fixed latest committed autosave and returns its scenario, timestamp and SHA-256 snapshot ID. An unfinished drag or uncommitted text edit is not persisted.
- `simulate_current` runs the exact headless solver on a private temporary copy and returns trajectory samples, meaningful contacts, breaks, verdict and whether the live autosave changed while running. Optionally pass the snapshot ID from the first tool, a body/root ID to focus samples, and a bounded sample count (2–120). It does not submit a turn or modify any save.

These are available through both MCP and `python3 Tools/order_mcp.py --call get_current_sandbox` / `--call simulate_current`. The latter reads JSON arguments from stdin, e.g. `{"body_id":3,"sample_limit":100}`.

### Именованные функции: композиция и ограниченная рекурсия

В выбранном ряду кнопка **ƒ Свернуть** открывает диапазон по номерам карт. Дайте
ему имя и сверните в одну карточку. Она содержит неизменяемый снимок тела
функции. В инспекторе задаются повторы 0–8; 0 является тождественной функцией,
а повтор n выполняет тело, затем повтор n−1. Внутрь функции можно включать
другие функции. Паузы сохраняют свои физические тики, а развёрнутый поток
исполняется тем же детерминированным планировщиком.

**Копировать** и **ƒ Вставить** создают независимую копию значения, без
глобальной изменяемой ссылки. **Тело ×1** раскрывает один экземпляр для
редактирования; **Развернуть повторы** раскрывает фактически исполняемые карты.
Имя, параметры, вложенные тела и повтор сохраняются в сценарии/автосохранении.
Clipboard живёт в текущем сеансе; отдельной глобальной библиотеки пока нет.
Ограничения: 3 вложенных функции, 128 развёрнутых действий на ряд, 1024 на сцену;
один исходный объект на ряд и случайная рука проверяются по развёрнутым картам.
Функции не создают бесплатные карты и не запускают произвольный код.

В JSON v1 функция имеет kind Function, modifier None, parameters [0,0,0,1],
functionName, repeat, суммарный pauseTicks и плоский functionNodes. Каждый
узел содержит поля обычной карты (или вложенной функции) и parent:
-1 для непосредственного ребёнка верхней функции, иначе индекс предыдущего
узла-функции. Циклы/превышение лимитов отклоняются. Старые документы v1
не требуют новых полей.

### Геометрия и отзывчивость

Каменный пьедестал состоит из четырёх статических коробок: большой/малой
опоры, стойки и верхней капители. Рендер и физический compound используют
одни размеры. Стекло при разрушении раскрывается в восемь частей исходной
тонкой латированной оболочки и отдельную пробку. Интактный коллайдер не
меняется до момента разрушения; первый исход дуэли сохраняется ещё на 120
физических тиков.

Отдельный медленный фоновый просчёт можно выключить в настройках: после
паузы и периода без ввода тот же StepImmediate исполняется Unity Job;
обычное воспроизведение и явная перемотка также запускают solver только
в Unity Job; главный поток публикует готовые кадры. Это одинаковые кадры физики, а не
отдельная альтернативная модель. Во время работы меню новый фоновый шаг
не запускается. R — начало, T — фактический финал, Q/E — плавный поворот
камеры, стрелки — точный кадр. Перетаскивание шкалы выше неё уменьшает
чувствительность; можно выбрать уже посчитанный кадр по видимой траектории.

«Притянуть» и «Оттолкнуть» действуют на собственное тело относительно мировой
точки на протяжении времени, «Волна» один раз действует на соседние тела из
заданного радиуса. «Связать» выбирает другой собственный объект; длина фиксации
Auto либо явно 0–10 м. Активная связь отображается на записанных центрах масс
даже без выделения.

### Physics version compatibility

Canonical editor: Unity 7000.0.0b2 with Unity Physics 7.0.0. The scenario format
remains version 1; optional engineVersion/physicsVersion metadata documents
the solver used by the last save. Older layouts load and are recomputed; the
same cards can produce slightly different trajectories after an engine change.
Trace headers and local AI turn requests identify the simulation version.

### Roadmap: incremental physics

- Implemented: canonical Unity 7, worker-only solver jobs, bounded native tick
  batches, recorded timeline and pooled ghosts for inspecting exact past/future
  recorded poses. Editing the UI never edits the recorded physical state.
- Stage 1: reuse the immutable recorded prefix at an unchanged scheduled
  physical segment boundary, with complete pre-action body/effect state,
  contact/decision metadata and the same solver settings. Compare every
  resumed trace against the complete solver, including timing and contacts.
  If no valid checkpoint exists (especially a tick-zero edit), recalculate.
- Stage 2 (experiment): dependency islands for changed bodies. Include all
  possible new contacts using conservative swept bounds, links, area effects,
  supports and broken glass; previous contacts alone are not a sufficient
  dependency graph. Fall back to the complete solver whenever causality or
  solver equivalence cannot be established. Benchmark actual scenarios,
  report memory/latency and reject approximations that change game outcomes.

#### Stage 2 editor-only experiment

Run `SpellDuel.IslandPrototype.Probe` using the canonical Unity editor in
batch mode; it does not run from the player or touch saves.
A controlled 120-tick, three-cube fixture moved one isolated cube while
the other pair made contact. The conservative swept bounds were disjoint
and all internal steps remained one per external tick. All 121 body
frames were bitwise identical to the full calculation; all 598 contact
samples matched after ordering by body/tick, but their native event
sequence did **not** match. In one local run full calculation took 41.4 ms,
the isolated body 35.9 ms before proof/merge overhead. This is not a
production speedup and the player deliberately retains full recomputation
for a tick-zero edit. For future work, exact proof needs a canonical
contact order (validated against simultaneous glass breaks and effect
application), the global adaptive substep partition and swept interactions,
including links, waves and moving supports. If global substep count or
duration changes, previously independent trajectories are not reusable
under the current solver semantics. Native solver ordering must be
validated, not inferred from independent spatial bounds alone.

### Transform and recorded appearance

Creator cards may carry optional `spawnEuler`: three finite degrees within
[-180,180], interpreted by the same Z-X-Y convention as Unity's Euler angles.
Missing or empty values retain the legacy identity rotation. Position remains
the lane-relative offset, exposed as world coordinates in the inspector.
The rotation rings apply a world-axis rotation, while the simultaneous arrows
edit world position. The actual rotated box bounds respect the tabletop and
own-side boundary, so turning a box at the centerline or at floor level may
raise/shift its center to maintain valid support. Both fields are immutable
card values, included in history, scenario/MCP validation, and calculation
signatures.

Timeline hover displays the already recorded frame with the same pooled
ghosts as trajectory hover, without moving the playhead. Creation and
successful split events have short analytic replay-time visual effects;
these do not add bodies or change physics. An unsuccessful split has no
effect, and rewinding before a creation hides its smoke.

### Roadmap: durable editing history

The shipped Undo/Redo keeps up to 80 real layout edits within the current
session. A future extension should persist an append-only, versioned command
history (or deduplicated immutable layout checkpoints plus commands) in a
separate sandbox history file, with crash-safe atomic writes and a high or
storage-budget-derived limit rather than an arbitrary 80-edit boundary.
Keep exact card/row identities, position and rotation, named functions and
replay cursor metadata; scope histories to the scenario/session and turn
ownership, with redo branches preserved or explicitly invalidated on a
divergent edit. Store the engine/physics version, but treat recorded physics
as a cache: invalidate incompatible traces and recompute with the current
solver rather than preserving stale trajectories. Recovery must be explicit
and preserve the current autosave and named presets; history never recorded
in prior versions cannot be retroactively recovered.

### Roadmap: distinct spell visuals

Keep the current candle appearance unchanged. Refine successful Split's
short visual accent into a nearly instantaneous light flash that reads
differently from the creation cloud. Add a brief directional visual pulse
to Push, anchored to the actual recorded action and oriented along its
applied impulse. Both should be analytic functions of replay time with
bounded pooled rendering, disappear on rewind, and never alter the solver.
