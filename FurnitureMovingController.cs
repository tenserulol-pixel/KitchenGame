using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Позволяет игроку поднимать и переставлять любые BaseCounter
/// во время фазы подготовки дня.
///
/// Управление:
/// T — поднять выбранный объект / подтвердить новое место.
/// Escape — отменить перенос и вернуть объект обратно.
///
/// Автокоррекция относительно стен (v2):
/// Призрак мебели НЕ заходит в стены — он остаётся на последнем корректном
/// месте, а подтверждение «в стену» блокируется. Работает в двух режимах:
///
/// 1) АВТО (wallMask = Nothing, по умолчанию): стены определяются сами,
///    настройка сцены НЕ нужна. Стеной считается любой коллайдер, который
///    НЕ является: мебелью (BaseCounter), стулом (Chair), игроком (Player),
///    клиентом (CustomerAI), динамическим физическим телом (дверное полотно)
///    или полом (плоский коллайдер под мебелью).
///
/// 2) Слои (wallMask != Nothing): стенами считаются ТОЛЬКО коллайдеры
///    выбранных слоёв. Ручной режим для тех, кто хочет жёстко задать,
///    что считать стеной (например, слой Wall).
///
/// ★ v2.1 (диагностика и интеграция):
/// - Призрак больше не молчит: если прыжок к ячейке заблокирован, в Console
///   раз в полсекунды пишется ТОЧНАЯ причина — «ячейка занята 'X'» или
///   «стена: коллайдер 'Y' (слой Z)». Это мгновенно вскрывает причины вида
///   «автопостановка перестала работать»: забытый статичный декор, кинематичная
///   створка двери, случайный коллайдер и т.п.
/// - GridPositioningSystem ищется лениво (ResolveInstance): если Instance
///   потерян (объект отключён/задублирован), система восстанавливается сама,
///   а в Console падает явный Warning с причиной.
/// - Перенос DiningTable теперь вызывает DisableNavMeshObstacle/EnableNavMeshObstacle
///   (DiningTable v7 их предоставляет и ожидает этих вызовов): раньше carving-дыра
///   в NavMesh таскалась за столом и ломала пути клиентов после перестановки.
/// - Клавиши переноса глушатся и при открытом черновике карт (IsDraftActive):
///   раньше гасилась только ходьба игрока, а T продолжал работать под гримуаром.
///
/// ★ v2.2 (запрет наложения мебели):
/// - Раньше пересечение мебели с мебелью отслеживала ТОЛЬКО сетка (одна pivot-ячейка
///   на предмет): станция шире ячейки, съехавший с центра pivot или незарегистрированный
///   объект сеткой не ловились — и станции можно было ставить друг в друга.
///   Теперь есть ФИЗИЧЕСКАЯ проверка: призрак не заходит в место, где его бокс
///   пересекает коллайдеры ЧУЖОЙ мебели (BaseCounter/Chair), а подтверждение такой
///   постановки блокируется с логом «место занято мебелью 'X'».
/// - Попутно: KitchenObject (тарелки/ингредиенты на станциях) больше не считается
///   стеной — раньше крупный предмет на соседней станции мог ложно заморозить призрак.
///
/// ★ v2.3 (поворот, подсветка призрака, звуки, постановка покупок):
/// - R — поворот призрака на 90° (шаг настраивается). Проверки стен и чужой
///   мебели стали поворотозависимыми: проверочный бокс вращается вместе с
///   предметом (раньше там стоял Quaternion.identity — с поворотом станцию
///   можно было «просунуть» в стену боком).
/// - Призрак подкрашивается: зелёный — место можно подтвердить, красный —
///   нельзя (стена/чужая мебель). Подкраска через MaterialPropertyBlock:
///   инстансы материалов не плодятся, на выходе из переноса блок снимается.
/// - Звуки: подъём, постановка, отказ (клипы в инспекторе; пусто — тихо).
/// - ПОСТАНОВКА ПОКУПОК: ShopManager больше не бросает купленный предмет в
///   первую попавшуюся ячейку — он передаёт инстанс сюда
///   (BeginPlacingPurchasedItem), и игрок сам ставит его как призрак.
///   Золото списывается ТОЛЬКО после подтверждения места
///   (ShopManager.CompletePendingPurchase); Escape — покупка отменяется,
///   инстанс уничтожается, деньги не тронуты.
///
/// Переключение стульев (убрать/вернуть) сюда не входит — оно висит
/// на обычной кнопке E через DiningTable.Interact(), см. этот файл.
///
/// После ЛЮБОЙ постановки мебели ВСЕ столы сцены перепроверяют своих стульев
/// (RecheckAllTableChairs): поставленная мебель могла перекрыть чужой стул.
///
/// ★ v2.4 (фича «Стены по рёбрам сетки» — прилипание между клеток и к друг другу):
/// - Предметы с маркером WallPiece (стены) переносятся по-особому: призрак
///   прилипает не к центрам ячеек, а к РЁБРАМ сетки — границам МЕЖДУ клетками,
///   и его длинная ось автоматически ложится вдоль ребра (0/90°).
/// - ПРИЛИПАНИЕ «К ДРУГ ДРУГУ»: соседние коллинеарные рёбра дают точный стык
///   торцами, перпендикулярные встречаются в узле; плюс магнит — ребро рядом
///   с уже стоящей стеной «притягивает» призрак (×0.5 к дистанции), и линия
///   стен продолжается естественно.
/// - R у стены переключает принудительную ориентацию: авто → вдоль X → вдоль Z
///   (у обычной мебели R по-прежнему крутит призрак на rotationStepDegrees).
/// - Конфликт «две стены на одном ребре» ловит рёберный реестр сетки;
///   лёгкое касание стен друг другом при стыковке физикой НЕ блокируется.
/// - Постановка купленной стены из лавки идёт по тому же рёберному пути.
///
/// ★ v2.5 (запрет переноса стен игроком):
/// - Попытка поднять стену по T (TryStartMoving) блокируется: стены ставятся
///   только в редакторе сцены (GridSnapEditor).
/// - Вся стеновая механика призрака (рёбра, магнит, R-ориентация) сохранена —
///   она не активна в рантайме (стены игрок не двигает), но код остаётся
///   для совместимости (isMovingWall, TrySnapWorldToWallEdge).
///
/// ★ v2.6 (стены полностью вне рук игрока):
/// - BeginPlacingPurchasedItem ОТКАЗЫВАЕТ стеновым товарам: покупка и постановка
///   стен игроком запрещены на уровне ShopManager.TryBuyItem (v1.6) и скрыты
///   из витрины (ShopUI), а это вторая линия обороны — если стеновой предмет
///   каким-то путём дошёл до призрачной постановки, она не начнётся, инстанс
///   уничтожит вызывающий код, золото не спишется (CompletePendingPurchase не звался).
/// - Стены живут только в редакторе Unity: расстановка — GridSnapEditor,
///   в игре они часть декораций.
///
/// ★ v2.7 (текст лога + стены без BaseCounter):
/// - Лог у T-гейта больше не упоминает лавку («расстановка стен — в редакторе
///   ИЛИ ЧЕРЕЗ ЛАВКУ» — устарело: с ShopManager v1.6 лавка стены не продаёт).
/// - WallPiece.IsWall теперь принимает Component (WallPiece v1.1) — гейты
///   работают и для стен, с которых сняли BaseCounter (у таких стен игрок
///   и так не может её выделить — луч ищет только BaseCounter).
///
/// ★ v2.8 (единые правила у стены: генератор ↔ ручной перенос):
/// - РАСХОЖДЕНИЕ: BSP-генератор ставит станции у стен чисто по клеткам (без
///   физики), а ручной перенос проверяет место физическим OverlapBox с
///   зазором wallClearance (0.05 м). Стены стоят НА рёбрах сетки и торчат
///   внутрь клетки на полтолщины (толщина 0.2 м → клин 0.1 м): у «стандартной»
///   станции (footprint ~ клетка) бокс всегда задевал этот клин — и клетки
///   у стен, куда генератор спокойно ставит станции, для ручного переноса
///   были всегда «в стене».
/// - ФИКС: если место заблокировала стена с маркером WallPiece, проверочный
///   бокс дополнительно сжимается на полтолщины ЭТОЙ стены + 2 см — клин
///   прощается (второй проход TryScanWallBlock). Реальное пересечение тела
///   стены (мебель шире клетки, перпендикулярная стена, стена лицом) и любой
///   декор без WallPiece блокируются по-прежнему.
///
/// ★ v2.9 (запрет постановки «СКВОЗЬ СТЕНУ»):
/// - ДЫРА: проверялось только МЕСТО постановки (OverlapBox у призрака), но не
///   ПУТЬ от игрока к этому месту. Ячейка за стеной сама по себе свободна и
///   ничего не пересекает — поэтому предмет можно было «продавить» сквозь
///   стену: маленькие предметы (бокс не доставал до клина стены) — всегда,
///   полноразмерные станции — с v2.8, когда клин WallPiece стал прощаться.
///   Отсюда симптом «сквозь НЕКОТОРЫЕ стены поставить можно»: зависело от
///   геометрии предмета и того, прощается ли клин конкретной стены.
/// - ФИКС: IsPlacementBlocked теперь проверяет и ПУТЬ: луч от игрока к
///   месту постановки на высоте 1 м. Перекрывать путь может то же, что и
///   место (стены, рамы, статичный декор); мебель, стулья, игрок, клиенты,
///   предметы на станциях, пол и динамические тела (открытая створка двери)
///   путь не перекрывают. Запертая створка кинематична — перекрывает, ровно
///   как и в проверке места. Ручной режим wallMask: путь перекрывают только
///   коллайдеры выбранных слоёв.
/// - v2.8 НЕ откатывает: место у стены, до которого можно дотянуться по
///   прямой БЕЗ пересечения стены, ставится как раньше. Если цель за стеной —
///   призрак остаётся на последнем корректном месте и красится, а лог говорит
///   «сквозь стену ставить нельзя»; обойди стену и подтверждай с той стороны.
///
/// ★ v2.10 (запрет постановки НА ИГРОКА/СИДЯЩЕГО ГОСТЯ):
/// - ДЫРА: игрок и клиенты сознательно исключены из проверок стен и мебели
///   (иначе призрак замирал бы рядом с самим собой / при пробегающем мимо
///   госте), но НИГДЕ не проверялись отдельно. Подтверждение (T) спокойно
///   ставило станцию прямо на персонажа — и он застревал внутри её
///   коллайдера: капсульные касты движения ловили станцию как стену со всех
///   сторон, вылезти было нельзя.
/// - ФИКС: IsPlacementBlocked добавил четвёртый род причин — место,
///   пересекающее капсулу ИГРОКА или СИДЯЩЕГО гостя (тот не может уйти сам),
///   блокируется: призрак краснеет и не подтверждается. Идущие гости мягкие
///   (тот же критерий, что у движения игрока: CustomerPhysicsAgent без
///   IsSeated) — они уйдут сами и перестановку не замораживают.
///
/// ★ v2.11 (клампы NonAlloc): во всех циклах по буферам OverlapBoxNonAlloc /
/// RaycastNonAlloc (TryScanWallBlock в обоих режимах, IsOverlappingOtherFurniture,
/// IsPathCrossingWall) счётчик попаданий клампится к длине буфера — NonAlloc
/// возвращает ОБЩЕЕ число попаданий, и на переполненной кухне (16+ коллайдеров
/// в проверочном боксе) цикл уходил за границы буфера с IndexOutOfRangeException.
/// Тот же класс бага, что уже ловили в Player.cs при движении.
/// </summary>
public class FurnitureMovingController : MonoBehaviour
{
    // Синглтон по тому же образцу, что и Player/GameLoopManager/GridPositioningSystem —
    // нужен, чтобы Player.cs мог проверить, не несёт ли игрок сейчас мебель, и на время
    // отключить притяжение к другим станциям.
    public static FurnitureMovingController Instance { get; private set; }

