using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================
// ★ Шаг 1: всплывающий тост «Новое открытие!» / «Веха: ...».
// Подписан на MetaProgress.OnUnlocked и OnMilestone. САМ строит визуал в коде —
// префаб не нужен. Достаточно повесить этот компонент на любой объект под
// канвасом GameScene (удобнее всего — на тот же GameObject, что GameUIManager,
// или на корень канваса).
//
// ОЧЕРЕДЬ: тосты складываются друг под друга сверху-вcentre. Если их больше
// maxVisibleAtOnce — остальные ждут в очереди и показываются по мере освобождения
// слотов. Каждый тост: всплытие (fade in) → visibleDuration → затухание (fade out).
//
// F8 — печатает в консоль сводку мета-статистики (MetaProgress.GetDebugSummary).
// Удобно проверить, что шаг 1 работает: отыграл день, нажал F8 — увидел, что
// daysSurvivedTotal и deliveriesTotal подросли и пережили выход в меню.
//
// Тост НЕ нужен в MainMenuScene: и вехи, и открытия стреляют только при
// изменении статистики, а она меняется исключительно в геймплее (GameScene).
// ============================================================================

public class UnlockToastUI : MonoBehaviour
{
    [Header("Тайминги")]
    [Tooltip("Сколько секунд тост висит на экране после полного появления")]
    [SerializeField] private float visibleDuration = 2.8f;
    [Tooltip("Длительность плавного появления/затухания")]
    [SerializeField] private float fadeDuration = 0.3f;

    [Header("Раскладка")]
    [Tooltip("Сколько тостов могут висеть одновременно — остальные ждут в очереди")]
    [SerializeField] private int maxVisibleAtOnce = 3;
    [Tooltip("Высота одного тоста в пикселях")]
    [SerializeField] private float slotHeight = 70f;
    [Tooltip("Отступ от верхнего края канваса до первого тоста")]
    [SerializeField] private float topOffset = 140f;
    [Tooltip("Ширина тоста")]
    [SerializeField] private float toastWidth = 380f;
    [Tooltip("Зазор между тостами по вертикали")]
    [SerializeField] private float slotSpacing = 8f;

    [Header("Цвета")]
    [SerializeField] private Color backgroundColor = new Color(0.08f, 0.05f, 0.12f, 0.92f);
    [SerializeField] private Color textColor = new Color(1f, 0.92f, 0.6f);

    private Canvas hostCanvas;
    private readonly List<ToastView> activeViews = new List<ToastView>();
    private readonly Queue<string> pendingTexts = new Queue<string>();

    private void Awake()
    {
        hostCanvas = GetComponentInParent<Canvas>();
        if (hostCanvas == null)
        {
            // Запасной поиск любого канваса в сцене (как FindObjectsByType в GameLoopManager).
            Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsSortMode.None);
            if (canvases != null && canvases.Length > 0) hostCanvas = canvases[0];
        }

        if (hostCanvas == null)
        {
            Debug.LogWarning("[UnlockToastUI] В сцене нет канваса — тосты показываться не будут. " +
                             "Повесьте компонент на объект под канвасом GameScene.");
            enabled = false;
        }
    }

    private void OnEnable()
    {
        MetaProgress.OnUnlocked += HandleUnlock;
        MetaProgress.OnMilestone += HandleMilestone;
    }

    private void OnDisable()
    {
        MetaProgress.OnUnlocked -= HandleUnlock;
        MetaProgress.OnMilestone -= HandleMilestone;
    }

    private void Update()
    {
        // Отладочный дамп мета-статистики — убедиться, что сейв копится.
        if (Input.GetKeyDown(KeyCode.F8))
        {
            Debug.Log(MetaProgress.GetDebugSummary());
        }
    }

    private void HandleUnlock(MetaProgress.UnlockInfo info)
    {
        Enqueue($"Новое открытие\n<size=80%>{info.displayName}</size>");
    }

    private void HandleMilestone(MetaProgress.MilestoneInfo info)
    {
        Enqueue($"Веха\n<size=80%>{info.title}</size>");
    }

    private void Enqueue(string text)
    {
        pendingTexts.Enqueue(text);
        TryShowNext();
    }

    private void TryShowNext()
    {
        while (activeViews.Count < maxVisibleAtOnce && pendingTexts.Count > 0)
        {
            string text = pendingTexts.Dequeue();
            int slot = activeViews.Count;
            activeViews.Add(new ToastView(this, text, slot));
        }
    }

    /// Вызывается тостом по завершению: освобождает слот и сдвигает очередь.
    private void OnViewFinished(ToastView view)
    {
        activeViews.Remove(view);
        TryShowNext();
    }

    // ===== Представление одного тоста =====
    // Сам создаёт GameObject (фон + текст) и управляет своим жизненным циклом
    // через корутину, запущенную на UnlockToastUI. Никаких внешних префабов.

    private class ToastView
    {
        private readonly UnlockToastUI owner;
        private readonly GameObject root;

        public ToastView(UnlockToastUI owner, string text, int slot)
        {
            this.owner = owner;

            root = new GameObject("UnlockToast");
            root.transform.SetParent(owner.hostCanvas.transform, false);

            var rt = root.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f); // верх-центр
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(owner.toastWidth, owner.slotHeight);
            rt.anchoredPosition = new Vector2(0f, -owner.topOffset - slot * (owner.slotHeight + owner.slotSpacing));

            var bg = root.AddComponent<Image>();
            bg.color = owner.backgroundColor;
            bg.raycastTarget = false;

            var txtGo = new GameObject("Text");
            txtGo.transform.SetParent(root.transform, false);
            var txtRt = txtGo.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(12f, 6f);
            txtRt.offsetMax = new Vector2(-12f, -6f);

            var txt = txtGo.AddComponent<TextMeshProUGUI>();
            txt.text = text;
            txt.alignment = TextAlignmentOptions.Center;
            txt.fontSize = 19f;
            txt.color = owner.textColor;
            txt.raycastTarget = false;

            var cg = root.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            cg.interactable = false;

            owner.StartCoroutine(Lifecycle(cg));
        }

        private IEnumerator Lifecycle(CanvasGroup cg)
        {
            yield return Fade(cg, 0f, 1f, owner.fadeDuration);
            yield return new WaitForSeconds(owner.visibleDuration);
            yield return Fade(cg, 1f, 0f, owner.fadeDuration);

            Finish();
        }

        private IEnumerator Fade(CanvasGroup cg, float from, float to, float duration)
        {
            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                cg.alpha = Mathf.Lerp(from, to, t / duration);
                yield return null;
            }
            cg.alpha = to;
        }

        private void Finish()
        {
            owner.OnViewFinished(this);
            if (root != null) Object.Destroy(root);
        }
    }
}
