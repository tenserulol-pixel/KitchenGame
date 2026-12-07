using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Отображение содержимого котла — иконки ингредиентов, лежащих в котле.
///
/// ДВА режима (выбирается автоматически):
///
/// РЕЖИМ 1 — UI-иконки через Layout Group (рекомендуется):
///   Заполни поле UI Contents Container → компонент сам создаёт Image-иконки
///   из спрайтов KitchenObjectSO.sprite (те же, что у иконок на тарелке) внутри
///   Layout Group на World Space Canvas над котлом. Список вручную заполнять
///   НЕ нужно: кратные ингредиенты тоже работают — по иконке на каждый экземпляр,
///   раскладкой целиком занимается Layout Group.
///
/// РЕЖИМ 2 — 3D-модели (старый): если UI Contents Container пуст, работает
///   прежняя схема — список kitchenObjectSOGameObjectList и переключение
///   заранее расставленных дочерних моделей SetActive'ем.
///
/// НАСТРОЙКА РЕЖИМА 1 В UNITY:
/// 1. На префабе котла: дочерний объект ContentsCanvas → Canvas (Render Mode =
///    World Space). Размер RectTransform ~ 300x100, Local Scale ~ (0.003, 0.003, 0.003)
///    — получится «плашка» ~0.9 x 0.3 мировых юнита. Подними над отверстием котла
///    и поверни к игроку (или добавь LookAtCamera — иконки всегда лицом к камере).
/// 2. Дочерний объект Icons (Rect Transform, Anchors: stretch/stretch) → добавь
///    HorizontalLayoutGroup (Spacing 8, Child Alignment: Middle Center,
///    Control Child Size OFF, Child Force Expand OFF) или GridLayoutGroup
///    (Constraint: Fixed Column Count = 3 — лишние иконки завернутся во второй ряд).
/// 3. Повесь этот компонент на ContentsCanvas и перетащи Icons в поле
///    UI Contents Container. Поле Stove Counter можно оставить пустым.
/// 4. Убедись, что у каждого кладомого в котёл KitchenObjectSO задан Sprite —
///    он и станет иконкой. Без спрайта в консоли будет Warning, иконка пропущена.
/// </summary>
public class CauldronContentsVisual : MonoBehaviour
{
    [Serializable]
    public struct KitchenObjectSO_GameObject
    {
        public KitchenObjectSO kitchenObjectSO;
        public GameObject gameObject;
    }

    [Header("Общее")]
    [Tooltip("Котёл, содержимое которого показываем. Пусто = StoveCounter в родителях.")]
    [SerializeField] private StoveCounter stoveCounter;

    [Header("Режим 1 — UI-иконки на World Space Canvas (Layout Group)")]
    [Tooltip("RectTransform-контейнер с Layout Group (дочерний объект World Space Canvas " +
             "над котлом). Заполнен — работает UI-режим, список 3D-моделей не используется.")]
    [SerializeField] private RectTransform uiContentsContainer;
    [Tooltip("Размер одной UI-иконки (ширина x высота в пикселях канваса).")]
    [SerializeField] private Vector2 uiIconSize = new Vector2(56f, 56f);
    [Tooltip("Спрайт-подложка под иконкой (кружок / скруглённый квадрат). " +
             "Пусто = простая полупрозрачная тёмная плашка.")]
    [SerializeField] private Sprite uiIconBackgroundSprite;
    [Tooltip("Цвет подложки под иконкой.")]
    [SerializeField] private Color uiIconBackgroundColor = new Color(0f, 0f, 0f, 0.55f);
    [Tooltip("Зазор между краем подложки и спрайтом ингредиента (в пикселях канваса).")]
    [SerializeField] private float uiIconPadding = 6f;
    [Tooltip("Плавное «выпрыгивание» иконки при появлении (масштаб 0.6 -> 1 за 0.12 c).")]
    [SerializeField] private bool uiPopAnimation = true;

    [Header("Режим 2 — 3D-модели (если UI-контейнер не задан)")]
    [Tooltip("Слоты иконок: KitchenObjectSO ингредиента + выключенный объект-иконка " +
             "на префабе котла. Для кратных ингредиентов — по слоту на каждый экземпляр.")]
    [SerializeField] private List<KitchenObjectSO_GameObject> kitchenObjectSOGameObjectList;

