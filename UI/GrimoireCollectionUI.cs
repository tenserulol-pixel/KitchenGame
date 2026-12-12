using System.Collections.Generic;
using UnityEngine;
using TMPro;

// ============================================================================
// ★ Шаг 3 (метапрогрессия): коллекция гримуара в главном меню.
//
// Показывает ВСЕ карты каталога (cardCatalog — тот же ассет UpgradeCardListSO,
// что назначен UpgradeManager-у в GameScene), разбитые по статусу:
//   • Открыто  — зелёный заголовок + сводка эффекта. Карта доступна в черновике.
//   • Закрыто  — серый заголовок + условие открытия + прогресс «3 / 25».
//                Когда условие выполнится — карта «приедет» в черновик тостом
//                OnUnlocked (в GameScene) и здесь загорится зелёным.
//
// ★ Шаг 4 (метапрогрессия): секция «Блюда».
// Если в поле Recipe Catalog назначен тот же RecipeListSO, что у префаба клиента,
// под картами появляется вторая секция: открытые рецепты — с составом и ценой
// («Лягушка + Мухомор → 40g»), закрытые — с условием открытия и прогрессом.
// Поле опциональное: пустое = гримуар показывает только карты (как в шаге 3).
// Тот же каталог рецептов регистрирует и CustomerAI.Awake в GameScene — реестр
// статический, обе регистрации безопасно сходятся.
//
// Прогресс в шапке: «Карты: 7 / 20» (и «Блюда: 3 / 12», если есть секция).
// Читается из MetaProgress.IsUnlocked по реестру, который ОН ЖЕ заполняет в
// Awake (см. ниже) — поэтому коллекция работает и из MainMenuScene, где
// UpgradeManager ещё не создан и реестр был бы пуст.
//
// Записи строятся КОДОМ при Show(): один GameObject + TextMeshProUGUI на карту,
// без префаба записи. Шрифт заимствуется у progressText — ему не нужен отдельный
// TMP_FontAsset в проекте. Parent (entriesParent) должен иметь Vertical Layout
// Group + Content Size Fitter (Vertical = Preferred) — тогда записи стекаются
// и панель растёт по содержимому (см. инструкцию к GrimoirePanel).
//
// Видимостью панели управляет MainMenuManager (как и Settings): он держит
// ссылку на этот компонент и зовёт Show()/Hide(). Escape тоже обрабатывается
// в MainMenuManager — там проверяется IsActive перед fallback на «выйти».
// ============================================================================

public class GrimoireCollectionUI : MonoBehaviour
{
    [Header("Каталог и контейнер")]
    [Tooltip("Тот же ассет UpgradeCardListSO, что назначен UpgradeManager в GameScene. По нему строится список записей.")]
    [SerializeField] private UpgradeCardListSO cardCatalog;
    [Tooltip("★ Шаг 4 (опционально): тот же RecipeListSO, что назначен префабу клиента (CustomerAI). Если назначен — в гримуаре появляется секция «Блюда»: открытые рецепты с составом и ценой, закрытые с условием и прогрессом. Оставь пустым, чтобы показывать только карты.")]
    [SerializeField] private RecipeListSO recipeCatalog;
    [Tooltip("Контейнер под записи. Должен иметь Vertical Layout Group + Content Size Fitter (Vertical Mode = Preferred).")]
    [SerializeField] private Transform entriesParent;

    [Header("Тексты")]
    [Tooltip("Текст прогресса «Карты: 7 / 20». Шрифт этого текста используется и для записей — progressText обязателен.")]
    [SerializeField] private TMP_Text progressText;
    [Tooltip("Заголовок панели — может быть пустым, тогда не обновляется.")]
    [SerializeField] private TMP_Text headerText;
    [Tooltip("Подсказка внизу — например «Esc / Назад — в меню». Может быть пустым.")]
    [SerializeField] private TMP_Text footerHintText;

    [Header("Цвета статусов (rich-text TMP)")]
    [SerializeField] private string openedColor = "#BFFF8F";   // салатовый — открыто
    [SerializeField] private string closedColor = "#888888";   // серый — закрыто
    [SerializeField] private string accentColor  = "#FFD9A0";  // тёплый акцент — сводка эффекта

    /// <summary>True, пока панель активна. MainMenuManager читает это для Escape.</summary>
    public bool IsActive => gameObject.activeInHierarchy;

    private void Awake()
    {
        // ★ Шаг 3: регистрируем каталог карт в реестре MetaProgress ТОТ ЖЕ способом,
        // что и UpgradeManager.Awake — но из MainMenuScene. Реестр статический,
        // переживает загрузку сцены, и IsUnlocked под коллекцией видит все карты
        // с их условиями, даже если игрок ещё ни разу не заходил в GameScene.
        // Повторная регистрация в GameScene (UpgradeManager.Awake) безопасна.
        RegisterCatalogInMeta();
    }

