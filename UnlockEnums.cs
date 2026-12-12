// ============================================================================
// ★ Шаг 1 (метапрогрессия) — общие enum для системы открытий.
// Один набор условий (MetaProgress) обслуживает ВСЕ категории контента:
// карты гримуара, рецепты, товары лавки, скины пола, ковен-челленджи.
// Шаги 3-5 добавят поля unlockCondition + unlockThreshold на соответствующие SO,
// зарегистрируют их в MetaProgress.RegisterUnlockable — и геймплейные фильтры
// (черновик карт, заказы клиентов, каталог магазина) начнут их учитывать.
// ============================================================================

/// Категория открываемого контента. По ней MetaProgress кладёт/ищет id в нужный
/// список сохранения (unlockedCards, unlockedRecipes, ...).
public enum UnlockCategory
{
    Card,         // UpgradeCardSO — идентификатор: cardName
    Recipe,       // RecipeSO — идентификатор: RecipeName (или имя ассета)
    ShopItem,     // ShopItemSO — идентификатор: itemId
    FloorSkin,    // FloorSkinSO — идентификатор: skinId
    Challenge,    // CovenChallengeSO — идентификатор: challengeId (шаг 5)
}

/// Тип условия открытия. Порог — число на самом SO (unlockThreshold).
/// None = открыто с самого начала (так будет у большинства стартового контента).
/// Проверка централизована в MetaProgress.IsConditionMet — SO ничего не знают
/// про статистику, они лишь описывают «что и когда должно открыться».
public enum UnlockConditionType
{
    None,              // открыто сразу
    DaysSurvived,      // завершённых дней за все забеги >= threshold
    BestDayReached,    // самый дальний достигнутый день забега >= threshold
    DeliveriesTotal,   // всего успешных подач >= threshold
    PotionsServed,     // подано зелий (needsPlate == false) >= threshold
    GoldInSingleDay,   // рекорд золота за один день >= threshold
    GoldEarnedTotal,   // всего заработано за все забеги >= threshold
    PerfectDays,       // дней без единого провала >= threshold
    Victories,         // побед (завершённый день 15) >= threshold
    EndlessDayReached, // достигнутый день в Бесконечной ночи >= threshold
    ChallengeCompleted // пройден конкретный челлендж; unlockParam = challengeId
}

// ============================================================================
// ★ Шаг 4 (метапрогрессия) — единый текст условий открытия.
//
// Один и тот же словарь «условие → человекочитаемая строка» нужен сразу трём SO
// (UpgradeCardSO, RecipeSO, ShopItemSO) и двум UI (коллекция гримуара, карточка
// товара в лавке). Раньше (шаг 3) switch жил внутри UpgradeCardSO — при добавлении
// рецептов и товаров он бы размножился на три копии, и тексты разъехались бы при
// первой же правке. Теперь строку строит ОДИН метод рядом с самим enum.
//
// ProgressSuffix — хвост прогресса « (3 / 25)» для ещё не выполненного условия.
// Оба метода читают только тип условия, порог и статистику MetaProgress —
// никакого своего состояния, чистые функции.
// ============================================================================

public static class UnlockConditionText
{
    /// <summary>
    /// Человекочитаемое описание условия открытия — «Подайте 25 блюд за все забеги».
    /// Строится из типа условия и порога, поэтому всегда совпадает с реальным
    /// условием в MetaProgress (нет отдельного поля-описания, которое можно забыть
    /// обновить при правке порога). Для ChallengeCompleted подставляется id челленджа.
    /// </summary>
    public static string Describe(UnlockConditionType condition, int threshold, string challengeId)
    {
        switch (condition)
        {
            case UnlockConditionType.None:
                return "Открыто с самого начала";

            case UnlockConditionType.DaysSurvived:
                return $"Завершите {threshold} дн. за все забеги";

            case UnlockConditionType.BestDayReached:
                return $"Достигните {threshold}-го дня забега";

            case UnlockConditionType.DeliveriesTotal:
                return $"Подайте {threshold} блюд за все забеги";

            case UnlockConditionType.PotionsServed:
                return $"Подайте {threshold} зелий за все забеги";

            case UnlockConditionType.GoldInSingleDay:
                return $"Заработайте {threshold} золота за один день";

            case UnlockConditionType.GoldEarnedTotal:
                return $"Заработайте {threshold} золота всего";

            case UnlockConditionType.PerfectDays:
                return $"Пройдите {threshold} дн. без единого провала";

            case UnlockConditionType.Victories:
                return $"Победите {threshold} раз";

            case UnlockConditionType.EndlessDayReached:
                return $"Достигните {threshold}-го дня Бесконечной ночи";

            case UnlockConditionType.ChallengeCompleted:
                return !string.IsNullOrEmpty(challengeId)
                    ? $"Пройдите ковен-челлендж «{challengeId}»"
                    : "Пройдите ковен-челлендж";

            default:
                return "Открыто с самого начала";
        }
    }

    /// <summary>
    /// Хвост прогресса для закрытой записи: « (3 / 25)» для числовых условий,
    /// « (Не пройдено)» для челленджа, пусто для None. Вызывается только для ещё
    /// НЕ выполненных условий (None всегда открыт, до сюда не доходит).
    /// Текущее значение статистики берётся из MetaProgress.GetStatForCondition.
    /// </summary>
    public static string ProgressSuffix(UnlockConditionType condition, int threshold, string challengeId)
    {
        if (condition == UnlockConditionType.None) return "";

        if (condition == UnlockConditionType.ChallengeCompleted)
        {
            bool done = MetaProgress.IsChallengeCompleted(challengeId);
            return done ? " (Пройдено)" : " (Не пройдено)";
        }

        int current = MetaProgress.GetStatForCondition(condition);
        return $" ({current} / {threshold})";
    }
}
