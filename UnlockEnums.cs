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
    Recipe,       // RecipeSO — идентификатор: имя ассета (recipe.name)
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
