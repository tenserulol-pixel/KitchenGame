using UnityEngine;

// Небольшой, сознательно ограниченный набор эффектов — каждый трогает одно простое
// поле на конкретном скрипте, а не общий ScriptableObject-рецепт (кроме случая с
// ценой рецептов ниже — там множитель применяется в момент выплаты, а не в самом
// RecipeSO, чтобы не мутировать общий на всех ассет).
//
// Синергетический набор (v6): эффекты копятся как МОДИФИКАТОРЫ в UpgradeManager
// (rewardBonus, cookSpeedMultiplier и т.д.), а другие системы читают их через
// геттеры. Синергии между картами не запрограммированы — они возникают сами
// из стека модификаторов (как в PlateUp).
public enum UpgradeEffectType
{
    MoveSpeed,
    InteractDistance,
    AngryCustomerTolerance,
    UnstableMagic,
    PenaltyReduction,     // Мягкая рука — снижает штраф за недовольного клиента
    BonusGold,            // Задаток покровителя — разовая прибавка золота при взятии карты
    SlowerQuotaGrowth,    // Щедрый день — снижает прирост дневной нормы групп
    DarkDeal,             // Тёмная сделка — цена рецептов выше (value), терпимость ниже (secondaryValue)
    BiggerRarerGroups,    // Большие компании (старая) — baseMaxGroupSize+, baseDailyGroupTarget-
    RushHour,             // Час пик — baseSpawnInterval- (value), baseMaxCustomers- (secondaryValue)

    // === Синергетический набор (v6) ===
    GroupSizeUp,       // Большие компании — группы +value клиент(а), без минусов
    BigPortions,       // Большие порции — группе нужно +value блюдо, награда +secondaryValue
    SameDishChance,    // Общий заказ — шанс value, что гость скопирует заказ соседа по столу
    FastFire,          // Быстрый огонь — котёл быстрее на value, но блюдо горит быстрее на secondaryValue
    HurriedGuests,     // Спешащие гости — терпение -value, награда +secondaryValue
    AlchemyChaos,      // Алхимический хаос — один ингредиент случайного рецепта меняется каждый день
    UnstableCauldron,  // Нестабильный котёл — +value перемешиваний, блюда из котла дороже на secondaryValue
}

[CreateAssetMenu]
public class UpgradeCardSO : ScriptableObject
{
    public string cardName;
    [TextArea] public string description;
    public UpgradeEffectType effectType;
    public float value;
    [Tooltip("Нужно не всем эффектам — используется UnstableMagic, DarkDeal и синергетическими картами (BigPortions, FastFire, HurriedGuests, UnstableCauldron)")]
    public float secondaryValue;

    [Header("UI карточек")]
    [Tooltip("Иконка для UI карточек. Может быть пустой — тогда UI скроет слот")]
    public Sprite icon;

    // ============================================================================
    // ★ Шаг 3 (метапрогрессия): условие открытия карты.
    //
    // По умолчанию None — карта доступна с первого забега (старый контент работает
    // как раньше, ничего не сломано). Чтобы карта «открывалась» по ходу метапрогресса,
    // выберите условие и порог в инспекторе: например, для карты «Большие порции»
    // поставить unlockCondition = DeliveriesTotal, unlockThreshold = 25 — её не
    // предложат в черновике, пока игрок не подаст 25 блюд за все забеги.
    //
    // Регистрацию делает UpgradeManager.Awake — пробегает весь каталог карт и
    // вызывает MetaProgress.RegisterUnlockable(Card, GetCardId(), cardName,
    // unlockCondition, unlockThreshold, unlockChallengeId). С этого момента
    // MetaProgress.IsUnlocked знает про карту, а условие None/порог 0 или уже
    // выполненное условие означает «открыта».
    //
    // Фильтр пула черновика: UpgradeManager.OfferDraft пропускает только открытые
    // карты — закрытые в предложение не попадают, пока условие не выполнится.
    // Первый раз когда условие выполнится, стреляет MetaProgress.OnUnlocked —
    // UnlockToastUI показывает тост «Новое открытие: <cardName>».
    //
    // Для условия ChallengeCompleted в unlockChallengeId пишется id челленджа
    // (шаг 5); пока челленджей нет, это поле оставляется пустым.
    // ============================================================================

    [Header("★ Шаг 3: Открытие карты")]
    [Tooltip("Условие открытия. None = открыта с самого начала (старый контент).")]
    public UnlockConditionType unlockCondition = UnlockConditionType.None;
    [Tooltip("Порог условия. Например, для DaysSurvived = 5 карта откроется после 5 завершённых дней за все забеги.")]
    public int unlockThreshold = 0;
    [Tooltip("Только для условия ChallengeCompleted — id ковен-челленджа, прохождение которого открывает карту. Шаг 5.")]
    public string unlockChallengeId;

    /// <summary>
    /// Канонический идентификатор карты в реестре MetaProgress. cardName — человекочитаемое
    /// имя (то же, что и в сейве забега для ownedUpgradeCardNames); если оно пустое,
    /// берётся имя ассета. Важно использовать ОДИН тот же id и в реестре открытий,
    /// и в фильтре пула черновика, и в GrimoireCollectionUI — иначе они не сойдутся.
    /// </summary>
    public string GetCardId()
    {
        return !string.IsNullOrEmpty(cardName) ? cardName : name;
    }