    private void RegisterCatalogInMeta()
    {
        // --- Карты (шаг 3) ---
        if (cardCatalog != null && cardCatalog.upgradeCardSOList != null)
        {
            int n = 0;
            foreach (UpgradeCardSO card in cardCatalog.upgradeCardSOList)
            {
                if (card == null) continue;
                string id = card.GetCardId();
                if (string.IsNullOrEmpty(id)) continue;

                MetaProgress.RegisterUnlockable(
                    UnlockCategory.Card,
                    id,
                    !string.IsNullOrEmpty(card.cardName) ? card.cardName : card.name,
                    card.unlockCondition,
                    card.unlockThreshold,
                    card.unlockChallengeId);
                n++;
            }
            Debug.Log($"[GrimoireCollectionUI] ★ Шаг 3: каталог карт зарегистрирован в реестре открытий ({n} шт.).");
        }

        // --- Рецепты (шаг 4) ---
        if (recipeCatalog != null && recipeCatalog.recipeSOList != null)
        {
            int n = 0;
            foreach (RecipeSO recipe in recipeCatalog.recipeSOList)
            {
                if (recipe == null) continue;
                string id = recipe.GetRecipeId();
                if (string.IsNullOrEmpty(id)) continue;

                MetaProgress.RegisterUnlockable(
                    UnlockCategory.Recipe,
                    id,
                    !string.IsNullOrEmpty(recipe.RecipeName) ? recipe.RecipeName : recipe.name,
                    recipe.unlockCondition,
                    recipe.unlockThreshold,
                    recipe.unlockChallengeId);
                n++;
            }
            Debug.Log($"[GrimoireCollectionUI] ★ Шаг 4: каталог рецептов зарегистрирован в реестре открытий ({n} шт.).");
        }
    }

    /// <summary>Показать панель и перестроить записи (статус мог измениться с прошлого открытия).</summary>
    public void Show()
    {
        gameObject.SetActive(true);
        RebuildEntries();
    }

