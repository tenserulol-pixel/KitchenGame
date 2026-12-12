using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Описание одного товара в магазине ведьмовской лавки.
///
/// Каждый .asset — это либо стол-алтарь (клиенты придут и сядут), либо станция-алтарь
/// (игрок готовит на ней зелья), либо контейнер-ларец (выдаёт ингредиенты по E),
/// либо декор/улучшение. Префаб указывает, какой именно BaseCounter создать при покупке.
///
/// ВАЖНО: для апгрейдов (category == Upgrade) prefab может быть null — тогда эффект
/// применяется через applyUpgradeMethod, без спавна нового объекта. Это позволяет
/// продавать "улучшить плиту" без создания второй плиты.
/// </summary>
[CreateAssetMenu(fileName = "ShopItem_", menuName = "KitchenGame/Shop Item")]
public class ShopItemSO : ScriptableObject
{
    [Header("Идентификация")]
    [Tooltip("Уникальный идентификатор. Используется в SaveManager для сериализации купленных предметов.")]
    public string itemId;

    [Tooltip("Отображаемое в UI название. Например, 'Малый алтарь' или 'Ларец трав'")]
    public string displayName;

    [Tooltip("Описание для карточки товара. 1-2 предложения, что делает и зачем нужно")]
    [TextArea] public string description;

    [Tooltip("Иконка для UI. Спрайт, который видит игрок в карточке товара. Например, силуэт котла или банки")]
    public Sprite icon;

    [Header("Категория")]
    public ShopItemCategory category;

    [Header("Префаб")]
    [Tooltip("Префаб BaseCounter, который заспавнится при покупке. Для апгрейдов — может быть null")]
    public BaseCounter prefab;

    [Header("Экономика")]
    [Tooltip("Сколько золота стоит этот товар")]
    public int cost;

    [Tooltip("С какого дня этот товар доступен в магазине. 1 = с первого дня. Если 3 — игрок увидит его только с 3-го дня")]
    public int availableFromDay = 1;

    [Tooltip("Сколько всего таких предметов можно купить за всю игру. 0 = без лимита. Например, легендарные предметы — 1 шт., обычные столы — без лимта")]
    public int maxPurchaseCount = 0;

    [Header("Апгрейд (опционально)")]
    [Tooltip("Для категории Upgrade — какой метод вызвать на уже существующем объекте. Для остальных категорий — пустая строка")]
    public UpgradeEffect upgradeEffect = UpgradeEffect.None;

    // ============================================================================
    // ★ Шаг 4 (метапрогрессия): условие открытия товара.
    //
    // По умолчанию None — товар продаётся с первого забега (старый контент работает
    // как раньше). Чтобы товар «открывался» по ходу метапрогресса, выберите условие
    // и порог в инспекторе: например, для легендарного котла поставить
    // unlockCondition = Victories, unlockThreshold = 1 — он исчезнет из лавки,
    // пока игрок не победит хотя бы раз.
    //
    // Регистрацию делает ShopManager.Awake — пробегает весь каталог и зовёт
    // MetaProgress.RegisterUnlockable(ShopItem, GetUnlockId(), ...). Id — itemId,
    // тот же, что использует сейв забега для счётчика покупок.
    //
    // Фильтр витрины: ShopManager.IsItemAvailable возвращает false для закрытых
    // товаров → TryBuyItem отклоняет покупку, а карточка в лавке затемняется и
    // показывает «Откроется: …» с прогрессом. Товар остаётся ВИДИМЫМ (затемнение,
    // а не сокрытие) — игрок видит, к чему стремиться. Товар, открывшийся посреди
    // дня, появится в лавке при следующем открытии магазина (карточки строятся
    // заново на каждое открытие).
    // ============================================================================

    [Header("★ Шаг 4: Открытие товара")]
    [Tooltip("Условие открытия. None = товар продаётся с самого начала (старый контент).")]
    public UnlockConditionType unlockCondition = UnlockConditionType.None;
    [Tooltip("Порог условия. Например, для Victories = 1 товар откроется после первой победы.")]
    public int unlockThreshold = 0;
    [Tooltip("Только для условия ChallengeCompleted — id ковен-челленджа, прохождение которого открывает товар. Шаг 5.")]
    public string unlockChallengeId;

    /// <summary>
    /// Канонический идентификатор товара в реестре MetaProgress. itemId — тот же
    /// ключ, по которому сейв забега хранит счётчик покупок; если он пуст,
    /// берётся имя ассета. Важно использовать ОДИН тот же id и в реестре открытий
    /// (ShopManager.Awake), и в проверке IsItemAvailable — иначе они не сойдутся.
    /// </summary>
    public string GetUnlockId()
    {
        return !string.IsNullOrEmpty(itemId) ? itemId : name;
    }

    /// <summary>
    /// ★ Шаг 4: человекочитаемое описание условия открытия — для карточки лавки.
    /// Текст строит общий UnlockConditionText.Describe (один словарь на все SO).
    /// </summary>
    public string GetUnlockDescription()
    {
        return UnlockConditionText.Describe(unlockCondition, unlockThreshold, unlockChallengeId);
    }

    /// <summary>
    /// Проверяет, доступен ли товар для покупки в данный момент.
    /// </summary>
    public bool IsAvailableOnDay(int currentDay, int alreadyPurchasedCount)
    {
        if (currentDay < availableFromDay) return false;
        if (maxPurchaseCount > 0 && alreadyPurchasedCount >= maxPurchaseCount) return false;
        return true;
    }
}

/// <summary>
/// Типы апгрейдов для категории Upgrade. Каждый соответствует методу на соответствующем Counter'е.
/// ShopManager.ApplyUpgradeEffect() по этому enum решает, что вызывать.
/// </summary>
public enum UpgradeEffect
{
    None,                 // Не апгрейд, а обычный товар
    RunicMortar,          // CuttingCounter.UpgradeToRunic() — быстрее перемалывает
    EternalFire,          // StoveCounter.UpgradeToEternalFire() — быстрее варит
    PurifyingWater,      // SinkCounter.UpgradeToPurifyingWater() — быстрее моет
    SelfRefilling,        // PlatesCounter.UpgradeToSelfRefilling() — больше тарелок в стопке
    Apprentice,          // будущая фича — помощник-ученик
    BookshelfKnowledge,  // будущая фича — открывает редкие рецепты
}
