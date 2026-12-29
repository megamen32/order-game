using UnityEngine;

namespace SpellDuel
{
    internal enum CardFamily { Create, Change, Move, Hold, Heat, Set }

    /// <summary>What a card does, why to play it and what to remember. One source for the card back, the hint and the guide.</summary>
    internal readonly struct CardNote
    {
        public readonly CardFamily Family;
        public readonly string What, Why, Tip;
        public CardNote(CardFamily family, string what, string why, string tip) { Family = family; What = what; Why = why; Tip = tip; }
    }

    internal static class CardNotes
    {
        internal static string Title(CardFamily family) => family switch
        {
            CardFamily.Create => "Создание",
            CardFamily.Change => "Изменение",
            CardFamily.Move => "Движение",
            CardFamily.Hold => "Контроль",
            CardFamily.Heat => "Тепло и холод",
            _ => "Набор карт"
        };

        // The same colours as the painted backgrounds.
        internal static Color Tint(CardFamily family) => family switch
        {
            CardFamily.Create => new Color(.38f, .84f, .66f),
            CardFamily.Change => new Color(.96f, .70f, .34f),
            CardFamily.Move => new Color(.72f, .58f, 1f),
            CardFamily.Hold => new Color(.46f, .72f, 1f),
            CardFamily.Heat => new Color(1f, .56f, .34f),
            _ => new Color(.96f, .52f, .76f)
        };

