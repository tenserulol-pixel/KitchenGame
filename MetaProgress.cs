using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================
// ★ Шаг 1 (метапрогрессия) — ВТОРОЙ, НЕСТИРАЕМЫЙ сейв.
//
// Зачем отдельный класс от SaveManager: сейв забега (kitchen_game_save_v1)
// стирается в GameLoopManager.TriggerGameOver — это правильно, игрок не должен
// «Продолжить» после поражения. Но метапрогрессия (открытые карты/рецепты/
// челленджи + накопительная статистика) обязана пережить смерть. Поэтому она
// живёт в отдельном ключе PlayerPrefs (witch_meta_v1) и НИКОГДА не чистится
// GameLoopManager-ом. Единственный способ её стереть — явный Wipe() (отладка).
//
// Почему static, а не MonoBehaviour: мета-прогресс — чистые данные без сценных
// ссылок. Прецедент в проекте уже есть: RecipeChaos — статический класс с
// состоянием на день. Тот же приём: MetaProgress лениво грузится при первом
// обращении (EnsureLoaded в каждом мутаторе) и не требует префаба в BootStrapper
// ни DontDestroyOnLoad — переживает любую загрузку сцены.
//
// Статистика копится хуками в DeliveryManager (успешные подачи) и
// GameLoopManager (старт/завершение дня, конец забега). Каждый мутатор:
//   EnsureLoaded → изменить число → проверить вехи и открытия → Save.
//
// ВЕХИ (OnMilestone) — встроенные «ачивки» шага 1, видны сразу, без SO:
// первая подача, 10 подач, первое зелье, первый чистый день, день 5, день 10,
// первая победа. Тот же тост (UnlockToastUI), что и для настоящих открытий.
//
// ОТКРЫТИЯ (OnUnlocked) — шаг 1 НЕ регистрирует ни одной записи (SO ещё без
// полей unlockCondition), поэтому событие пока не стреляет. Шаги 3-5 добавят
// поля на SO и зарегистрируют их через RegisterUnlockable — тост заработает
// автоматически, ничего в MetaProgress менять не придётся.
// ============================================================================

public static class MetaProgress
{
    private const string SAVE_KEY = "witch_meta_v1";

    // ===== События =====

    /// Настоящее открытие контента (карта/рецепт/товар/скин/челлендж).
    /// Стреляет, когда условие SO впервые выполнено. UnlockToastUI показывает
    /// «Новое открытие — {displayName}». В шаге 1 не стреляет (реестр пуст).
    public static event Action<UnlockInfo> OnUnlocked;

    /// Веха — встроенная ачивка шага 1. Стреляет при переходе статистики через
    /// порог (например, deliveriesTotal 0→1 = «Первая подача»).
    public static event Action<MilestoneInfo> OnMilestone;

    public struct UnlockInfo
    {
        public UnlockCategory category;
        public string id;
        public string displayName;
    }

    public struct MilestoneInfo
    {
        public string title;
        public string description;
    }

    // ===== Сохраняемое состояние =====

    [Serializable]
    public class MetaStatsData
    {
        public int daysSurvivedTotal;   // завершённые дни за все забеги
        public int bestDayReached;      // самый дальний достигнутый день
        public int deliveriesTotal;     // все успешные подачи
        public int potionsServedTotal;  // подачи needsPlate == false (зелья)
        public int goldEarnedTotal;     // всего заработано за все забеги
        public int bestGoldInDay;       // рекорд золота за один день
        public int perfectDaysTotal;    // дней без единого провала
        public int victories;           // побед (завершённый день 15) — шаг 2
        public int bestEndlessDay;      // рекорд Бесконечной ночи — шаг 2
        public int totalRuns;           // всего сыграно забегов
    }

    [Serializable]
    public class GameMetaSaveData
    {
        public int schemaVersion = 1;
        public MetaStatsData stats = new MetaStatsData();

        // Явно открытые id по категориям. Условие None не пишет сюда — открыто
        // «по умолчанию» и так (см. IsUnlocked). Списки нужны, чтобы открытые
        // однажды записи не «закрывались» обратно и чтобы UI коллекции (шаг 3-5)
        // мог быстро сказать «открыто / закрыто» без переоценки условия.
        public List<string> unlockedCards = new List<string>();
        public List<string> unlockedRecipes = new List<string>();
        public List<string> unlockedShopItems = new List<string>();
        public List<string> unlockedFloorSkins = new List<string>();
        public List<string> unlockedChallenges = new List<string>();

