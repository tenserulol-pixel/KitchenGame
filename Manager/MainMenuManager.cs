using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

/// <summary>
/// Управляет главным меню: показ/скрытие панелей, реакция на кнопки,
/// проверка наличия сохранения для активации кнопки "Продолжить".
///
/// Логика кнопок:
/// - "Новая игра": ★ Шаг 5 — сначала диалог подтверждения (если есть сейв),
///   затем ПАНЕЛЬ ВЫБОРА РАЗМЕРА КАРТЫ (MapSizeSelectUI); «Начать забег» на
///   ней кладёт пресет+сид в MapSizeSelection и грузит GameScene.
///   Если панель не настроена — сразу LoadGameScene (RuntimeMapGenerator
///   возьмёт дефолтный пресет: старое поведение как запасной путь).
/// - "Продолжить": грузит GameScene. RuntimeMapGenerator восстанавливает
///   здание из сейва (mapSizeId + mapSeed), GameLoopManager — день и золото.
/// - "Настройки": панель настроек.
/// - "Гримоар": коллекция открытых карт/блюд (шаги 3–4).
/// - "Выход": диалог подтверждения, затем Application.Quit().
///
/// Не persistent: создаётся в MainMenuScene, уничтожается при переходе в GameScene.
/// </summary>
public class MainMenuManager : MonoBehaviour
{
    [Header("Кнопки главного меню")]
    [SerializeField] private Button newGameButton;
    [SerializeField] private Button continueButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button quitButton;

    [Header("★ Шаг 3: Кнопка и панель коллекции гримуара")]
    [Tooltip("Кнопка «Гримуар» на главном меню. Может быть null — тогда коллекция недоступна (код её не требует).")]
    [SerializeField] private Button grimoireButton;
    [Tooltip("Компонент GrimoireCollectionUI на объекте панели коллекции. Показывается по кнопке, скрывается по Esc/«Назад».")]
    [SerializeField] private GrimoireCollectionUI grimoireUI;
    [Tooltip("Кнопка «Назад» на панели коллекции. onClick в инспекторе вешается на публичный BackToMainMenuFromGrimoire(). Может быть null — тогда работает только Esc.")]
    [SerializeField] private Button grimoireBackButton;

    [Header("★ Шаг 5: Панель выбора размера карты")]
    [Tooltip("Компонент MapSizeSelectUI на объекте панели выбора размера. Открывается после «Новая игра». Может быть null — тогда новая игра стартует сразу с дефолтным размером.")]
    [SerializeField] private MapSizeSelectUI mapSizeSelectUI;

    [Header("Панели UI")]
    [Tooltip("Корневая панель главного меню — то, что видно при старте сцены.")]
    [SerializeField] private GameObject mainMenuPanel;
    [Tooltip("Панель настроек — открывается при нажатии на кнопку Settings.")]
    [SerializeField] private GameObject settingsPanel;
    [Tooltip("Диалог подтверждения (универсальный: для новой игры поверх сохранения и для выхода).")]
    [SerializeField] private ConfirmationDialog confirmationDialog;

    [Header("Тексты диалогов")]
    [SerializeField] private string newGameOverwriteTitle = "Начать новую игру?";
    [SerializeField] private string newGameOverwriteMessage =
        "У вас есть несохранённый прогресс. Начать новую игру — это удалит текущее сохранение. Продолжить?";
    [SerializeField] private string quitConfirmationTitle = "Выйти из игры?";
    [SerializeField] private string quitConfirmationMessage = "Вы уверены?";

    /// <summary>
    /// True, пока показан диалог подтверждения. На это время кнопки главного меню
    /// блокируются — иначе можно нажать несколько кнопок подряд и запустить несколько
    /// корутин перехода между сценами, что приведёт к гонкам состояний.
    /// </summary>
    private bool isDialogActive = false;

