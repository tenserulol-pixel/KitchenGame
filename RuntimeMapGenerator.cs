using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// ============================================================================
// ★ Шаг 5 (размеры карт): РАНТАЙМ-ГЕНЕРАТОР ЗДАНИЯ В GAMESCENE.
//
// Вешается на объект в GameScene (например, рядом с GridPositioningSystem).
// При загрузке сцены (Awake — раньше всех Start) строит здание выбранного
// размера тем же BSP-алгоритмом, что и editor-окно Building Generator:
//
//   НОВАЯ ИГРА:  MainMenuScene → «Новая игра» → выбор размера →
//                MapSizeSelection (пресет + сид) → здесь.
//   ПРОДОЛЖИТЬ:  сейв хранит mapSizeId + mapSeed → тот же пресет и сид →
//                здание восстанавливается ДО ТАЙЛА одинаковой детализацией;
//                переставленная игроком мебель накладывается поверх через
//                FurnitureSaveUtility.ApplySavedLayout (кадр спустя).
//   ПРЯМОЙ ЗАПУСК GameScene в редакторе: дефолтный пресет (удобно для
//                отладки без прохода через меню).
//
// ЧТО ДЕЛАЕТ Awake (по порядку):
// 1. Определяет пресет и сид (выбор меню → сейв → дефолт).
// 2. Сносит ВСЕ корни 'BSP Building' (editor-постройки в сцене) через
//    DestroyImmediate — генератор расставляет мебель сам (решение по
//    дизайну), а отложенный Destroy успел бы подсунуть старые рёбра
//    в CollectExistingWallEdges и продырявить новое здание.
// 3. Гасит «авторскую» мебель сцены (sceneFurnitureRoot) и выключает
//    StartingLayoutRandomizer — расстановку делает генератор.
// 4. BspGeneratorCore.Generate — стены, двери, станции, столы.
// 5. Вешает на стены NavMeshObstacle с carving: NavMesh запечён на пустую
//    сетку ЦЕЛИКОМ, а стены «выгрызают» себя в рантайме (выбранный вариант
//    без пакетов; двери проходимы — створки толкаются телом).
//
// Start: переставляет игрока, точку спавна гостей и точку очереди к
// рассчитанному входу — независимо от того, где они стояли в сцене.
//
// СТАТИКИ ДЛЯ СЕЙВА: CurrentMapSizeId / CurrentMapSeed читает
// GameLoopManager.SaveCurrentProgress — с первого сохранения забега в сейве
// всегда лежит корректная пара (id, сид) для «Продолжить».
// ============================================================================

public class RuntimeMapGenerator : MonoBehaviour
{
    public static RuntimeMapGenerator Instance { get; private set; }

    /// <summary>id размера карты текущего забега — пишется в сейв при сохранении.</summary>
    public static string CurrentMapSizeId { get; private set; }

    /// <summary>сид генерации текущего забега — пишется в сейв при сохранении.</summary>
    public static int CurrentMapSeed { get; private set; }

    [Header("Пресеты размеров")]
    [Tooltip("Дефолтный пресет: используется при прямом запуске GameScene в редакторе и как запасной, если id из сейва не нашёлся в библиотеке.")]
    [SerializeField] private MapSizePresetSO defaultPreset;

    [Tooltip("Все пресеты размеров (в том же порядке, что и в панели выбора главного меню). По mapSizeId из сейва здесь ищется пресет для «Продолжить».")]
    [SerializeField] private List<MapSizePresetSO> presetLibrary = new List<MapSizePresetSO>();

    [Header("Префабы по умолчанию (как в окне генератора)")]
    [Tooltip("Префаб стены (WallPiece на корне) — используется, если у пресета нет своего переопределения.")]
    [SerializeField] private GameObject wallPrefab;

    [Tooltip("Префаб створки двери (PhysicalDoor на корне) — используется, если у пресета нет своего.")]
    [SerializeField] private GameObject doorPrefab;

