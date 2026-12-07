using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

public class DiningTable : BaseCounter, IHasProgress
{
    public enum TableState
    {
        Free,
        Occupied,
        Dirty
    }

    public event EventHandler OnStateChanged;

    // === IHasProgress: прогресс-бар ЧИСТКИ ГРЯЗИ ===
    // Стреляет только пока игрок оттирает грязь зажатием F. ProgressBarUI,
    // прикреплённый к префабу грязи (hasProgressGameObject = объект стола),
    // покажет полоску уборки. Если бар не прикреплён — событие просто
    // никому не уходит, механика работает и без UI.
    public event EventHandler<IHasProgress.OnProgressChangedEventArgs> OnProgressChanged;

    [Header("Настройки стульев")]
    [SerializeField] private Chair[] chairs;

    // Стулья, убранные через E (см. ToggleNearestChair) — ждут возврата тем же способом
    private readonly List<Chair> storedChairs = new List<Chair>();

    [Header("Настройки Грязной Посуды")]
    [SerializeField] private KitchenObjectSO dirtyPlateKitchenObjectSO; // Ссылка на Scriptable Object грязной тарелки
    [SerializeField] private Transform dirtyPlateVisualPrefab; // Префаб визуальной модели тарелки для стопки

    // === ГРЯЗЬ НА СТОЛЕ (новая механика) ===
    // После того как гость СЪЕЛ блюдо, стол с шансом, ЗАДАННЫМ У БЛЮДА
    // (RecipeSO.dirtChance — у каждого блюда свой), может испачкаться:
    // на столешнице появляется префаб грязи. Гость выигрывает свой бросок
    // в момент НАЧАЛА еды (CustomerAI.DeliverOrder → RegisterDirtRoll),
    // но грязь материализуется, когда вся компания уйдёт
    // (OnCustomerLeft) — чистить стол под сидящими нельзя.
    //
    // Уборка: ЗАЖАТЬ F (InteractAlternate) рядом со столом — тот же способ,
    // что у лужи (Puddle), мойки (SinkCounter) и резки (CuttingCounter).
    // Прогресс сохраняется, если отпустить кнопку на полпути (как у резки).
    // Пока грязь не оттерта — стол не принимает новых гостей.
    [Header("Грязь на столе (шанс задаётся у блюда: RecipeSO.dirtChance)")]
    [Tooltip("Префаб грязи — спавнится на столешнице, когда сработал шанс блюда. " +
             "Оттирается зажатием F. Если не назначен — стол становится «невидимо " +
             "грязным»: посадка всё равно заблокирована, оттирать можно вслепую.")]
    [SerializeField] private Transform dirtVisualPrefab;
    [Tooltip("Сколько секунд нужно держать F, чтобы оттереть грязь")]
    [SerializeField, Min(0.5f)] private float cleanDirtTime = 2f;

    private bool dirtPending;               // бросок текущей группы выпал на грязь
    private bool hasDirtVisual;             // грязь реально стоит на столе (в т.ч. «невидимая» без префаба)
    private GameObject dirtVisualInstance;  // заспавненный визуал грязи (null, если префаба нет)
    private float cleanProgress;            // прогресс оттирания зажатием F
    private bool isBeingCleaned;            // игрок сейчас держит F на грязном столе

    // === ВАРИАЦИИ СТОЛОВ (настраиваются на ПРЕФАБЕ — как autoStir у котла,
    // флаги переживают сохранение: FurnitureSaveUtility восстанавливает стол
    // инстанцированием префаба, и все значения приедут вместе с ним) ===
    // 1. «Уютный стол» — терпение гостей длиннее (patienceMultiplier),
    //    но и трапеза длится дольше (eatingTimeMultiplier): стол дольше занят.
    // 2. «Стол знакомств» (mergeMaxGroupSize > 0) — небольшие группы и одиночки
    //    ДОСАЖИВАЮТСЯ к уже сидящим, если свободных стульев хватает. Каскад ухода
    //    («один уходит — все уходят») при этом утягивает только СОБСТВЕННУЮ компанию
    //    уходящего (см. OnCustomerLeft) — незнакомцы доедают спокойно.
    // 3. «Стол аскета» (maxOrdersPerVisit = 1) — повторные заказы запрещены:
    //    призрак сделает один заказ вместо серии, обычные гости и так заказывают один.
    [Tooltip("УЮТНЫЙ СТОЛ: во сколько раз длиннее терпение гостей за этим столом (1.5 = +50% к времени ожидания)")]
    [SerializeField, Range(0.5f, 3f)] private float patienceMultiplier = 1f;
    [Tooltip("УЮТНЫЙ СТОЛ: во сколько раз дольше гости едят после подачи (1.5 = трапеза в полтора раза дольше — стол дольше занят)")]
    [SerializeField, Range(0.5f, 3f)] private float eatingTimeMultiplier = 1f;
    [Tooltip("СТОЛ ЗНАКОМСТВ: разрешить досадку — к сидящим подсаживаются небольшие группы, если свободных стульев хватает. 0 = досадка выключена; N = к столу подсаживаются группы не больше N человек")]
    [SerializeField, Min(0)] private int mergeMaxGroupSize = 0;
    [Tooltip("СТОЛ АСКЕТА: максимум заказов за визит (0 = без ограничений). 1 = повторные заказы запрещены")]
    [SerializeField, Min(0)] private int maxOrdersPerVisit = 0;

    /// <summary>★ Уютный стол: множитель терпения гостей (читает CustomerAI при посадке и в серии призрака).</summary>
    public float GetPatienceMultiplier() => Mathf.Max(0.1f, patienceMultiplier);

    /// <summary>★ Уютный стол: множитель длительности трапезы (читает CustomerAI в StartEating).</summary>
    public float GetEatingTimeMultiplier() => Mathf.Max(0.1f, eatingTimeMultiplier);

    /// <summary>★ Стол аскета: максимум заказов за визит, 0 = без ограничений (читает CustomerAI в SitDown).</summary>
    public int GetMaxOrdersPerVisit() => Mathf.Max(0, maxOrdersPerVisit);

    private TableState tableState;

    // Списки для отслеживания группы клиентов за столом
    private readonly List<CustomerAI> currentCustomers = new List<CustomerAI>();
    private readonly List<CustomerAI> finishedEatingCustomers = new List<CustomerAI>();

    // Список для хранения ссылок на заспавненные визуальные тарелки на столе
    private readonly List<GameObject> dirtyPlateVisualGameObjectList = new List<GameObject>();

    private int finishedEatingCountCached = 0; // Сколько гостей реально поели (для точного количества посуды)
    private int dirtyPlatesCount = 0; // Сколько грязных тарелок сейчас физически находится на столе

    // ★ Подача без тарелки (needsPlate == false): гости, которым блюдо отдали
    // «голыми руками» — зелья и т.п. Посуды у них не было, значит и грязной
    // тарелки после еды за них на стол не появляется.
    private readonly List<CustomerAI> platelessCustomers = new List<CustomerAI>();
    private int platelessFinishedEatingCount = 0; // из них уже поели — вычитается из стопки посуды