    private void Start()
    {
        // Включаем стартовую панель — главное меню.
        ShowMainMenuPanel();

        // Continue активен только если есть сохранение.
        RefreshContinueButtonInteractable();

        // Подписка на изменения сохранения — если по какой-то причине сохранение
        // изменилось, пока меню открыто (маловероятно, но возможно при асинхронных операциях),
        // обновим состояние кнопки.
        if (SaveManager.Instance != null)
        {
            SaveManager.Instance.OnSaveChanged += SaveManager_OnSaveChanged;
        }

        // Подписываемся на кнопки.
        if (newGameButton != null)
        {
            newGameButton.onClick.AddListener(OnNewGameClicked);
        }
        if (continueButton != null)
        {
            continueButton.onClick.AddListener(OnContinueClicked);
        }
        if (settingsButton != null)
        {
            settingsButton.onClick.AddListener(OnSettingsClicked);
        }
        if (quitButton != null)
        {
            quitButton.onClick.AddListener(OnQuitClicked);
        }

        // ★ Шаг 3: кнопка «Гримуар» открывает коллекцию; «Назад» внутри коллекции
        // закрывает её. Оба слушателя вешаются кодом — пользователю достаточно
        // перетащить ссылки кнопок в инспекторе, вручную onClick настраивать НЕ нужно.
        // Панель уже скрыта выше вызовом ShowMainMenuPanel() (он теперь гасит и grimoireUI).
        if (grimoireButton != null)
        {
            grimoireButton.onClick.AddListener(OnGrimoireClicked);
        }
        if (grimoireBackButton != null)
        {
            grimoireBackButton.onClick.AddListener(BackToMainMenuFromGrimoire);
        }

        // ★ Шаг 5: панель выбора размера скрыта до «Новой игры».
        if (mapSizeSelectUI != null)
        {
            mapSizeSelectUI.Hide();
        }

        // Если диалог подтверждения есть — настраиваем его на блокировку ввода в меню.
        if (confirmationDialog != null)
        {
            confirmationDialog.OnConfirmed += HandleDialogConfirmed;
            confirmationDialog.OnCancelled += HandleDialogCancelled;
            confirmationDialog.gameObject.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        if (SaveManager.Instance != null)
        {
            SaveManager.Instance.OnSaveChanged -= SaveManager_OnSaveChanged;
        }

        // Отписываемся от кнопок — UnityButton.onClick сохраняет ссылки делегатов,
        // и если MainMenuManager уничтожен, а кнопки остались (что невозможно при
        // выгрузке сцены, но всё же), подписки повисли бы в воздухе.
        if (newGameButton != null) newGameButton.onClick.RemoveListener(OnNewGameClicked);
        if (continueButton != null) continueButton.onClick.RemoveListener(OnContinueClicked);
        if (settingsButton != null) settingsButton.onClick.RemoveListener(OnSettingsClicked);
        if (quitButton != null) quitButton.onClick.RemoveListener(OnQuitClicked);
        if (grimoireButton != null) grimoireButton.onClick.RemoveListener(OnGrimoireClicked);
        if (grimoireBackButton != null) grimoireBackButton.onClick.RemoveListener(BackToMainMenuFromGrimoire);

        if (confirmationDialog != null)
        {
            confirmationDialog.OnConfirmed -= HandleDialogConfirmed;
            confirmationDialog.OnCancelled -= HandleDialogCancelled;
        }
    }

    private void Update()
    {
        // Escape закрывает открытую панель или выходит из игры.
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (isDialogActive)
            {
                // Диалог сам обработает Escape внутри себя.
                return;
            }

            if (settingsPanel != null && settingsPanel.activeSelf)
            {
                ShowMainMenuPanel();
                return;
            }

            // ★ Шаг 5: открыта панель выбора размера — Esc возвращает в меню.
            if (mapSizeSelectUI != null && mapSizeSelectUI.IsActive)
            {
                BackToMainMenuFromMapSize();
                return;
            }

            // ★ Шаг 3: коллекция гримуара открыта — Esc закрывает её, а не выходит.
            // Проверка по grimoireUI.IsActive (а не по отдельному GameObject-у поля),
            // потому что GrimoireCollectionUI висит на самом объекте панели.
            if (grimoireUI != null && grimoireUI.IsActive)
            {
                BackToMainMenuFromGrimoire();
                return;
            }

            // Если ни одна вложенная панель не открыта — это попытка выйти.
            OnQuitClicked();
        }
    }