    [Tooltip("Ось полотна двери в префабе — включи, если геометрия не определилась сама.")]
    [SerializeField] private bool autoDetectLeafAxis = true;

    [SerializeField] private BspDoorLeafAxis doorLeafAxis = BspDoorLeafAxis.PlusZ;

    [Tooltip("Уличная дверь всегда распахнута наружу и прижата к фасаду (проём свободен всегда).")]
    [SerializeField] private bool streetDoorAlwaysOpen = true;

    [Header("Сцена")]
    [Tooltip("Контейнер «авторской» мебели сцены (станции/столы, расставленные дизайнером). Гасится при генерации — расстановку делает генератор. Можно оставить пустым, если в сцене мебели нет.")]
    [SerializeField] private Transform sceneFurnitureRoot;

    [Tooltip("Игрок (для телепорта ко входу). Пусто — ищется Player.Instance.")]
    [SerializeField] private Player player;

    [Tooltip("Точка спавна гостей CustomerManager (переставляется ко входу). Пусто — берётся из CustomerManager.Instance.")]
    [SerializeField] private Transform customerSpawnPoint;

    [Tooltip("Точка очереди CustomerManager (переставляется ко входу). Пусто — берётся из CustomerManager.Instance.")]
    [SerializeField] private Transform queueSpot;

    [Header("Спавн у входа")]
    [Tooltip("Насколько от входа наружу ставить игрока и точку спавна гостей (в метрах).")]
    [SerializeField] private float spawnDistance = 2.5f;

    [Tooltip("При телепорте игрока сохранять его текущую высоту Y (иначе Y входа).")]
    [SerializeField] private bool keepPlayerY = true;

    /// <summary>Позиция входа последней генерации (для отладки из других систем).</summary>
    public Vector3 EntranceWorldPosition { get; private set; }

    /// <summary>Валидна ли позиция входа.</summary>
    public bool HasEntrance { get; private set; }

    // Результат последней генерации (для логов/отладки).
    private BspResult lastResult;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        // ── 1. Пресет и сид ──
        MapSizePresetSO preset = null;
        int seed = 0;
        string source = "";

        if (MapSizeSelection.TryConsume(out preset, out seed))
        {
            source = "выбор в главном меню";
        }
        else if (SaveManager.Instance != null && SaveManager.Instance.HasSave())
        {
            GameSaveData save = SaveManager.Instance.GetCurrentSave();
            if (save != null && !string.IsNullOrEmpty(save.mapSizeId))
            {
                preset = FindPresetById(save.mapSizeId);
                seed = save.mapSeed;
                source = "сохранение (Продолжить)";

                if (preset == null)
                {
                    Debug.LogWarning("[RuntimeMapGen] Пресет '" + save.mapSizeId +
                                     "' не найден в библиотеке — использую дефолтный. " +
                                     "Карта может отличаться от сохранённой!");
                    preset = defaultPreset;
                }
            }
        }

        if (preset == null)
        {
            preset = defaultPreset;
            seed = RollSeed(preset);
            source = "дефолт (прямой запуск сцены?)";
        }

        if (preset == null)
        {
            Debug.LogError("[RuntimeMapGen] Не задан ни пресет, ни дефолтный пресет — здание не сгенерировано.");
            return;
        }

        CurrentMapSizeId = preset.GetPresetId();
        CurrentMapSeed = seed;

        GridPositioningSystem grid = BspGeneratorCore.FindActiveGrid();
        if (grid == null)
        {
            Debug.LogError("[RuntimeMapGen] GridPositioningSystem не найден — генерация отменена.");
            return;
        }

        // ── 2. Снос старых зданий (editor-постройки в сцене) ──
        // DestroyImmediate, а не Destroy: отложенное удаление оставило бы
        // старые стены видимыми для CollectExistingWallEdges внутри Generate.
        int removedRoots = 0;
        foreach (GameObject oldRoot in BspGeneratorCore.FindBuildingRoots())
        {
            DestroyImmediate(oldRoot); // немедленно — до чтения рёбер внутри Generate
            removedRoots++;
        }