    // Иконки, созданные в UI-режиме (чистятся при каждом обновлении списка).
    private readonly List<GameObject> spawnedUiIcons = new List<GameObject>();

    private void Start()
    {
        if (stoveCounter == null)
        {
            stoveCounter = GetComponentInParent<StoveCounter>();
        }

        if (stoveCounter == null)
        {
            Debug.LogError("[CauldronContentsVisual] StoveCounter не найден — иконки содержимого " +
                           "котла работать не будут. Перетащи котёл (StoveCounter) в поле " +
                           "Stove Counter или повесь компонент дочерним объектом котла.");
            return;
        }

        if (uiContentsContainer != null && uiContentsContainer.GetComponent<LayoutGroup>() == null)
        {
            Debug.LogWarning($"[CauldronContentsVisual] '{name}': на UI Contents Container нет " +
                             "Layout Group (Horizontal/Vertical/Grid) — иконки лягут в одну точку. " +
                             "Добавь Layout Group на контейнер.");
        }

        stoveCounter.OnIngredientsChanged += StoveCounter_OnIngredientsChanged;

        // Первичная синхронизация: котёл после загрузки сцены всегда пуст,
        // но метод идемпотентен — просто убирает все иконки.
        RefreshVisual(stoveCounter.GetCurrentIngredients());
    }

    private void OnDestroy()
    {
        if (stoveCounter != null)
        {
            stoveCounter.OnIngredientsChanged -= StoveCounter_OnIngredientsChanged;
        }
    }

    private void StoveCounter_OnIngredientsChanged(object sender, StoveCounter.OnIngredientsChangedEventArgs e)
    {
        RefreshVisual(e.ingredients);
    }

    /// <summary>
    /// Выбор режима отображения и обновление иконок.
    /// </summary>
    private void RefreshVisual(IReadOnlyList<KitchenObjectSO> ingredients)
    {
        if (uiContentsContainer != null)
        {
            RefreshUiIcons(ingredients);
        }
        else
        {
            RefreshModelIcons(ingredients);
        }
    }

    // === РЕЖИМ 1: UI-иконки через Layout Group ===

    /// <summary>
    /// UI-режим: пересоздаёт иконки-Image из KitchenObjectSO.sprite внутри
    /// контейнера с Layout Group. По одной иконке на каждый экземпляр ингредиента
    /// (кратность поддерживается автоматически), раскладкой занимается Layout Group.
    /// </summary>
    private void RefreshUiIcons(IReadOnlyList<KitchenObjectSO> ingredients)
    {
        ClearSpawnedUiIcons();

        if (ingredients == null || ingredients.Count == 0)
        {
            return;
        }

        foreach (KitchenObjectSO ingredient in ingredients)
        {
            if (ingredient == null) continue;

            if (ingredient.sprite == null)
            {
                Debug.LogWarning($"[CauldronContentsVisual] '{name}': у KitchenObjectSO " +
                                 $"'{ingredient.objectName}' не задан Sprite — иконка пропущена. " +
                                 "Заполни поле Sprite в ассете ингредиента.");
                continue;
            }

            spawnedUiIcons.Add(CreateUiIcon(ingredient.sprite));
        }
    }