    // ===== Обработчики кнопок =====

    private void OnNewGameClicked()
    {
        if (isDialogActive) return;

        // Если есть сохранение — спрашиваем подтверждение перед затиранием.
        if (SaveManager.Instance != null && SaveManager.Instance.HasSave())
        {
            ShowConfirmationDialog(
                newGameOverwriteTitle,
                newGameOverwriteMessage,
                confirmAction: () =>
                {
                    SaveManager.Instance.ClearSave();
                    ShowMapSizeSelectPanel();
                });
            return;
        }

        // Сохранения нет — сразу к выбору размера карты.
        ShowMapSizeSelectPanel();
    }

    private void OnContinueClicked()
    {
        if (isDialogActive) return;

        if (SaveManager.Instance == null || !SaveManager.Instance.HasSave())
        {
            // Кнопка должна быть неинтерактивной, но на всякий случай.
            Debug.LogWarning("[MainMenuManager] Continue нажат, но сохранения нет.");
            return;
        }

        // Выбора размера не будет: RuntimeMapGenerator восстановит карту из сейва.
        MapSizeSelection.Clear();
        LoadGameScene();
    }

    private void OnSettingsClicked()
    {
        if (isDialogActive) return;
        ShowSettingsPanel();
    }

    // ===== ★ Шаг 5: Выбор размера карты =====

    /// <summary>
    /// Показать панель выбора размера. Если она не настроена — новая игра
    /// стартует сразу (RuntimeMapGenerator возьмёт дефолтный пресет).
    /// </summary>
    private void ShowMapSizeSelectPanel()
    {
        if (mapSizeSelectUI == null)
        {
            Debug.LogWarning("[MainMenuManager] MapSizeSelectUI не назначен — новая игра стартует с дефолтным размером карты.");
            LoadGameScene();
            return;
        }

        if (mainMenuPanel != null) mainMenuPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(false);
        if (grimoireUI != null) grimoireUI.Hide();
        mapSizeSelectUI.Show();
    }

    /// <summary>
    /// Старт забега с выбранным пресетом — вызывается MapSizeSelectUI по кнопке
    /// «Начать забег». Сид выбирается ЗДЕСЬ и попадает в сейв при первом
    /// сохранении: «Продолжить» воспроизведёт то же здание.
    /// </summary>
    public void StartRunWithSelectedMap(MapSizePresetSO preset)
    {
        if (isDialogActive) return;
        if (preset == null)
        {
            Debug.LogError("[MainMenuManager] StartRunWithSelectedMap: пресет null.");
            return;
        }

        int seed = preset.randomSeedEachRun
            ? Random.Range(0, int.MaxValue)
            : preset.fixedSeed;

        MapSizeSelection.Set(preset, seed);
        LoadGameScene();
    }

    /// <summary>
    /// Публичный обработчик «Назад» из панели выбора размера. Возвращает
    /// главное меню (тот же путь, что и Esc).
    /// </summary>
    public void BackToMainMenuFromMapSize()
    {
        if (isDialogActive) return;
        if (mapSizeSelectUI != null) mapSizeSelectUI.Hide();
        MapSizeSelection.Clear();
        ShowMainMenuPanel();
    }

    // ===== ★ Шаг 3: Коллекция гримуара =====

    private void OnGrimoireClicked()
    {
        if (isDialogActive) return;
        ShowGrimoirePanel();
    }