    // FIX: флаг «группа за этим столом уже полностью ушла и стол приведён в порядок».
    // Без него вложенные вызовы OnCustomerLeft (каскад «один уходит — все уходят»)
    // выполняли блок очистки НЕСКОЛЬКО раз: второй проход видел finishedEatingCountCached == 0
    // и вызывал CleanTable() поверх только что установленной Dirty —
    // стопка грязной посуды исчезала, стол возвращался в Free без уборки.
    private bool groupCleanupDone = false;

    // === КАРТЫ АПГРЕЙДОВ ===
    // «Общий заказ» (SameDishChance) и «Большие порции» (BigPortions) опрашиваются
    // на ходу через DeliveryManager.HasUpgrade() — ничего не нужно включать/выключать
    // при взятии карты, эффект читает актуальное состояние UpgradeManager.
    //
    // Сколько гостей группы ещё НЕ село на стулья. Заполняется в OccupyTable,
    // уменьшается в CustomerSeated. Когда достигает нуля — вся группа на месте,
    // и можно добавлять доп. блюдо от «Больших порций».
    private int pendingSeatCount = 0;
    // Доп. порции уже зарегистрированы для текущей группы (защита от повтора)
    private bool extraPortionsRegistered = false;
    // Невыданные доп. блюда группы (рецепты совпадают с заказами сидящих гостей)
    private readonly List<RecipeSO> extraPortionOrders = new List<RecipeSO>();

    [Header("NavMesh (обход стола клиентами)")]
    [Tooltip("NavMeshObstacle на столе. Если назначен — клиенты будут обходить стол при" +
             " пути к другим столам. Carve=true обязателен, иначе дыра в NavMesh не вырежется.")]
    [SerializeField] private UnityEngine.AI.NavMeshObstacle navMeshObstacle;

    protected override void Awake()
    {
        // ВАЖНО: раньше здесь был "private void Awake()" без base.Awake() —
        // это молча скрывало Awake() из BaseCounter (Unity вызывает только его),
        // и обеденные столы вообще не регистрировались в GridPositioningSystem.
        base.Awake();

        tableState = TableState.Free;

        // Делаем стулья дочерними объектами стола programmatically — тогда при переносе
        // стола (FurnitureMovingController или вообще любое изменение transform.position)
        // они едут вместе с ним автоматически через обычную иерархию Unity, независимо
        // от того, как стулья были расставлены в сцене изначально. worldPositionStays: true
        // сохраняет их текущее место в мире — при запуске сцены ничего визуально не дёрнется,
        // просто у объекта поменяется родитель в иерархии.
        if (chairs != null)
        {
            foreach (Chair chair in chairs)
            {
                if (chair != null)
                {
                    chair.transform.SetParent(transform, true);
                }
            }
        }

        // Регистрируемся в CustomerManager — спавнер клиентов должен знать про этот стол,
        // чтобы направлять к нему группы. RequestRegisterTable — статический метод,
        // он безопасен, даже если CustomerManager ещё не создан (порядок Awake в Unity
        // не гарантирован): в этом случае стол складывается в pendingRegistrations и
        // применяется в CustomerManager.Awake.
        //
        // Замена старого FindObjectsOfType<DiningTable>() в CustomerManager.Awake:
        // теперь купленные через магазин столы (шаг 3.2) тоже автоматически попадают
        // в список — Instantiate вызывает их Awake, и RegisterTable срабатывает.
        CustomerManager.RequestRegisterTable(this);

        // Активируем NavMeshObstacle — стол должен вырезать дыру в NavMesh, чтобы клиенты
        // его обходили. Если obstacle не назначен в инспекторе — логируем предупреждение,
        // но не падаем (игра работает, просто клиенты могут проходить сквозь стол).
        if (navMeshObstacle != null)
        {
            navMeshObstacle.carving = true;
            navMeshObstacle.enabled = true;
        }
        else
        {
            Debug.LogWarning($"[DiningTable] '{name}': NavMeshObstacle не назначен. " +
                             "Клиенты могут проходить сквозь стол. Добавьте компонент NavMeshObstacle и назначьте его в поле navMeshObstacle.");
        }
    }

    /// <summary>
    /// Временно отключает NavMeshObstacle — вызывается FurnitureMovingController'ом
    /// перед началом переноса стола. Без этого carving "тянет" за собой дыру в NavMesh,
    /// которая не успевает перестроиться, и клиенты путаются в путях.
    /// </summary>
    public void DisableNavMeshObstacle()
    {
        if (navMeshObstacle != null)
        {
            navMeshObstacle.enabled = false;
        }
    }

    /// <summary>
    /// Включает NavMeshObstacle обратно — вызывается FurnitureMovingController'ом
    /// после успешного размещения стола на новой ячейке. NavMesh перестраивается под
    /// новой позицией, и клиенты снова обходят стол.
    /// </summary>
    public void EnableNavMeshObstacle()
    {
        if (navMeshObstacle != null)
        {
            navMeshObstacle.enabled = true;
        }
    }

    protected override void OnDestroy()
    {
        // Обязательно base.OnDestroy() — снимает стол с учёта в GridPositioningSystem,
        // иначе ячейка навсегда остаётся "занятой", и на неё ничего нельзя поставить.
        base.OnDestroy();

        // Снимаемся с учёта в CustomerManager — иначе спавнер мог бы вернуть этот стол
        // из FindAvailableTable как null-ссылку (после Destroy), и OccupyTable упал бы
        // с NRE. RequestUnregisterTable — статический, безопасен при Instance==null.
        CustomerManager.RequestUnregisterTable(this);
    }

    public bool HasFreeChair()
    {
        foreach (Chair chair in chairs)
        {
            if (!chair.IsOccupied())
            {
                return true;
            }
        }
        return false;
    }

    public Chair GetFreeChair()
    {
        foreach (Chair chair in chairs)
        {
            if (!chair.IsOccupied())
            {
                return chair;
            }
        }
        return null;
    }

    public bool IsAvailable()
    {
        return tableState == TableState.Free && dirtyPlatesCount == 0;
    }

    public bool CanAccommodateGroup(int groupSize)
    {
        return tableState == TableState.Free && chairs.Length >= groupSize && dirtyPlatesCount == 0;
    }

    /// <summary>
    /// ★ «Стол знакомств»: можно ли подсадить группу к уже сидящим.
    /// Досадка разрешена только на ЗАНЯТОМ столе с этой вариацией (свободный стол
    /// идёт через обычный путь CanAccommodateGroup), без грязной посуды, если
    /// размер подсаживаемой группы не превышает лимит вариации и стульев хватает.
    /// </summary>
    public bool CanJoinGroup(int groupSize)
    {
        return mergeMaxGroupSize > 0
            && tableState == TableState.Occupied
            && dirtyPlatesCount == 0
            && groupSize <= mergeMaxGroupSize
            && CountFreeChairs() >= groupSize;
    }