    /// <summary>Скрыть панель. Записи не чистим — при следующем Show пересоберутся.</summary>
    public void Hide()
    {
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Полное перестроение записей. Вызывается из Show. Карт немного (~16),
    /// поэтому пересборка каждый раз дешевле, чем держать подписку на OnUnlocked.
    /// </summary>
    private void RebuildEntries()
    {
        if (cardCatalog == null || cardCatalog.upgradeCardSOList == null)
        {
            if (progressText != null) progressText.text = "Каталог карт не назначен.";
            return;
        }

        ClearEntries();

        bool hasRecipes = recipeCatalog != null && recipeCatalog.recipeSOList != null;

        // --- Секция карт ---
        // ★ Шаг 4: заголовок «Карты» печатаем только когда ниже будет ещё одна
        // секция — без рецептов гримуар выглядит в точности как в шаге 3.
        if (hasRecipes)
        {
            BuildSectionHeader("Карты");
        }

        int total = 0;
        int opened = 0;

        foreach (UpgradeCardSO card in cardCatalog.upgradeCardSOList)
        {
            if (card == null) continue;
            total++;

            string id = card.GetCardId();
            bool isOpened = MetaProgress.IsUnlocked(UnlockCategory.Card, id);

            if (isOpened) opened++;

            BuildEntry(card, id, isOpened);
        }

        // --- Секция блюд (шаг 4) ---
        int recipesTotal = 0;
        int recipesOpened = 0;

        if (hasRecipes)
        {
            BuildSectionHeader("Блюда");

            foreach (RecipeSO recipe in recipeCatalog.recipeSOList)
            {
                if (recipe == null) continue;
                recipesTotal++;

                string id = recipe.GetRecipeId();
                bool isOpened = MetaProgress.IsUnlocked(UnlockCategory.Recipe, id);

                if (isOpened) recipesOpened++;

                BuildRecipeEntry(recipe, id, isOpened);
            }
        }

        if (progressText != null)
        {
            if (hasRecipes)
            {
                progressText.text = $"Карты: <color={openedColor}>{opened}</color> / {total}" +
                                    $"\nБлюда: <color={openedColor}>{recipesOpened}</color> / {recipesTotal}";
            }
            else
            {
                progressText.text = $"Открыто: <color={openedColor}>{opened}</color> / {total}";
            }
        }

        if (headerText != null)
        {
            headerText.text = "Гримуар открытий";
        }

        if (footerHintText != null)
        {
            footerHintText.text = "Esc или «Назад» — в главное меню";
        }
    }

    private void ClearEntries()
    {
        if (entriesParent == null) return;
        for (int i = entriesParent.childCount - 1; i >= 0; i--)
        {
            Destroy(entriesParent.GetChild(i).gameObject);
        }
    }

    /// <summary>
    /// ★ Шаг 4: заголовок секции внутри списка записей («Карты» / «Блюда»).
    /// Собран тем же кодом, что и записи, — объект TMP с LayoutElement, поэтому
    /// раскладка секций и записей едина.
    /// </summary>
    private void BuildSectionHeader(string title)
    {
        if (entriesParent == null) return;

        GameObject go = new GameObject($"Header_{title}");
        go.transform.SetParent(entriesParent, false);

        TMP_Text tmp = CreateEntryText(go, 42f);
        tmp.text = $"<color={accentColor}><b>— {title} —</b></color>";

        UnityEngine.UI.LayoutElement le = go.AddComponent<UnityEngine.UI.LayoutElement>();
        le.flexibleWidth = 1f;
        le.preferredHeight = 70f;
    }

    /// <summary>
    /// Общая для всех записей заготовка: TextMeshProUGUI со шрифтом progressText
    /// и выравниванием по левому верхнему углу. Rich text включён — записи
    /// раскрашивают себя тегами цвета.
    /// </summary>
    private TMP_Text CreateEntryText(GameObject go, float fontSize)
    {
        TMP_Text tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.richText = true;
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.enableWordWrapping = true;
        tmp.fontSize = fontSize;

        // Шрифт заимствуем у progressText — без отдельного TMP_FontAsset в проекте
        // записи гарантированно рендерятся тем же шрифтом, что и остальное UI меню.
        if (progressText != null && progressText.font != null)
        {
            tmp.font = progressText.font;
        }

        return tmp;
    }

    /// <summary>
    /// Создаёт одну запись-строку под картой. Открытые — зелёным заголовком и
    /// сводкой эффекта; закрытые — серым с условием и прогрессом. Прогресс
    /// «3 / 25» строит общий UnlockConditionText.ProgressSuffix.
    /// </summary>
    private void BuildEntry(UpgradeCardSO card, string id, bool isOpened)
    {
        if (entriesParent == null) return;

        GameObject go = new GameObject($"Entry_{id}");
        go.transform.SetParent(entriesParent, false);

        TMP_Text tmp = CreateEntryText(go, 36f);

        string display = !string.IsNullOrEmpty(card.cardName) ? card.cardName : card.name;

        if (isOpened)
        {
            tmp.text = $"<color={openedColor}><b>{display}</b></color> — " +
                       $"<color={accentColor}>{card.GetEffectSummary()}</color>";
        }
        else
        {
            string unlockDesc = card.GetUnlockDescription();
            string progress = UnlockConditionText.ProgressSuffix(card.unlockCondition, card.unlockThreshold, card.unlockChallengeId);
            tmp.text = $"<color={closedColor}><b>{display}</b></color>\n" +
                       $"<color={closedColor}><size=70%>Закрыто: {unlockDesc}{progress}</size></color>";
        }

        // ★ Запись авто-размеряется по тексту независимо от того, как настроена
        // Layout Group на entriesParent:
        //   • LayoutElement.flexibleWidth = 1 — запись тянется на всю ширину родителя
        //     (если родитель VerticalLayoutGroup с Control Child Size Width = true).
        //   • LayoutElement.preferredHeight — минимальная высота под одно-/двухстрочную
        //     запись, чтобы записи не слипались даже без spacing в Layout Group.
        //   • ContentSizeFitter (Vertical = Preferred) — запись растёт, если текст
        //     длиннее предпочитаемой высоты (длинная сводка эффекта переносится).
        // Всё это не ломает раскладку при любой конфигурации родителя — LayoutElement
        // и ContentSizeFitter только сообщают предпочитаемый размер, не форсируя.
        UnityEngine.UI.LayoutElement le = go.AddComponent<UnityEngine.UI.LayoutElement>();
        le.flexibleWidth = 1f;
        le.preferredHeight = isOpened ? 60f : 90f;

        UnityEngine.UI.ContentSizeFitter csf = go.AddComponent<UnityEngine.UI.ContentSizeFitter>();
        csf.verticalFit = UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
    }

    /// <summary>
    /// ★ Шаг 4: запись-строка под рецептом. Открытые — зелёным заголовком и
    /// сводкой состава («Лягушка + Мухомор → 40g»); закрытые — серым с условием
    /// открытия и прогрессом, ровно как у карт.
    /// </summary>
    private void BuildRecipeEntry(RecipeSO recipe, string id, bool isOpened)
    {
        if (entriesParent == null) return;

        GameObject go = new GameObject($"Entry_Recipe_{id}");
        go.transform.SetParent(entriesParent, false);

        TMP_Text tmp = CreateEntryText(go, 36f);

        string display = !string.IsNullOrEmpty(recipe.RecipeName) ? recipe.RecipeName : recipe.name;

        if (isOpened)
        {
            tmp.text = $"<color={openedColor}><b>{display}</b></color> — " +
                       $"<color={accentColor}>{recipe.GetRecipeSummary()}</color>";
        }
        else
        {
            string unlockDesc = recipe.GetUnlockDescription();
            string progress = UnlockConditionText.ProgressSuffix(recipe.unlockCondition, recipe.unlockThreshold, recipe.unlockChallengeId);
            tmp.text = $"<color={closedColor}><b>{display}</b></color>\n" +
                       $"<color={closedColor}><size=70%>Закрыто: {unlockDesc}{progress}</size></color>";
        }

        UnityEngine.UI.LayoutElement le = go.AddComponent<UnityEngine.UI.LayoutElement>();
        le.flexibleWidth = 1f;
        le.preferredHeight = isOpened ? 60f : 90f;

        UnityEngine.UI.ContentSizeFitter csf = go.AddComponent<UnityEngine.UI.ContentSizeFitter>();
        csf.verticalFit = UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
    }
}