        // Пройденные ковен-челленджи (для условия ChallengeCompleted) — шаг 5.
        public List<string> completedChallenges = new List<string>();

        public bool hasWonOnce;         // первая победа открывает Бесконечную ночь (шаг 2)
    }

    // Реестр открываемых записей (шаги 3-5). Ключ: (int)category|id.
    private class UnlockableEntry
    {
        public UnlockCategory category;
        public string id;
        public string displayName;
        public UnlockConditionType condition;
        public int threshold;
        public string param; // challengeId для условия ChallengeCompleted
    }

    private static GameMetaSaveData data;
    private static bool loaded;
    private static readonly Dictionary<string, UnlockableEntry> registry = new Dictionary<string, UnlockableEntry>();

    // ===== Загрузка / сохранение =====

    private static void EnsureLoaded()
    {
        if (loaded) return;
        Load();
    }

    public static void Load()
    {
        if (loaded) return;

        string json = PlayerPrefs.GetString(SAVE_KEY, "");
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                data = JsonUtility.FromJson<GameMetaSaveData>(json);
                if (data == null) data = new GameMetaSaveData();
                if (data.stats == null) data.stats = new MetaStatsData();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MetaProgress] Сейв повреждён («{e.Message}»), начинаем с чистой меты.");
                data = new GameMetaSaveData();
            }
        }
        else
        {
            data = new GameMetaSaveData();
        }

        // Подстраховка: пустые списки могут прийти из старого/битого сейва.
        if (data.unlockedCards == null) data.unlockedCards = new List<string>();
        if (data.unlockedRecipes == null) data.unlockedRecipes = new List<string>();
        if (data.unlockedShopItems == null) data.unlockedShopItems = new List<string>();
        if (data.unlockedFloorSkins == null) data.unlockedFloorSkins = new List<string>();
        if (data.unlockedChallenges == null) data.unlockedChallenges = new List<string>();
        if (data.completedChallenges == null) data.completedChallenges = new List<string>();

        loaded = true;
        Debug.Log($"[MetaProgress] Загружено: дней завершено {data.stats.daysSurvivedTotal}, подач {data.stats.deliveriesTotal}, забегов {data.stats.totalRuns}.");
    }

    public static void Save()
    {
        if (data == null) return;
        PlayerPrefs.SetString(SAVE_KEY, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    /// Полный сброс мета-прогрессии — только для отладки (меню «Сбросить коллекцию»
    /// в будущем, или вызов из контекстного меню инспектора). Сейв забега не трогает.
    public static void Wipe()
    {
        PlayerPrefs.DeleteKey(SAVE_KEY);
        PlayerPrefs.Save();
        data = new GameMetaSaveData();
        loaded = true;
        Debug.Log("[MetaProgress] Мета-прогресс полностью стёрт.");
    }

    // ===== Мутаторы статистики (хуки из геймплея) =====

    /// Успешная подача блюда. isPotion = рецепт.needsPlate == false (зелья).
    /// Хук в DeliveryManager.TryDeliverRecipeToTable и TryDeliverLooseItemToTable.
    public static void AddDelivery(bool isPotion)
    {
        EnsureLoaded();

        int oldDeliveries = data.stats.deliveriesTotal;
        int oldPotions = data.stats.potionsServedTotal;

        data.stats.deliveriesTotal++;
        if (isPotion) data.stats.potionsServedTotal++;

        CheckMilestone(oldDeliveries, data.stats.deliveriesTotal, 1, "Первая подача!", "Подано первое блюдо.");
        CheckMilestone(oldDeliveries, data.stats.deliveriesTotal, 10, "Десять подач", "10 успешных подач за все забеги.");
        CheckMilestone(oldDeliveries, data.stats.deliveriesTotal, 50, "Полсотни подач", "50 успешных подач.");
        CheckMilestone(oldPotions, data.stats.potionsServedTotal, 1, "Первое зелье", "Подано первое зелье (без тарелки).");
        CheckMilestone(oldPotions, data.stats.potionsServedTotal, 15, "Травница", "Подано 15 зелий.");

        CheckUnlocks();
        Save();

        Debug.Log($"[MetaProgress] +подача (всего {data.stats.deliveriesTotal}, зелий {data.stats.potionsServedTotal}).");
    }

    /// День начал играть (переход CountdownToStart → GamePlaying).
    /// Обновляет «самый дальний достигнутый день» — включая день, на котором игрок
    /// потом умрёт (FinishActiveDay для него не отработает). Хук в GameLoopManager.Update.
    public static void OnDayStarted(int day)
    {
        EnsureLoaded();
        if (day <= data.stats.bestDayReached) return;

        int old = data.stats.bestDayReached;
        data.stats.bestDayReached = day;

        CheckMilestone(old, day, 5, "Пятый день", "Достигнут 5-й день забега.");
        CheckMilestone(old, day, 10, "Десятый день", "Достигнут 10-й день забега.");

        CheckUnlocks();
        Save();
    }

    /// День завершён (FinishActiveDay). finishedDay — день, который ИМЕННО завершён
    /// (currentDay до инкремента). goldToday/deliveriesToday/failedToday — итоги дня.
    /// Хук в GameLoopManager.FinishActiveDay.
    public static void OnDayCompleted(int finishedDay, int goldToday, int deliveriesToday, int failedToday)
    {
        EnsureLoaded();

        int goldBefore = data.stats.goldEarnedTotal;

        data.stats.daysSurvivedTotal++;
        if (goldToday > 0) data.stats.goldEarnedTotal += goldToday;
        if (goldToday > data.stats.bestGoldInDay) data.stats.bestGoldInDay = goldToday;

        bool perfect = (failedToday == 0 && deliveriesToday >= 1);
        if (perfect)
        {
            int old = data.stats.perfectDaysTotal;
            data.stats.perfectDaysTotal++;
            CheckMilestone(old, data.stats.perfectDaysTotal, 1, "Чистый день", "Первый день без единого провала.");
            CheckMilestone(old, data.stats.perfectDaysTotal, 3, "Безупречная репутация", "3 чистых дня за все забеги.");
        }

        CheckMilestone(goldBefore, data.stats.goldEarnedTotal, 500, "Сундучок", "Всего заработано 500 золота.");

        CheckUnlocks();
        Save();

        Debug.Log($"[MetaProgress] День {finishedDay} завершён (всего дней: {data.stats.daysSurvivedTotal}, всего золота: {data.stats.goldEarnedTotal}).");
    }

    /// Забег окончен — поражение или победа (шаг 2). partialGoldToday — золото
    /// незавершённого дня смерти (FinishActiveDay для него не звали, поэтому
    /// учитываем здесь, чтобы оно не потерялось из «всего заработано»).
    /// Мета-сейв НЕ стирается — только сейв забега (в GameLoopManager.TriggerGameOver).
    /// Хук в GameLoopManager.TriggerGameOver (victory: false) и в победу (шаг 2, victory: true).
    public static void OnRunEnded(bool victory, int partialGoldToday)
    {
        EnsureLoaded();

        data.stats.totalRuns++;

        if (partialGoldToday > 0)
        {
            data.stats.goldEarnedTotal += partialGoldToday;
            if (partialGoldToday > data.stats.bestGoldInDay) data.stats.bestGoldInDay = partialGoldToday;
        }

        if (victory)
        {
            int old = data.stats.victories;
            data.stats.victories++;
            if (!data.hasWonOnce)
            {
                data.hasWonOnce = true;
                FireMilestone("Первая победа!", "Завершён первый забег — открыт режим «Бесконечная ночь».");
            }
            CheckMilestone(old, data.stats.victories, 1, "Победа!", "Первая победа (день 15).");
        }

        CheckUnlocks();
        Save();

        Debug.Log($"[MetaProgress] Забег окончен (victory={victory}). Всего забегов: {data.stats.totalRuns}, побед: {data.stats.victories}.");
    }

    /// Бесконечная ночь: обновление рекорда достигнутого дня (шаг 2).
    public static void OnEndlessDayReached(int endlessDay)
    {
        EnsureLoaded();
        if (endlessDay <= data.stats.bestEndlessDay) return;
        data.stats.bestEndlessDay = endlessDay;
        CheckUnlocks();
        Save();
    }

    /// Ковен-челлендж пройден (шаг 5). Добавляет challengeId в completedChallenges
    /// и перепроверяет открытия — условие ChallengeCompleted других записей может
    /// зависеть именно от этого челленджа (unlockParam == challengeId).
    public static void OnChallengeCompleted(string challengeId)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(challengeId)) return;
        if (data.completedChallenges.Contains(challengeId)) return;

        data.completedChallenges.Add(challengeId);
        CheckUnlocks();
        Save();

        Debug.Log($"[MetaProgress] Челлендж «{challengeId}» пройден.");
    }

    // ===== Реестр открываемых записей (шаги 3-5) =====

    /// Регистрирует, что контент (category, id) открывается условием condition
    /// с порогом threshold (и параметром param для ChallengeCompleted). Вызывают
    /// каталоги/сами SO при старте сцены. Повторная регистрация того же id просто
    /// перезаписывает запись — безопасно.
    /// Если условие УЖЕ выполнено (статистика накоплена раньше регистрации) —
    /// помечаем открытым сразу, без тоста (не первый раз видит игрок это открытие).
    public static void RegisterUnlockable(UnlockCategory category, string id, string displayName,
                                          UnlockConditionType condition, int threshold, string param = null)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(id)) return;

        string key = RegistryKey(category, id);
        var entry = new UnlockableEntry
        {
            category = category,
            id = id,
            displayName = displayName,
            condition = condition,
            threshold = threshold,
            param = param
        };
        registry[key] = entry;

        if (!IsInUnlockedList(category, id) && IsConditionMet(entry))
        {
            AddToUnlockedList(category, id);
        }
    }

    /// Открыт ли контент. True если: явно в списке открытого, ИЛИ условие None,
    /// ИЛИ записи о нём нет в реестре (по умолчанию всё открыто — так старый
    /// контент без полей unlockCondition работает как раньше).
    public static bool IsUnlocked(UnlockCategory category, string id)
    {
        EnsureLoaded();
        if (IsInUnlockedList(category, id)) return true;

        string key = RegistryKey(category, id);
        if (!registry.TryGetValue(key, out UnlockableEntry entry)) return true; // нет записи = открыто
        return IsConditionMet(entry);
    }

    /// Текущее значение статистики под условие — для UI «прогресс 7/20» (шаги 3-5).
    public static int GetStatForCondition(UnlockConditionType type)
    {
        EnsureLoaded();
        switch (type)
        {
            case UnlockConditionType.DaysSurvived: return data.stats.daysSurvivedTotal;
            case UnlockConditionType.BestDayReached: return data.stats.bestDayReached;
            case UnlockConditionType.DeliveriesTotal: return data.stats.deliveriesTotal;
            case UnlockConditionType.PotionsServed: return data.stats.potionsServedTotal;
            case UnlockConditionType.GoldInSingleDay: return data.stats.bestGoldInDay;
            case UnlockConditionType.GoldEarnedTotal: return data.stats.goldEarnedTotal;
            case UnlockConditionType.PerfectDays: return data.stats.perfectDaysTotal;
            case UnlockConditionType.Victories: return data.stats.victories;
            case UnlockConditionType.EndlessDayReached: return data.stats.bestEndlessDay;
            default: return 0;
        }
    }

    /// Пройден ли ковен-челлендж (для UI карточек челленджей — шаг 5).
    public static bool IsChallengeCompleted(string challengeId)
    {
        EnsureLoaded();
        return !string.IsNullOrEmpty(challengeId) && data.completedChallenges.Contains(challengeId);
    }

    // ===== Геттеры для UI =====

    public static MetaStatsData GetStats() { EnsureLoaded(); return data.stats; }
    public static bool HasWonOnce() { EnsureLoaded(); return data.hasWonOnce; }
    public static int GetBestEndlessDay() { EnsureLoaded(); return data.stats.bestEndlessDay; }

    /// Сводка для отладки. UnlockToastUI печатает её в консоль по F8.
    public static string GetDebugSummary()
    {
        EnsureLoaded();
        MetaStatsData s = data.stats;
        return $"[Meta] дней завершено: {s.daysSurvivedTotal} | лучший день: {s.bestDayReached} | " +
               $"подач: {s.deliveriesTotal} (зелий {s.potionsServedTotal}) | " +
               $"чистых дней: {s.perfectDaysTotal} | всего золота: {s.goldEarnedTotal} (рекорд за день: {s.bestGoldInDay}) | " +
               $"забегов: {s.totalRuns} | побед: {s.victories} (hasWonOnce={data.hasWonOnce}) | " +
               $"беск. ночь рекорд: {s.bestEndlessDay}";
    }

    // ===== Внутреннее =====

    private static bool IsConditionMet(UnlockableEntry e)
    {
        switch (e.condition)
        {
            case UnlockConditionType.None: return true;
            case UnlockConditionType.DaysSurvived: return data.stats.daysSurvivedTotal >= e.threshold;
            case UnlockConditionType.BestDayReached: return data.stats.bestDayReached >= e.threshold;
            case UnlockConditionType.DeliveriesTotal: return data.stats.deliveriesTotal >= e.threshold;
            case UnlockConditionType.PotionsServed: return data.stats.potionsServedTotal >= e.threshold;
            case UnlockConditionType.GoldInSingleDay: return data.stats.bestGoldInDay >= e.threshold;
            case UnlockConditionType.GoldEarnedTotal: return data.stats.goldEarnedTotal >= e.threshold;
            case UnlockConditionType.PerfectDays: return data.stats.perfectDaysTotal >= e.threshold;
            case UnlockConditionType.Victories: return data.stats.victories >= e.threshold;
            case UnlockConditionType.EndlessDayReached: return data.stats.bestEndlessDay >= e.threshold;
            case UnlockConditionType.ChallengeCompleted:
                return !string.IsNullOrEmpty(e.param) && data.completedChallenges.Contains(e.param);
            default: return true;
        }
    }

    /// После любого изменения статистики — перепроверяем все зарегистрированные,
    /// ещё не открытые записи. Первое выполнение условия = открытие + тост.
    private static void CheckUnlocks()
    {
        if (registry.Count == 0) return;
        foreach (KeyValuePair<string, UnlockableEntry> kvp in registry)
        {
            UnlockableEntry e = kvp.Value;
            if (IsInUnlockedList(e.category, e.id)) continue;
            if (IsConditionMet(e))
            {
                AddToUnlockedList(e.category, e.id);
                FireUnlock(e);
            }
        }
    }

    private static void AddToUnlockedList(UnlockCategory cat, string id)
    {
        switch (cat)
        {
            case UnlockCategory.Card: if (!data.unlockedCards.Contains(id)) data.unlockedCards.Add(id); break;
            case UnlockCategory.Recipe: if (!data.unlockedRecipes.Contains(id)) data.unlockedRecipes.Add(id); break;
            case UnlockCategory.ShopItem: if (!data.unlockedShopItems.Contains(id)) data.unlockedShopItems.Add(id); break;
            case UnlockCategory.FloorSkin: if (!data.unlockedFloorSkins.Contains(id)) data.unlockedFloorSkins.Add(id); break;
            case UnlockCategory.Challenge: if (!data.unlockedChallenges.Contains(id)) data.unlockedChallenges.Add(id); break;
        }
    }

    private static bool IsInUnlockedList(UnlockCategory cat, string id)
    {
        switch (cat)
        {
            case UnlockCategory.Card: return data.unlockedCards.Contains(id);
            case UnlockCategory.Recipe: return data.unlockedRecipes.Contains(id);
            case UnlockCategory.ShopItem: return data.unlockedShopItems.Contains(id);
            case UnlockCategory.FloorSkin: return data.unlockedFloorSkins.Contains(id);
            case UnlockCategory.Challenge: return data.unlockedChallenges.Contains(id);
            default: return false;
        }
    }

    private static void FireUnlock(UnlockableEntry e)
    {
        Debug.Log($"[MetaProgress] ОТКРЫТО: {e.category} «{e.displayName}» ({e.id}).");
        OnUnlocked?.Invoke(new UnlockInfo { category = e.category, id = e.id, displayName = e.displayName });
    }

    /// Стреляет вехой, если значение пересекло порог снизу (старое < порога, новое >=).
    private static void CheckMilestone(int oldValue, int newValue, int threshold, string title, string description)
    {
        if (oldValue < threshold && newValue >= threshold)
        {
            FireMilestone(title, description);
        }
    }

    private static void FireMilestone(string title, string description)
    {
        Debug.Log($"[MetaProgress] ВЕХА: {title} — {description}");
        OnMilestone?.Invoke(new MilestoneInfo { title = title, description = description });
    }

    private static string RegistryKey(UnlockCategory cat, string id) => ((int)cat) + "|" + id;
}