    /// <summary>
    /// Создаёт одну иконку: подложка (Image) + спрайт ингредиента (внутренний Image
    /// с полем по краям). Размер задаётся и через RectTransform, и через LayoutElement —
    /// чтобы работать при любых настройках Layout Group.
    /// </summary>
    private GameObject CreateUiIcon(Sprite glyphSprite)
    {
        // 1) Подложка — корневой объект иконки.
        GameObject root = new GameObject("IngredientIcon", typeof(Image), typeof(LayoutElement));
        root.transform.SetParent(uiContentsContainer, false);

        RectTransform rootRect = root.GetComponent<RectTransform>();
        rootRect.sizeDelta = uiIconSize;

        LayoutElement layoutElement = root.GetComponent<LayoutElement>();
        layoutElement.preferredWidth = uiIconSize.x;
        layoutElement.preferredHeight = uiIconSize.y;
        layoutElement.minWidth = uiIconSize.x;
        layoutElement.minHeight = uiIconSize.y;

        Image backgroundImage = root.GetComponent<Image>();
        backgroundImage.sprite = uiIconBackgroundSprite; // может быть пусто — будет цветная плашка
        backgroundImage.color = uiIconBackgroundColor;
        backgroundImage.raycastTarget = false;

        // 2) Спрайт ингредиента внутри подложки, с зазором uiIconPadding по краям.
        GameObject glyph = new GameObject("Glyph", typeof(Image));
        glyph.transform.SetParent(root.transform, false);

        RectTransform glyphRect = glyph.GetComponent<RectTransform>();
        glyphRect.anchorMin = Vector2.zero;
        glyphRect.anchorMax = Vector2.one;
        glyphRect.offsetMin = new Vector2(uiIconPadding, uiIconPadding);
        glyphRect.offsetMax = new Vector2(-uiIconPadding, -uiIconPadding);

        Image glyphImage = glyph.GetComponent<Image>();
        glyphImage.sprite = glyphSprite;
        glyphImage.preserveAspect = true;
        glyphImage.raycastTarget = false;

        if (uiPopAnimation)
        {
            StartCoroutine(PopInAnimation(root.transform));
        }

        return root;
    }

    /// <summary>
    /// Лёгкая анимация появления: масштаб 0.6 -> 1 за ~0.12 секунды (ease-out).
    /// Масштаб не влияет на Layout Group (тот считает по прямоугольникам) — безопасно.
    /// </summary>
    private IEnumerator PopInAnimation(Transform iconTransform)
    {
        const float duration = 0.12f;
        const float startScale = 0.6f;
        float t = 0f;

        if (iconTransform == null) yield break;
        iconTransform.localScale = Vector3.one * startScale;

        while (t < 1f)
        {
            yield return null;
            t += Time.deltaTime / duration;

            if (iconTransform == null) yield break; // иконку уже удалили — выходим

            float clamped = Mathf.Clamp01(t);
            float eased = 1f - (1f - clamped) * (1f - clamped); // ease-out quadratic
            iconTransform.localScale = Vector3.Lerp(Vector3.one * startScale, Vector3.one, eased);
        }

        if (iconTransform != null)
        {
            iconTransform.localScale = Vector3.one;
        }
    }

    private void ClearSpawnedUiIcons()
    {
        foreach (GameObject icon in spawnedUiIcons)
        {
            if (icon != null)
            {
                Destroy(icon);
            }
        }
        spawnedUiIcons.Clear();
    }

    // === РЕЖИМ 2: 3D-модели (прежняя логика) ===

    /// <summary>
    /// Показ 3D-иконок по списку: все иконки гаснут, затем для каждого ингредиента
    /// включается первая СВОБОДНАЯ иконка его типа — так поддерживаются кратные
    /// ингредиенты (две одинаковые иконки = два одинаковых ингредиента в котле).
    /// </summary>
    private void RefreshModelIcons(IReadOnlyList<KitchenObjectSO> ingredients)
    {
        // 1) Гасим всё.
        foreach (KitchenObjectSO_GameObject entry in kitchenObjectSOGameObjectList)
        {
            if (entry.gameObject != null)
            {
                entry.gameObject.SetActive(false);
            }
        }

        if (ingredients == null || ingredients.Count == 0)
        {
            return;
        }

        // 2) Включаем по одному слоту на каждый ингредиент из котла.
        foreach (KitchenObjectSO ingredient in ingredients)
        {
            if (ingredient == null) continue;

            bool slotFound = false;

            foreach (KitchenObjectSO_GameObject entry in kitchenObjectSOGameObjectList)
            {
                if (entry.kitchenObjectSO == ingredient
                    && entry.gameObject != null
                    && !entry.gameObject.activeSelf)
                {
                    entry.gameObject.SetActive(true);
                    slotFound = true;
                    break;
                }
            }

            if (!slotFound)
            {
                Debug.LogWarning($"[CauldronContentsVisual] '{name}': в списке иконок нет свободного слота для " +
                                 $"'{ingredient.objectName}'. Добавь дочерний объект-иконку в список " +
                                 "(для кратных ингредиентов — по одному слоту на каждый экземпляр).");
            }
        }
    }
}
