using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================
// ★ Шаг 5 (размеры карт): ПАНЕЛЬ ВЫБОРА РАЗМЕРА КАРТЫ В ГЛАВНОМ МЕНЮ.
//
// Открывается после «Новая игра» (MainMenuManager): карточки пресетов
// (MapSizePresetSO) — название, габариты, число станций/столов, описание.
// Клик по карточке выделяет её, «Начать забег» запускает GameScene с
// выбранным пресетом. Esc / «Назад» — назад в меню.
//
// КАРТОЧКИ СТРОЯТСЯ КОДОМ (как записи гримуара): один GameObject с Button +
// TMP-текст на пресет, шрифт берётся у headerText — отдельный TMP_FontAsset
// не нужен. cardsParent должен иметь Vertical Layout Group + Content Size
// Fitter (Vertical = Preferred), как EntriesParent гримуара.
//
// Слушатели вешаются кодом в Awake — onClick в инспекторе настраивать НЕ надо.
// Запуском забега управляет MainMenuManager (StartRunWithSelectedMap): UI
// только хранит выделение и дёргает его публичный метод.
// ============================================================================

public class MapSizeSelectUI : MonoBehaviour
{
    [Header("Пресеты")]
    [Tooltip("Пресеты размеров в порядке показа. Тот же список назначь RuntimeMapGenerator в GameScene (порядок не важен, важно наличие всех id).")]
    [SerializeField] private List<MapSizePresetSO> presets = new List<MapSizePresetSO>();

    [Header("UI")]
    [Tooltip("Контейнер карточек. Vertical Layout Group + Content Size Fitter (Vertical = Preferred).")]
    [SerializeField] private Transform cardsParent;

    [Tooltip("Заголовок «Выбери размер карты». Его шрифт наследуют карточки — поле обязательное.")]
    [SerializeField] private TMP_Text headerText;

    [Tooltip("Кнопка «Начать забег» — активна только при выбранной карточке.")]
    [SerializeField] private Button startButton;

    [Tooltip("Кнопка «Назад» в главное меню.")]
    [SerializeField] private Button backButton;

    [Header("Владелец потока")]
    [Tooltip("MainMenuManager — запускает забег с выбранным пресетом.")]
    [SerializeField] private MainMenuManager mainMenu;

    [Header("Цвета (rich-text TMP)")]
    [SerializeField] private string selectedColor = "#BFFF8F";   // салатовый — выбрано
    [SerializeField] private string normalColor = "#E8D9C0";     // обычный текст карточки
    [SerializeField] private string statsColor = "#FFD9A0";      // тёплый акцент — статы

    /// <summary>Выделенный пресет (null — ничего не выбрано).</summary>
    private MapSizePresetSO selected;

    /// <summary>Кнопки карточек по пресету — для подсветки выделения.</summary>
    private readonly Dictionary<MapSizePresetSO, TMP_Text> cardTexts =
        new Dictionary<MapSizePresetSO, TMP_Text>();

    /// <summary>True, пока панель активна. MainMenuManager читает для Esc.</summary>
    public bool IsActive => gameObject.activeInHierarchy;

    private void Awake()
    {
        if (startButton != null)
        {
            startButton.onClick.AddListener(OnStartClicked);
        }
        if (backButton != null)
        {
            backButton.onClick.AddListener(OnBackClicked);
        }
    }

    private void OnDestroy()
    {
        if (startButton != null) startButton.onClick.RemoveListener(OnStartClicked);
        if (backButton != null) backButton.onClick.RemoveListener(OnBackClicked);
    }

    /// <summary>
    /// Показать панель и перестроить карточки. Выделение сбрасывается —
    /// каждый забег выбирает размер заново.
    /// </summary>
    public void Show()
    {
        gameObject.SetActive(true);
        RebuildCards();
    }

    /// <summary>Скрыть панель.</summary>
    public void Hide()
    {
        gameObject.SetActive(false);
    }