    /// <summary>
    /// Каноническая сводка механики карты для UI. Строится из тех же значений,
    /// которые читает UpgradeManager.ApplyEffect() — тултип не разойдётся с эффектом.
    ///
    /// ВАЖНО: строка DarkDeal написана под Патч 2 (DecreaseAngryCustomerTolerance).
    /// Пока Патч 2 не применён, фактический эффект противоположен тексту.
    /// </summary>
    public string GetEffectSummary()
    {
        switch (effectType)
        {
            case UpgradeEffectType.MoveSpeed:
                return $"Скорость движения +{value:0.#}";

            case UpgradeEffectType.InteractDistance:
                return $"Дистанция взаимодействия +{value:0.#}";

            case UpgradeEffectType.AngryCustomerTolerance:
                return $"Лимит недовольных клиентов +{value:0}";

            case UpgradeEffectType.UnstableMagic:
                return $"Скорость резки +{value * 100f:0}%, шанс порчи блюда +{secondaryValue * 100f:0}%";

            case UpgradeEffectType.PenaltyReduction:
                return $"Штраф за недовольного клиента -{value:0}g";

            case UpgradeEffectType.BonusGold:
                return $"Золото сейчас +{value:0}g";

            case UpgradeEffectType.SlowerQuotaGrowth:
                return $"Прирост дневной нормы -{value:0}";

            case UpgradeEffectType.DarkDeal:
                return $"Цены рецептов +{value * 100f:0}%, лимит недовольных -{secondaryValue:0}";

            case UpgradeEffectType.BiggerRarerGroups:
                return $"Макс. размер группы +{value:0}, дневная норма -{secondaryValue:0}";

            case UpgradeEffectType.RushHour:
                return $"Интервал спавна -{value:0.#}с, макс. клиентов -{secondaryValue:0}";

            // === Синергетический набор (v6) ===

            case UpgradeEffectType.GroupSizeUp:
                return $"Группы гостей: +{value:0} клиент(а) к максимуму";

            case UpgradeEffectType.BigPortions:
                return $"Каждой группе нужно +{value:0} блюдо, награда за заказ +{secondaryValue * 100f:0}%";

            case UpgradeEffectType.SameDishChance:
                return $"Гость копирует заказ соседа по столу с шансом {value * 100f:0}%";

            case UpgradeEffectType.FastFire:
                return $"Котёл готовит быстрее на {value * 100f:0}%, но блюдо горит быстрее на {secondaryValue * 100f:0}%";

            case UpgradeEffectType.HurriedGuests:
                return $"Терпение гостей -{value * 100f:0}%, награда за заказ +{secondaryValue * 100f:0}%";

            case UpgradeEffectType.AlchemyChaos:
                return "Каждый день один ингредиент случайного рецепта меняется на другой";

            case UpgradeEffectType.UnstableCauldron:
                return $"Котёл требует +{value:0} перемешиваний, но блюда из котла дороже на {secondaryValue * 100f:0}%";

            default:
                return string.Empty;
        }
    }

    /// <summary>
    /// ★ Шаг 3: человекочитаемое описание условия открытия — для коллекции гримуара.
    /// Текст строится из типа условия и порога, поэтому всегда совпадает с реальным
    /// условием в MetaProgress (нет отдельного поля-описания, которое можно забыть
    /// обновить при правке порога). Для ChallengeCompleted подставляется id челленджа.
    /// </summary>
    public string GetUnlockDescription()
    {
        switch (unlockCondition)
        {
            case UnlockConditionType.None:
                return "Открыто с самого начала";

            case UnlockConditionType.DaysSurvived:
                return $"Завершите {unlockThreshold} дн. за все забеги";

            case UnlockConditionType.BestDayReached:
                return $"Достигните {unlockThreshold}-го дня забега";

            case UnlockConditionType.DeliveriesTotal:
                return $"Подайте {unlockThreshold} блюд за все забеги";

            case UnlockConditionType.PotionsServed:
                return $"Подайте {unlockThreshold} зелий за все забеги";

            case UnlockConditionType.GoldInSingleDay:
                return $"Заработайте {unlockThreshold} золота за один день";

            case UnlockConditionType.GoldEarnedTotal:
                return $"Заработайте {unlockThreshold} золота всего";

            case UnlockConditionType.PerfectDays:
                return $"Пройдите {unlockThreshold} дн. без единого провала";

            case UnlockConditionType.Victories:
                return $"Победите {unlockThreshold} раз";

            case UnlockConditionType.EndlessDayReached:
                return $"Достигните {unlockThreshold}-го дня Бесконечной ночи";

            case UnlockConditionType.ChallengeCompleted:
                return !string.IsNullOrEmpty(unlockChallengeId)
                    ? $"Пройдите ковен-челлендж «{unlockChallengeId}»"
                    : "Пройдите ковен-челлендж";

            default:
                return "Открыто с самого начала";
        }
    }
}