    [Header("Управление")]
    [SerializeField] private KeyCode moveFurnitureKey = KeyCode.T;
    [SerializeField] private KeyCode cancelKey = KeyCode.Escape;

    [Header("Настройки переноса")]
    [SerializeField] private float placementDistance = 2f;

    [Header("Стены (автокоррекция призрака)")]
    [Tooltip("Nothing (0) = АВТО-режим: стены определяются сами (любой коллайдер, " +
             "кроме мебели/стульев/игроков/клиентов/дверного полотна/пола). " +
             "Настройка сцены не требуется. Если выбрать слои — стенами " +
             "считаются ТОЛЬКО они (ручной режим).")]
    [SerializeField] private LayerMask wallMask = 0;
    [Tooltip("Допустимый зазор в метрах. Проверочный бокс сжимается на эту " +
             "величину с каждой стороны — касание стены или соседней мебели " +
             "вплотную не блокирует постановку, только реальное пересечение.")]
    [SerializeField] private float wallClearance = 0.05f;

    [Header("Диагностика")]
    [Tooltip("Писать в Console причину, по которой призрак не идёт в ячейку " +
             "(занята другим объектом / стена). Раз в 0.5 с, только пока блокирует.")]
    [SerializeField] private bool logBlockedReasons = true;

    [Header("Поворот мебели (★ v2.3)")]
    [Tooltip("Клавиша поворота призрака во время переноса и постановки покупки")]
    [SerializeField] private KeyCode rotateFurnitureKey = KeyCode.R;
    [Tooltip("Шаг поворота в градусах. 90 — классика для сетки; мебель с асимметричным " +
             "пивотом лучше смотрится именно на кратных 90 поворотах")]
    [SerializeField] private float rotationStepDegrees = 90f;

    [Header("Подсветка призрака (★ v2.3)")]
    [Tooltip("Цвет, в который подмешивается окраска мебели, когда место ПОДХОДИТ")]
    [SerializeField] private Color validGhostTint = new Color(0.35f, 1f, 0.45f, 1f);
    [Tooltip("Цвет, когда место занято стеной/мебелью — подтверждение будет заблокировано")]
    [SerializeField] private Color invalidGhostTint = new Color(1f, 0.3f, 0.25f, 1f);
    [Range(0f, 1f)]
    [Tooltip("Сила подкраски: 0 — не красить вовсе, 1 — полностью перекрыть родной цвет")]
    [SerializeField] private float ghostTintStrength = 0.5f;

    [Header("Звуки (★ v2.3)")]
    [Tooltip("Звук подъёма мебели (и выдачи покупки на постановку). Пусто — без звука")]
    [SerializeField] private AudioClip pickupSound;
    [Tooltip("Звук успешной постановки")]
    [SerializeField] private AudioClip placeSound;
    [Tooltip("Звук отказа (подтверждение на недопустимом месте)")]
    [SerializeField] private AudioClip blockedSound;

    private BaseCounter movingCounter;
    private Vector3 originalWorldPosition;

    // ★ v2: ВСЕ коллайдеры переносимого предмета, включая дочерние объекты.
    // В v1 брали только GetComponent<Collider>() с корня — если коллайдер префаба
    // висит на дочернем объекте, проверка стен молча отключалась.
    private Collider[] movingColliders = new Collider[0];

    // Геометрия проверочного бокса: смещение центра относительно pivot предмета
    // и полуразмеры. Снимается ОДИН раз в момент подъёма — ДО выключения
    // коллайдеров (у выключенного коллайдера bounds нулевые — баг v1), а в
    // приоритетном источнике (BoxCollider.size/center) от состояния enabled
    // вообще ничего не зависит.
    private Vector3 wallBoxOffset;
    private Vector3 wallBoxHalfExtents;
    private bool wallBoxValid;

    // Переиспользуемый буфер для OverlapBoxNonAlloc — ноль аллокаций в кадр.
    private static readonly Collider[] wallOverlapBuffer = new Collider[16];

    // ★ v2.1: кэш сетки (ленивое восстановление через ResolveInstance)
    // и состояние троттлинга диагностических логов.
    private GridPositioningSystem grid;
    private float blockLogTimer;
    private Vector2Int lastBlockedCell;
    private bool hasBlockedCell;

    // ★ v2.1: последний коллайдер-«стена», найденный проверкой, — для лога причины.
    private Collider lastWallHit;

    // ★ v2.2: последний коллайдер ЧУЖОЙ мебели, найденный проверкой наложения, — для лога причины.
    private Collider lastFurnitureHit;

    // ★ v2.9: последний коллайдер, перекрывший ПУТЬ от игрока к месту
    // постановки (луч пути), — для лога причины «сквозь стену». Чистится
    // в IsPlacementBlocked, как и остальные причины.
    private Collider lastPathWallHit;

    // ★ v2.10: последний коллайдер игрока или сидящего гостя, найденный
    // проверкой постановки «на персонажа», — для лога причины. Чистится
    // в IsPlacementBlocked, как и остальные причины.
    private Collider lastPlayerHit;

    // ★ v2.10: зазор между боксом предмета и капсулой персонажа при проверке
    // постановки: вплотную к игроку ставить МОЖНО (касание не блокирует),
    // пересекать его капсулу — нельзя.
    private const float PlayerOverlapClearance = 0.05f;

    // ★ v2.9: высота луча проверки пути над полом (м). Стены — вертикальные
    // коллайдеры высотой ~2.5 м, игрок в этой игре живёт от пола — луч на 1 м
    // ловит именно стены/рамы и не цепляет ни пол, ни верхние перекладины проёмов.
    private const float PathCheckHeight = 1.0f;

    // ★ v2.9: переиспользуемый буфер для RaycastNonAlloc (луч «игрок → место»;
    // у Physics.Linecast нет NonAlloc-перегрузки) — ноль аллокаций в кадр.
    private static readonly RaycastHit[] pathHitBuffer = new RaycastHit[16];

    // ★ v2.1: ссылка на стол с NavMeshObstacle, поднятый прямо сейчас, — чтобы
    // гарантированно вернуть obstacle при подтверждении И при отмене.
    private DiningTable liftedTableWithObstacle;

    // ★ v2.3: поворот призрака. capturedRotation — поворот предмета в МОМЕНТ
    // подъёма: смещение проверочного бокса (wallBoxOffset) снималось именно в
    // этой ориентации. Чтобы получить корректный оффсет в текущей ориентации,
    // домножаем на дельту «текущий поворот * inverse(захваченный)».
    private Quaternion capturedRotation = Quaternion.identity;

    // ★ v2.3: подсветка призрака. Рендеры и их родные цвета снимаются один раз
    // при подъёме; MaterialPropertyBlock не плодит инстансы материалов,
    // а на выходе из переноса снимается целиком (SetPropertyBlock(null)).
    private Renderer[] movingRenderers = new Renderer[0];
    private readonly List<Color> originalRendererColors = new List<Color>();
    private readonly List<bool> originalColorUsesBaseColor = new List<bool>();
    private bool? lastGhostValid; // null = ещё не красили в этот перенос
    private MaterialPropertyBlock tintBlock;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP/HDRP
    private static readonly int ColorId = Shader.PropertyToID("_Color");         // Built-in