    private void RebuildCards()
    {
        selected = null;
        cardTexts.Clear();

        if (cardsParent == null || headerText == null)
        {
            Debug.LogWarning("[MapSizeSelectUI] Не назначены cardsParent/headerText — карточки не построить.");
            return;
        }

        // Чистим старые карточки (кроме первой генерации).
        for (int i = cardsParent.childCount - 1; i >= 0; i--)
        {
            Destroy(cardsParent.GetChild(i).gameObject);
        }

        foreach (MapSizePresetSO preset in presets)
        {
            if (preset == null) continue;
            BuildCard(preset);
        }

        RefreshSelectionVisuals();
    }

    private void BuildCard(MapSizePresetSO preset)
    {
        GameObject cardGo = new GameObject("Card_" + preset.GetPresetId(),
            typeof(RectTransform), typeof(Button), typeof(Image));

        RectTransform rect = (RectTransform)cardGo.transform;
        rect.SetParent(cardsParent, false);

        // Каждая карточка растягивается на ширину контейнера и имеет
        // фиксированную высоту — Vertical Layout Group родителя стекает их.
        LayoutElement layout = cardGo.AddComponent<LayoutElement>();
        layout.flexibleWidth = 1f;
        layout.preferredHeight = 72f;

        Image background = cardGo.GetComponent<Image>();
        background.color = new Color(0.12f, 0.1f, 0.16f, 0.85f);

        Button button = cardGo.GetComponent<Button>();
        button.targetGraphic = background;
        button.onClick.AddListener(() => Select(preset));

        GameObject textGo = new GameObject("Text", typeof(RectTransform));
        RectTransform textRect = (RectTransform)textGo.transform;
        textRect.SetParent(rect, false);
        textRect.anchorMin = new Vector2(0f, 0f);
        textRect.anchorMax = new Vector2(1f, 1f);
        textRect.offsetMin = new Vector2(12f, 6f);
        textRect.offsetMax = new Vector2(-12f, -6f);

        TMP_Text text = textGo.AddComponent<TextMeshProUGUI>();
        text.font = headerText.font;
        text.fontSize = 22f;
        text.alignment = TextAlignmentOptions.Left;
        text.raycastTarget = false;   // клики ловит Button карточки
        text.enableWordWrapping = true;

        text.text = "<b>" + preset.displayName + "</b>\n" +
                    "<color=" + statsColor + ">" + preset.GetStatsLine() + "</color>" +
                    (!string.IsNullOrEmpty(preset.description)
                        ? "\n<size=70%>" + preset.description + "</size>"
                        : "");

        cardTexts[preset] = text;
    }

    private void Select(MapSizePresetSO preset)
    {
        selected = preset;
        RefreshSelectionVisuals();
    }

    private void RefreshSelectionVisuals()
    {
        foreach (KeyValuePair<MapSizePresetSO, TMP_Text> kvp in cardTexts)
        {
            bool isSelected = kvp.Key == selected;
            TMP_Text text = kvp.Value;

            text.text = (isSelected
                    ? "<color=" + selectedColor + "><b>▶ " + kvp.Key.displayName + "</b></color>"
                    : "<b>" + kvp.Key.displayName + "</b>") +
                "\n<color=" + statsColor + ">" + kvp.Key.GetStatsLine() + "</color>" +
                (!string.IsNullOrEmpty(kvp.Key.description)
                    ? "\n<size=70%>" + kvp.Key.description + "</size>"
                    : "");
        }

        if (startButton != null)
        {
            startButton.interactable = selected != null;
        }
    }

    private void OnStartClicked()
    {
        if (selected == null) return;

        if (mainMenu != null)
        {
            mainMenu.StartRunWithSelectedMap(selected);
        }
        else
        {
            Debug.LogError("[MapSizeSelectUI] MainMenuManager не назначен — забег не стартует.");
        }
    }

    private void OnBackClicked()
    {
        if (mainMenu != null)
        {
            mainMenu.BackToMainMenuFromMapSize();
        }
    }
}