        // ── 3. Авторская мебель и стартовый рандомизатор ──
        // Уничтожаем (а НЕ деактивируем!): BaseCounter регистрируется в сетке
        // в Awake и снимается в OnDestroy — SetActive(false) оставило бы
        // фантомные «занятые» ячейки в GridPositioningSystem. Play-режим не
        // трогает ассет сцены — в редакторе контейнер остаётся как был.
        if (sceneFurnitureRoot != null)
        {
            DestroyImmediate(sceneFurnitureRoot.gameObject);
        }

        StartingLayoutRandomizer[] randomizers = Object.FindObjectsByType<StartingLayoutRandomizer>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (StartingLayoutRandomizer randomizer in randomizers)
        {
            if (randomizer != null) randomizer.enabled = false;
        }

        // ── 4. Генерация ──
        BspSettings settings = BuildSettings(preset, seed);

        GameObject root = new GameObject(BspGeneratorCore.BuildingRootName);
        root.transform.SetParent(null);

        lastResult = BspGeneratorCore.Generate(settings, grid, new RuntimeBspFactory(), root.transform);

        if (lastResult == null || !lastResult.success)
        {
            Debug.LogError("[RuntimeMapGen] Генерация не удалась: " +
                           (lastResult != null ? lastResult.errorMessage : "нет результата."));
            return;
        }

        // ── 5. NavMeshObstacle на стены (carving) ──
        AddNavMeshObstacles(root);

        if (lastResult.entranceValid)
        {
            EntranceWorldPosition = lastResult.entranceWorldPosition;
            HasEntrance = true;
        }