    private int CountFreeChairs()
    {
        int free = 0;
        foreach (Chair chair in chairs)
        {
            if (chair != null && !chair.IsOccupied()) free++;
        }
        return free;
    }

    /// <summary>
    /// ★ «Стол знакомств»: досадка группы к уже сидящим. Стол НЕ очищается и НЕ
    /// переинициализируется — новая компания дописывается в список сидящих, стулья
    /// раздаются через тот же SeatCustomers, а pendingSeatCount увеличивается на
    /// размер новой компании (когда её последний гость сядет, счётчик снова дойдёт
    /// до нуля — но «Большие порции» уже отработали для этой посадки стола и
    /// ранний выход по extraPortionsRegistered не даст бросить второй раз).
    /// Возвращает true, если досадка удалась (CustomerManager после этого НЕ ищет
    /// другой стол и не отправляет группу в очередь).
    /// </summary>
    public bool JoinTable(List<CustomerAI> customers)
    {
        if (customers == null || customers.Count == 0) return false;

        if (!CanJoinGroup(customers.Count))
        {
            Debug.Log($"[DiningTable] '{name}': досадка группы из {customers.Count} отклонена " +
                      $"(вариация выключена / стол не занят / грязный / мало стульев или лимит {mergeMaxGroupSize}).");
            return false;
        }

        pendingSeatCount += customers.Count;
        currentCustomers.AddRange(customers);
        SetOccupied();
        SeatCustomers(customers);

        Debug.Log($"[DiningTable] «Стол знакомств»: к '{name}' подсели {customers.Count} чел. " +
                  $"(за столом теперь {currentCustomers.Count}).");
        return true;
    }

    public void OccupyTable(List<CustomerAI> customers)
    {
        if (customers.Count > chairs.Length)
        {
            Debug.LogError($"Стол {name} не может вместить группу из {customers.Count} человек!");
            return;
        }

        currentCustomers.Clear();
        finishedEatingCustomers.Clear();
        finishedEatingCountCached = 0;
        platelessCustomers.Clear();
        platelessFinishedEatingCount = 0;
        groupCleanupDone = false; // FIX: новая группа — снова разрешаем однократную очистку

        // КАРТЫ: сброс состояния группы. pendingSeatCount = размер группы —
        // когда каждый гость сядет (CustomerSeated), счётчик дойдёт до нуля
        // и сработает TryRegisterExtraPortions для «Больших порций».
        pendingSeatCount = customers.Count;
        extraPortionsRegistered = false;
        extraPortionOrders.Clear();

        // ГРЯЗЬ: новая группа — сбрасываем бросок предыдущей (страховка:
        // обычно бросок уже отработал в OnCustomerLeft).
        dirtPending = false;

        currentCustomers.AddRange(customers);
        SetOccupied();
        SeatCustomers(customers);
    }

    /// <summary>
    /// Рассадка по свободным стульям (общая для OccupyTable и JoinTable).
    /// FIX: через GetFreeChair(), а не chairs[i] — стул выбирается реально свободный,
    /// а не по индексу: иначе после убранного через E стула или «залипшей» пометки
    /// гость получал «чужой» или де-факто недостижимый стул и уводил за собой всю
    /// компанию через каскад OnCustomerLeft.
    /// </summary>
    private void SeatCustomers(List<CustomerAI> customers)
    {
        for (int i = 0; i < customers.Count; i++)
        {
            Chair freeChair = GetFreeChair();
            if (freeChair == null)
            {
                Debug.LogError($"[DiningTable] '{name}': свободные стулья кончились при рассадке " +
                               $"(рассажено {i} из {customers.Count}). Проверь ClearCustomer у стульев.");
                break;
            }
            customers[i].SetTargetSeat(freeChair, this);
        }
    }

    public void CustomerSeated(CustomerAI customer)
    {
        if (customer == null) return;

        // === ТИП «КОБОЛЬД»: вся КОМПАНИЯ заказывает ОДНО блюдо ===
        // Зеркало берётся от первого севшего члена СВОЕЙ компании (SameGroupAs):
        // на обычном столе все сидящие — одна группа (поведение как раньше), а на
        // «столе знакомств» рядом могут сидеть незнакомцы — кобольд у них заказывать
        // не должен. Если кобольд сел первым из своей компании — заказ уже выбран в
        // SitDown, зеркалить нечего; его напарник найдёт его через SameGroupAs.
        // Вызывается ДО добавления в список и ДО ShowOrder/AddOrderFromTable —
        // и пузырь, и список заказов получат уже общий рецепт.
        CustomerAI groupNeighbor = currentCustomers.Find(c => c != null && c.SameGroupAs(customer));

        if (customer.GetCustomerType() == CustomerAI.CustomerType.Kobold
            && groupNeighbor != null)
        {
            customer.MirrorOrderFrom(groupNeighbor);
        }
        // === КАРТА «Общий заказ» ===
        // С вероятностью value (0..1) гость берёт то же блюдо, что и первый севший
        // член его же компании (на «столе знакомств» незнакомцы блюда не копируют).
        // Синергия с «Большие порции»: зеркальная компания + доп. блюдо, скопированное
        // с заказов гостей = серия одинаковых блюд за один прогон по кухне.
        else if (groupNeighbor != null
            && DeliveryManager.HasUpgrade(UpgradeEffectType.SameDishChance))
        {
            float mirrorChance = DeliveryManager.GetUpgradeValue(UpgradeEffectType.SameDishChance);
            if (UnityEngine.Random.value < mirrorChance)
            {
                customer.MirrorOrderFrom(groupNeighbor);
            }
        }

        if (!currentCustomers.Contains(customer))
        {
            currentCustomers.Add(customer);
        }
        SetOccupied();

        // === КАРТА «Большие порции»: отслеживание посадки группы ===
        pendingSeatCount = Mathf.Max(0, pendingSeatCount - 1);
        if (pendingSeatCount == 0)
        {
            TryRegisterExtraPortions();
        }
    }