    /// <summary>
    /// Показать панель коллекции гримуара. Главное меню скрывается (как при Settings),
    /// GrimoireCollectionUI.Show() перестраивает записи из актуального MetaProgress.
    /// Если grimoireUI не назначен — тихий no-op (функция опциональна).
    /// </summary>
    private void ShowGrimoirePanel()
    {
        if (grimoireUI == null)
        {
            Debug.LogWarning("[MainMenuManager] GrimoireCollectionUI не назначен — кнопка «Гримуар» ничего не откроет.");
            return;
        }
        if (mainMenuPanel != null) mainMenuPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(false);
        grimoireUI.Show();
    }

    /// <summary>
    /// ★ Шаг 3: публичный обработчик «Назад» из панели гримуара. Вешается на onClick
    /// кнопки «Назад» в инспекторе (Unity OnClick не видит приватные методы). Скрывает
    /// коллекцию и возвращает главное меню — тот же путь, что и Esc.
    /// </summary>
    public void BackToMainMenuFromGrimoire()
    {
        if (isDialogActive) return;
        if (grimoireUI != null) grimoireUI.Hide();
        ShowMainMenuPanel();
    }

    private void OnQuitClicked()
    {
        if (isDialogActive) return;

        ShowConfirmationDialog(
            quitConfirmationTitle,
            quitConfirmationMessage,
            confirmAction: () =>
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });
    }

    // ===== Внутренние методы =====

    private void LoadGameScene()
    {
        if (SceneLoader.Instance == null)
        {
            Debug.LogError("[MainMenuManager] SceneLoader не найден — BootStrapper не отработал?");
            return;
        }

        SceneLoader.Instance.LoadGameScene(showLoadingScreen: true);
    }

    /// <summary>
    /// Публичная обёртка над ShowMainMenuPanel — нужна для назначения на OnClick кнопки
    /// "Назад" в Settings панели через инспектор. Unity OnClick не видит приватные методы.
    /// </summary>
    public void BackToMainMenuFromSettings()
    {
        if (isDialogActive) return;
        ShowMainMenuPanel();
    }

    private void ShowMainMenuPanel()
    {
        if (mainMenuPanel != null) mainMenuPanel.SetActive(true);
        if (settingsPanel != null) settingsPanel.SetActive(false);
        // ★ Шаг 5: главное меню не показывается поверх выбора размера.
        if (mapSizeSelectUI != null) mapSizeSelectUI.Hide();
        // ★ Шаг 3: страховка — главное меню не должно показываться поверх коллекции.
        // Штатно grimoireUI уже скрыт вызывающим (BackToMainMenuFromGrimoire / Escape),
        // но любой другой вызов ShowMainMenuPanel тоже обязан погасить панель коллекции.
        if (grimoireUI != null) grimoireUI.Hide();
    }

    private void ShowSettingsPanel()
    {
        if (mainMenuPanel != null) mainMenuPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(true);
    }

    private void RefreshContinueButtonInteractable()
    {
        if (continueButton == null) return;

        bool hasSave = SaveManager.Instance != null && SaveManager.Instance.HasSave();
        continueButton.interactable = hasSave;
    }

    private void SaveManager_OnSaveChanged(object sender, System.EventArgs e)
    {
        RefreshContinueButtonInteractable();
    }

    // ===== Диалог подтверждения =====

    private void ShowConfirmationDialog(string title, string message, System.Action confirmAction)
    {
        if (confirmationDialog == null)
        {
            // Диалог не настроен — выполняем подтверждение сразу. Это не идеально
            // (пользователь не успеет передумать), но лучше, чем блокировать игру.
            Debug.LogWarning("[MainMenuManager] ConfirmationDialog не назначен — подтверждаю сразу.");
            confirmAction?.Invoke();
            return;
        }

        isDialogActive = true;
        confirmationDialog.Show(title, message, confirmAction);
    }

    private void HandleDialogConfirmed(object sender, System.EventArgs e)
    {
        isDialogActive = false;
        // Сам confirmAction выполняется внутри диалога в момент нажатия "ОК" —
        // здесь только снимаем флаг блокировки.
    }

    private void HandleDialogCancelled(object sender, System.EventArgs e)
    {
        isDialogActive = false;
    }
}
