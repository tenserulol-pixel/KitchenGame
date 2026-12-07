using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using System.Collections;

public class GameUIManager : MonoBehaviour
{
    [Header("Панели состояний (GameObject)")]
    [SerializeField] private GameObject preparationPanel;
    [SerializeField] private GameObject countdownPanel;
    [SerializeField] private GameObject gameplayPanel;
    [SerializeField] private GameObject resultsPanel;
    [SerializeField] private GameObject gameOverPanel;

    [Header("Элементы панели подготовки")]
    [SerializeField] private TextMeshProUGUI pressEnterText;
    [SerializeField] private float pulseSpeed = 2f; // Скорость пульсации надписи

    [Header("Элементы панели обратного отсчета")]
    [SerializeField] private TextMeshProUGUI countdownText;
    [SerializeField] private float countdownPunchScale = 1.8f; // Насколько сильно сжимается/разжимается цифра
    [SerializeField] private float countdownPunchDuration = 0.3f; // Время анимации цифры

    [Header("Элементы игровой панели (Gameplay)")]
    [SerializeField] private TextMeshProUGUI dayText;
    [SerializeField] private TextMeshProUGUI goldText;
    [SerializeField] private Image timerBarImage; // Индикатор дневной нормы (Type: Filled)
    [SerializeField] private TextMeshProUGUI dailyProgressText; // Необязательно: "3 / 6" рядом с индикатором

    [Header("Элементы панели результатов (Results)")]
    [SerializeField] private TextMeshProUGUI resultsDayTitleText;
    [SerializeField] private TextMeshProUGUI earnedTodayText;
    [SerializeField] private TextMeshProUGUI lostTodayText;
    [SerializeField] private TextMeshProUGUI netProfitTodayText;
    [SerializeField] private TextMeshProUGUI totalGoldResultsText;
    [SerializeField] private TextMeshProUGUI successfulDeliveriesText;
    [SerializeField] private TextMeshProUGUI failedDeliveriesText;
    [Tooltip("Кнопка выхода в главное меню с экрана результатов дня. Может быть null — тогда работает только Escape.")]
    [SerializeField] private UnityEngine.UI.Button quitToMenuButton;

    [Header("★ Шаг 2: Элементы панели победы (Victory)")]
    [Tooltip("Панель экрана победы. Пока не собрана — может быть null: экран просто не покажется (ошибок не будет)")]
    [SerializeField] private GameObject victoryPanel;
    [SerializeField] private TextMeshProUGUI victoryTitleText;
    [SerializeField] private TextMeshProUGUI victoryStatsText;
    [Tooltip("Строка-подсказка на экране победы. Может быть null")]
    [SerializeField] private TextMeshProUGUI victoryHintText;
    [Tooltip("Кнопка «Бесконечная ночь». Может быть null — тогда работает Enter/Space")]
    [SerializeField] private UnityEngine.UI.Button victoryEndlessButton;
    [Tooltip("Кнопка «Новый забег» — стирает сейв выигранного забега. Может быть null")]
    [SerializeField] private UnityEngine.UI.Button victoryNewRunButton;
    [Tooltip("Кнопка «В меню» с сохранением (Продолжить вернёт в бесконечный день). Может быть null")]
    [SerializeField] private UnityEngine.UI.Button victoryQuitButton;

    [Header("Элементы панели поражения (Game Over)")]
    [SerializeField] private TextMeshProUGUI gameOverReasonText;
    [Tooltip("Кнопка выхода в главное меню с экрана Game Over. Может быть null — тогда работает только Escape/R.")]
    [SerializeField] private UnityEngine.UI.Button gameOverQuitButton;

    private int lastDisplayedCountdownValue = -1;
    private Coroutine countdownPunchCoroutine;