    /// <summary>
    /// Вся группа села — бросаем «Большие порции»: с шансом value (0..1) ассета карты
    /// столу добавляется РОВНО ОДНО доп. блюдо. Рецепт доп. блюда = заказ случайного
    /// уже сидящего гостя: игрок всегда может его приготовить (этот рецепт кто-то уже
    /// заказал) и видно его в списке заказов. Доп. блюдо НЕ имеет своего едока —
    /// при подаче просто потребляется в TryServe.
    /// Бросок ОДИН на группу: метод вызывается после посадки последнего гостя и
    /// защищён флагом extraPortionsRegistered — состав блюд группы не «мигает»
    /// и не перевыбирается, шанс либо сработал, либо нет.
    /// </summary>
    private void TryRegisterExtraPortions()
    {
        if (extraPortionsRegistered) return;
        extraPortionsRegistered = true;

        if (!DeliveryManager.HasUpgrade(UpgradeEffectType.BigPortions)) return;
        if (DeliveryManager.Instance == null) return;

        // Шанс (0..1) живёт в value ассета карты — тултип строится из того же
        // числа (UpgradeCardSO.GetEffectSummary), поэтому текст и эффект совпадают.
        // Ассет со старой семантикой (value = 1) ведёт себя как раньше: +1 блюдо всегда.
        float chance = Mathf.Clamp01(DeliveryManager.GetUpgradeValue(UpgradeEffectType.BigPortions));
        if (chance <= 0f) return;
        if (UnityEngine.Random.value >= chance) return;

        // Собираем заказы всех севших гостей
        List<RecipeSO> seatedOrders = new List<RecipeSO>();
        foreach (CustomerAI seated in currentCustomers)
        {
            if (seated != null && seated.GetOrderedRecipe() != null)
            {
                seatedOrders.Add(seated.GetOrderedRecipe());
            }
        }

        if (seatedOrders.Count == 0)
        {
            Debug.LogWarning($"[DiningTable] '{name}': «Большие порции» не сработали — у севших гостей нет заказов (пустой recipeListSO?).");
            return;
        }

        RecipeSO extraRecipe = seatedOrders[UnityEngine.Random.Range(0, seatedOrders.Count)];
        extraPortionOrders.Add(extraRecipe);
        DeliveryManager.Instance.AddOrderFromTable(extraRecipe, this);
        Debug.Log($"[DiningTable] «Большие порции»: столу '{name}' нужно ещё одно блюдо: {extraRecipe.RecipeName} (шанс {chance * 100f:0}% сработал).");
    }

    /// <summary>
    /// Группа ушла (полностью) — снимаем недоставленные доп. блюда «Больших порций»,
    /// чтобы по столу не висели заказы-призраки без едоков.
    /// </summary>
    private void CancelExtraPortions()
    {
        if (extraPortionOrders.Count == 0) return;

        int cancelled = extraPortionOrders.Count;
        extraPortionOrders.Clear();

        if (DeliveryManager.Instance != null)
        {
            for (int i = 0; i < cancelled; i++)
            {
                DeliveryManager.Instance.RemoveOrderFromTable(this);
            }
        }

        Debug.Log($"[DiningTable] «Большие порции»: группа ушла, не доев {cancelled} доп. блюдо(а) — заказы сняты.");
    }

    /// <summary>
    /// Гость уходит за этим столом.
    ///
    /// FIX 1: параметр pullWholeGroup. Гость, который так и не дошёл до стула
    /// (CustomerAI.AbandonUnreachableSeat → LeaveTable(pullWholeGroup: false)),
    /// вычеркивается из группы БЕЗ каскада: сидящие с заказами гости остаются.
    /// Сидящий гость, потерявший терпение (LeaveTableAngry), по-прежнему уводит всех —
    /// это осознанный дизайн «один уходит — все уходят».
    ///
    /// FIX 2: finishedEatingCustomers тоже чистится — раньше ушедший после еды гость
    /// оставался в этом списке и искажал проверку «все ли поели».
    ///
    /// FIX 3: groupCleanupDone — блок очистки выполняется ровно один раз. Раньше
    /// вложенные вызовы каскада гоняли очистку повторно, и второй проход вызывал
    /// CleanTable() поверх Dirty — грязная посуда исчезала.
    /// </summary>
    public void OnCustomerLeft(CustomerAI customer, bool pullWholeGroup = true)
    {
        if (customer == null) return;

        currentCustomers.Remove(customer);
        finishedEatingCustomers.Remove(customer);
        platelessCustomers.Remove(customer); // ★ пометку «ел без тарелки» уводим вместе с гостем

        // Защита: если СИДЯЩИЙ гость уходит (например, разозлился) — принудительно
        // уводим ТОЛЬКО ЕГО КОМПАНИЮ (одна спавн-волна = один groupId). На обычном
        // столе все сидящие — одна группа, поведение как раньше; на «столе знакомств»
        // чужая компания спокойно доедает. Отказавшегося от места «ходока» — не трогаем.
        if (pullWholeGroup && currentCustomers.Count > 0)
        {
            List<CustomerAI> remaining = new List<CustomerAI>(currentCustomers);
            foreach (CustomerAI remainingCustomer in remaining)
            {
                if (remainingCustomer != null && remainingCustomer.SameGroupAs(customer))
                {
                    remainingCustomer.LeaveTable();
                }
            }
        }

        if (currentCustomers.Count == 0 && !groupCleanupDone)
        {
            groupCleanupDone = true;

            // КАРТЫ: сначала снимаем недоставленные доп. блюда — до переключения состояния
            CancelExtraPortions();

            // ГРЯЗЬ: выиграл ли хоть один съеденный блюдом бросок (RegisterDirtRoll).
            bool hasDirt = dirtPending;

            // Если хотя бы один клиент за столом успел покушать — посуда и/или грязь на столе
            if (finishedEatingCountCached > 0)
            {
                // ★ Подача без тарелки: поевшие «голыми руками» посуды не оставляют —
                // вычитаем их из стопки. Все ели без тарелки — посуды нет вовсе.
                int dirtyPlates = Mathf.Max(0, finishedEatingCountCached - platelessFinishedEatingCount);

                if (dirtyPlates > 0 || hasDirt)
                {
                    SetDirty();

                    if (dirtyPlates > 0)
                    {
                        // Стопка по количеству поевших НА ТАРЕЛКЕ
                        // (доп. порции «Больших порций», поданные на тарелке, тоже оставляют посуду)
                        SpawnDirtyPlatesStack(dirtyPlates);
                    }

                    if (hasDirt)
                    {
                        SpawnDirtVisual();
                    }
                }
                else
                {
                    // Ели только без тарелки (зелья и т.п.), и грязь не выпала —
                    // грязной посуды нет вовсе, стол сразу чистый
                    CleanTable();
                }

                finishedEatingCountCached = 0;
                platelessFinishedEatingCount = 0;
            }
            else
            {
                // Если все ушли злыми и никто не ел — бросков грязи не было
                // (RegisterDirtRoll вызывается только при старте еды) —
                // просто освобождаем стол без грязной посуды
                CleanTable();
            }

            // Бросок текущей группы отработан — до следующей посадки
            dirtPending = false;
        }
    }