    // ★ v2.3: режим постановки КУПЛЕННОГО предмета. Отличается от обычного
    // переноса тем, что: (1) предмет freshly-спавнен из префаба магазина;
    // (2) деньги ещё НЕ списаны — списание происходит после подтверждения места
    // через ShopManager.CompletePendingPurchase; (3) Escape уничтожает инстанс,
    // а не возвращает его на исходное место.
    private ShopItemSO purchasedItemContext;

    // ★ v2.4: стена-призрак. isMovingWall включает рёберный режим снапа;
    // lastSnappedEdge/hasSnappedEdge — ребро, на которое призрак прилип сейчас;
    // wallOrientationOverride — принудительная ориентация (R): 0 авто,
    // 1 = только AlongX, 2 = только AlongZ.
    private bool isMovingWall;
    private GridPositioningSystem.WallEdgeKey lastSnappedEdge;
    private bool hasSnappedEdge;
    private int wallOrientationOverride;

    /// <summary>★ v2.3: идёт ли сейчас постановка купленного в магазине предмета.</summary>
    public bool IsPlacingPurchase => purchasedItemContext != null;

    private bool IsMoving => movingCounter != null;

    // Публичный флаг для других систем (сейчас — для Player.HandleCounterSnap)
    public bool IsCarryingFurniture => IsMoving;

    private void Awake()
    {
        Instance = this;
    }

    private void Update()
    {
        if (GameLoopManager.Instance == null ||
            !GameLoopManager.Instance.IsPreparationActive())
        {
            if (IsMoving)
            {
                CancelMove();
            }

            return;
        }

        // Модальный экран (гримуар/магазин) открыт: клавиши переноса глушатся,
        // перенос замирает на месте — до закрытия экрана.
        // ★ v2.1: магазин теперь честно Push'ит блокировку, а черновик карт
        // гейтится напрямую через IsDraftActive (он блокировку не pus'ит).
        if (GameLoopManager.Instance.IsUiInputLocked)
        {
            return;
        }

        if (UpgradeManager.Instance != null && UpgradeManager.Instance.IsDraftActive)
        {
            return;
        }

        if (!IsMoving)
        {
            if (Input.GetKeyDown(moveFurnitureKey))
            {
                TryStartMoving();
            }
        }
        else
        {
            UpdateGhostPosition();

            // ★ v2.3: поворот работает и при переносе, и при постановке покупки.
            // ★ v2.4: у стены R не крутит призрак — переключает принудительную
            // ориентацию ребра (у стены поворот диктует само ребро).
            if (Input.GetKeyDown(rotateFurnitureKey))
            {
                if (isMovingWall)
                {
                    CycleWallOrientationOverride();
                }
                else
                {
                    RotateGhost();
                }
            }

            if (Input.GetKeyDown(moveFurnitureKey))
            {
                TryConfirmPlacement();
            }
            else if (Input.GetKeyDown(cancelKey))
            {
                CancelMove();
            }
        }
    }

    /// <summary>
    /// ★ v2.1: ленивое получение сетки с самовосстановлением. Если Instance
    /// потерян (объект GridPositioningSystem отключён/удалён/задублирован),
    /// ResolveInstance ищет его по сцене и пишет явный Warning — молчаливого
    /// «перестало работать» больше не бывает.
    /// </summary>
    private bool EnsureGrid()
    {
        if (grid != null)
        {
            return true;
        }

        grid = GridPositioningSystem.ResolveInstance();
        return grid != null;
    }

    /// <summary>
    /// ★ v2.3: поворачивает призрак на один шаг. Валидность места после
    /// поворота могла измениться — цвет призрака обновится в UpdateGhostPosition
    /// этого же/следующего кадра, а подтверждение честно перепроверяет физику.
    /// </summary>
    private void RotateGhost()
    {
        if (movingCounter == null) return;

        movingCounter.transform.Rotate(0f, rotationStepDegrees, 0f);
    }

    /// <summary>
    /// ★ v2.3: дельта поворота «текущий − захваченный». Смещение центра
    /// проверочного бокса (wallBoxOffset) снималось в ориентации capturedRotation,
    /// поэтому в текущей ориентации его нужно довернуть этой дельтой.
    /// </summary>
    private Quaternion GetCurrentBoxRotation()
    {
        return movingCounter != null
            ? movingCounter.transform.rotation * Quaternion.Inverse(capturedRotation)
            : Quaternion.identity;
    }

    /// <summary>
    /// ★ v2.3: снимает рендеры предмета и их родные цвета (до первой подкраски).
    /// Ключ цвета зависит от пайплайна: _BaseColor (URP/HDRP) или _Color (Built-in).
    /// </summary>
    private void CaptureRenderersForTint()
    {
        originalRendererColors.Clear();
        originalColorUsesBaseColor.Clear();

        movingRenderers = movingCounter.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer rend in movingRenderers)
        {
            Material sharedMat = rend != null ? rend.sharedMaterial : null;

            if (sharedMat != null && sharedMat.HasProperty(BaseColorId))
            {
                originalRendererColors.Add(sharedMat.GetColor(BaseColorId));
                originalColorUsesBaseColor.Add(true);
            }
            else if (sharedMat != null && sharedMat.HasProperty(ColorId))
            {
                originalRendererColors.Add(sharedMat.GetColor(ColorId));
                originalColorUsesBaseColor.Add(false);
            }
            else
            {
                // Нестандартный шейдер — красить нечем, но индексы держим параллельно.
                originalRendererColors.Add(Color.white);
                originalColorUsesBaseColor.Add(false);
            }
        }