        // Numbers repeat SpellModel, ArenaEffects, MaterialCondition and WaterPhysics.
        internal static CardNote Of(CardKind kind) => kind switch
        {
            CardKind.CreateCube => new(CardFamily.Create,
                "Создаёт деревянный куб. С предмета начинается любой ряд: без него остальным картам не на что действовать.",
                "Устойчивый щит перед своей склянкой: от удара не укатится, как шар.",
                "Дерево горит. В одном ряду может быть только один предмет."),
            CardKind.CreateSphere => new(CardFamily.Create,
                "Создаёт каменный шар.",
                "Хороший снаряд: катится, легко долетает и не горит.",
                "Как щит слабее куба: от удара укатывается."),
            CardKind.CreateWater => new(CardFamily.Create,
                "Создаёт семь капель воды, которые держатся вместе.",
                "Остужает предметы рядом и не даёт им загореться.",
                "Разделить воду нельзя. На сильном холоде она становится льдом."),
            CardKind.CreateIce => new(CardFamily.Create,
                "Создаёт семь ледяных капель. Они сцеплены крепче, чем вода.",
                "Снаряд, который заодно остужает всё рядом.",
                "От огня тает и превращается в воду."),
            CardKind.Push => new(CardFamily.Move,
                "Один раз толкает предмет этого ряда.",
                "Главный способ добросить снаряд до чужой склянки.",
                "Обычный толчок идёт прямо вперёд и часто проходит мимо. Чтобы попасть в склянку, выбери у карты режим «В цель»."),
            CardKind.Split => new(CardFamily.Change,
                "Разрезает предмет пополам.",
                "Два снаряда остановить труднее, чем один.",
                "Половина вдвое легче, поэтому толчок после разреза разгоняет её вдвое сильнее."),
            CardKind.Compress => new(CardFamily.Change,
                "Сплющивает предмет вдоль выбранной оси. Масса не меняется.",
                "Из куба получается плита или тонкий щит.",
                "Ось X смотрит на соперника, Y вверх, Z в глубину стола."),
            CardKind.Grow => new(CardFamily.Change,
                "Увеличивает предмет в полтора раза. Масса не меняется.",
                "Большой щит закрывает больше, большой снаряд чаще попадает.",
                "Больше чем вдвое предмет не вырастет."),
            CardKind.Shrink => new(CardFamily.Change,
                "Уменьшает предмет вдвое. Масса не меняется.",
                "Маленький снаряд легче провести мимо щита.",
                "Меньше четверти обычного размера предмет не станет."),
            CardKind.Heavier => new(CardFamily.Change,
                "Делает предмет вдвое тяжелее.",
                "Тяжёлый снаряд бьёт сильнее, а тяжёлый щит труднее сдвинуть.",
                "Для снаряда ставь после «Толкнуть»: скорость сохранится. До толчка он полетит медленнее."),
            CardKind.Lighter => new(CardFamily.Change,
                "Делает предмет вдвое легче.",
                "Лёгкий предмет от толчка летит быстрее.",
                "Ставь до «Толкнуть». Помни, что лёгкий предмет проще сбить."),
            CardKind.Spin => new(CardFamily.Move,
                "Раскручивает предмет.",
                "Вращение меняет отскок и помогает разбросать чужие предметы.",
                "Действует один раз: о стол вращение быстро гаснет."),
            CardKind.Pause => new(CardFamily.Hold,
                "Ждёт секунду и только потом пускает в ход следующие карты этого ряда.",
                "Помогает ударить, когда защита соперника уже закончилась.",
                "Ждать можно до пяти секунд. Другие ряды пауза не задерживает."),
            CardKind.Attract => new(CardFamily.Move,
                "Секунду тянет предмет этого ряда к выбранной точке.",
                "Поворачивает снаряд в полёте или держит предмет у нужного места.",
                "Точку выбирают у самой карты. Сначала это центр стола."),
            CardKind.Repel => new(CardFamily.Move,
                "Секунду отталкивает предмет этого ряда от выбранной точки.",
                "Разгоняет предмет или уводит его в сторону.",
                "Точку выбирают у самой карты. Сначала это центр стола."),
            CardKind.Freeze => new(CardFamily.Hold,
                "Останавливает предмет на секунду, даже в воздухе. Потом он летит дальше с прежней скоростью.",
                "Снаряд прилетит позже, чем ждёт соперник.",
                "К холоду не относится: температуру меняет «Охладить»."),
            CardKind.Link => new(CardFamily.Hold,
                "На секунду связывает предметы двух твоих рядов, как пружиной.",
                "Один предмет тащит за собой другой.",
                "Обязательно выбери у карты второй ряд, иначе связи не будет."),
            CardKind.RepulseArea => new(CardFamily.Move,
                "Один раз отбрасывает всё вокруг предмета. Сам предмет не сдвигается.",
                "Расчищает место и сбивает летящие снаряды.",
                "Не различает своих и чужих: рядом с твоей склянкой заденет и её."),
            CardKind.Anchor => new(CardFamily.Hold,
                "Секунду намертво держит предмет на месте.",
                "Лучшая защита: такой щит не сдвинет никакой удар.",
                "Держать можно до пяти секунд. Прежняя скорость потом не вернётся."),
            CardKind.Reflect => new(CardFamily.Hold,
                "Секунду ждёт удара и отбивает его без потери скорости.",
                "Возвращает снаряд туда, откуда он прилетел.",
                "Срабатывает один раз. Касание стола не считается."),
            CardKind.Fire => new(CardFamily.Heat,
                "Секунду греет предмет этого ряда и всё рядом с ним.",
                "Поджигает деревянные кубы и плавит лёд.",
                "Камень не горит. Склянка лопается только от сильного жара вплотную."),
            CardKind.Chill => new(CardFamily.Heat,
                "Секунду остужает предмет этого ряда и всё рядом с ним.",
                "Тушит огонь и превращает воду в лёд.",
                "Предмет не останавливает: для этого есть «Заморозить»."),
            CardKind.Function => new(CardFamily.Set,
                "Несколько карт, свёрнутых в одну. Выполняет их по порядку.",
                "Экономит место и повторяет удачную связку несколько раз.",
                "Собери ряд, нажми «ƒ Свернуть» и выбери карты."),
            _ => new(CardFamily.Set, "", "", "")
        };
    }
}