    public void OnCustomerFinishedEating(CustomerAI customer)
    {
        if (!finishedEatingCustomers.Contains(customer))
        {
            finishedEatingCustomers.Add(customer);
            finishedEatingCountCached++;

            // ★ Подача без тарелки: этот гость посуду не использовал —
            // в стопку грязных тарелок он не попадёт.
            if (platelessCustomers.Contains(customer))
            {
                platelessFinishedEatingCount++;
            }
        }

        // Компания уходит, когда ВСЕ её сидящие члены поели. На обычном столе сидит
        // одна компания — поведение как раньше; на «столе знакомств» компании уходят
        // независимо: поевший одиночка не ждёт чужого соседа, который ещё ест.
        // ВАЖНО: доп. блюда «Больших порций» НЕ блокируют уход — если игрок не успел
        // подать их до конца трапезы, заказы снимаются в CancelExtraPortions
        // (упущенная выгода, но не софтлок).
        List<CustomerAI> companyMembers = currentCustomers.FindAll(c => c != null && c.SameGroupAs(customer));
        bool companyDone = companyMembers.Count > 0;

        foreach (CustomerAI member in companyMembers)
        {
            if (!finishedEatingCustomers.Contains(member))
            {
                companyDone = false;
                break;
            }
        }

        if (companyDone)
        {
            List<CustomerAI> membersToLeave = new List<CustomerAI>(companyMembers);
            foreach (CustomerAI c in membersToLeave)
            {
                c.LeaveTable();
            }
        }
    }

    private void SpawnDirtyPlatesStack(int amount)
    {
        ClearDirtyPlatesVisuals();

        dirtyPlatesCount = amount;
        float plateOffsetY = 0.08f; // Высота смещения каждой тарелки в стопке

        for (int i = 0; i < amount; i++)
        {
            // Спавним визуальный префаб тарелки дочерним объектом к точке стола counterTopPoint (GetKitchenObjectFollowTransform)
            Transform plateVisualTransform = Instantiate(dirtyPlateVisualPrefab, GetKitchenObjectFollowTransform());
            plateVisualTransform.localPosition = new Vector3(0, plateOffsetY * i, 0);
            plateVisualTransform.localRotation = Quaternion.identity;

            dirtyPlateVisualGameObjectList.Add(plateVisualTransform.gameObject);
        }

        Debug.Log($"На столе {name} появилась стопка из {amount} грязных тарелок.");
    }

    private void ClearDirtyPlatesVisuals()
    {
        foreach (GameObject visual in dirtyPlateVisualGameObjectList)
        {
            if (visual != null) Destroy(visual);
        }
        dirtyPlateVisualGameObjectList.Clear();
        dirtyPlatesCount = 0;
    }

    /// <summary>
    /// ★ Подача без тарелки: servedOnPlate == false — поевший гость посуду не
    /// использовал, и после еды за него НЕ появляется грязная тарелка.
    /// Правило «безтарельное блюдо — без посуды» действует для ЛЮБОГО способа
    /// подачи: и «голыми руками» (DeliveryManager.TryDeliverLooseItemToTable),
    /// и когда зелье привезли на тарелке (гость пьёт из бутылки — тарелка
    /// остаётся чистой; флаг передаёт TryDeliverRecipeToTable по needsPlate).
    /// Доп. блюда «Больших порций» считаются так же: на тарелке — посуда,
    /// без неё (или needsPlate == false) — нет.
    /// </summary>
    public bool TryServe(RecipeSO recipeSO, bool servedOnPlate = true)
    {
        // Итерируем по СНИМКУ списка: призрак после последнего заказа уходит ПРЯМО
        // отсюда (TryDeliver → DeliverOrder → LeaveTable → OnCustomerLeft), и это
        // модифицирует currentCustomers прямо во время перебора — foreach по живому
        // списку упал бы с InvalidOperationException. Для гоблинов/кобольдов снимок
        // тоже не мешает: уход после еды происходит позже, из Update, а не отсюда.
        List<CustomerAI> serveSnapshot = new List<CustomerAI>(currentCustomers);
        foreach (CustomerAI customer in serveSnapshot)
        {
            if (customer == null) continue;

            if (customer.TryDeliver(recipeSO))
            {
                // ★ Без тарелки: помечаем едока — грязной тарелки за ним не будет.
                // ЗАЩИТА от «мёртвой» пометки: призрак с последним заказом уходит
                // ПРЯМО из TryDeliver (LeaveTable → OnCustomerLeft → CleanTable),
                // и списки группы к этому моменту уже обнулены — помечать ушедшего
                // нельзя, иначе в platelessCustomers останется мусор до следующей
                // группы (OccupyTable его чистит, но копить мусор незачем).
                if (!servedOnPlate
                    && currentCustomers.Contains(customer)
                    && !platelessCustomers.Contains(customer))
                {
                    platelessCustomers.Add(customer);
                }

                return true;
            }
        }

        // === КАРТА «Большие порции»: подача доп. блюда группы ===
        // У доп. порции нет конкретного едока — считаем её поданной, если рецепт
        // совпал с одним из невыданных доп. блюд. Поданная НА ТАРЕЛКЕ доп. порция
        // оставляет после себя грязную тарелку (finishedEatingCountCached++),
        // поданная «голыми руками» — нет (platelessFinishedEatingCount++).
        // ГРЯЗЬ: доп. блюдо тоже «съедают» — оно бросает свой кубик (dirtChance)
        // наравне с обычными заказами.
        int extraIndex = extraPortionOrders.IndexOf(recipeSO);
        if (extraIndex >= 0)
        {
            extraPortionOrders.RemoveAt(extraIndex);
            RegisterDirtRoll(recipeSO);

            // Поданная на тарелке доп. порция оставляет грязную тарелку,
            // поданная «голыми руками» — нет (как и у обычных гостей).
            if (servedOnPlate)
            {
                finishedEatingCountCached++;
            }
            else
            {
                platelessFinishedEatingCount++;
            }

            Debug.Log($"[DiningTable] «Большие порции»: доп. блюдо ({recipeSO.RecipeName}) подано на стол '{name}'. Осталось доп. блюд: {extraPortionOrders.Count}.");
            return true;
        }

        return false;
    }