        lastGhostValid = null;
    }

    /// <summary>★ v2.3: подкрасить призрак зелёным/красным. Перекрашиваем только при смене состояния.</summary>
    private void ApplyGhostTint(bool valid)
    {
        if (lastGhostValid.HasValue && lastGhostValid.Value == valid) return;

        lastGhostValid = valid;

        if (tintBlock == null) tintBlock = new MaterialPropertyBlock();

        Color tint = valid ? validGhostTint : invalidGhostTint;

        for (int i = 0; i < movingRenderers.Length; i++)
        {
            Renderer rend = movingRenderers[i];

            if (rend == null) continue;

            rend.GetPropertyBlock(tintBlock);
            tintBlock.SetColor(
                originalColorUsesBaseColor[i] ? BaseColorId : ColorId,
                Color.Lerp(originalRendererColors[i], tint, ghostTintStrength));
            rend.SetPropertyBlock(tintBlock);
        }
    }

    /// <summary>★ v2.3: снять подкраску — предмет снова выглядит как обычно.</summary>
    private void ClearGhostTint()
    {
        for (int i = 0; i < movingRenderers.Length; i++)
        {
            if (movingRenderers[i] != null)
            {
                movingRenderers[i].SetPropertyBlock(null);
            }
        }

        movingRenderers = new Renderer[0];
        lastGhostValid = null;
    }

    /// <summary>★ v2.3: проиграть клип в мировой точке. Пустой клип — тихо, без ошибок.</summary>
    private static void PlaySoundAt(AudioClip clip, Vector3 position)
    {
        if (clip == null) return;

        AudioSource.PlayClipAtPoint(clip, position);
    }

    /// <summary>
    /// ★ v2.3: начать ПОСТАНОВКУ КУПЛЕННОГО предмета. Вызывается ShopManager'ом
    /// сразу после Instantiate префаба товара. Деньги ещё НЕ списаны: они спишутся
    /// только при успешном подтверждении места (см. TryConfirmPlacement), а Escape
    /// уничтожит инстанс без списания.
    /// </summary>
    public bool BeginPlacingPurchasedItem(ShopItemSO item, BaseCounter instance)
    {
        if (item == null || instance == null)
        {
            return false;
        }

        // ★ v2.6: стены игрок не покупает и не ставит — расстановка только в
        // редакторе Unity (GridSnapEditor). Страховка поверх гейта в
        // ShopManager.TryBuyItem: если стеновой товар каким-то путём дошёл до
        // призрачной постановки — отказываем, вызывающий код (TryBeginGhostPurchase)
        // уничтожит инстанс; золото не тронуто (CompletePendingPurchase не звался).
        if (WallPiece.IsWall(instance))
        {
            Debug.LogWarning($"[FurnitureMoving] '{instance.name}' — стены не ставятся игроком " +
                             "(расстановка стен — только в редакторе Unity).");
            return false;
        }

        if (IsMoving)
        {
            Debug.LogWarning("[FurnitureMoving] Нельзя начать постановку покупки — " +
                             "сейчас уже переносится другая мебель.");
            return false;
        }

        movingCounter = instance;
        purchasedItemContext = item;
        originalWorldPosition = instance.transform.position;
        capturedRotation = instance.transform.rotation;

        // ★ v2.4: купленная стена ставится по рёбрам — как и переносимая.
        isMovingWall = WallPiece.IsWall(instance);
        wallOrientationOverride = 0;
        hasSnappedEdge = false;

        // Купленному столу глушим NavMeshObstacle на время призрака — та же
        // логика, что при обычном переносе. При отмене obstacle умрёт вместе
        // с объектом, при подтверждении вернётся штатно.
        liftedTableWithObstacle = instance as DiningTable;

        if (liftedTableWithObstacle != null)
        {
            liftedTableWithObstacle.DisableNavMeshObstacle();
        }

        // Awake инстанса уже зарегистрировал его в сетке на точке спавна.
        // Снимаем регистрацию: предмет «в воздухе», ячейку забронирует только
        // подтверждение. Иначе точка спавна осталась бы занятой фантомно.
        if (EnsureGrid())
        {
            grid.RemoveCounter(instance);
        }

        movingColliders = instance.GetComponentsInChildren<Collider>();

        CaptureWallBox();

        foreach (Collider col in movingColliders)
        {
            col.enabled = false;
        }

        CaptureRenderersForTint();

        hasBlockedCell = false;
        lastWallHit = null;
        lastFurnitureHit = null;
        lastPathWallHit = null;

        PlaySoundAt(pickupSound, instance.transform.position);

        Debug.Log(
            $"[FurnitureMoving] Куплен '{item.displayName}'. Поставь его: " +
            $"{moveFurnitureKey} — поставить (списание {item.cost}g), " +
            $"{rotateFurnitureKey} — повернуть, {cancelKey} — отменить покупку.");

        return true;
    }

    private void TryStartMoving()
    {
        if (Player.Instance == null)
        {
            return;
        }

        if (Player.Instance.HasKitchenObject())
        {
            return;
        }

        BaseCounter selectedCounter = Player.Instance.GetSelectedCounter();

        if (selectedCounter == null)
        {
            return;
        }

        // ★ v2.5/v2.7: стены игрок не переносит — их расстановка происходит только
        // в редакторе Unity (GridSnapEditor). Подъём по T у стены отклоняется.
        if (WallPiece.IsWall(selectedCounter))
        {
            if (logBlockedReasons)
            {
                Debug.Log($"[FurnitureMoving] '{selectedCounter.name}' — стену переносить нельзя " +
                          "(расстановка стен — только в редакторе Unity).");
            }

            return;
        }

        movingCounter = selectedCounter;
        originalWorldPosition = selectedCounter.transform.position;

        // ★ v2.4: стены — особый режим призрака (рёбра сетки вместо ячеек).
        // ★ v2.5: сюда стены больше не доходят (блок выше), но флаг оставлен —
        // BeginPlacingPurchasedItem включает его для купленных стен.
        isMovingWall = WallPiece.IsWall(selectedCounter);
        wallOrientationOverride = 0;
        hasSnappedEdge = false;

        // ★ v2.3: фиксируем ориентацию на момент подъёма — от неё считается
        // дельта поворота проверочного бокса (см. GetCurrentBoxRotation).
        capturedRotation = selectedCounter.transform.rotation;

        // ★ v2.1: переносимому столу глушим NavMeshObstacle — иначе carving-дыра
        // в NavMesh поедет за столом и не успеет перестроиться (DiningTable v7
        // создаёт эти методы именно для этого вызова).
        liftedTableWithObstacle = movingCounter as DiningTable;

        if (liftedTableWithObstacle != null)
        {
            liftedTableWithObstacle.DisableNavMeshObstacle();
        }

        // ★ v2: собираем коллайдеры со всего предмета, включая дочерние объекты.
        movingColliders = selectedCounter.GetComponentsInChildren<Collider>();

        // ★ v2: геометрия снимается ДО выключения коллайдеров. В v1 это
        // делалось после — bounds выключенного коллайдера нулевые, проверочный
        // бокс становился (0,0,0), и проверка стен всегда давала «стены нет».
        CaptureWallBox();

        foreach (Collider col in movingColliders)
        {
            col.enabled = false;
        }

        // ★ v2.3: снимаем рендеры для подкраски призрака (зелёный/красный).
        CaptureRenderersForTint();

        LogWallCheckDiagnostics();

        hasBlockedCell = false;
        lastWallHit = null;
        lastFurnitureHit = null;
        lastPathWallHit = null;

        PlaySoundAt(pickupSound, selectedCounter.transform.position);

        Debug.Log(
            $"[FurnitureMoving] '{movingCounter.name}' поднят. " +
            $"{moveFurnitureKey} — поставить, {rotateFurnitureKey} — повернуть, {cancelKey} — отменить.");
    }

    /// <summary>
    /// ★ v2: запоминает форму переносимого предмета — смещение центра его
    /// коллайдера относительно pivot и полуразмеры. Источники геометрии
    /// (по приоритету):
    /// 1) самый крупный BoxCollider предмета — size/center не зависят от enabled;
    /// 2) суммарные bounds всех его коллайдеров (они ещё включены — валидны);
    /// 3) bounds рендерера (у предмета совсем нет коллайдеров).
    /// Дальше этот бокс переставляется к призраку и проверяется физикой на стены.
    /// </summary>
    private void CaptureWallBox()
    {
        wallBoxOffset = Vector3.zero;
        wallBoxHalfExtents = Vector3.zero;
        wallBoxValid = false;

        if (movingCounter == null)
        {
            return;
        }

        // 1) Прямой источник: BoxCollider на корне или в детях, самый объёмный.
        BoxCollider[] boxes = movingCounter.GetComponentsInChildren<BoxCollider>();

        BoxCollider bestBox = null;
        float bestVolume = 0f;

        foreach (BoxCollider box in boxes)
        {
            Vector3 worldSize = Vector3.Scale(box.size, box.transform.lossyScale);
            float volume = worldSize.x * worldSize.y * worldSize.z;

            if (box.size != Vector3.zero && volume > bestVolume)
            {
                bestVolume = volume;
                bestBox = box;
            }
        }

        if (bestBox != null)
        {
            Vector3 worldCenter = bestBox.transform.TransformPoint(bestBox.center);
            Vector3 worldSize = Vector3.Scale(bestBox.size, bestBox.transform.lossyScale);

            wallBoxOffset = worldCenter - movingCounter.transform.position;
            wallBoxHalfExtents = worldSize * 0.5f;
            wallBoxValid = wallBoxHalfExtents.magnitude > 0.01f;

            return;
        }

        // 2) Fallback: суммарные bounds всех коллайдеров. Валидны, потому что
        //    CaptureWallBox вызывается ДО их выключения.
        if (movingColliders != null && movingColliders.Length > 0)
        {
            Bounds bounds = movingColliders[0].bounds;

            for (int i = 1; i < movingColliders.Length; i++)
            {
                bounds.Encapsulate(movingColliders[i].bounds);
            }

            wallBoxOffset = bounds.center - movingCounter.transform.position;
            wallBoxHalfExtents = bounds.extents;
            wallBoxValid = wallBoxHalfExtents.magnitude > 0.01f;

            return;
        }

        // 3) Fallback: рендереры (у предмета вообще нет коллайдеров).
        Renderer itemRenderer = movingCounter.GetComponentInChildren<Renderer>();

        if (itemRenderer != null)
        {
            Bounds bounds = itemRenderer.bounds;

            wallBoxOffset = bounds.center - movingCounter.transform.position;
            wallBoxHalfExtents = bounds.extents;
            wallBoxValid = wallBoxHalfExtents.magnitude > 0.01f;
        }
    }

    /// <summary>
    /// ★ v2: диагностика в Console в момент подъёма — сразу видно, каким
    /// режимом работает проверка стен и какого размера проверочный бокс.
    /// Если бокс нулевой — будет Warning с точной причиной.
    /// </summary>
    private void LogWallCheckDiagnostics()
    {
        if (!wallBoxValid)
        {
            Debug.LogWarning(
                $"[FurnitureMoving] У '{movingCounter.name}' не найдено геометрии " +
                "(ни BoxCollider, ни Collider, ни Renderer) — проверка стен для " +
                "этого предмета работать не будет.");

            return;
        }

        if (wallMask.value != 0)
        {
            Debug.Log(
                $"[FurnitureMoving] Проверка стен: режим «слои» (mask={wallMask.value}), " +
                $"бокс предмета {wallBoxHalfExtents * 2f} м.");
        }
        else
        {
            Debug.Log(
                "[FurnitureMoving] Проверка стен: АВТО-режим (стены определяются сами), " +
                $"бокс предмета {wallBoxHalfExtents * 2f} м.");
        }
    }

    private void UpdateGhostPosition()
    {
        if (Player.Instance == null || !EnsureGrid())
        {
            return;
        }

        // ★ v2.4: стены прилипают к рёбрам — свой путь призрака.
        if (isMovingWall)
        {
            UpdateWallGhostPosition();
            return;
        }

        Vector3 aheadPoint =
            Player.Instance.transform.position +
            Player.Instance.transform.forward * placementDistance;

        Vector2Int candidateCell = grid.GetGridPosition(aheadPoint);

        if (grid.IsCellFreeFor(candidateCell, movingCounter))
        {
            hasBlockedCell = false;

            Vector3 snapped = grid.GetWorldPosition(candidateCell);

            snapped.y = originalWorldPosition.y;

            // ★ Автокоррекция стены: в ячейку, пересекающую стену, призрак НЕ
            // заходит — он остаётся на текущем (уже корректном) месте. Со стороны
            // это выглядит как «мебель упёрлась в стену», позиция всегда валидна
            // и её можно сразу подтвердить.
            // ★ v2.2: то же самое для ЧУЖОЙ мебели — призрак не заходит в место,
            // где его бокс пересекает коллайдеры другой станции/стула.
            if (!IsPlacementBlocked(snapped))
            {
                movingCounter.transform.position = snapped;
            }
            else
            {
                LogBlockedPlacementReason(snapped);
            }
        }
        else
        {
            LogBlockedCellReason(candidateCell);
        }

        // ★ v2.3: цвет призрака — честный ответ на вопрос «подтвердится ли
        // место ПРЯМО СЕЙЧАС» (ячейка свободна И бокс ни во что не упирается).
        Vector3 ghostPosition = movingCounter.transform.position;
        bool placeable =
            grid.IsCellFreeFor(grid.GetGridPosition(ghostPosition), movingCounter) &&
            !IsPlacementBlocked(ghostPosition);

        ApplyGhostTint(placeable);
    }

    // ============================================================
    //  ★ v2.4: СТЕНЫ — ПРИЛИПАНИЕ К РЁБРАМ СЕТКИ
    // ============================================================

    /// <summary>
    /// Циклит принудительную ориентацию стены: авто → только вдоль X → только
    /// вдоль Z → авто. Нажимается R — у стены обычный поворот бессмыслен:
    /// ориентацию диктует само ребро, R лишь подсказывает системе, какой тип
    /// рёбер предпочесть в спорных случаях.
    /// </summary>
    private void CycleWallOrientationOverride()
    {
        wallOrientationOverride = (wallOrientationOverride + 1) % 3;

        string mode = wallOrientationOverride == 0
            ? "авто (ближайшее ребро)"
            : wallOrientationOverride == 1
                ? "только продольные (вдоль X)"
                : "только поперечные (вдоль Z)";

        Debug.Log($"[FurnitureMoving] Ориентация стены: {mode}.");
    }

    /// <summary>
    /// Призрак стены: прилипает к ближайшему свободному РЕБРУ сетки (границе
    /// между клетками) с магнитом к продолжению линий стен, длинная ось
    /// автоматически ложится вдоль ребра. Геометрический центр садится точно
    /// на середину ребра — работает с любым пивотом префаба (wallBoxOffset).
    /// </summary>
    private void UpdateWallGhostPosition()
    {
        if (Player.Instance == null || !EnsureGrid())
        {
            return;
        }

        Vector3 aheadPoint =
            Player.Instance.transform.position +
            Player.Instance.transform.forward * placementDistance;

        if (!grid.TrySnapWorldToWallEdge(aheadPoint, movingCounter, wallOrientationOverride, out GridPositioningSystem.WallEdgeKey edge))
        {
            // Свободного ребра рядом нет — призрак замирает на последнем
            // корректном месте (та же философия, что у клеток: подтверждать
            // нельзя, но и телепортировать в невалид ничего не нужно).
            hasSnappedEdge = false;
            ApplyGhostTint(false);
            return;
        }

        lastSnappedEdge = edge;
        hasSnappedEdge = true;

        // Поворот: длинная ось вдоль ребра. Ставим ПЕРЕД расчётом оффсета —
        // GetCurrentBoxRotation() считается от актуального поворота призрака.
        bool edgeAlongX = edge.axis == GridPositioningSystem.WallEdgeAxis.AlongX;
        movingCounter.transform.rotation = Quaternion.Euler(0f, GetWallAlignedYaw(edgeAlongX), 0f);

        // Позиция: геометрический центр стены на середину ребра.
        Vector3 midpoint = grid.GetWallEdgeMidpoint(edge);
        Vector3 centerOffset = GetCurrentBoxRotation() * wallBoxOffset;

        movingCounter.transform.position = new Vector3(
            midpoint.x - centerOffset.x,
            originalWorldPosition.y,
            midpoint.z - centerOffset.z);

        // Честная валидность для подсветки: ребро свободно И физика ни во что не упирается.
        bool placeable =
            grid.IsEdgeFreeFor(edge, movingCounter) &&
            !IsPlacementBlocked(movingCounter.transform.position);

        ApplyGhostTint(placeable);
    }

    /// <summary>
    /// Yaw, при котором длинная ось стены ложится вдоль ребра (AlongX → 0/180,
    /// AlongZ → 90/270). Длинная ось берётся из захваченного проверочного бокса
    /// (wallBoxHalfExtents) с поправкой на захваченный поворот — работает и для
    /// префабов, authored под 90/180/270.
    /// </summary>
    private float GetWallAlignedYaw(bool edgeAlongX)
    {
        bool longIsXAtCapture = wallBoxHalfExtents.x >= wallBoxHalfExtents.z;

        float capturedYaw = capturedRotation.eulerAngles.y % 360f;
        if (capturedYaw < 0f) capturedYaw += 360f;

        int quarter = Mathf.RoundToInt(capturedYaw / 90f);
        bool longWasWorldX = (quarter % 2 == 0) == longIsXAtCapture;

        float alignedYaw = quarter * 90f;

        if (longWasWorldX != edgeAlongX)
        {
            alignedYaw += 90f;
        }

        return alignedYaw;
    }

    /// <summary>
    /// Подтверждение места стены: ребро свободно (рёберный реестр), внутри
    /// сетки, физика не против (статичные стены/мебель). Дальше конвейер общий:
    /// NavMeshObstacle стола, оплата покупки, звук.
    /// </summary>
    private void TryConfirmWallPlacement()
    {
        if (!EnsureGrid())
        {
            Debug.LogWarning("[FurnitureMoving] GridPositioningSystem не найден — стену поставить нельзя.");
            return;
        }

        if (!hasSnappedEdge ||
            !grid.IsEdgeInsideGrid(lastSnappedEdge) ||
            !grid.IsEdgeFreeFor(lastSnappedEdge, movingCounter))
        {
            Debug.Log("[FurnitureMoving] Это ребро занято другой стеной или вне сетки — выбери другое место.");

            PlaySoundAt(blockedSound, movingCounter.transform.position);
            return;
        }

        if (IsPlacementBlocked(movingCounter.transform.position))
        {
            LogBlockedPlacementReason(movingCounter.transform.position);

            Debug.Log("[FurnitureMoving] Здесь стену ставить нельзя — пересечение со стеной или мебелью.");

            PlaySoundAt(blockedSound, movingCounter.transform.position);
            return;
        }

        Vector3 confirmPos = movingCounter.transform.position;

        if (grid.TryPlaceWall(movingCounter, lastSnappedEdge))
        {
            Debug.Log("[FurnitureMoving] Стена встала на ребро и прилипла к соседям.");

            if (liftedTableWithObstacle != null)
            {
                liftedTableWithObstacle.EnableNavMeshObstacle();
                liftedTableWithObstacle = null;
            }

            FinishMoving();

            // ★ v2.3 (перенесено в стеновой путь): если это была ПОКУПКА —
            // только теперь списываем золото (ShopManager.CompletePendingPurchase).
            if (purchasedItemContext != null)
            {
                ShopItemSO purchased = purchasedItemContext;
                purchasedItemContext = null;

                if (ShopManager.Instance != null)
                {
                    ShopManager.Instance.CompletePendingPurchase(purchased);
                }
                else
                {
                    Debug.LogError("[FurnitureMoving] ShopManager не найден — не удалось списать золото " +
                                   $"за '{purchased.displayName}'. Стена остаётся у игрока бесплатно.");
                }
            }

            PlaySoundAt(placeSound, confirmPos);
        }
        else
        {
            Debug.Log("[FurnitureMoving] Это ребро занято — выбери другое место.");

            PlaySoundAt(blockedSound, confirmPos);
        }
    }

    /// <summary>
    /// ★ v2.1: почему призрак не идёт в ячейку — «занята объектом X».
    /// Троттлинг: не чаще раза в 0.5 с и только пока блокирует та же ячейка.
    /// </summary>
    private void LogBlockedCellReason(Vector2Int cell)
    {
        if (!logBlockedReasons)
        {
            return;
        }

        blockLogTimer -= Time.deltaTime;

        bool sameCell = hasBlockedCell && lastBlockedCell.Equals(cell);

        if (sameCell && blockLogTimer > 0f)
        {
            return;
        }

        blockLogTimer = 0.5f;
        lastBlockedCell = cell;
        hasBlockedCell = true;

        string occupierName = "неизвестно";

        if (grid.TryGetCellOwner(cell, out BaseCounter owner) && owner != null)
        {
            occupierName = owner.gameObject.name;
        }

        Debug.Log($"[FurnitureMoving] Ячейка {cell} занята '{occupierName}' — призрак ждёт свободную.");
    }

    /// <summary>
    /// ★ v2.1: почему призрак не идёт в позицию — «стена: коллайдер 'X' (слой Y)»
    /// или (v2.2) «место занято мебелью 'X'». Заполняется внутри IsOverlappingWall /
    /// IsOverlappingOtherFurniture, сбрасывается в IsPlacementBlocked.
    /// </summary>
    private void LogBlockedPlacementReason(Vector3 testPosition)
    {
        if (!logBlockedReasons)
        {
            return;
        }

        blockLogTimer -= Time.deltaTime;

        // grid может быть ещё не разрешён (проверка на подтверждении идёт до EnsureGrid) —
        // сравнение «та же ячейка» просто не делаем.
        bool samePlace = hasBlockedCell && grid != null &&
                         lastBlockedCell.Equals(grid.GetGridPosition(testPosition));

        if (samePlace && blockLogTimer > 0f)
        {
            return;
        }

        blockLogTimer = 0.5f;

        if (grid != null)
        {
            lastBlockedCell = grid.GetGridPosition(testPosition);
        }

        hasBlockedCell = true;

        // ★ v2.2/v2.9: три рода причин — чужая мебель, стена НА МЕСТЕ и
        // стена НА ПУТИ. Формулировка зависит от того, что именно нашлось
        // (все поля чистятся в IsPlacementBlocked, поэтому «протухших»
        // значений с прошлого кадра здесь не бывает).
        if (lastPlayerHit != null)
        {
            Debug.Log($"[FurnitureMoving] Здесь предмет ставить нельзя: место пересекает " +
                      $"'{lastPlayerHit.gameObject.name}' (игрок или сидящий гость). " +
                      "Отойди и подтверждай с другого места.");
            return;
        }

        if (lastFurnitureHit != null)
        {
            Debug.Log($"[FurnitureMoving] Место занято мебелью: '{lastFurnitureHit.gameObject.name}' " +
                      $"(объект '{lastFurnitureHit.transform.root.name}') — призрак ждёт свободную ячейку.");
            return;
        }

        // ★ v2.9: путь от игрока перекрыт стеной — отдельная формулировка,
        // чтобы «сквозь стену» не путался с «место в стене».
        if (lastPathWallHit != null)
        {
            Debug.Log($"[FurnitureMoving] Сквозь стену ставить нельзя: путь от игрока к месту " +
                      $"пересекает '{lastPathWallHit.gameObject.name}' " +
                      $"(объект '{lastPathWallHit.transform.root.name}'). " +
                      "Обойди препятствие и подтверждай с той стороны, где место видно.");
            return;
        }

        string wallDescription = "не найден (пересечение без имени)";

        if (lastWallHit != null)
        {
            wallDescription =
                $"'{lastWallHit.gameObject.name}' " +
                $"(слой {LayerMask.LayerToName(lastWallHit.gameObject.layer)}, " +
                $"объект '{lastWallHit.transform.root.name}')";
        }

        Debug.Log($"[FurnitureMoving] Место блокирует стена/препятствие: {wallDescription}. " +
                  "Если это НЕ стена — объект попал в АВТО-фильтр стен, см. чеклист.");
    }

    private void TryConfirmPlacement()
    {
        if (movingCounter == null)
        {
            return;
        }

        // ★ v2.4: стены подтверждаются по рёбрам — отдельный путь.
        if (isMovingWall)
        {
            TryConfirmWallPlacement();
            return;
        }

        Vector3 candidatePos = movingCounter.transform.position;

        // ★ Страховка на подтверждении. Штатно призрак не заходит ни в стену,
        // ни в чужую мебель, но проверка защищает от любых будущих путей
        // постановки (смена пивота, ресайз коллайдера, правки UpdateGhostPosition).
        // ★ v2.2: теперь единая проверка — стена ИЛИ чужая мебель.
        if (IsPlacementBlocked(candidatePos))
        {
            LogBlockedPlacementReason(candidatePos);

            Debug.Log("[FurnitureMoving] Здесь мебель ставить нельзя — стена или уже стоящая мебель.");

            PlaySoundAt(blockedSound, candidatePos);

            return;
        }

        if (!EnsureGrid())
        {
            Debug.LogWarning("[FurnitureMoving] GridPositioningSystem не найден — поставить мебель нельзя. См. чеклист сцены.");
            return;
        }

        if (grid.TryPlaceCounter(movingCounter, candidatePos))
        {
            Debug.Log(
                $"[FurnitureMoving] '{movingCounter.name}' размещён на новом месте.");

            // ★ v2.1: возвращаем столу NavMeshObstacle ДО FinishMoving —
            // NavMesh перестроится под новой позицией, клиенты снова обходят стол.
            if (liftedTableWithObstacle != null)
            {
                liftedTableWithObstacle.EnableNavMeshObstacle();
                liftedTableWithObstacle = null;
            }

            // Сначала FinishMoving, потом проверка стульев: FinishMoving
            // возвращает коллайдеры переносимой мебели — без них мебель невидима
            // для физики, и стулья соседних столов не поняли бы, что им тесно.
            FinishMoving();

            // ★ v2.3: если это была ПОКУПКА — только теперь списываем золото.
            // Контекст сбрасываем ДО вызова, чтобы CompletePendingPurchase
            // не увидел «висящую» покупку при реентерабельности.
            if (purchasedItemContext != null)
            {
                ShopItemSO purchased = purchasedItemContext;
                purchasedItemContext = null;

                if (ShopManager.Instance != null)
                {
                    ShopManager.Instance.CompletePendingPurchase(purchased);
                }
                else
                {
                    Debug.LogError(
                        "[FurnitureMoving] ShopManager не найден — не удалось списать золото " +
                        $"за '{purchased.displayName}'. Предмет остаётся у игрока бесплатно.");
                }
            }

            // Проверяем стулья ВСЕХ столов, а не только переставленного:
            // новая мебель (стол, печь, прилавок) могла перекрыть чужие стулья.
            // Сами столы решают, убирать ли стул, через DiningTable.RemoveChairsWithoutRoom.
            RecheckAllTableChairs();

            PlaySoundAt(placeSound, candidatePos);
        }
        else
        {
            Debug.Log(
                "[FurnitureMoving] Это место занято — выбери другую ячейку.");

            PlaySoundAt(blockedSound, candidatePos);
        }
    }

    /// <summary>
    /// ★ v2: пересекает ли проверочный бокс предмета в позиции testPosition
    /// стену. Триггеры игнорируются (зоны двери/луж — не стены), собственные
    /// выключенные коллайдеры предмета физика не видит — ложного
    /// самопересечения нет. wallClearance сжимает бокс: касание стены
    /// вплотную не блокирует постановку.
    ///
    /// ★ v2.8: сетевые стены (WallPiece) торчат внутрь клетки на полтолщины —
    /// стандартная станция у стены всегда задевала этот клин, хотя генератор
    /// ставит такие места без физики. Если блокировка пришла от WallPiece,
    /// бокс дополнительно сжимается на полтолщины этой стены + 2 см — клин
    /// прощается; реальное пересечение тела стены (мебель шире клетки,
    /// перпендикулярная стена, декор без WallPiece) блокируется по-прежнему.
    /// </summary>
    private bool IsOverlappingWall(Vector3 testPosition)
    {
        lastWallHit = null;

        if (!wallBoxValid)
        {
            return false;
        }

        if (!TryScanWallBlock(testPosition, wallClearance, out float wallAllowance))
        {
            return false;
        }

        // Блокировка есть. Если виновники — сетевые стены, прощаем их клин
        // в клетку: повторный проход с увеличенным зазором. Пересечение
        // осталось (стена толще, предмет шире клетки, чужой декор) —
        // честное «в стену».
        if (wallAllowance <= 0f)
        {
            return true;
        }

        return TryScanWallBlock(testPosition, wallClearance + wallAllowance, out _);
    }

    /// <summary>
    /// ★ v2.8: один проход проверки стен с заданным зазором. Возвращает true,
    /// если бокс (сжатый на clearance с каждой стороны) пересекает стену;
    /// wallAllowance — максимальный «клин» среди стен-виновников
    /// (WallPiece: полтолщины + 2 см; у прочих коллайдеров 0).
    /// lastWallHit — первый найденный виновник (для диагностики).
    /// wallMask != 0 — ручной режим: стенами считаются только выбранные слои.
    /// wallMask == 0 — АВТО-режим: опрашиваем все слои и отсеиваем всё,
    /// что НЕ стена (мебель, стулья, игрок, клиенты, дверное полотно, пол).
    /// </summary>
    private bool TryScanWallBlock(Vector3 testPosition, float clearance, out float wallAllowance)
    {
        wallAllowance = 0f;

        Vector3 half = wallBoxHalfExtents;
        half.x = Mathf.Max(0.01f, half.x - clearance);
        half.y = Mathf.Max(0.01f, half.y - clearance);
        half.z = Mathf.Max(0.01f, half.z - clearance);

        // ★ v2.3: бокс вращается вместе с предметом — смещение центра и сама
        // ориентация бокса зависят от текущего поворота призрака.
        Quaternion boxRotation = GetCurrentBoxRotation();
        Vector3 center = testPosition + boxRotation * wallBoxOffset;

        // ── Ручной режим: только выбранные слои ──
        if (wallMask.value != 0)
        {
            int layerHits = Physics.OverlapBoxNonAlloc(
                center,
                half,
                wallOverlapBuffer,
                boxRotation,
                wallMask,
                QueryTriggerInteraction.Ignore);

            // ★ Кламп v2.11: NonAlloc возвращает ОБЩЕЕ число попаданий, которое может
            // превысить длину буфера (лишние не записываются) — тот же класс бага,
            // что и у движения игрока: переполненная кухня давала IndexOutOfRange.
            layerHits = Mathf.Min(layerHits, wallOverlapBuffer.Length);

            for (int i = 0; i < layerHits; i++)
            {
                Collider hit = wallOverlapBuffer[i];

                if (hit == null)
                {
                    break;
                }

                if (lastWallHit == null)
                {
                    lastWallHit = hit;
                }

                wallAllowance = Mathf.Max(wallAllowance, WallIntrusionAllowance(hit));
            }

            return layerHits > 0;
        }

        // ── АВТО-режим: стены определяются сами ──
        int hits = Physics.OverlapBoxNonAlloc(
            center,
            half,
            wallOverlapBuffer,
            boxRotation, // ★ v2.3: повернут вместе с предметом
            ~0, // все слои
            QueryTriggerInteraction.Ignore);

        // ★ Кламп v2.11 — см. ручной режим выше.
        hits = Mathf.Min(hits, wallOverlapBuffer.Length);

        for (int i = 0; i < hits; i++)
        {
            Collider hit = wallOverlapBuffer[i];

            if (hit == null)
            {
                break;
            }

            // Собственный предмет выключен, но страховка лишней не бывает.
            if (IsOwnCollider(hit))
            {
                continue;
            }

            // Динамические физические тела (дверное полотно на HingeJoint,
            // физические реквизиты) — не стены: они двигаются сами.
            // ★ ВАЖНО: если створка двери ВДРУГ стала «стеной» — проверь,
            // не стоит ли у её Rigidbody галка Is Kinematic (замок PhysicalDoor
            // тоже делает тело кинематичным: startLocked / SetLocked(true)).
            Rigidbody hitBody = hit.attachedRigidbody;

            if (hitBody != null && !hitBody.isKinematic)
            {
                continue;
            }

            // Мебель (все счётчики, столы, печи) — не стена: за пересечение
            // с ней отвечает сетка GridPositioningSystem (занятые ячейки).
            if (hit.GetComponentInParent<BaseCounter>() != null)
            {
                continue;
            }

            // Стул — не стена.
            if (hit.GetComponentInParent<Chair>() != null)
            {
                continue;
            }

            // Игрок — не стена (иначе призрак замирал бы рядом с самим собой).
            if (hit.GetComponentInParent<Player>() != null)
            {
                continue;
            }

            // Клиент — не стена: пробегающий мимо покупатель не должен
            // замораживать перестановку мебели. Ловит и капсулу CustomerCollision,
            // и любые дочерние коллайдеры префаба гостя.
            if (hit.GetComponentInParent<CustomerAI>() != null)
            {
                continue;
            }

            // ★ v2.2: предмет на станции (тарелка, ингредиент) — не стена:
            // крупный KitchenObject на соседней станции раньше ложно
            // замораживал призрак рядом с ней.
            if (hit.GetComponentInParent<KitchenObject>() != null)
            {
                continue;
            }

            // Пол: плоский и крупный коллайдер под мебелью — не стена.
            // Страховка на случай, если мебель чуть утоплена в пол.
            if (IsFloorLike(hit, half * 2f))
            {
                continue;
            }

            // Всё остальное (стены, дверная рама, колонны, статичный декор) —
            // считается стеной: призрак туда не идёт. Для сетевых стен
            // (WallPiece) запоминаем их «клин» — полтолщины внутрь клетки.
            if (lastWallHit == null)
            {
                lastWallHit = hit;
            }

            wallAllowance = Mathf.Max(wallAllowance, WallIntrusionAllowance(hit));
        }

        return lastWallHit != null;
    }

    /// <summary>
    /// ★ v2.8: «клин» сетевой стены — насколько её тело торчит внутрь клетки
    /// (полтолщины сегмента: стеновые префабы ставятся НА ребро, центр
    /// геометрии на линии ребра) + 2 см зазора. Только для коллайдеров с
    /// маркером WallPiece; геометрию снять не удалось — 0 (строгий режим).
    /// </summary>
    private static float WallIntrusionAllowance(Collider hit)
    {
        WallPiece wall = hit.GetComponentInParent<WallPiece>();

        if (wall == null || !WallPiece.TryGetGeometryBounds(wall, out Bounds bounds))
        {
            return 0f;
        }

        return Mathf.Min(bounds.size.x, bounds.size.z) * 0.5f + 0.02f;
    }

    /// <summary>
    /// ★ v2.9: перекрывает ли ПРЯМОЙ ПУТЬ от игрока к месту постановки стену.
    /// Раньше проверялось только МЕСТО (OverlapBox у призрака): ячейка за
    /// стеной сама по себе свободна и ничего не пересекает, поэтому предмет
    /// можно было «продавить» сквозь стену — маленькие предметы всегда,
    /// крупные станции с v2.8 (прощённый клин WallPiece).
    ///
    /// Классификация препятствий — та же, что в проверке места: стены, дверные
    /// рамы, колонны и статичный декор перекрывают путь; мебель (BaseCounter),
    /// стулья, игрок, клиенты, предметы на станциях, пол и динамические тела
    /// (открытая створка двери, физический реквизит) — нет. Запертая створка
    /// кинематична и перекрывает путь — ровно как и в проверке места.
    ///
    /// Ручной режим (wallMask != 0): путь перекрывают ТОЛЬКО коллайдеры
    /// выбранных слоёв — согласовано с TryScanWallBlock.
    /// </summary>
    private bool IsPathCrossingWall(Vector3 targetPosition)
    {
        lastPathWallHit = null;

        if (Player.Instance == null || !wallBoxValid || movingCounter == null)
        {
            return false;
        }

        Vector3 from = Player.Instance.transform.position + Vector3.up * PathCheckHeight;
        Vector3 to = targetPosition + Vector3.up * PathCheckHeight;

        // Игрок уже в точке постановки (или луч вырожден) — путь проверять нечем.
        if ((to - from).magnitude < 0.05f)
        {
            return false;
        }

        // LinecastNonAlloc в Unity нет — луч пути строим через RaycastNonAlloc:
        // Linecast == Raycast по направлению на длину вектора «игрок → место».
        Vector3 pathDelta = to - from;
        Ray pathRay = new Ray(from, pathDelta.normalized);
        int hits = Physics.RaycastNonAlloc(pathRay, pathHitBuffer, pathDelta.magnitude,
            wallMask.value != 0 ? wallMask.value : ~0, QueryTriggerInteraction.Ignore);

        // ★ Кламп v2.11: NonAlloc может вернуть больше, чем влезло в буфер —
        // читаем только записанную часть (см. TryScanWallBlock).
        hits = Mathf.Min(hits, pathHitBuffer.Length);

        for (int i = 0; i < hits; i++)
        {
            Collider hit = pathHitBuffer[i].collider;

            if (hit == null)
            {
                break;
            }

            // ── Ручной режим: любой коллайдер выбранных слоёв перекрывает путь ──
            if (wallMask.value != 0)
            {
                lastPathWallHit = hit;
                return true;
            }

            // ── АВТО-режим: те же исключения, что у проверки места ──

            // Собственный предмет: коллайдеры выключены на время переноса,
            // но страховка лишней не бывает (и стулья переносимого стола — дети).
            if (IsOwnCollider(hit) ||
                (movingCounter != null && hit.transform.IsChildOf(movingCounter.transform)))
            {
                continue;
            }

            // Динамические тела (открытая створка двери, физический реквизит) —
            // не стены: путь через открытый проём остаётся свободным.
            Rigidbody hitBody = hit.attachedRigidbody;

            if (hitBody != null && !hitBody.isKinematic)
            {
                continue;
            }

            // Мебель/стулья/игрок/клиенты/предметы на станциях — не стены:
            // до клетки ЗА соседней станцией дотянуться можно (ставится она
            // туда по решению сетки, а не физики).
            if (hit.GetComponentInParent<BaseCounter>() != null ||
                hit.GetComponentInParent<Chair>() != null ||
                hit.GetComponentInParent<Player>() != null ||
                hit.GetComponentInParent<CustomerAI>() != null ||
                hit.GetComponentInParent<KitchenObject>() != null)
            {
                continue;
            }

            // Пол: горизонтальная тонкая плита — луч идёт параллельно ему на
            // высоте 1 м, отсечка — страховка на случай неровностей рельефа.
            if (IsFloorLike(hit, wallBoxHalfExtents * 2f))
            {
                continue;
            }

            // Всё остальное (стены, рамы, колонны, статичный декор) — путь
            // перекрыт: «сквозь стену» ставить нельзя.
            lastPathWallHit = hit;
            return true;
        }

        return false;
    }

    /// <summary>
    /// ★ v2.2: полная проверка места постановки — стена ИЛИ чужая мебель.
    /// Единственная точка входа для призрака, подтверждения и гизмо:
    /// все поля-«причины» чистятся в начале, поэтому лог всегда честный.
    /// ★ v2.9: добавлен третий род причин — ПУТЬ от игрока к месту, пересекающий
    /// стену (постановка «сквозь стену»). Место может быть свободно, но если
    /// дотянуться до него можно только через стену — постановка блокируется.
    /// </summary>
    private bool IsPlacementBlocked(Vector3 testPosition)
    {
        lastWallHit = null;
        lastFurnitureHit = null;
        lastPathWallHit = null;
        lastPlayerHit = null;

        if (IsOverlappingWall(testPosition))
        {
            return true;
        }

        if (IsOverlappingOtherFurniture(testPosition))
        {
            return true;
        }

        // ★ v2.10: место свободно, но прямо НА персонаже (игрок или сидящий
        // гость) — подтверждение застрелило бы его внутри коллайдера мебели.
        if (IsOverlappingPlayerOrSeatedGuest(testPosition))
        {
            return true;
        }

        // ★ v2.9: место свободно, но дотянуться до него можно только СКВОЗЬ
        // стену — такая постановка запрещена.
        return IsPathCrossingWall(testPosition);
    }

    /// <summary>
    /// ★ v2.2: пересекает ли проверочный бокс предмета в позиции testPosition
    /// коллайдеры ЧУЖОЙ мебели (BaseCounter/Chair).
    ///
    /// Зачем это нужно, если есть сетка: GridPositioningSystem знает только ОДНУ
    /// pivot-ячейку на предмет. Станция шире ячейки, pivot съехал с центра,
    /// объект не зарегистрирован (конфликт при старте сцены) — сетка его не видит,
    /// и раньше станции ставились друг в друга. Физическая проверка ловит ВСЕ
    /// эти случаи, потому что смотрит на коллайдеры напрямую.
    ///
    /// Свои коллайдеры (и стулья переносимого стола — они его дети) выключены
    /// на время переноса и дополнительно отсекаются по иерархии — ложного
    /// самопересечения нет. Игрок/клиенты/динамические тела — не мебель,
    /// их блокировку (если нужно) делает IsOverlappingWall.
    /// </summary>
    private bool IsOverlappingOtherFurniture(Vector3 testPosition)
    {
        lastFurnitureHit = null;

        if (!wallBoxValid)
        {
            return false;
        }

        Vector3 half = wallBoxHalfExtents;
        half.x = Mathf.Max(0.01f, half.x - wallClearance);
        half.y = Mathf.Max(0.01f, half.y - wallClearance);
        half.z = Mathf.Max(0.01f, half.z - wallClearance);

        // ★ v2.3: тот же поворотозависимый бокс, что и в проверке стен.
        Quaternion boxRotation = GetCurrentBoxRotation();
        Vector3 center = testPosition + boxRotation * wallBoxOffset;

        int hits = Physics.OverlapBoxNonAlloc(
            center,
            half,
            wallOverlapBuffer,
            boxRotation,
            ~0, // все слои — мебель может стоять на любом
            QueryTriggerInteraction.Ignore);

        // ★ Кламп v2.11: NonAlloc возвращает общее число попаданий — без клампа
        // переполненная кухня бросала IndexOutOfRangeException (см. TryScanWallBlock).
        hits = Mathf.Min(hits, wallOverlapBuffer.Length);

        for (int i = 0; i < hits; i++)
        {
            Collider hit = wallOverlapBuffer[i];

            if (hit == null)
            {
                break;
            }

            // Свой предмет целиком (страховка: коллайдеры выключены, но мало ли).
            if (IsOwnCollider(hit) || hit.transform.IsChildOf(movingCounter.transform))
            {
                continue;
            }

            // Чужая мебель — именно её мы и ловим.
            BaseCounter otherCounter = hit.GetComponentInParent<BaseCounter>();

            if (otherCounter != null && otherCounter != movingCounter)
            {
                // ★ v2.4: стены стыкуются друг с другом (торцы и углы) — их
                // касание при стыковке НЕ блокирует постановку. Конфликт
                // «две стены на одном ребре» ловит рёберный реестр сетки.
                if (WallPiece.IsWall(otherCounter))
                {
                    continue;
                }

                lastFurnitureHit = hit;
                return true;
            }

            // Стул чужого стола — тоже мебель: станцию на стул ставить нельзя.
            // (Стулья переносимого стола — его дети, отсечены проверкой выше.)
            if (hit.GetComponentInParent<Chair>() != null)
            {
                lastFurnitureHit = hit;
                return true;
            }

            // Всё остальное — не мебель: стены/пол/игрок/клиенты проверяет
            // IsOverlappingWall, мебельных причин у этого хита нет.
        }

        return false;
    }

    /// <summary>
    /// ★ v2.10: пересекает ли проверочный бокс предмета в позиции testPosition
    /// коллайдер ИГРОКА или СИДЯЩЕГО гостя. ФИКС «поставил станцию на себя —
    /// и застрял»: из проверок стен и мебели персонажи исключены сознательно
    /// (призрак не должен замирать у самого игрока и при пробегающем госте),
    /// но без отдельной проверки подтверждение (T) ставило мебель прямо на
    /// персонажа, и он оказывался заперт внутри её коллайдера. Теперь такое
    /// место блокируется: призрак краснеет, T-гейт отказывает, лог называет
    /// причину. Зазор PlayerOverlapClearance — вплотную ставить можно, только
    /// НАКРЫВАТЬ нельзя. Идущие гости мягкие (тот же критерий, что у движения
    /// игрока: CustomerPhysicsAgent без IsSeated) — они уйдут сами, их место
    /// не занимает.
    /// </summary>
    private bool IsOverlappingPlayerOrSeatedGuest(Vector3 testPosition)
    {
        lastPlayerHit = null;

        if (!wallBoxValid || movingCounter == null)
        {
            return false;
        }

        Vector3 half = wallBoxHalfExtents;
        half.x = Mathf.Max(0.01f, half.x - PlayerOverlapClearance);
        half.y = Mathf.Max(0.01f, half.y - PlayerOverlapClearance);
        half.z = Mathf.Max(0.01f, half.z - PlayerOverlapClearance);

        // Тот же поворотозависимый бокс, что у проверок стен и мебели.
        Quaternion boxRotation = GetCurrentBoxRotation();
        Vector3 center = testPosition + boxRotation * wallBoxOffset;

        int hitCount = Physics.OverlapBoxNonAlloc(
            center,
            half,
            wallOverlapBuffer,
            boxRotation,
            ~0, // все слои — коллайдер персонажа может лежать на любом
            QueryTriggerInteraction.Ignore);

        // ★ Кламп: NonAlloc возвращает общее число попаданий, которое может
        // превысить длину буфера (лишние не записываются).
        int resultCount = Mathf.Min(hitCount, wallOverlapBuffer.Length);

        for (int i = 0; i < resultCount; i++)
        {
            Collider hit = wallOverlapBuffer[i];

            if (hit == null)
            {
                break;
            }

            // Свой предмет целиком (страховка: коллайдеры выключены, но мало ли).
            if (IsOwnCollider(hit) || hit.transform.IsChildOf(movingCounter.transform))
            {
                continue;
            }

            // Игрок: мебель, накрывшая игрока, запирает его внутри коллайдера.
            if (hit.GetComponentInParent<Player>() != null)
            {
                lastPlayerHit = hit;
                return true;
            }

            // Сидящий гость (и legacy-гость без агента) не может уйти сам —
            // накрывать его мебелью нельзя. Идущий гость мягкий: уйдёт сам.
            CustomerAI guest = hit.GetComponentInParent<CustomerAI>();

            if (guest != null)
            {
                CustomerPhysicsAgent guestAgent = guest.GetComponent<CustomerPhysicsAgent>();

                if (guestAgent == null || guestAgent.IsSeated)
                {
                    lastPlayerHit = hit;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// ★ v2: принадлежит ли коллайдер переносимому предмету.
    /// </summary>
    private bool IsOwnCollider(Collider hit)
    {
        for (int i = 0; i < movingColliders.Length; i++)
        {
            if (movingColliders[i] == hit)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// ★ v2: похож ли коллайдер на пол — тонкий по высоте и крупнее
    /// проверочного бокса по обеим горизонтальным осям. Стены вертикальные
    /// (высокие), пол горизонтальный и тонкий — так их и различаем.
    /// </summary>
    private bool IsFloorLike(Collider hit, Vector3 boxSize)
    {
        Bounds hitBounds = hit.bounds;

        return hitBounds.size.y <= 0.5f &&
               hitBounds.size.x >= boxSize.x * 1.5f &&
               hitBounds.size.z >= boxSize.z * 1.5f;
    }

    /// <summary>
    /// Визуализация проверочного бокса в Scene view во время переноса —
    /// зелёный = место валидно, красный = пересекает стену.
    /// </summary>
    private void OnDrawGizmosSelected()
    {
        if (!IsMoving || !wallBoxValid)
        {
            return;
        }

        // ★ v2.3: центр бокса с учётом поворота предмета.
        Vector3 center = movingCounter.transform.position +
                         GetCurrentBoxRotation() * wallBoxOffset;

        Gizmos.color = IsPlacementBlocked(movingCounter.transform.position)
            ? Color.red
            : Color.green;

        Gizmos.DrawWireCube(center, wallBoxHalfExtents * 2f);
    }

    /// <summary>
    /// Повторная проверка места для стульев всех столов сцены. Столов немного,
    /// проверка дешёвая (OverlapSphere + до 4 лучей на стул), а вызывается только
    /// в момент постановки мебели — поэтому обходим все столы без оптимизаций.
    /// </summary>
    private void RecheckAllTableChairs()
    {
        DiningTable[] allTables = FindObjectsByType<DiningTable>(FindObjectsSortMode.None);

        foreach (DiningTable table in allTables)
        {
            if (table == null) continue;

            table.RemoveChairsWithoutRoom();
        }
    }

    private void CancelMove()
    {
        // ★ v2.3: отмена ПОКУПКИ — инстанс уничтожается, деньги НЕ списаны.
        // Должна обрабатываться ДО обычной ветки: возвращать нечего — предмета
        // в сцене «не было», мы сами его заспавнили из префаба товара.
        if (purchasedItemContext != null)
        {
            ShopItemSO cancelled = purchasedItemContext;
            purchasedItemContext = null;

            // Obstacle умрёт вместе с объектом — ссылку чистим заранее,
            // чтобы не дёргать методы уничтоженного компонента.
            liftedTableWithObstacle = null;

            Vector3 destroyPosition = movingCounter != null
                ? movingCounter.transform.position
                : Vector3.zero;

            if (movingCounter != null)
            {
                Destroy(movingCounter.gameObject);
            }

            FinishMoving();

            PlaySoundAt(blockedSound, destroyPosition);

            Debug.Log(
                $"[FurnitureMoving] Покупка '{cancelled.displayName}' отменена — предмет удалён, " +
                $"золото не списано. Открыть магазин заново: {KeyCode.B}.");

            return;
        }

        if (movingCounter != null)
        {
            movingCounter.transform.position = originalWorldPosition;

            // ★ v2.4: возвращаем и поворот. Для стен это критично: призрак
            // выравнивает длинную ось по НАЖАТОМУ ребру, и без возврата стена
            // легла бы обратно на своё ребро, но развёрнутой поперёк — реестр
            // и геометрия разошлись бы. Заодно чинится старый quirк обычной
            // мебели: поворот по R больше не остаётся после отмены.
            movingCounter.transform.rotation = capturedRotation;

            Debug.Log(
                $"[FurnitureMoving] Перенос отменён, '{movingCounter.name}' вернулся на место.");
        }

        // ★ v2.1: столу, у которого глушали obstacle, возвращаем его и при отмене.
        if (liftedTableWithObstacle != null)
        {
            liftedTableWithObstacle.EnableNavMeshObstacle();
            liftedTableWithObstacle = null;
        }

        FinishMoving();
    }

    private void FinishMoving()
    {
        // ★ v2.3: снимаем подкраску призрака — предмет снова выглядит обычно.
        ClearGhostTint();

        // ★ v2: возвращаем ВСЕ коллайдеры предмета (включая дочерние).
        if (movingColliders != null)
        {
            foreach (Collider col in movingColliders)
            {
                if (col != null)
                {
                    col.enabled = true;
                }
            }
        }

        movingColliders = new Collider[0];
        movingCounter = null;
        hasBlockedCell = false;
        lastWallHit = null;
        lastFurnitureHit = null;
        lastPathWallHit = null;

        // ★ v2.4: сброс стенового режима.
        isMovingWall = false;
        hasSnappedEdge = false;
        wallOrientationOverride = 0;
    }
}