        Debug.Log("[RuntimeMapGen] Источник: " + source + ". Пресет '" + preset.GetPresetId() +
                  "', сид " + seed + ". Снесено старых зданий: " + removedRoots + ". " + lastResult.report);
    }

    private void Start()
    {
        // Телепорт игрока и точек гостей ко входу. Start — все Awake уже
        // отработали, а гости приходят только в GamePlaying, так что точки
        // гарантированно переедут до первого спавна.
        //
        // Точки спавна/очереди — приватные поля CustomerManager без публичного
        // доступа, поэтому сюда их передают ССЫЛКАМИ на те же самые Transform-ы
        // (инспектор: перетащи те же объекты, что назначены в CustomerManager).
        if (!HasEntrance) return;

        Vector3 spawn = EntranceWorldPosition + Vector3.back * spawnDistance;

        Player playerInstance = player != null ? player : Player.Instance;
        if (playerInstance != null)
        {
            Vector3 pos = playerInstance.transform.position;
            playerInstance.transform.position = keepPlayerY
                ? new Vector3(spawn.x, pos.y, spawn.z)
                : spawn;
        }

        MoveScenePoint(customerSpawnPoint, spawn);
        MoveScenePoint(queueSpot, spawn + Vector3.right * 1.2f);

        if (customerSpawnPoint == null)
        {
            Debug.LogWarning("[RuntimeMapGen] Точка спавна гостей не назначена — осталась на авторском месте. " +
                             "Перетащи в поле Customer Spawn Point тот же Transform, что стоит у CustomerManager.");
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    /// <summary>Собирает BspSettings из пресета (+дефолты префабов из сцены).</summary>
    private BspSettings BuildSettings(MapSizePresetSO preset, int seed)
    {
        BspSettings s = new BspSettings
        {
            wallPrefab = preset.wallPrefabOverride != null ? preset.wallPrefabOverride : wallPrefab,
            doorPrefab = preset.doorPrefabOverride != null ? preset.doorPrefabOverride : doorPrefab,
            autoDetectLeafAxis = autoDetectLeafAxis,
            doorLeafAxis = doorLeafAxis,
            streetDoorAlwaysOpen = streetDoorAlwaysOpen,

            seed = seed,
            buildingCells = preset.buildingCells,
            buildingOffset = preset.buildingOffset,
            minRoomCells = preset.minRoomCells,
            maxRoomCells = preset.maxRoomCells,
            earlyStopChance = preset.earlyStopChance,
            buildInteriorWalls = preset.buildInteriorWalls,
            extraDoorChance = preset.extraDoorChance,
            streetEntrance = preset.streetEntrance,

            jaggedWalls = preset.jaggedWalls,
            jaggedStrength = preset.jaggedStrength,
            cutCorners = preset.cutCorners,

            placeFurniture = true,
            kitchenMode = preset.kitchenMode,
            stationFront = preset.stationFront,
            stationsAlongWalls = preset.stationsAlongWalls,
            keepDoorCellsFree = preset.keepDoorCellsFree,
            stationEntries = preset.stationEntries,
            tableEntries = preset.tableEntries
        };

        return s;
    }

    private MapSizePresetSO FindPresetById(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;

        foreach (MapSizePresetSO preset in presetLibrary)
        {
            if (preset != null && preset.GetPresetId() == id) return preset;
        }

        return null;
    }

    private int RollSeed(MapSizePresetSO preset)
    {
        return preset.randomSeedEachRun ? Random.Range(0, int.MaxValue) : preset.fixedSeed;
    }

    /// <summary>
    /// Вариант 1 (без пакетов): NavMesh запечён на всю пустую сетку, а каждая
    /// сгенерированная стена получает NavMeshObstacle с carving и выгрызает
    /// себя из меша. Стены статичны — carveOnlyStationary = true безопасен и
    /// дёшев. Двери остаются проходимыми: створки — физика, не obstacle.
    /// </summary>
    private void AddNavMeshObstacles(GameObject root)
    {
        WallPiece[] walls = root.GetComponentsInChildren<WallPiece>(true);
        int added = 0;

        foreach (WallPiece wall in walls)
        {
            if (wall == null) continue;

            GameObject go = wall.gameObject;
            if (go.GetComponent<NavMeshObstacle>() != null) continue;

            NavMeshObstacle obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;

            // Габарит по геометрии стены (BoxCollider отдаёт ЛОКАЛЬНЫЕ размеры,
            // поворот стены — только yaw, поэтому X/Z усредняем: препятствие
            // чуть больше стены — безопасно для выгрызания).
            if (WallPiece.TryGetGeometryBounds(wall, out Bounds bounds))
            {
                Vector3 localCenter = go.transform.InverseTransformPoint(bounds.center);
                float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);

                obstacle.center = localCenter;
                obstacle.size = new Vector3(horizontal, bounds.size.y, horizontal);
            }

            added++;
        }

        Debug.Log("[RuntimeMapGen] NavMeshObstacle (carving) добавлен на " + added + " стен.");
    }

    private static void MoveScenePoint(Transform point, Vector3 position)
    {
        if (point == null) return;
        point.position = new Vector3(position.x, point.position.y, position.z);
    }

    /// <summary>
    /// Рантайм-фабрика: Object.Instantiate вместо PrefabUtility, Destroy
    /// вместо Undo. Удаление компонентов отложено до конца кадра — их Start
    /// (PhysicalDoor и пр.) в этом кадре ещё не успел выполниться.
    /// </summary>
    private class RuntimeBspFactory : IBspFactory
    {
        public GameObject Instantiate(GameObject prefab, Transform parent, string undoName)
        {
            GameObject instance = Object.Instantiate(prefab);
            instance.transform.SetParent(parent, true);
            return instance;
        }

        public GameObject CreateChild(string name, Transform parent)
        {
            GameObject child = new GameObject(name);
            child.transform.SetParent(parent, false);
            return child;
        }

        public void DestroyComponent(Component component)
        {
            if (component != null) Object.Destroy(component);
        }

        public Component AddDoorOpener(GameObject leaf)
        {
            return leaf.AddComponent<CustomerDoorOpener>();
        }

        public void ReportProgress(string title, string info, float progress)
        {
            // Рантайм: без прогресс-бара — генерация мгновенная.
        }

        public void EndProgress()
        {
        }
    }
}