    public override void Interact(Player player)
    {
        if (player == null) return;

        // В фазе подготовки, с пустыми руками, E на столе переключает ближайший стул
        // (убрать/вернуть) вместо обычной подачи блюда — подавать всё равно некому,
        // клиентов в этой фазе не бывает. Если в руках что-то есть — ведём себя как раньше,
        // мало ли для чего это понадобится (например, забрать что-то со стола).
        if (GameLoopManager.Instance != null
            && GameLoopManager.Instance.IsPreparationActive()
            && !player.HasKitchenObject())
        {
            ToggleNearestChair(player.transform.position);
            return;
        }

        // === СОСТОЯНИЕ 1: ЗА СТОЛОМ СИДЯТ КЛИЕНТЫ ===
        if (IsOccupied())
        {
            if (!player.HasKitchenObject())
            {
                Debug.Log("[DiningTable] Руки пусты — нечего подавать за стол.");
                return;
            }

            if (DeliveryManager.Instance == null)
            {
                Debug.LogWarning("[DiningTable] DeliveryManager.Instance == null — подача невозможна!");
                return;
            }

            if (player.GetKitchenObject().TryGetPlate(out PlateKitchenObject plateKitchenObject))
            {
                // Обычная подача на тарелке: менеджер сверит содержимое тарелки с заказом стола
                if (DeliveryManager.Instance.TryDeliverRecipeToTable(plateKitchenObject, this))
                {
                    // Золото начисляется внутри DeliveryManager.TryDeliverRecipeToTable —
                    // там же, где известна реальная стоимость рецепта (recipeSO.Cost).
                    Debug.Log("Заказ успешно передан клиенту за столом!");
                }
                else
                {
                    Debug.Log("Никто за этим столом не заказывал такое блюдо!");
                }
            }
            else
            {
                // Подача БЕЗ тарелки: предмет в руках и есть блюдо целиком (зелья и т.п.).
                // Сработает, только если заказ стола имеет needsPlate == false и состоит
                // ровно из одного ингредиента, совпадающего с предметом (см. DeliveryManager).
                KitchenObject looseItem = player.GetKitchenObject();
                KitchenObjectSO looseSO = looseItem.GetKitchenObjectSo();
                string looseName = looseSO != null ? looseSO.name : looseItem.name;

                if (DeliveryManager.Instance.TryDeliverLooseItemToTable(looseItem, this))
                {
                    Debug.Log("Заказ без тарелки успешно передан клиенту за столом!");
                }
                else
                {
                    Debug.Log($"[DiningTable] '{looseName}' не принят за столом '{name}': без тарелки подаются " +
                              "только заказы с needsPlate == false и ровно одним ингредиентом.");
                }
            }
            return;
        }

        // === СОСТОЯНИЕ 2: КЛИЕНТЫ УШЛИ, НА СТОЛЕ ГРЯЗНАЯ ПОСУДА ===
        if (IsDirty() && dirtyPlatesCount > 0)
        {
            if (!player.HasKitchenObject())
            {
                // У игрока пустые руки — берем ОДНУ верхнюю грязную тарелку
                dirtyPlatesCount--;

                // Спавним реальную грязную тарелку в руки игроку
                KitchenObject.SpawnKitchenObject(dirtyPlateKitchenObjectSO, player);

                // Удаляем визуальную верхнюю тарелку со стола
                if (dirtyPlateVisualGameObjectList.Count > 0)
                {
                    GameObject topPlateVisual = dirtyPlateVisualGameObjectList[dirtyPlateVisualGameObjectList.Count - 1];
                    dirtyPlateVisualGameObjectList.Remove(topPlateVisual);
                    Destroy(topPlateVisual);
                }

                // Если все тарелки убраны со стола — он чист!
                if (dirtyPlatesCount <= 0)
                {
                    CleanTable();
                }

                Debug.Log($"Игрок забрал грязную тарелку. Осталось на столе: {dirtyPlatesCount}");
            }
            else
            {
                Debug.Log("Ваши руки заняты, вы не можете взять посуду!");
            }
        }
    }