    private void Start()
    {
        // Подписываемся на события менеджера игрового цикла
        if (GameLoopManager.Instance != null)
        {
            GameLoopManager.Instance.OnStateChanged += GameLoopManager_OnStateChanged;
            GameLoopManager.Instance.OnCountdownTimerChanged += GameLoopManager_OnCountdownTimerChanged;
            GameLoopManager.Instance.OnGoldChanged += GameLoopManager_OnGoldChanged;
            GameLoopManager.Instance.OnDayChanged += GameLoopManager_OnDayChanged;
        }

        // Кнопки выхода в меню. На Results — с сохранением прогресса, на GameOver —
        // без (там уже всё очищено в GameLoopManager.TriggerGameOver).
        if (quitToMenuButton != null)
        {
            quitToMenuButton.onClick.AddListener(() =>
            {
                if (GameLoopManager.Instance != null)
                {
                    GameLoopManager.Instance.QuitToMainMenu(saveProgress: true);
                }
            });
        }
        if (gameOverQuitButton != null)
        {
            gameOverQuitButton.onClick.AddListener(() =>
            {
                if (GameLoopManager.Instance != null)
                {
                    GameLoopManager.Instance.QuitToMainMenu(saveProgress: false);
                }
            });
        }

        // ★ Шаг 2: кнопки экрана победы. Все действия дублируются клавишами
        // (Enter/Space — бесконечная ночь, Escape — в меню), кнопки — для мыши.
        if (victoryEndlessButton != null)
        {
            victoryEndlessButton.onClick.AddListener(() =>
            {
                if (GameLoopManager.Instance != null)
                {
                    GameLoopManager.Instance.StartEndlessMode();
                }
            });
        }
        if (victoryNewRunButton != null)
        {
            victoryNewRunButton.onClick.AddListener(() =>
            {
                if (GameLoopManager.Instance != null)
                {
                    GameLoopManager.Instance.StartNewRun();
                }
            });
        }
        if (victoryQuitButton != null)
        {
            victoryQuitButton.onClick.AddListener(() =>
            {
                if (GameLoopManager.Instance != null)
                {
                    GameLoopManager.Instance.QuitToMainMenu(saveProgress: true);
                }
            });
        }

        // Первоначальное обновление интерфейса при старте сцены
        UpdateUIState();
        UpdateGoldUI(GameLoopManager.Instance != null ? GameLoopManager.Instance.GetTotalGold() : 0);
        UpdateDayUI();
    }

    private void OnDestroy()
    {
        // Предотвращаем утечки памяти при уничтожении UI
        if (GameLoopManager.Instance != null)
        {
            GameLoopManager.Instance.OnStateChanged -= GameLoopManager_OnStateChanged;
            GameLoopManager.Instance.OnCountdownTimerChanged -= GameLoopManager_OnCountdownTimerChanged;
            GameLoopManager.Instance.OnGoldChanged -= GameLoopManager_OnGoldChanged;
            GameLoopManager.Instance.OnDayChanged -= GameLoopManager_OnDayChanged;
        }

        // removeAllListeners не нужен — при уничтожении объекта Unity сама отвязывает
        // его onClick, но явная отписка хорошая практика, особенно для лямбд.
        if (quitToMenuButton != null) quitToMenuButton.onClick.RemoveAllListeners();
        if (gameOverQuitButton != null) gameOverQuitButton.onClick.RemoveAllListeners();
        if (victoryEndlessButton != null) victoryEndlessButton.onClick.RemoveAllListeners();
        if (victoryNewRunButton != null) victoryNewRunButton.onClick.RemoveAllListeners();
        if (victoryQuitButton != null) victoryQuitButton.onClick.RemoveAllListeners();
    }

    private void Update()
    {
        // 1. Пульсация текста "Нажмите Enter" на этапе подготовки
        if (GameLoopManager.Instance != null && GameLoopManager.Instance.IsPreparationActive())
        {
            if (pressEnterText != null)
            {
                float alpha = Mathf.PingPong(Time.time * pulseSpeed, 1f);
                Color color = pressEnterText.color;
                color.a = Mathf.Lerp(0.3f, 1f, alpha); // Плавная прозрачность от 30% до 100%
                pressEnterText.color = color;
            }
        }

        // 2. Плавная работа индикатора дневной нормы (раньше — таймер, теперь прогресс по группам)
        if (GameLoopManager.Instance != null && GameLoopManager.Instance.IsGamePlaying())
        {
            if (timerBarImage != null && CustomerManager.Instance != null)
            {
                timerBarImage.fillAmount = CustomerManager.Instance.GetDailyProgressNormalized();
            }

            if (dailyProgressText != null && CustomerManager.Instance != null)
            {
                dailyProgressText.text = CustomerManager.Instance.GetGroupsSpawnedToday() +
                    " / " + CustomerManager.Instance.GetDailyGroupTarget();
            }
        }
    }

