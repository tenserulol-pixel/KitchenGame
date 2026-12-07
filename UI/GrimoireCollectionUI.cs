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
// Прогресс в шапке: «Открыто: 7 / 20» — число открытых карт каталога. Читается
// из MetaProgress.IsUnlocked по реестру, который ОН ЖЕ заполняет в Awake (см.
// ниже) — поэтому коллекция работает и из MainMenuScene, где UpgradeManager
// ещё не создан и реестр был бы пуст.
//
// Записи строятся КОДОМ при Show(): один GameObject + TextMeshProUGUI на карту,
// без префаба записи. Шрифт заимствуется у progressText — ему не нужен отдельный
// TMP_FontAsset в проекте. Parent (entriesParent) должен иметь Vertical Layout
// Group + Content Size Fitter (Vertical = Preferred) — тогда записи стекаются
// и панель растёт по содержимому (см. инструкцию к шагу 3).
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
    [Tooltip("Контейнер под записи. Должен иметь Vertical Layout Group + Content Size Fitter (Vertical Mode = Preferred).")]
    [SerializeField] private Transform entriesParent;

    [Header("Тексты")]
    [Tooltip("Текст прогресса «Открыто: 7 / 20». Шрифт этого текста используется и для записей — progressText обязателен.")]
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
        // ★ Шаг 3: регистрируем каталог в реестре MetaProgress ТОТ ЖЕ способом,
        // что и UpgradeManager.Awake — но из MainMenuScene. Реестр статический,
        // переживает загрузку сцены, и IsUnlocked под коллекцией видит все карты
        // с их условиями, даже если игрок ещё ни разу не заходил в GameScene.
        // Повторная регистрация в GameScene (UpgradeManager.Awake) безопасна.
        RegisterCatalogInMeta();
    }

    private void RegisterCatalogInMeta()
    {
        if (cardCatalog == null || cardCatalog.upgradeCardSOList == null) return;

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
        Debug.Log($"[GrimoireCollectionUI] ★ Шаг 3: каталог зарегистрирован в реестре открытий ({n} карт).");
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

    /// <summary>Полное перестроение записей. Вызывается из Show. Карт немного (~16),
    /// поэтому пересборка каждый раз дешевле, чем держать подписку на OnUnlocked.</summary>
    private void RebuildEntries()
    {
        if (cardCatalog == null || cardCatalog.upgradeCardSOList == null)
        {
            if (progressText != null) progressText.text = "Каталог карт не назначен.";
            return;
        }

        ClearEntries();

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

        if (progressText != null)
        {
            progressText.text = $"Открыто: <color={openedColor}>{opened}</color> / {total}";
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
    /// Создаёт одну запись-строку под картой. Открытые — зелёным заголовком и
    /// сводкой эффекта; закрытые — серым с условием и прогрессом. Прогресс
    /// «3 / 25» берётся из MetaProgress.GetStatForCondition; для условия
    /// ChallengeCompleted — булево «Пройдено/Не пройдено».
    /// </summary>
    private void BuildEntry(UpgradeCardSO card, string id, bool isOpened)
    {
        if (entriesParent == null) return;

        GameObject go = new GameObject($"Entry_{id}");
        go.transform.SetParent(entriesParent, false);

        TMP_Text tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.richText = true;
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.enableWordWrapping = true;
        tmp.fontSize = 36f;

        // Шрифт заимствуем у progressText — без отдельного TMP_FontAsset в проекте
        // записи гарантированно рендерятся тем же шрифтом, что и остальное UI меню.
        if (progressText != null && progressText.font != null)
        {
            tmp.font = progressText.font;
        }

        string display = !string.IsNullOrEmpty(card.cardName) ? card.cardName : card.name;

        if (isOpened)
        {
            tmp.text = $"<color={openedColor}><b>{display}</b></color> — " +
                       $"<color={accentColor}>{card.GetEffectSummary()}</color>";
        }
        else
        {
            string unlockDesc = card.GetUnlockDescription();
            string progress = GetProgressSuffix(card);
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
    /// Хвост условия для закрытой карты: « (3 / 25)» для числовых условий,
    /// « (Не пройдено)» для челленджа. Для None — пусто (но None всегда открыта,
    /// поэтому сюда мы не попадаем).
    /// </summary>
    private string GetProgressSuffix(UpgradeCardSO card)
    {
        if (card.unlockCondition == UnlockConditionType.None) return "";

        if (card.unlockCondition == UnlockConditionType.ChallengeCompleted)
        {
            bool done = MetaProgress.IsChallengeCompleted(card.unlockChallengeId);
            return done ? " (Пройдено)" : " (Не пройдено)";
        }

        int current = MetaProgress.GetStatForCondition(card.unlockCondition);
        return $" ({current} / {card.unlockThreshold})";
    }
}