    public void SetFree()
    {
        tableState = TableState.Free;
        OnStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetOccupied()
    {
        tableState = TableState.Occupied;
        OnStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetDirty()
    {
        tableState = TableState.Dirty;
        OnStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CleanTable()
    {
        foreach (Chair chair in chairs)
        {
            if (chair != null) chair.ClearCustomer();
        }

        currentCustomers.Clear();
        finishedEatingCustomers.Clear();
        finishedEatingCountCached = 0;
        platelessCustomers.Clear();
        platelessFinishedEatingCount = 0;
        ClearDirtyPlatesVisuals();

        // ГРЯЗЬ: полный сброс — пятно исчезает вместе с посудой (конец дня,
        // оттерт игровой рукой или страховка перед новой группой)
        dirtPending = false;
        ClearDirtVisual();

        // КАРТЫ: страховка — на чистом столе не должно оставаться доп. блюд
        // (обычно они уже сняты в CancelExtraPortions; здесь это no-op)
        extraPortionOrders.Clear();
        extraPortionsRegistered = false;
        pendingSeatCount = 0;

        groupCleanupDone = true; // FIX: стол приведён в порядок — очистка группы выполнена

        SetFree();

        // Стал свободным — подаём сигнал CustomerManager, чтобы он попытался посадить
        // кого-нибудь из очереди. Если очереди нет — метод просто выйдет без действия.
        if (CustomerManager.Instance != null)
        {
            CustomerManager.Instance.NotifyTableBecameAvailable();
        }
    }

    public bool IsDirty() => tableState == TableState.Dirty;
    public bool IsOccupied() => tableState == TableState.Occupied;
    public TableState GetState() => tableState;
    public int GetCustomerCount() => currentCustomers.Count;
    public List<CustomerAI> GetCustomers() => currentCustomers;
    public Chair[] GetChairs() => chairs;

    // ======================================================================
    // === ГРЯЗЬ НА СТОЛЕ: бросок блюда, спавн и уборка зажатием F ===
    // ======================================================================

    /// <summary>
    /// ГРЯЗЬ: бросок на испачканье стола. У каждого блюда СВОЙ шанс —
    /// RecipeSO.dirtChance (0 = блюдо никогда не пачкает). Вызывается из
    /// CustomerAI.DeliverOrder в момент НАЧАЛА еды и из TryServe для доп. блюд
    /// «Больших порций». Призрак еду не ест — стол не пачкает (серия заказов
    /// уходит раньше блока еды).
    /// Результат копится в dirtPending и материализуется (SpawnDirtVisual),
    /// когда вся компания уйдёт — чистить стол под сидящими нельзя.
    /// </summary>
    public void RegisterDirtRoll(RecipeSO recipe)
    {
        if (recipe == null) return;

        float chance = Mathf.Clamp01(recipe.dirtChance);
        if (chance <= 0f) return;

        if (UnityEngine.Random.value < chance)
        {
            dirtPending = true;
            Debug.Log($"[DiningTable] '{name}': блюдо «{recipe.RecipeName}» испачкает стол " +
                      $"(шанс {chance * 100f:0}% сработал). Грязь появится, когда гости уйдут.");
        }
    }

    /// <summary>
    /// ГРЯЗЬ: материализует накопленный бросок — стол переходит в Dirty и
    /// принимает префаб грязи на столешницу. Без назначенного префаба работает
    /// «невидимая» грязь: посадка заблокирована, уборка вслепую зажатием F.
    /// </summary>
    private void SpawnDirtVisual()
    {
        hasDirtVisual = true;
        cleanProgress = 0f;
        isBeingCleaned = false;

        if (dirtVisualPrefab != null)
        {
            dirtVisualInstance = Instantiate(dirtVisualPrefab, GetKitchenObjectFollowTransform()).gameObject;
            dirtVisualInstance.transform.localPosition = Vector3.zero;
            Debug.Log($"[DiningTable] '{name}': на столешнице появилась грязь — оттирается зажатием F.");
        }
        else
        {
            Debug.LogWarning($"[DiningTable] '{name}': шанс грязи сработал, но dirtVisualPrefab не назначен — " +
                             "стол стал «невидимо грязным» (посадка заблокирована, оттирается вслепую). " +
                             "Назначь префаб грязи в инспекторе стола.");
        }
    }

    /// <summary>
    /// ГРЯЗЬ: стоит ли на столе пятно (в т.ч. «невидимое» без префаба).
    /// Читается Player.GetHoldTarget — зажатие F включается ТОЛЬКО на грязном столе.
    /// </summary>
    public bool HasDirt() => hasDirtVisual;

    /// <summary>
    /// ГРЯЗЬ: зажатие F рядом со столом. Вызывается из Player.UpdateHoldStates
    /// каждый кадр — тем же способом, что SetCleaningState у Puddle,
    /// SetWashingState у SinkCounter и SetCuttingState у CuttingCounter.
    /// Отпустил кнопку на полпути — прогресс сохраняется (как у резки).
    /// </summary>
    public void SetCleaningState(bool isHeld)
    {
        isBeingCleaned = isHeld && hasDirtVisual;
    }

    /// <summary>
    /// ГРЯЗЬ: оттерта — пятно исчезает. Если на столе ещё стоит стопка грязной
    /// посуды, стол остаётся в Dirty до разборки стопки; иначе CleanTable()
    /// возвращает стол в Free и зовёт очередь.
    /// </summary>
    public void ClearDirt()
    {
        if (!hasDirtVisual) return;

        ClearDirtVisual();

        Debug.Log($"[DiningTable] '{name}': грязь оттерта зажатием F.");

        if (dirtyPlatesCount > 0)
        {
            // Посуда ещё стоит — стол остаётся Dirty до разборки стопки,
            // но пятна уже нет. Бар чистки гасится (0f внутри ClearDirtVisual).
        }
        else
        {
            // Посуды нет — стол полностью чист: CleanTable сам уведомит очередь
            // через NotifyTableBecameAvailable.
            CleanTable();
        }
    }

    /// <summary>ГРЯЗЬ: снимает пятно и гасит прогресс-бар чистки.</summary>
    private void ClearDirtVisual()
    {
        hasDirtVisual = false;
        isBeingCleaned = false;
        cleanProgress = 0f;

        if (dirtVisualInstance != null)
        {
            Destroy(dirtVisualInstance);
            dirtVisualInstance = null;
        }

        // Бар чистки: принудительно 0f → ProgressBarUI вызовет Hide()
        OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs
        {
            progressNormalized = 0f
        });
    }

    /// <summary>
    /// ГРЯЗЬ: таймер оттирания зажатием F — копия Update у Puddle.
    /// Прогресс растёт только пока isBeingCleaned (SetCleaningState),
    /// полупрогресс не теряется при отпускании кнопки.
    /// </summary>
    private void Update()
    {
        if (!isBeingCleaned || !hasDirtVisual)
        {
            return;
        }

        cleanProgress += Time.deltaTime;

        OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs
        {
            progressNormalized = cleanDirtTime > 0f ? Mathf.Clamp01(cleanProgress / cleanDirtTime) : 1f
        });

        if (cleanProgress >= cleanDirtTime)
        {
            ClearDirt();
        }
    }

    /// <summary>Сколько доп. блюд «Больших порций» ещё не подано на этот стол.</summary>
    public int GetExtraPortionsRemaining() => extraPortionOrders.Count;

    /// <summary>
    /// Ищет ближайший к указанной позиции СВОБОДНЫЙ (на месте) стул, ничего не меняя.
    /// </summary>
    public Chair GetNearestFreeChair(Vector3 fromPosition)
    {
        if (chairs == null || chairs.Length == 0) return null;

        Chair nearest = null;
        float nearestDistance = float.MaxValue;

        foreach (Chair chair in chairs)
        {
            if (chair == null || chair.IsOccupied()) continue;

            float distance = Vector3.Distance(chair.transform.position, fromPosition);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = chair;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Ищет ближайший к указанной позиции УБРАННЫЙ (отложенный) стул. Стул неактивен,
    /// но его transform.position всё равно доступен для запроса — SetActive(false)
    /// не обнуляет позицию, просто выключает рендер/коллайдер/обновления.
    /// </summary>
    public Chair GetNearestStoredChair(Vector3 fromPosition)
    {
        if (storedChairs.Count == 0) return null;

        Chair nearest = null;
        float nearestDistance = float.MaxValue;

        foreach (Chair chair in storedChairs)
        {
            if (chair == null) continue;

            float distance = Vector3.Distance(chair.transform.position, fromPosition);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = chair;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Решает, что должно произойти при нажатии E рядом с указанной позицией: убрать
    /// ближайший стул на месте или вернуть ближайший убранный — смотря что физически
    /// ближе к игроку прямо сейчас. Общая точка правды и для ToggleNearestChair(),
    /// и для подсветки (IsRemoveTarget) — чтобы они не могли разойтись между собой.
    /// </summary>
    private Chair GetCurrentChairActionTarget(Vector3 fromPosition, out bool isRemove)
    {
        Chair nearestFree = GetNearestFreeChair(fromPosition);
        Chair nearestStored = GetNearestStoredChair(fromPosition);

        if (nearestFree == null && nearestStored == null)
        {
            isRemove = false;
            return null;
        }

        float freeDistance = nearestFree != null ? Vector3.Distance(nearestFree.transform.position, fromPosition) : float.MaxValue;
        float storedDistance = nearestStored != null ? Vector3.Distance(nearestStored.transform.position, fromPosition) : float.MaxValue;

        if (storedDistance < freeDistance)
        {
            isRemove = false;
            return nearestStored;
        }

        isRemove = true;
        return nearestFree;
    }

    /// <summary>
    /// Убирает/возвращает стул, смотря что ближе к игроку — по одной кнопке E можно
    /// убрать НЕСКОЛЬКО разных стульев подряд (просто подходя к каждому по очереди),
    /// а не только один: раньше любой отложенный стул блокировал повторное убирание,
    /// теперь решение принимается per-стулу, а не "есть ли вообще что-то отложенное".
    /// </summary>
    public void ToggleNearestChair(Vector3 fromPosition)
    {
        Chair target = GetCurrentChairActionTarget(fromPosition, out bool isRemove);

        if (target == null)
        {
            Debug.Log($"[DiningTable] '{name}': стульев нет вообще — ни на месте, ни убранных.");
            return;
        }

        if (isRemove)
        {
            RemoveSpecificChair(target);
        }
        else
        {
            ReturnSpecificChair(target);
        }
    }

    /// <summary>
    /// Для подсветки (ChairHighlightVisual): является ли конкретный стул тем, который
    /// уберётся при нажатии E прямо сейчас.
    /// </summary>
    public bool IsRemoveTarget(Chair chair, Vector3 fromPosition)
    {
        Chair target = GetCurrentChairActionTarget(fromPosition, out bool isRemove);
        return isRemove && target == chair;
    }

    /// <summary>
    /// Убирает конкретный стул (а не "ближайший к позиции") и откладывает его —
    /// чтобы позже можно было вернуть тем же стулом. Массив chairs пересобирается
    /// без него, а не просто зануляется — HasFreeChair()/GetFreeChair() выше по файлу
    /// не проверяют chairs на null, дыра в массиве была бы риском вылета в рантайме.
    /// </summary>
    private void RemoveSpecificChair(Chair chair)
    {
        if (chair == null) return;

        List<Chair> remaining = new List<Chair>(chairs);
        if (!remaining.Remove(chair)) return;
        chairs = remaining.ToArray();

        // Стул остаётся дочерним объектом стола (просто неактивным), поэтому его позиция
        // относительно стола не теряется — даже если стол потом передвинут, стул при
        // возврате появится там же, где и должен, без отдельного хранения координат.
        chair.gameObject.SetActive(false);
        storedChairs.Add(chair);

        Debug.Log($"[DiningTable] '{name}': стул убран, осталось мест — {chairs.Length}.");
    }

    /// <summary>
    /// Возвращает конкретный убранный стул (а не обязательно последний по очереди).
    /// </summary>
    private void ReturnSpecificChair(Chair chair)
    {
        if (chair == null) return;
        if (!storedChairs.Remove(chair)) return;

        chair.gameObject.SetActive(true);

        List<Chair> updated = new List<Chair>(chairs);
        updated.Add(chair);
        chairs = updated.ToArray();

        Debug.Log($"[DiningTable] '{name}': стул возвращён, мест теперь — {chairs.Length}.");
    }

    public int GetStoredChairCount() => storedChairs.Count;

    [Header("Проверка места для стульев (после переноса мебели и на старте сцены)")]
    [Tooltip("Радиус проверки ПЕРЕСЕЧЕНИЙ — примерный физический размер стула")]
    [SerializeField] private float chairFitCheckRadius = 0.3f;
    [Tooltip("На какой высоте от пола проверяется место — чтобы не задеть коллайдер самого пола")]
    [SerializeField] private float chairFitCheckHeightOffset = 0.4f;
    [Tooltip("Какие слои считаются помехой; по умолчанию — все. Сузьте, если пол/декор даёт ложные срабатывания")]
    [SerializeField] private LayerMask chairFitCheckMask = ~0;
    [Tooltip("Проверять ли СВОБОДНОЕ ПРОСТРАНСТВО вокруг стула лучами по 4 сторонам. Именно этот этап ловит стену, в которую стул упёрся спинкой")]
    [SerializeField] private bool chairClearanceCheckEnabled = true;
    [Tooltip("Минимальное свободное место вокруг стула по каждой из 4 сторон, метры. Стена или мебель ближе этого — стул убирается")]
    [SerializeField] private float chairClearanceDistance = 0.35f;
    [Tooltip("При старте сцены автоматически убрать стулья, которым не хватило места (залезли в стену/мебель ещё при расстановке)")]
    [SerializeField] private bool autoRemoveBlockedChairsOnStart = true;

    private void Start()
    {
        if (autoRemoveBlockedChairsOnStart)
        {
            // Один кадр ожидания: к этому моменту Awake/Start всех объектов сцены уже
            // выставили финальные позиции (снап к сетке, StartingLayoutRandomizer и т.п.),
            // и физические запросы видят сцену в её настоящем виде.
            StartCoroutine(CheckChairsOnStartRoutine());
        }
    }

    private IEnumerator CheckChairsOnStartRoutine()
    {
        yield return null;
        RemoveChairsWithoutRoom();
    }

    /// <summary>
    /// Физическая проверка места для стула. Два этапа:
    ///  1) ПЕРЕСЕЧЕНИЕ (OverlapSphere): чужой коллайдер прямо в объёме стула —
    ///     стул в стене / в другом столе / в прилавке.
    ///  2) ЗАЗОР (4 горизонтальных луча по осям): стул ничего не пересекает, но
    ///     упёрся спинкой в стену или мебель ближе chairClearanceDistance —
    ///     места для гостя нет, стул убирается. Именно этот этап добавлен для стен.
    ///
    /// Свои коллайдеры (сам стул, его стол, соседние стулья этого же стола),
    /// игрок и гости помехой не считаются — см. IsOwnOrIgnored.
    /// </summary>
    private bool HasRoomForChair(Chair chair, out string reason)
    {
        Vector3 checkPosition = chair.transform.position + Vector3.up * chairFitCheckHeightOffset;

        // === Этап 1: пересечение ===
        Collider[] overlaps = Physics.OverlapSphere(checkPosition, chairFitCheckRadius, chairFitCheckMask);
        foreach (Collider col in overlaps)
        {
            if (IsOwnOrIgnored(chair, col)) continue;

            reason = $"пересечение с '{GetObstacleName(col)}'";
            return false;
        }

        // === Этап 2: свободное пространство по 4 сторонам ===
        if (chairClearanceCheckEnabled && chairClearanceDistance > 0f)
        {
            Vector3[] checkDirections =
            {
                Vector3.forward, Vector3.back, Vector3.left, Vector3.right
            };

            foreach (Vector3 direction in checkDirections)
            {
                if (Physics.Raycast(checkPosition, direction, out RaycastHit hit,
                                    chairClearanceDistance, chairFitCheckMask))
                {
                    if (IsOwnOrIgnored(chair, hit.collider)) continue;

                    reason = $"слишком близко к '{GetObstacleName(hit.collider)}' " +
                             $"({hit.distance:F2} м, зазор меньше {chairClearanceDistance:F2} м)";
                    return false;
                }
            }
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// True, если коллайдер НЕ считается помехой: сам стул, его стол со всей иерархией
    /// (включая соседние стулья этого же стола — иначе стулья тесного стола убирали бы
    /// друг друга), игрок (стоит рядом в момент постановки мебели) и гости.
    /// </summary>
    private bool IsOwnOrIgnored(Chair chair, Collider col)
    {
        if (col == null) return true;
        if (col.transform == chair.transform) return true;
        if (col.transform == transform || col.transform.IsChildOf(transform)) return true;
        if (col.GetComponentInParent<Player>() != null) return true;
        if (col.GetComponentInParent<CustomerAI>() != null) return true;
        return false;
    }

    /// <summary>Имя объекта-помехи для диагностического лога.</summary>
    private static string GetObstacleName(Collider col)
    {
        return col != null ? col.transform.name : "null";
    }

    /// <summary>
    /// Проверяет все стулья стола и убирает те, которым не хватило места.
    /// Вызывается: (1) FurnitureMovingController'ом после ЛЮБОЙ перестановки мебели —
    /// метод больше не привязан только к перенесённому столу; (2) на старте сцены,
    /// если включён autoRemoveBlockedChairsOnStart. Снимок списка нужен, поскольку
    /// RemoveSpecificChair меняет chairs изнутри перебора.
    /// </summary>
    public void RemoveChairsWithoutRoom()
    {
        if (chairs == null || chairs.Length == 0) return;

        List<Chair> chairsSnapshot = new List<Chair>(chairs);

        foreach (Chair chair in chairsSnapshot)
        {
            if (chair == null) continue;

            if (!HasRoomForChair(chair, out string reason))
            {
                Debug.Log($"[DiningTable] '{name}': стул убран автоматически — {reason}.");
                RemoveSpecificChair(chair);
            }
        }
    }
}