    private void GameLoopManager_OnStateChanged(object sender, EventArgs e)
    {
        UpdateUIState();
    }

    private void GameLoopManager_OnCountdownTimerChanged(object sender, EventArgs e)
    {
        if (GameLoopManager.Instance == null || countdownText == null) return;

        float timer = GameLoopManager.Instance.GetCountdownToStartTimer();
        int currentCeilValue = Mathf.CeilToInt(timer);

        // Запускаем сочную анимацию "удара" только при фактическом изменении секунды (3 -> 2 -> 1)
        if (currentCeilValue != lastDisplayedCountdownValue && currentCeilValue > 0)
        {
            lastDisplayedCountdownValue = currentCeilValue;
            countdownText.text = currentCeilValue.ToString();

            if (countdownPunchCoroutine != null)
            {
                StopCoroutine(countdownPunchCoroutine);
            }
            countdownPunchCoroutine = StartCoroutine(PunchCountdownTextRoutine());
        }
    }

    /// <summary>
    /// Корутина для сочного эффекта пульсации цифры обратного отсчета.
    /// </summary>
    private IEnumerator PunchCountdownTextRoutine()
    {
        Vector3 originalScale = Vector3.one;
        Vector3 targetScale = Vector3.one * countdownPunchScale;

        // Фаза резкого увеличения
        countdownText.transform.localScale = targetScale;

        // Фаза плавного возврата в исходный размер
        float elapsed = 0f;
        while (elapsed < countdownPunchDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / countdownPunchDuration;
            // Используем квадратичное сглаживание для упругости
            countdownText.transform.localScale = Vector3.Lerp(targetScale, originalScale, t * t);
            yield return null;
        }

        countdownText.transform.localScale = originalScale;
    }

    private void GameLoopManager_OnGoldChanged(object sender, GameLoopManager.OnGoldChangedEventArgs e)
    {
        UpdateGoldUI(e.currentTotalGold);
    }

    private void GameLoopManager_OnDayChanged(object sender, EventArgs e)
    {
        UpdateDayUI();
    }

    private void UpdateUIState()
    {
        if (GameLoopManager.Instance == null) return;

        HideAllPanels();

        if (GameLoopManager.Instance.IsPreparationActive())
        {
            preparationPanel.SetActive(true);
            lastDisplayedCountdownValue = -1; // Сбрасываем кэш отсчета
        }
        else if (GameLoopManager.Instance.IsCountdownToStartActive())
        {
            countdownPanel.SetActive(true);
        }
        else if (GameLoopManager.Instance.IsGamePlaying())
        {
            gameplayPanel.SetActive(true);
        }
        else if (GameLoopManager.Instance.IsDayResultsActive())
        {
            resultsPanel.SetActive(true);
            PopulateResultsUI();
        }
        else if (GameLoopManager.Instance.IsVictoryActive())
        {
            // ★ Шаг 2: экран победы. Панель может быть ещё не собрана — тогда просто
            // ничего не показываем (день всё равно продолжается клавишами).
            if (victoryPanel != null) victoryPanel.SetActive(true);
            PopulateVictoryUI();
        }
        else if (GameLoopManager.Instance.IsGameOver())
        {
            gameOverPanel.SetActive(true);
            PopulateGameOverUI();
        }
    }

    private void HideAllPanels()
    {
        if (preparationPanel != null) preparationPanel.SetActive(false);
        if (countdownPanel != null) countdownPanel.SetActive(false);
        if (gameplayPanel != null) gameplayPanel.SetActive(false);
        if (resultsPanel != null) resultsPanel.SetActive(false);
        if (victoryPanel != null) victoryPanel.SetActive(false);
        if (gameOverPanel != null) gameOverPanel.SetActive(false);
    }

    private void UpdateGoldUI(int currentGold)
    {
        if (goldText != null)
        {
            goldText.text = currentGold.ToString() + "g";
        }
    }

    private void UpdateDayUI()
    {
        if (GameLoopManager.Instance != null && dayText != null)
        {
            dayText.text = "День: " + GameLoopManager.Instance.GetCurrentDay().ToString();
        }
    }

    private void PopulateResultsUI()
    {
        if (GameLoopManager.Instance == null) return;

        if (resultsDayTitleText != null)
            // ★ v3-багфикс (доехал только в шаге 2): currentDay инкрементируется
            // в FinishActiveDay, поэтому на экране итогов GetCurrentDay() показывал
            // СЛЕДУЮЩИЙ день. GetCompletedDay() — ровно завершённый.
            resultsDayTitleText.text = "ИТОГИ ДНЯ " + GameLoopManager.Instance.GetCompletedDay().ToString();

        if (earnedTodayText != null)
            earnedTodayText.text = "+" + GameLoopManager.Instance.GetGoldEarnedToday().ToString() + "g";

        if (lostTodayText != null)
            lostTodayText.text = "-" + GameLoopManager.Instance.GetGoldLostToday().ToString() + "g";

        int netProfit = GameLoopManager.Instance.GetNetProfitToday();
        if (netProfitTodayText != null)
        {
            string sign = netProfit >= 0 ? "+" : "";
            netProfitTodayText.text = sign + netProfit.ToString() + "g";
            netProfitTodayText.color = netProfit >= 0 ? Color.green : Color.red;
        }

        if (totalGoldResultsText != null)
            totalGoldResultsText.text = "Баланс: " + GameLoopManager.Instance.GetTotalGold().ToString() + "g";

        if (successfulDeliveriesText != null)
            successfulDeliveriesText.text = "Выполнено заказов: " + GameLoopManager.Instance.GetSuccessfulDeliveriesToday().ToString();

        if (failedDeliveriesText != null)
            failedDeliveriesText.text = "Упущено заказов: " + GameLoopManager.Instance.GetFailedDeliveriesToday().ToString();
    }

    private void PopulateGameOverUI()
    {
        if (GameLoopManager.Instance == null || gameOverReasonText == null) return;

        // ★ Шаг 2: в Бесконечной ночи текст поражения другой — с днём обрыва и рекордом.
        if (GameLoopManager.Instance.IsEndlessRun())
        {
            int record = MetaProgress.GetBestEndlessDay();
            gameOverReasonText.text = "Бесконечная ночь оборвалась на дне " + GameLoopManager.Instance.GetCurrentDay() +
                ": слишком много недовольных клиентов (" + GameLoopManager.Instance.GetFailedDeliveriesToday() + ")" +
                (record > 0 ? "\n<size=80%>Рекорд Бесконечной ночи: день " + record + "</size>" : "");
            return;
        }

        gameOverReasonText.text = "День " + GameLoopManager.Instance.GetCurrentDay() +
            ": слишком много недовольных клиентов (" +
            GameLoopManager.Instance.GetFailedDeliveriesToday() + ")";
    }

    /// <summary>
    /// ★ Шаг 2: заполнение экрана победы. Собирается из готовых геттеров —
    /// ничего считать отдельно не нужно. GetCompletedDay — только что завершённый
    /// (победный) день; метастатистика — из MetaProgress (переживает забеги).
    /// </summary>
    private void PopulateVictoryUI()
    {
        if (GameLoopManager.Instance == null) return;

        if (victoryTitleText != null)
        {
            int day = GameLoopManager.Instance.GetCompletedDay();
            victoryTitleText.text = "СЛАВА ЛАВКЕ!\n<size=70%>День " + day + " завершён — забег выигран</size>";
        }

        if (victoryStatsText != null)
        {
            MetaProgress.MetaStatsData meta = MetaProgress.GetStats();
            victoryStatsText.text =
                "Баланс: " + GameLoopManager.Instance.GetTotalGold() + "g\n" +
                "Подано за сегодня: " + GameLoopManager.Instance.GetSuccessfulDeliveriesToday() + "\n" +
                "Побед за всё время: " + meta.victories + "\n" +
                "Дней завершено за всё время: " + meta.daysSurvivedTotal;
        }

        if (victoryHintText != null)
        {
            victoryHintText.text = "Enter — Бесконечная ночь      Esc — в меню";
        }
    }
}