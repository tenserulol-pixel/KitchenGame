using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// ============================================================================
// ★ Шаг 5 (размеры карт): ЯДРО BSP-ГЕНЕРАЦИИ, ОБЩЕЕ ДЛЯ РЕДАКТОРА И РАНТАЙМА.
//
// Исторически весь алгоритм жил внутри Editor-окна BuildingGeneratorWindow
// (Tools → Building Generator). Для рантайм-генерации карты по выбранному
// размеру ( MainMenuScene → «Новая игра» → Маленькая/Средняя/Большая ) ядро
// вынесено сюда, в обычный рантайм-класс. Окно теперь — тонкая обёртка:
// тот же GUI → те же настройки → BspGeneratorCore.Generate.
//
// КАК РАЗДЕЛЕНА РЕДАКТОРСКАЯ И ИГРОВАЯ ЧАСТЬ:
// - весь АЛГОРИТМ (BSP, клеточная модель, срезы углов, ломаные перегородки,
//   рёбра стен, остовное дерево дверей, вход с улицы, расстановка мебели)
//   живёт здесь и не содержит ни одного editor-only вызова;
// - создание инстансов и удаление компонентов идут через IBspFactory:
//     • редактор → PrefabUtility + Undo (окно, как раньше);
//     • рантайм  → Object.Instantiate / Object.Destroy (RuntimeMapGenerator);
// - прогресс-бар — тоже колбэк фабрики: редактор показывает
//   EditorUtility.DisplayProgressBar, рантайм молчит.
//
// АЛГОРИТМ (перенесён из окна без изменения логики, v1.7):
// 1) BSP: прямоугольник здания рекурсивно режется на комнаты.
// 2) Клеточная модель: каждая клетка здания принадлежит одной комнате
//    (комнаты — полиомино, не прямоугольники).
// 3) Ступенчатый срез углов (опционально) и ломаные перегородки (опционально)
//    с проверкой связности комнат и откатом неудачных шагов.
// 4) Рёбра стен: между клетками разных владельцев (перегородки) и по контуру
//    здания; проёмы — по остовному дереву графа комнат (BFS) + доп. проёмы.
// 5) Вход с улицы: 2 клетки на южном фасаде, комната-владелец — всегда зал.
// 6) Мебель: кухня (кроме зала у входа) → станции у стен; столы — по всем
//    остальным комнатам, сначала свободно стоящие клетки.
//
// ДЕТЕРМИНИЗМ: один и тот же (настройки + сид) даёт одно и то же здание —
// на этом построено «Продолжить»: сейв хранит mapSizeId + mapSeed, рантайм
// восстанавливает здание тем же сидом, а переставленная игроком мебель
// накладывается поверх через FurnitureSaveUtility.ApplySavedLayout.
//
// ВАЖНО ДЛЯ ВЫЗЫВАЮЩИХ: снос предыдущего здания (корень 'BSP Building')
// делается САМИМ вызывающим ДО вызова Generate — рёбра уже стоящих стен
// собираются внутри, и старое здание не должно им мешать.
// ============================================================================

/// <summary>Ось полотна двери в префабе при yaw 0 (ручной override).</summary>
public enum BspDoorLeafAxis
{
    PlusX = 0,
    PlusZ = 1
}

/// <summary>Как выбирается комната-кухня.</summary>
public enum BspKitchenPickMode
{
    LargestRoom = 0,
    RandomRoom = 1,
    FirstRoom = 2
}

/// <summary>Где у префаба станции его «лицо» (фронт, обращённый к игроку).</summary>
public enum BspPrefabFront
{
    PlusZ = 0,
    PlusX = 1,
    MinusZ = 2,
    MinusX = 3
}

/// <summary>Строка списка «префаб + сколько поставить» (общая для окна и пресета).</summary>
[System.Serializable]
public class BspFurnitureEntry
{
    public GameObject prefab;
    public int count = 1;
}

/// <summary>
/// Все настройки генерации. Заполняется editor-окном из своих полей или
/// собирается из MapSizePresetSO + сид. Сознательно НЕ [Serializable]:
/// это транспорт между вызывающим и ядром, хранится всё равно в окне/пресете.
/// </summary>
public class BspSettings
{
    // Префабы
    public GameObject wallPrefab;
    public GameObject doorPrefab;
    public bool autoDetectLeafAxis = true;
    public BspDoorLeafAxis doorLeafAxis = BspDoorLeafAxis.PlusZ;
    public bool streetDoorAlwaysOpen = true;

    // Габариты и BSP
    public int seed = 12345;
    public Vector2Int buildingCells = new Vector2Int(10, 8);
    public Vector2Int buildingOffset = Vector2Int.zero;
    public int minRoomCells = 3;
    public int maxRoomCells = 6;
    public float earlyStopChance = 0.1f;
    public bool buildInteriorWalls = true;
    public float extraDoorChance = 0.25f;
    public bool streetEntrance = true;

    // Форма стен (v1.7)
    public bool jaggedWalls = true;
    public float jaggedStrength = 0.4f;
    public bool cutCorners = false;

    // Мебель
    public bool placeFurniture = true;
    public BspKitchenPickMode kitchenMode = BspKitchenPickMode.LargestRoom;
    public BspPrefabFront stationFront = BspPrefabFront.PlusZ;
    public bool stationsAlongWalls = true;
    public bool keepDoorCellsFree = true;
    public List<BspFurnitureEntry> stationEntries = new List<BspFurnitureEntry>();
    public List<BspFurnitureEntry> tableEntries = new List<BspFurnitureEntry>();
}

/// <summary>
/// Абстракция над созданием/удалением объектов: editor-окно проводит всё
/// через PrefabUtility + Undo (связь с ассетом и отмена), рантайм — через
/// Object.Instantiate / Object.Destroy. Ядро алгоритма ничего про редактор
/// не знает и зовёт только эти методы.
/// </summary>
public interface IBspFactory
{
    /// <summary>Инстанс префаба под родителем. undoName — только для редактора.</summary>
    GameObject Instantiate(GameObject prefab, Transform parent, string undoName);

    /// <summary>Дочерний пустой объект под родителем (BSP Doors / Stations / Tables).</summary>
    GameObject CreateChild(string name, Transform parent);

    /// <summary>Удалить компонент с объекта (настройка состояний двери).</summary>
    void DestroyComponent(Component component);

    /// <summary>Добавить CustomerDoorOpener на створку (межкомнатная дверь).</summary>
    Component AddDoorOpener(GameObject leaf);

    /// <summary>Прогресс (редактор — прогресс-бар, рантайм — no-op).</summary>
    void ReportProgress(string title, string info, float progress);

    /// <summary>Убрать индикатор прогресса.</summary>
    void EndProgress();
}

/// <summary>Итог генерации: статистика, отчёт и позиция входа (для спавна).</summary>
public class BspResult
{
    public bool success;
    public string errorMessage;
    public string report;

    public int roomCount;
    public int wallsPlaced;
    public int wallsPlacedAlongX;
    public int wallsPlacedAlongZ;
    public int wallsSkippedOccupiedEdges;
    public int doorsPlaced;
    public bool streetDoorOpen;
    public int stationsPlaced;
    public int stationsMissing;
    public int tablesPlaced;
    public int tablesMissing;

    /// <summary>Мировая позиция клетки входа (валидна при entranceValid).</summary>
    public Vector3 entranceWorldPosition;

    /// <summary>True, если вход с улицы прорублен (и позиция входа осмысленна).</summary>
    public bool entranceValid;
}

/// <summary>
/// Статическое ядро BSP-генерации. Единственная точка входа — Generate.
/// </summary>
public static class BspGeneratorCore
{
    public const string BuildingRootName = "BSP Building";

    // ============================================================
    //  ТОЧКА ВХОДА
    // ============================================================

    /// <summary>
    /// Полный цикл генерации: комнаты → стены → двери → мебель. Всё создаётся
    /// под root (его создаёт и регистрирует вызывающий). Предыдущее здание
    /// вызывающий должен снести ДО вызова (CollectExistingWallEdges внутри
    /// видит только «ручные» стены, оставшиеся в сцене).
    /// </summary>
    public static BspResult Generate(BspSettings s, GridPositioningSystem grid, IBspFactory factory, Transform root)
    {
        BspResult result = new BspResult();

        if (s == null || grid == null || factory == null || root == null)
        {
            result.errorMessage = "Нулевые аргументы Generate (settings/grid/factory/root).";
            return result;
        }

        if (s.wallPrefab == null)
        {
            result.errorMessage = "Не задан префаб стены — генерация отменена.";
            return result;
        }

        if (s.wallPrefab.GetComponent<WallPiece>() == null)
        {
            result.errorMessage = "На корне префаба стены нет WallPiece — генерация отменена.";
            return result;
        }

        int minRoom = Mathf.Max(2, s.minRoomCells);
        int maxRoom = Mathf.Max(minRoom, s.maxRoomCells);

        Vector2Int gridBounds = grid.GetGridBounds();

        if (s.buildingCells.x < minRoom || s.buildingCells.y < minRoom)
        {
            result.errorMessage = "Здание меньше минимальной комнаты (" + minRoom +
                                  " клеток) — увеличь габариты здания или уменьши мин. комнату.";
            return result;
        }

        if (s.buildingOffset.x < 0 || s.buildingOffset.y < 0 ||
            s.buildingOffset.x + s.buildingCells.x > gridBounds.x ||
            s.buildingOffset.y + s.buildingCells.y > gridBounds.y)
        {
            result.errorMessage = "Здание " + s.buildingCells.x + "x" + s.buildingCells.y +
                                  " клеток со смещением " + s.buildingOffset + " не влезает в сетку " +
                                  gridBounds.x + "x" + gridBounds.y + " клеток. Уменьши здание или смещение.";
            return result;
        }

        System.Random rng = new System.Random(s.seed);

        // 1) BSP: режем прямоугольник здания на комнаты.
        RoomRect building = new RoomRect
        {
            x = s.buildingOffset.x,
            z = s.buildingOffset.y,
            w = s.buildingCells.x,
            h = s.buildingCells.y
        };

        List<RoomRect> rooms = new List<RoomRect>();
        SplitRoom(building, minRoom, maxRoom, s.earlyStopChance, rng, rooms);

        // 2) Клеточная модель.
        List<HashSet<Vector2Int>> roomCells;
        Dictionary<Vector2Int, int> cellOwner;
        HashSet<Vector2Int> buildingCellSet;
        BuildCellModel(rooms, out roomCells, out cellOwner, out buildingCellSet);

        // 2a) Ступенчатый срез углов (до джиттера).
        int cornerCuts = 0;
        if (s.cutCorners)
        {
            cornerCuts = CutBuildingCorners(building, roomCells, cellOwner, buildingCellSet, rng);
        }

        // 2b) Ломаные перегородки.
        int jitterSteps = 0;
        if (s.jaggedWalls && s.buildInteriorWalls)
        {
            jitterSteps = ApplyWallJitter(building, roomCells, cellOwner, buildingCellSet, s.jaggedStrength, rng);
        }

        // 3) Рёбра стен.
        HashSet<GridPositioningSystem.WallEdgeKey> wallSet =
            DeriveWallEdges(buildingCellSet, cellOwner, s.buildInteriorWalls);

        // 4) Дверные проёмы между комнатами.
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet =
            new HashSet<GridPositioningSystem.WallEdgeKey>();

        int openingsTwo = 0;
        int openingsOne = 0;
        int flushFallbacks = 0;

        if (s.buildInteriorWalls)
        {
            BuildRoomDoors(roomCells, cellOwner, buildingCellSet, rng, s.extraDoorChance,
                wallSet, doorSet, out openingsTwo, out openingsOne, out flushFallbacks);
        }

        // 4a) Вход с улицы; его комната всегда становится залом.
        Vector2Int? entranceCell = null;
        if (s.streetEntrance)
        {
            entranceCell = CarveStreetEntrance(building, cellOwner, wallSet, doorSet,
                out int streetTwo, out int streetOne, out int streetFlush);

            openingsTwo += streetTwo;
            openingsOne += streetOne;
            flushFallbacks += streetFlush;
        }

        // 5) Рёбра, занятые УЖЕ стоящими в сцене стенами, — туда ничего не ставим.
        HashSet<GridPositioningSystem.WallEdgeKey> existingEdges = CollectExistingWallEdges(grid);

        // Сортировка — стабильный порядок в иерархии при одном и том же сиде.
        List<GridPositioningSystem.WallEdgeKey> ordered = new List<GridPositioningSystem.WallEdgeKey>(wallSet);
        ordered.Sort(CompareWallEdges);

        int placed = 0;
        int skipped = 0;
        int placedAlongX = 0;
        int placedAlongZ = 0;

        try
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                GridPositioningSystem.WallEdgeKey edge = ordered[i];

                if (existingEdges.Contains(edge))
                {
                    skipped++;
                    continue;
                }

                GameObject instance = factory.Instantiate(s.wallPrefab, root, "BSP wall");

                PlaceWallOnEdge(grid, instance, edge);
                placed++;

                if (edge.axis == GridPositioningSystem.WallEdgeAxis.AlongX) placedAlongX++;
                else placedAlongZ++;

                if ((i & 3) == 0)
                {
                    factory.ReportProgress("BSP Building",
                        "Стена " + (i + 1) + " / " + ordered.Count,
                        (float)(i + 1) / ordered.Count);
                }
            }

            // Двери-створки в каждый проём (после стен, до мебели).
            int doorsPlaced = 0;
            bool streetDoorOpen = false;

            if (s.doorPrefab != null && doorSet.Count > 0)
            {
                doorsPlaced = PlaceDoors(s, grid, root, doorSet, building, entranceCell,
                    factory, out streetDoorOpen);
            }

            result.doorsPlaced = doorsPlaced;
            result.streetDoorOpen = streetDoorOpen;

            // Мебель: кухня + станции, залы + столы.
            int kitchenIndex = -1;
            int entranceRoomIndex = -1;
            int stationsPlaced = 0;
            int stationsMissing = 0;
            int tablesPlaced = 0;
            int tablesMissing = 0;

            if (s.placeFurniture)
            {
                PlaceFurniture(s, grid, root, roomCells, buildingCellSet, cellOwner,
                    doorSet, entranceCell, rng, factory,
                    out kitchenIndex, out entranceRoomIndex, out stationsPlaced,
                    out stationsMissing, out tablesPlaced, out tablesMissing);
            }

            result.stationsPlaced = stationsPlaced;
            result.stationsMissing = stationsMissing;
            result.tablesPlaced = tablesPlaced;
            result.tablesMissing = tablesMissing;

            // ── Отчёт ──
            result.success = true;
            result.roomCount = rooms.Count;
            result.wallsPlaced = placed;
            result.wallsPlacedAlongX = placedAlongX;
            result.wallsPlacedAlongZ = placedAlongZ;
            result.wallsSkippedOccupiedEdges = skipped;

            string shapeReport = "";
            if (jitterSteps > 0) shapeReport += " Ступеней в перегородках: " + jitterSteps + ".";
            if (cornerCuts > 0) shapeReport += " Срезано углов: " + cornerCuts + ".";

            string report = "Комнат: " + rooms.Count + ". Стен поставлено: " + placed +
                            " (вдоль X: " + placedAlongX + ", вдоль Z: " + placedAlongZ + ")." +
                            shapeReport +
                            " Проёмов: " + (openingsTwo + openingsOne) +
                            " (" + doorSet.Count + " ребер; 2-клеточных: " + openingsTwo +
                            (openingsOne > 0 ? ", 1-клеточных: " + openingsOne : "") +
                            (flushFallbacks > 0 ? ", без отступа от стены: " + flushFallbacks : "") +
                            ")" +
                            (s.doorPrefab != null
                                ? ". Дверей поставлено: " + result.doorsPlaced +
                                  (s.streetEntrance
                                      ? (result.streetDoorOpen
                                          ? " (уличная — распахнута наружу, прижата к фасаду)"
                                          : " (уличная — закрыта как остальные)")
                                      : "")
                                : ". Двери не ставились: префаб двери не задан") +
                            ". Пропущено занятых рёбер: " + skipped + ".";

            if (s.placeFurniture)
            {
                int kitchenCellCount = roomCells.Count > 0 && kitchenIndex >= 0 && kitchenIndex < roomCells.Count
                    ? roomCells[kitchenIndex].Count
                    : buildingCellSet.Count;

                string entranceNote = entranceRoomIndex >= 0
                    ? "Зал у входа: комната №" + (entranceRoomIndex + 1) + " (кухня — не она). "
                    : "";

                report += "\n" + entranceNote +
                          "Кухня: " + (kitchenIndex >= 0 ? "комната №" + (kitchenIndex + 1) : "всё здание") +
                          " (" + kitchenCellCount + " клеток), станций: " + result.stationsPlaced +
                          (result.stationsMissing > 0 ? " (не хватило мест: " + result.stationsMissing + ")" : "") +
                          ", столов: " + result.tablesPlaced +
                          (result.tablesMissing > 0 ? " (не хватило мест: " + result.tablesMissing + ")" : "") + ".";
            }

            result.report = report;

            // Позиция входа — для спавна игрока и точек прихода гостей.
            if (entranceCell.HasValue)
            {
                Vector3 world = grid.GetWorldPosition(entranceCell.Value);
                result.entranceWorldPosition = new Vector3(world.x, 0f, world.z);
                result.entranceValid = true;
            }
        }
        finally
        {
            factory.EndProgress();
        }

        return result;
    }

    // ============================================================
    //  СЛУЖЕБНОЕ: сетка, корень здания
    // ============================================================

    /// <summary>Поиск сетки — работает и в редакторе, и в рантайме.</summary>
    public static GridPositioningSystem FindActiveGrid()
    {
        if (GridPositioningSystem.Instance != null)
        {
            return GridPositioningSystem.Instance;
        }

        GridPositioningSystem[] grids = Object.FindObjectsByType<GridPositioningSystem>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        return grids != null && grids.Length > 0 ? grids[0] : null;
    }

    /// <summary>Корень сгенерированного здания по имени среди загруженных сцен.</summary>
    public static GameObject FindBuildingRoot()
    {
        List<GameObject> roots = FindBuildingRoots();
        return roots.Count > 0 ? roots[0] : null;
    }

    /// <summary>ВСЕ корни 'BSP Building' (в рантайме сносим каждый).</summary>
    public static List<GameObject> FindBuildingRoots()
    {
        List<GameObject> found = new List<GameObject>();

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;

            GameObject[] roots = scene.GetRootGameObjects();

            foreach (GameObject go in roots)
            {
                if (go != null && go.name == BuildingRootName)
                {
                    found.Add(go);
                }
            }
        }

        return found;
    }

    // ============================================================
    //  BSP: РАЗБИЕНИЕ НА КОМНАТЫ
    // ============================================================

    /// <summary>Комната BSP в клеточных координатах сетки (глобальных, с учётом смещения).</summary>
    private struct RoomRect
    {
        public int x;
        public int z;
        public int w;
        public int h;
    }

    /// <summary>
    /// Рекурсивное BSP-разбиение: комната режется, пока её сторона позволяет
    /// отложить minRoom с обеих сторон разреза. Комнаты не пересекаются и
    /// вместе покрывают весь прямоугольник здания.
    /// </summary>
    private static void SplitRoom(RoomRect room, int minRoom, int maxRoom, float earlyStopChance,
        System.Random rng, List<RoomRect> output)
    {
        bool canSplitV = room.w >= minRoom * 2;
        bool canSplitH = room.h >= minRoom * 2;
        bool smallEnough = room.w <= maxRoom && room.h <= maxRoom;

        if ((smallEnough && rng.NextDouble() < earlyStopChance) || (!canSplitV && !canSplitH))
        {
            output.Add(room);
            return;
        }

        bool splitV;

        if (canSplitV && canSplitH)
        {
            splitV = room.w > room.h || (room.w == room.h && rng.Next(2) == 0);
        }
        else
        {
            splitV = canSplitV;
        }

        if (splitV)
        {
            int cut = rng.Next(minRoom, room.w - minRoom + 1);

            RoomRect left = room;
            left.w = cut;

            RoomRect right = room;
            right.x = room.x + cut;
            right.w = room.w - cut;

            SplitRoom(left, minRoom, maxRoom, earlyStopChance, rng, output);
            SplitRoom(right, minRoom, maxRoom, earlyStopChance, rng, output);
        }
        else
        {
            int cut = rng.Next(minRoom, room.h - minRoom + 1);

            RoomRect bottom = room;
            bottom.h = cut;

            RoomRect top = room;
            top.z = room.z + cut;
            top.h = room.h - cut;

            SplitRoom(bottom, minRoom, maxRoom, earlyStopChance, rng, output);
            SplitRoom(top, minRoom, maxRoom, earlyStopChance, rng, output);
        }
    }

    // ============================================================
    //  КЛЕТОЧНАЯ МОДЕЛЬ (комнаты — полиомино)
    // ============================================================

    private static void BuildCellModel(
        List<RoomRect> rooms,
        out List<HashSet<Vector2Int>> roomCells,
        out Dictionary<Vector2Int, int> cellOwner,
        out HashSet<Vector2Int> buildingCellSet)
    {
        roomCells = new List<HashSet<Vector2Int>>(rooms.Count);

        for (int i = 0; i < rooms.Count; i++)
        {
            roomCells.Add(new HashSet<Vector2Int>());
        }

        cellOwner = new Dictionary<Vector2Int, int>();
        buildingCellSet = new HashSet<Vector2Int>();

        for (int i = 0; i < rooms.Count; i++)
        {
            foreach (Vector2Int cell in EnumerateRectCells(rooms[i]))
            {
                roomCells[i].Add(cell);
                cellOwner[cell] = i;
                buildingCellSet.Add(cell);
            }
        }
    }

    private static IEnumerable<Vector2Int> EnumerateRectCells(RoomRect room)
    {
        for (int x = room.x; x < room.x + room.w; x++)
        {
            for (int z = room.z; z < room.z + room.h; z++)
            {
                yield return new Vector2Int(x, z);
            }
        }
    }

    /// <summary>
    /// Ступенчатый срез углов здания: с каждого угла снимается «ступенчатая
    /// диагональ» (dx + dz &lt; k). Если срез оставил комнату пустой или
    /// несвязной — угол откатывается. Возвращает число фактических срезов.
    /// </summary>
    private static int CutBuildingCorners(
        RoomRect building,
        List<HashSet<Vector2Int>> roomCells,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> buildingCellSet,
        System.Random rng)
    {
        if (building.w < 6 || building.h < 6) return 0;

        int maxSize = Mathf.Clamp(Mathf.Min(building.w, building.h) / 3, 1, 3);

        Vector2Int[] cornerOrigin =
        {
            new Vector2Int(building.x, building.z),
            new Vector2Int(building.x + building.w - 1, building.z),
            new Vector2Int(building.x, building.z + building.h - 1),
            new Vector2Int(building.x + building.w - 1, building.z + building.h - 1)
        };

        int[] dxSign = { 1, -1, 1, -1 };
        int[] dzSign = { 1, 1, -1, -1 };

        int cuts = 0;

        for (int c = 0; c < cornerOrigin.Length; c++)
        {
            int size = 1 + rng.Next(maxSize);

            List<Vector2Int> removed = new List<Vector2Int>();
            Dictionary<Vector2Int, int> removedOwners = new Dictionary<Vector2Int, int>();

            for (int dx = 0; dx < size; dx++)
            {
                for (int dz = 0; dz < size - dx; dz++)
                {
                    Vector2Int cell = new Vector2Int(
                        cornerOrigin[c].x + dxSign[c] * dx,
                        cornerOrigin[c].y + dzSign[c] * dz);

                    if (cellOwner.ContainsKey(cell))
                    {
                        removed.Add(cell);
                    }
                }
            }

            if (removed.Count == 0) continue;

            RemoveCellsFromModel(removed, roomCells, cellOwner, buildingCellSet, removedOwners);

            if (AllRoomsConnected(roomCells))
            {
                cuts++;
            }
            else
            {
                RestoreCellsToModel(removed, roomCells, cellOwner, buildingCellSet, removedOwners);
            }
        }

        return cuts;
    }

    private static void RemoveCellsFromModel(
        List<Vector2Int> cells,
        List<HashSet<Vector2Int>> roomCells,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> removedOwners)
    {
        foreach (Vector2Int cell in cells)
        {
            int owner;
            if (!cellOwner.TryGetValue(cell, out owner)) continue;

            removedOwners[cell] = owner;
            roomCells[owner].Remove(cell);
            cellOwner.Remove(cell);
            buildingCellSet.Remove(cell);
        }
    }

    private static void RestoreCellsToModel(
        List<Vector2Int> cells,
        List<HashSet<Vector2Int>> roomCells,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> removedOwners)
    {
        foreach (Vector2Int cell in cells)
        {
            int owner;
            if (!removedOwners.TryGetValue(cell, out owner)) continue;

            roomCells[owner].Add(cell);
            cellOwner[cell] = owner;
            buildingCellSet.Add(cell);
        }
    }

    /// <summary>Пара клеток по разные стороны внутреннего граничного ребра.</summary>
    private struct CellPair
    {
        public Vector2Int a;
        public Vector2Int b;
    }

    /// <summary>Прямой прогон внутренних границ.</summary>
    private class BoundaryRun
    {
        public bool vertical;
        public int line;
        public int ownerA;
        public int ownerB;
        public List<CellPair> cells = new List<CellPair>();
    }

    /// <summary>
    /// Ломаные перегородки: прямые прогоны внутренних границ из 5+ рёбер с
    /// шансом jaggedStrength сдвигаются сегментом 1..4 клеток. После шага
    /// проверяется связность и размер обеих комнат — иначе откат. Нижний ряд
    /// (фасад со входом) не трогается.
    /// </summary>
    private static int ApplyWallJitter(
        RoomRect building,
        List<HashSet<Vector2Int>> roomCells,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> buildingCellSet,
        float jaggedStrength,
        System.Random rng)
    {
        List<BoundaryRun> runs = CollectBoundaryRuns(cellOwner, buildingCellSet);

        int steps = 0;

        foreach (BoundaryRun run in runs)
        {
            int runLength = run.cells.Count;

            if (runLength < 5) continue;

            int maxSegmentLength = Mathf.Min(4, runLength - 4);

            if (maxSegmentLength < 1) continue;
            if (rng.NextDouble() > jaggedStrength) continue;

            int segmentLength = 1 + rng.Next(maxSegmentLength);
            int sideZoneCount = runLength - segmentLength - 3;

            if (sideZoneCount < 1) continue;

            int segmentStart = rng.Next(2) == 0
                ? rng.Next(sideZoneCount)
                : 4 + rng.Next(sideZoneCount);

            bool moveSideA = rng.Next(2) == 0;

            List<Vector2Int> moved = new List<Vector2Int>();
            Dictionary<Vector2Int, int> movedFrom = new Dictionary<Vector2Int, int>();

            bool stepValid = true;

            for (int i = segmentStart; i < segmentStart + segmentLength; i++)
            {
                Vector2Int a = run.cells[i].a;
                Vector2Int b = run.cells[i].b;

                int ownerA;
                int ownerB;

                if (!cellOwner.TryGetValue(a, out ownerA) ||
                    !cellOwner.TryGetValue(b, out ownerB) ||
                    ownerA == ownerB)
                {
                    stepValid = false;
                    break;
                }

                if (a.y == building.z || b.y == building.z)
                {
                    stepValid = false;
                    break;
                }

                Vector2Int victim = moveSideA ? a : b;
                int donor = moveSideA ? ownerA : ownerB;
                int receiver = moveSideA ? ownerB : ownerA;

                if (roomCells[donor].Count <= 2)
                {
                    stepValid = false;
                    break;
                }

                movedFrom[victim] = donor;
                moved.Add(victim);

                roomCells[donor].Remove(victim);
                roomCells[receiver].Add(victim);
                cellOwner[victim] = receiver;
            }

            if (stepValid)
            {
                HashSet<int> affected = new HashSet<int>();

                foreach (KeyValuePair<Vector2Int, int> kv in movedFrom)
                {
                    affected.Add(kv.Value);
                    affected.Add(cellOwner[kv.Key]);
                }

                foreach (int roomIndex in affected)
                {
                    if (roomCells[roomIndex].Count == 0 || !IsConnected(roomCells[roomIndex]))
                    {
                        stepValid = false;
                        break;
                    }
                }
            }

            if (stepValid)
            {
                steps++;
            }
            else
            {
                foreach (Vector2Int victim in moved)
                {
                    int donor = movedFrom[victim];
                    int receiver = cellOwner[victim];

                    roomCells[receiver].Remove(victim);
                    roomCells[donor].Add(victim);
                    cellOwner[victim] = donor;
                }
            }
        }

        return steps;
    }

    private static List<BoundaryRun> CollectBoundaryRuns(
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> buildingCellSet)
    {
        Dictionary<long, BoundaryRun> byKey = new Dictionary<long, BoundaryRun>();

        foreach (Vector2Int cell in buildingCellSet)
        {
            int owner;
            if (!cellOwner.TryGetValue(cell, out owner)) continue;

            Vector2Int east = cell + Vector2Int.right;

            if (buildingCellSet.Contains(east))
            {
                int eastOwner = cellOwner[east];

                if (eastOwner != owner)
                {
                    AddBoundaryPair(byKey, true, cell.x + 1, owner, eastOwner, cell, east);
                }
            }

            Vector2Int north = cell + Vector2Int.up;

            if (buildingCellSet.Contains(north))
            {
                int northOwner = cellOwner[north];

                if (northOwner != owner)
                {
                    AddBoundaryPair(byKey, false, cell.y + 1, owner, northOwner, cell, north);
                }
            }
        }

        List<BoundaryRun> runs = new List<BoundaryRun>(byKey.Values);

        foreach (BoundaryRun run in runs)
        {
            run.cells.Sort((p, q) => (run.vertical ? p.a.y : p.a.x)
                .CompareTo(run.vertical ? q.a.y : q.a.x));
        }

        runs.Sort(CompareRuns);

        return runs;
    }

    private static void AddBoundaryPair(
        Dictionary<long, BoundaryRun> byKey,
        bool vertical,
        int line,
        int ownerA,
        int ownerB,
        Vector2Int a,
        Vector2Int b)
    {
        long key = ((vertical ? 1L : 0L) << 40) |
                   ((long)line << 24) |
                   ((long)(ownerA & 0xFFF) << 12) |
                   (long)(ownerB & 0xFFF);

        BoundaryRun run;

        if (!byKey.TryGetValue(key, out run))
        {
            run = new BoundaryRun
            {
                vertical = vertical,
                line = line,
                ownerA = ownerA,
                ownerB = ownerB
            };
            byKey[key] = run;
        }

        run.cells.Add(new CellPair { a = a, b = b });
    }

    private static int CompareRuns(BoundaryRun a, BoundaryRun b)
    {
        int va = a.vertical ? 1 : 0;
        int vb = b.vertical ? 1 : 0;

        if (va != vb) return va.CompareTo(vb);
        if (a.line != b.line) return a.line.CompareTo(b.line);
        if (a.ownerA != b.ownerA) return a.ownerA.CompareTo(b.ownerA);
        return a.ownerB.CompareTo(b.ownerB);
    }

    // ============================================================
    //  РЁБРА СТЕН
    // ============================================================

    /// <summary>
    /// Рёбра стен из клеточной модели: между клетками разных владельцев
    /// (перегородки) и по контуру здания. Семантика: AlongX (x, z) — нижняя
    /// граница клетки (x, z); AlongZ (x, z) — левая граница клетки (x, z).
    /// </summary>
    private static HashSet<GridPositioningSystem.WallEdgeKey> DeriveWallEdges(
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> cellOwner,
        bool includeInterior)
    {
        HashSet<GridPositioningSystem.WallEdgeKey> edges =
            new HashSet<GridPositioningSystem.WallEdgeKey>();

        foreach (Vector2Int cell in buildingCellSet)
        {
            int owner = cellOwner[cell];

            Vector2Int south = cell + Vector2Int.down;
            if (IsBoundaryNeighbor(south, buildingCellSet, cellOwner, owner, includeInterior))
            {
                edges.Add(new GridPositioningSystem.WallEdgeKey(
                    cell.x, cell.y, GridPositioningSystem.WallEdgeAxis.AlongX));
            }

            Vector2Int north = cell + Vector2Int.up;
            if (IsBoundaryNeighbor(north, buildingCellSet, cellOwner, owner, includeInterior))
            {
                edges.Add(new GridPositioningSystem.WallEdgeKey(
                    cell.x, cell.y + 1, GridPositioningSystem.WallEdgeAxis.AlongX));
            }

            Vector2Int west = cell + Vector2Int.left;
            if (IsBoundaryNeighbor(west, buildingCellSet, cellOwner, owner, includeInterior))
            {
                edges.Add(new GridPositioningSystem.WallEdgeKey(
                    cell.x, cell.y, GridPositioningSystem.WallEdgeAxis.AlongZ));
            }

            Vector2Int east = cell + Vector2Int.right;
            if (IsBoundaryNeighbor(east, buildingCellSet, cellOwner, owner, includeInterior))
            {
                edges.Add(new GridPositioningSystem.WallEdgeKey(
                    cell.x + 1, cell.y, GridPositioningSystem.WallEdgeAxis.AlongZ));
            }
        }

        return edges;
    }

    private static bool IsBoundaryNeighbor(
        Vector2Int neighbor,
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> cellOwner,
        int owner,
        bool includeInterior)
    {
        if (!buildingCellSet.Contains(neighbor)) return true;
        if (!includeInterior) return false;
        return cellOwner[neighbor] != owner;
    }

    /// <summary>Стабильный порядок рёбер в иерархии: ось, затем координаты.</summary>
    private static int CompareWallEdges(
        GridPositioningSystem.WallEdgeKey a,
        GridPositioningSystem.WallEdgeKey b)
    {
        int axisA = (int)a.axis;
        int axisB = (int)b.axis;

        if (axisA != axisB) return axisA.CompareTo(axisB);
        if (a.z != b.z) return a.z.CompareTo(b.z);
        return a.x.CompareTo(b.x);
    }

    // ============================================================
    //  ВХОД С УЛИЦЫ
    // ============================================================

    /// <summary>
    /// Вход с улицы: 2 клетки на нижней стороне здания (середина / чуть
    /// левее), с отступом от торцов нижнего сегмента комнаты-владельца.
    /// Комната, владеющая клеткой входа, всегда становится залом.
    /// </summary>
    private static Vector2Int? CarveStreetEntrance(
        RoomRect building,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<GridPositioningSystem.WallEdgeKey> wallSet,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        out int openingsTwo,
        out int openingsOne,
        out int flushFallbacks)
    {
        openingsTwo = 0;
        openingsOne = 0;
        flushFallbacks = 0;

        int midCellX = building.x + (building.w - 1) / 2;

        int owner = -1;
        int anchorX = midCellX;

        for (int dx = 0; dx < building.w && owner < 0; dx++)
        {
            int left = midCellX - dx;

            if (left >= building.x &&
                cellOwner.TryGetValue(new Vector2Int(left, building.z), out int leftOwner))
            {
                owner = leftOwner;
                anchorX = left;
                break;
            }

            int right = midCellX + dx;

            if (right < building.x + building.w &&
                cellOwner.TryGetValue(new Vector2Int(right, building.z), out int rightOwner))
            {
                owner = rightOwner;
                anchorX = right;
            }
        }

        if (owner < 0) return null;

        int segStart = anchorX;

        while (segStart > building.x &&
               cellOwner.TryGetValue(new Vector2Int(segStart - 1, building.z), out int leftOwner2) &&
               leftOwner2 == owner)
        {
            segStart--;
        }

        int segEnd = anchorX;

        while (segEnd < building.x + building.w - 1 &&
               cellOwner.TryGetValue(new Vector2Int(segEnd + 1, building.z), out int rightOwner2) &&
               rightOwner2 == owner)
        {
            segEnd++;
        }

        int segLength = segEnd - segStart + 1;

        int lo = segStart + 1;
        int hi = segEnd - 2;

        if (hi >= lo)
        {
            int start = Mathf.Clamp(segStart + (segLength - 1) / 2, lo, hi);

            MoveWallEdgeToDoor(wallSet, doorSet, start, building.z,
                GridPositioningSystem.WallEdgeAxis.AlongX);
            MoveWallEdgeToDoor(wallSet, doorSet, start + 1, building.z,
                GridPositioningSystem.WallEdgeAxis.AlongX);

            openingsTwo++;

            return new Vector2Int(start, building.z);
        }

        int single = segStart + (segLength - 1) / 2;
        bool flush = single == segStart || single == segEnd;

        MoveWallEdgeToDoor(wallSet, doorSet, single, building.z,
            GridPositioningSystem.WallEdgeAxis.AlongX);

        if (flush) flushFallbacks++;
        else openingsOne++;

        return new Vector2Int(single, building.z);
    }

    private static bool AllRoomsConnected(List<HashSet<Vector2Int>> roomCells)
    {
        foreach (HashSet<Vector2Int> cells in roomCells)
        {
            if (cells.Count == 0) return false;
            if (!IsConnected(cells)) return false;
        }

        return true;
    }

    private static bool IsConnected(HashSet<Vector2Int> cells)
    {
        if (cells.Count == 0) return true;

        Vector2Int start = new Vector2Int(int.MaxValue, int.MaxValue);

        foreach (Vector2Int cell in cells)
        {
            if (cell.x < start.x || (cell.x == start.x && cell.y < start.y))
            {
                start = cell;
            }
        }

        HashSet<Vector2Int> visited = new HashSet<Vector2Int> { start };
        Stack<Vector2Int> stack = new Stack<Vector2Int>();
        stack.Push(start);

        while (stack.Count > 0)
        {
            Vector2Int current = stack.Pop();

            Vector2Int[] neighbors =
            {
                current + Vector2Int.right,
                current + Vector2Int.left,
                current + Vector2Int.up,
                current + Vector2Int.down
            };

            foreach (Vector2Int neighbor in neighbors)
            {
                if (cells.Contains(neighbor) && visited.Add(neighbor))
                {
                    stack.Push(neighbor);
                }
            }
        }

        return visited.Count == cells.Count;
    }

    // ============================================================
    //  ДВЕРИ: ОСТОВНОЕ ДЕРЕВО ГРАФА КОМНАТ
    // ============================================================

    private static void BuildRoomDoors(
        List<HashSet<Vector2Int>> roomCells,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> buildingCellSet,
        System.Random rng,
        float extraDoorChance,
        HashSet<GridPositioningSystem.WallEdgeKey> wallSet,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        out int doorsTwo,
        out int doorsOne,
        out int flushFallbacks)
    {
        doorsTwo = 0;
        doorsOne = 0;
        flushFallbacks = 0;

        int roomCount = roomCells.Count;

        Dictionary<long, List<GridPositioningSystem.WallEdgeKey>> sharedByPair =
            new Dictionary<long, List<GridPositioningSystem.WallEdgeKey>>();

        List<List<int>> adjacency = new List<List<int>>(roomCount);

        for (int i = 0; i < roomCount; i++)
        {
            adjacency.Add(new List<int>());
        }

        foreach (Vector2Int cell in buildingCellSet)
        {
            int owner;

            if (!cellOwner.TryGetValue(cell, out owner))
            {
                continue;
            }

            Vector2Int east = cell + Vector2Int.right;

            if (buildingCellSet.Contains(east))
            {
                int eastOwner = cellOwner[east];

                if (eastOwner != owner)
                {
                    AddSharedEdge(sharedByPair, adjacency, owner, eastOwner,
                        new GridPositioningSystem.WallEdgeKey(
                            cell.x + 1, cell.y,
                            GridPositioningSystem.WallEdgeAxis.AlongZ));
                }
            }

            Vector2Int north = cell + Vector2Int.up;

            if (buildingCellSet.Contains(north))
            {
                int northOwner = cellOwner[north];

                if (northOwner != owner)
                {
                    AddSharedEdge(sharedByPair, adjacency, owner, northOwner,
                        new GridPositioningSystem.WallEdgeKey(
                            cell.x, cell.y + 1,
                            GridPositioningSystem.WallEdgeAxis.AlongX));
                }
            }
        }

        bool[] visited = new bool[roomCount];
        HashSet<long> treePairs = new HashSet<long>();
        Queue<int> queue = new Queue<int>();

        queue.Enqueue(0);
        visited[0] = true;

        while (queue.Count > 0)
        {
            int current = queue.Dequeue();

            List<int> neighbors = new List<int>(adjacency[current]);

            for (int i = neighbors.Count - 1; i > 0; i--)
            {
                int swap = rng.Next(i + 1);
                int tmp = neighbors[i];
                neighbors[i] = neighbors[swap];
                neighbors[swap] = tmp;
            }

            foreach (int neighbor in neighbors)
            {
                if (visited[neighbor]) continue;

                visited[neighbor] = true;
                treePairs.Add(PairKey(Mathf.Min(current, neighbor), Mathf.Max(current, neighbor)));
                queue.Enqueue(neighbor);
            }
        }

        CarveDoors(treePairs, sharedByPair, rng, wallSet, doorSet,
            true, out doorsTwo, out doorsOne, out flushFallbacks);

        if (extraDoorChance > 0f)
        {
            List<long> extraPairs = new List<long>();

            for (int i = 0; i < roomCount; i++)
            {
                for (int j = i + 1; j < roomCount; j++)
                {
                    long key = PairKey(i, j);

                    if (treePairs.Contains(key)) continue;
                    if (!sharedByPair.ContainsKey(key)) continue;
                    if (rng.NextDouble() < extraDoorChance) extraPairs.Add(key);
                }
            }

            CarveDoors(extraPairs, sharedByPair, rng, wallSet, doorSet,
                false, out int extraTwo, out int extraOne, out int extraFlush);

            doorsTwo += extraTwo;
            doorsOne += extraOne;
            flushFallbacks += extraFlush;
        }
    }

    private static void AddSharedEdge(
        Dictionary<long, List<GridPositioningSystem.WallEdgeKey>> sharedByPair,
        List<List<int>> adjacency,
        int ownerA,
        int ownerB,
        GridPositioningSystem.WallEdgeKey edge)
    {
        int lo = Mathf.Min(ownerA, ownerB);
        int hi = Mathf.Max(ownerA, ownerB);
        long key = PairKey(lo, hi);

        List<GridPositioningSystem.WallEdgeKey> list;

        if (!sharedByPair.TryGetValue(key, out list))
        {
            list = new List<GridPositioningSystem.WallEdgeKey>();
            sharedByPair[key] = list;
            adjacency[lo].Add(hi);
            adjacency[hi].Add(lo);
        }

        list.Add(edge);
    }

    private static long PairKey(int i, int j)
    {
        return (long)i * 100000L + j;
    }

    private static void CarveDoors(
        IEnumerable<long> pairs,
        Dictionary<long, List<GridPositioningSystem.WallEdgeKey>> sharedByPair,
        System.Random rng,
        HashSet<GridPositioningSystem.WallEdgeKey> wallSet,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        bool allowFlushFallback,
        out int doorsTwo,
        out int doorsOne,
        out int flushFallbacks)
    {
        doorsTwo = 0;
        doorsOne = 0;
        flushFallbacks = 0;

        foreach (long key in pairs)
        {
            List<GridPositioningSystem.WallEdgeKey> shared;

            if (!sharedByPair.TryGetValue(key, out shared)) continue;

            List<List<GridPositioningSystem.WallEdgeKey>> runs = SplitIntoRuns(shared);

            List<List<GridPositioningSystem.WallEdgeKey>> twoCellRuns =
                new List<List<GridPositioningSystem.WallEdgeKey>>();
            List<List<GridPositioningSystem.WallEdgeKey>> oneCellRuns =
                new List<List<GridPositioningSystem.WallEdgeKey>>();
            List<List<GridPositioningSystem.WallEdgeKey>> flushRuns =
                new List<List<GridPositioningSystem.WallEdgeKey>>();

            foreach (List<GridPositioningSystem.WallEdgeKey> run in runs)
            {
                if (run.Count >= 4) twoCellRuns.Add(run);
                else if (run.Count == 3) oneCellRuns.Add(run);
                else flushRuns.Add(run);
            }

            List<GridPositioningSystem.WallEdgeKey> chosen;
            int start;
            int width;

            if (twoCellRuns.Count > 0)
            {
                chosen = twoCellRuns[rng.Next(twoCellRuns.Count)];
                width = 2;
                start = 1 + rng.Next(chosen.Count - 3);
            }
            else if (oneCellRuns.Count > 0)
            {
                chosen = oneCellRuns[rng.Next(oneCellRuns.Count)];
                width = 1;
                start = 1 + rng.Next(chosen.Count - 2);
            }
            else if (flushRuns.Count > 0 && allowFlushFallback)
            {
                chosen = flushRuns[rng.Next(flushRuns.Count)];
                width = 1;
                start = rng.Next(chosen.Count);
                flushFallbacks++;
            }
            else
            {
                continue;
            }

            for (int i = start; i < start + width; i++)
            {
                MoveWallEdgeToDoor(wallSet, doorSet,
                    chosen[i].x, chosen[i].z, chosen[i].axis);
            }

            if (width == 2) doorsTwo++;
            else doorsOne++;
        }
    }

    private static List<List<GridPositioningSystem.WallEdgeKey>> SplitIntoRuns(
        List<GridPositioningSystem.WallEdgeKey> edges)
    {
        Dictionary<long, List<GridPositioningSystem.WallEdgeKey>> byLine =
            new Dictionary<long, List<GridPositioningSystem.WallEdgeKey>>();

        foreach (GridPositioningSystem.WallEdgeKey edge in edges)
        {
            long lineKey = ((long)(int)edge.axis << 32) |
                           (long)(edge.axis == GridPositioningSystem.WallEdgeAxis.AlongX
                               ? edge.z
                               : edge.x);

            List<GridPositioningSystem.WallEdgeKey> list;

            if (!byLine.TryGetValue(lineKey, out list))
            {
                list = new List<GridPositioningSystem.WallEdgeKey>();
                byLine[lineKey] = list;
            }

            list.Add(edge);
        }

        List<List<GridPositioningSystem.WallEdgeKey>> runs =
            new List<List<GridPositioningSystem.WallEdgeKey>>();

        foreach (KeyValuePair<long, List<GridPositioningSystem.WallEdgeKey>> kv in byLine)
        {
            List<GridPositioningSystem.WallEdgeKey> line = kv.Value;
            bool alongX = line[0].axis == GridPositioningSystem.WallEdgeAxis.AlongX;

            line.Sort((a, b) => (alongX ? a.x : a.z).CompareTo(alongX ? b.x : b.z));

            List<GridPositioningSystem.WallEdgeKey> current =
                new List<GridPositioningSystem.WallEdgeKey> { line[0] };

            for (int i = 1; i < line.Count; i++)
            {
                int prevCoord = alongX ? line[i - 1].x : line[i - 1].z;
                int coord = alongX ? line[i].x : line[i].z;

                if (coord == prevCoord + 1)
                {
                    current.Add(line[i]);
                }
                else
                {
                    runs.Add(current);
                    current = new List<GridPositioningSystem.WallEdgeKey> { line[i] };
                }
            }

            runs.Add(current);
        }

        return runs;
    }

    private static void MoveWallEdgeToDoor(
        HashSet<GridPositioningSystem.WallEdgeKey> wallSet,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        int a, int b,
        GridPositioningSystem.WallEdgeAxis axis)
    {
        GridPositioningSystem.WallEdgeKey edge =
            new GridPositioningSystem.WallEdgeKey(a, b, axis);

        if (wallSet.Remove(edge))
        {
            doorSet.Add(edge);
        }
    }

    // ============================================================
    //  ДВЕРИ: ГРУППИРОВКА ПРОЁМОВ И ПОСТАНОВКА СТВОРОК
    // ============================================================

    private struct DoorSpan
    {
        public int x;
        public int z;
        public GridPositioningSystem.WallEdgeAxis axis;
        public int width;
    }

    private static List<DoorSpan> GroupDoorSpans(
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet)
    {
        List<DoorSpan> spans = new List<DoorSpan>();

        Dictionary<int, List<int>> alongXByLine = new Dictionary<int, List<int>>();
        Dictionary<int, List<int>> alongZByLine = new Dictionary<int, List<int>>();

        foreach (GridPositioningSystem.WallEdgeKey edge in doorSet)
        {
            if (edge.axis == GridPositioningSystem.WallEdgeAxis.AlongX)
            {
                if (!alongXByLine.TryGetValue(edge.z, out List<int> cells))
                {
                    cells = new List<int>();
                    alongXByLine[edge.z] = cells;
                }

                cells.Add(edge.x);
            }
            else
            {
                if (!alongZByLine.TryGetValue(edge.x, out List<int> cells))
                {
                    cells = new List<int>();
                    alongZByLine[edge.x] = cells;
                }

                cells.Add(edge.z);
            }
        }

        CollectSpans(alongXByLine, GridPositioningSystem.WallEdgeAxis.AlongX, spans);
        CollectSpans(alongZByLine, GridPositioningSystem.WallEdgeAxis.AlongZ, spans);

        return spans;
    }

    private static void CollectSpans(
        Dictionary<int, List<int>> lineCells,
        GridPositioningSystem.WallEdgeAxis axis,
        List<DoorSpan> spans)
    {
        foreach (KeyValuePair<int, List<int>> kv in lineCells)
        {
            List<int> cells = kv.Value;
            cells.Sort();

            int runStart = cells[0];
            int runLength = 1;

            for (int i = 1; i < cells.Count; i++)
            {
                if (cells[i] == cells[i - 1] + 1)
                {
                    runLength++;
                    continue;
                }

                AddDoorSpan(spans, axis, kv.Key, runStart, runLength);

                runStart = cells[i];
                runLength = 1;
            }

            AddDoorSpan(spans, axis, kv.Key, runStart, runLength);
        }
    }

    private static void AddDoorSpan(
        List<DoorSpan> spans,
        GridPositioningSystem.WallEdgeAxis axis,
        int line, int start, int length)
    {
        DoorSpan span = new DoorSpan();

        if (axis == GridPositioningSystem.WallEdgeAxis.AlongX)
        {
            span.x = start;
            span.z = line;
        }
        else
        {
            span.x = line;
            span.z = start;
        }

        span.axis = axis;
        span.width = length;
        spans.Add(span);
    }

    /// <summary>
    /// Ставит створку в каждый проём: петля — в начальный угол проёма,
    /// закрытая створка ложится вдоль проёма; уличная (при streetDoorAlwaysOpen)
    /// распахивается наружу на 180° и прижимается к фасаду. rng не тратится.
    /// </summary>
    private static int PlaceDoors(
        BspSettings s,
        GridPositioningSystem grid,
        Transform root,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        RoomRect building,
        Vector2Int? entranceCell,
        IBspFactory factory,
        out bool streetDoorOpen)
    {
        streetDoorOpen = false;

        if (s.doorPrefab == null) return 0;

        GameObject doorsRoot = factory.CreateChild("BSP Doors", root);
        float halfCell = grid.GetCellSize() * 0.5f;
        float wallHalfThickness = ComputeWallHalfThickness(s.wallPrefab);

        int placed = 0;

        foreach (DoorSpan span in GroupDoorSpans(doorSet))
        {
            GameObject instance = factory.Instantiate(s.doorPrefab, doorsRoot.transform, "BSP door");

            bool alongX = span.axis == GridPositioningSystem.WallEdgeAxis.AlongX;

            bool isStreet = entranceCell.HasValue && alongX &&
                            span.z == building.z &&
                            entranceCell.Value.x >= span.x &&
                            entranceCell.Value.x < span.x + span.width;

            bool parkedOpen = isStreet && s.streetDoorAlwaysOpen;

            Vector3 mid = grid.GetWallEdgeMidpoint(
                new GridPositioningSystem.WallEdgeKey(span.x, span.z, span.axis));

            Vector3 hinge = alongX
                ? new Vector3(mid.x - halfCell, mid.y, mid.z)
                : new Vector3(mid.x, mid.y, mid.z - halfCell);

            instance.transform.SetPositionAndRotation(
                new Vector3(hinge.x, instance.transform.position.y, hinge.z),
                Quaternion.identity);
            LeafFrame leaf = DetectLeafFrame(instance);

            float yaw = ComputeDoorYaw(s, alongX, leaf);

            Vector3 pivot = leaf.pivotCentered
                ? new Vector3(
                    alongX ? hinge.x + span.width * halfCell : mid.x,
                    instance.transform.position.y,
                    alongX ? mid.z : hinge.z + span.width * halfCell)
                : new Vector3(hinge.x, instance.transform.position.y, hinge.z);

            instance.transform.SetPositionAndRotation(
                pivot, Quaternion.Euler(0f, yaw, 0f));

            if (parkedOpen)
            {
                Bounds closedBounds = ComputeLeafBounds(instance);
                float innerOffset = closedBounds.min.z - pivot.z;
                float streetFaceZ = mid.z - wallHalfThickness;

                instance.transform.SetPositionAndRotation(
                    new Vector3(pivot.x, pivot.y, streetFaceZ + innerOffset - 0.02f),
                    Quaternion.Euler(0f, yaw + 180f, 0f));

                streetDoorOpen = true;
            }

            ConfigureDoorState(instance, parkedOpen, factory);

            placed++;
        }

        return placed;
    }

    /// <summary>
    /// Начальное состояние створки: межкомнатная закрыта (+ CustomerDoorOpener),
    /// уличная распахнутая — статика (PhysicalDoor/HingeJoint/Rigidbody/opener сняты).
    /// </summary>
    private static void ConfigureDoorState(GameObject leaf, bool parkedOpen, IBspFactory factory)
    {
        CustomerDoorOpener opener = leaf.GetComponent<CustomerDoorOpener>();

        if (parkedOpen)
        {
            if (opener != null)
            {
                factory.DestroyComponent(opener);
            }

            PhysicalDoor physical = leaf.GetComponent<PhysicalDoor>();

            if (physical != null)
            {
                factory.DestroyComponent(physical);
            }

            HingeJoint joint = leaf.GetComponent<HingeJoint>();

            if (joint != null)
            {
                factory.DestroyComponent(joint);
            }

            Rigidbody body = leaf.GetComponent<Rigidbody>();

            if (body != null)
            {
                factory.DestroyComponent(body);
            }

            return;
        }

        if (opener == null && leaf.GetComponent<PhysicalDoor>() != null)
        {
            factory.AddDoorOpener(leaf);
        }
    }

    private static float ComputeWallHalfThickness(GameObject wallPrefab)
    {
        WallPiece piece = wallPrefab.GetComponent<WallPiece>();

        if (piece != null && WallPiece.TryGetGeometryBounds(piece, out Bounds bounds))
        {
            return Mathf.Max(0.02f, Mathf.Min(bounds.size.x, bounds.size.z) * 0.5f);
        }

        return 0.1f;
    }

    private static Bounds ComputeLeafBounds(GameObject leaf)
    {
        Bounds bounds = new Bounds(leaf.transform.position, Vector3.zero);
        bool any = false;

        Renderer[] renderers = leaf.GetComponentsInChildren<Renderer>();

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;

            if (!any)
            {
                bounds = renderer.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        Collider[] colliders = leaf.GetComponentsInChildren<Collider>();

        foreach (Collider collider in colliders)
        {
            if (collider == null) continue;

            if (!any)
            {
                bounds = collider.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(collider.bounds);
            }
        }

        return bounds;
    }

    /// <summary>Фактическое направление полотна в префабе (identity-поза).</summary>
    private struct LeafFrame
    {
        public bool valid;
        public bool alongX;
        public bool pivotCentered;
        public float dirSign;
    }

    private static LeafFrame DetectLeafFrame(GameObject leaf)
    {
        LeafFrame frame;
        frame.valid = false;
        frame.alongX = false;
        frame.pivotCentered = false;
        frame.dirSign = 1f;

        Bounds bounds = ComputeLeafBounds(leaf);

        if (bounds.size.magnitude <= 0.001f)
        {
            return frame;
        }

        frame.valid = true;
        frame.alongX = bounds.size.x >= bounds.size.z;

        Vector3 localCenter = leaf.transform.InverseTransformPoint(bounds.center);
        float offset = frame.alongX ? localCenter.x : localCenter.z;
        frame.dirSign = offset >= 0f ? 1f : -1f;

        float offsetAbs = Mathf.Abs(offset);
        float halfLength = frame.alongX ? bounds.size.x * 0.5f : bounds.size.z * 0.5f;
        frame.pivotCentered = offsetAbs < halfLength * 0.25f;

        return frame;
    }

    private static float ComputeDoorYaw(BspSettings s, bool alongX, LeafFrame leaf)
    {
        float nativeYaw;

        if (leaf.valid)
        {
            nativeYaw = leaf.alongX
                ? (leaf.dirSign > 0f ? 90f : 270f)
                : (leaf.dirSign > 0f ? 0f : 180f);
        }
        else
        {
            nativeYaw = s.doorLeafAxis == BspDoorLeafAxis.PlusX ? 90f : 0f;
        }

        float targetYaw = alongX ? 90f : 0f;

        return Mathf.Repeat(targetYaw - nativeYaw, 360f);
    }

    // ============================================================
    //  ПОСТАНОВКА СТЕН
    // ============================================================

    private static void PlaceWallOnEdge(
        GridPositioningSystem grid,
        GameObject wallInstance,
        GridPositioningSystem.WallEdgeKey edge)
    {
        bool edgeAlongX = edge.axis == GridPositioningSystem.WallEdgeAxis.AlongX;
        Vector3 midpoint = grid.GetWallEdgeMidpoint(edge);
        Transform t = wallInstance.transform;

        Quaternion alignedRotation =
            Quaternion.Euler(0f, ComputeEdgeAlignedYaw(t, edgeAlongX), 0f);

        WallPiece piece = wallInstance.GetComponent<WallPiece>();
        Vector3 center;

        if (piece != null && WallPiece.TryGetGeometryCenter(piece, out center))
        {
            Vector3 localOffset = Quaternion.Inverse(t.rotation) * (center - t.position);
            Vector3 worldOffset = alignedRotation * localOffset;

            t.SetPositionAndRotation(
                new Vector3(midpoint.x - worldOffset.x, t.position.y, midpoint.z - worldOffset.z),
                alignedRotation);
        }
        else
        {
            t.SetPositionAndRotation(
                new Vector3(midpoint.x, t.position.y, midpoint.z),
                alignedRotation);
        }
    }

    private static float ComputeEdgeAlignedYaw(Component wall, bool edgeAlongX)
    {
        float currentYaw = NormalizeAngleTo360(wall.transform.rotation.eulerAngles.y);
        int quarter = Mathf.RoundToInt(currentYaw / 90f);
        float snappedYaw = NormalizeAngleTo360(quarter * 90f);

        bool longAxisIsWorldX = WallRunsAlongX(wall);

        return (longAxisIsWorldX == edgeAlongX)
            ? snappedYaw
            : NormalizeAngleTo360(snappedYaw + 90f);
    }

    private static bool WallRunsAlongX(Component wall)
    {
        if (!WallPiece.TryGetGeometryBounds(wall, out Bounds bounds))
        {
            return true;
        }

        float currentYaw = NormalizeAngleTo360(wall.transform.rotation.eulerAngles.y);
        int quarter = Mathf.RoundToInt(currentYaw / 90f) % 2;

        return (quarter == 0)
            ? bounds.size.x >= bounds.size.z
            : bounds.size.z >= bounds.size.x;
    }

    private static float NormalizeAngleTo360(float angle)
    {
        return ((angle % 360f) + 360f) % 360f;
    }

    /// <summary>Рёбра, занятые стенами, уже стоящими в сцене (кроме снесённого корня).</summary>
    private static HashSet<GridPositioningSystem.WallEdgeKey> CollectExistingWallEdges(
        GridPositioningSystem grid)
    {
        HashSet<GridPositioningSystem.WallEdgeKey> edges =
            new HashSet<GridPositioningSystem.WallEdgeKey>();

        WallPiece[] walls = Object.FindObjectsByType<WallPiece>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        foreach (WallPiece wp in walls)
        {
            if (wp == null) continue;

            edges.Add(DeriveWallEdgeLocal(grid, wp));
        }

        return edges;
    }

    private static GridPositioningSystem.WallEdgeKey DeriveWallEdgeLocal(
        GridPositioningSystem grid, Component wall)
    {
        Vector3 probe = wall.transform.position;

        if (WallPiece.TryGetGeometryCenter(wall, out Vector3 center))
        {
            probe = center;
        }

        float size = grid.GetCellSize();
        Vector3 origin = grid.GetGridOrigin();
        Vector2Int bounds = grid.GetGridBounds();

        if (WallRunsAlongX(wall))
        {
            int lineZ = Mathf.Clamp(Mathf.RoundToInt((probe.z - origin.z) / size), 0, bounds.y);
            int cellX = Mathf.Clamp(Mathf.FloorToInt((probe.x - origin.x) / size), 0, bounds.x - 1);
            return new GridPositioningSystem.WallEdgeKey(cellX, lineZ, GridPositioningSystem.WallEdgeAxis.AlongX);
        }

        int lineX = Mathf.Clamp(Mathf.RoundToInt((probe.x - origin.x) / size), 0, bounds.x);
        int cellZ = Mathf.Clamp(Mathf.FloorToInt((probe.z - origin.z) / size), 0, bounds.y - 1);
        return new GridPositioningSystem.WallEdgeKey(lineX, cellZ, GridPositioningSystem.WallEdgeAxis.AlongZ);
    }

    // ============================================================
    //  КОМНАТА-КУХНЯ + СТАНЦИИ И СТОЛЫ
    // ============================================================

    private enum RoomSide
    {
        North = 0,
        South = 1,
        West = 2,
        East = 3
    }

    private struct SideCell
    {
        public Vector2Int cell;
        public RoomSide side;
    }

    private static void PlaceFurniture(
        BspSettings s,
        GridPositioningSystem grid,
        Transform root,
        List<HashSet<Vector2Int>> roomCells,
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        Vector2Int? entranceCell,
        System.Random rng,
        IBspFactory factory,
        out int kitchenIndex,
        out int entranceRoomIndex,
        out int stationsPlaced,
        out int stationsMissing,
        out int tablesPlaced,
        out int tablesMissing)
    {
        kitchenIndex = -1;
        entranceRoomIndex = -1;
        stationsPlaced = 0;
        stationsMissing = 0;
        tablesPlaced = 0;
        tablesMissing = 0;

        HashSet<Vector2Int> kitchenCells = buildingCellSet;
        List<HashSet<Vector2Int>> diningCells = new List<HashSet<Vector2Int>>();

        if (s.buildInteriorWalls && roomCells.Count > 0)
        {
            if (entranceCell.HasValue &&
                cellOwner.TryGetValue(entranceCell.Value, out int entranceOwner))
            {
                entranceRoomIndex = entranceOwner;
            }

            kitchenIndex = ChooseKitchenIndex(s, roomCells, rng, entranceRoomIndex);
            kitchenCells = roomCells[kitchenIndex];

            for (int i = 0; i < roomCells.Count; i++)
            {
                if (i != kitchenIndex)
                {
                    diningCells.Add(roomCells[i]);
                }
            }
        }

        HashSet<Vector2Int> taken = CollectBlockedCells(grid, doorSet, s.keepDoorCellsFree);

        if (HasPendingEntries(s.stationEntries))
        {
            GameObject stationsRoot = factory.CreateChild("BSP Stations", root);

            stationsPlaced = PlaceStationsInKitchen(
                s, grid, kitchenCells, buildingCellSet, cellOwner, taken,
                stationsRoot.transform, rng, factory, out stationsMissing);
        }

        if (HasPendingEntries(s.tableEntries))
        {
            GameObject tablesRoot = factory.CreateChild("BSP Tables", root);

            tablesPlaced = PlaceTablesInDiningRooms(
                s, grid, diningCells, taken, tablesRoot.transform, rng, factory, out tablesMissing);
        }
    }

    private static int ChooseKitchenIndex(
        BspSettings s,
        List<HashSet<Vector2Int>> roomCells,
        System.Random rng,
        int excludeIndex)
    {
        List<int> candidates = new List<int>();

        for (int i = 0; i < roomCells.Count; i++)
        {
            if (i != excludeIndex)
            {
                candidates.Add(i);
            }
        }

        if (candidates.Count == 0) return 0;

        if (s.kitchenMode == BspKitchenPickMode.FirstRoom) return candidates[0];
        if (s.kitchenMode == BspKitchenPickMode.RandomRoom) return candidates[rng.Next(candidates.Count)];

        int best = candidates[0];

        for (int c = 1; c < candidates.Count; c++)
        {
            int i = candidates[c];

            if (roomCells[i].Count > roomCells[best].Count)
            {
                best = i;
            }
        }

        return best;
    }

    private static HashSet<Vector2Int> CollectBlockedCells(
        GridPositioningSystem grid,
        HashSet<GridPositioningSystem.WallEdgeKey> doorSet,
        bool reserveDoorCells)
    {
        HashSet<Vector2Int> blocked = new HashSet<Vector2Int>();

        if (reserveDoorCells)
        {
            foreach (GridPositioningSystem.WallEdgeKey edge in doorSet)
            {
                if (edge.axis == GridPositioningSystem.WallEdgeAxis.AlongX)
                {
                    blocked.Add(new Vector2Int(edge.x, edge.z - 1));
                    blocked.Add(new Vector2Int(edge.x, edge.z));
                }
                else
                {
                    blocked.Add(new Vector2Int(edge.x - 1, edge.z));
                    blocked.Add(new Vector2Int(edge.x, edge.z));
                }
            }
        }

        BaseCounter[] existing = Object.FindObjectsByType<BaseCounter>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        foreach (BaseCounter counter in existing)
        {
            if (counter == null || WallPiece.IsWall(counter)) continue;

            blocked.Add(grid.GetGridPosition(counter.transform.position));
        }

        return blocked;
    }

    private static List<SideCell> BuildWallAdjacentCandidates(
        HashSet<Vector2Int> roomCellSet,
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> cellOwner,
        System.Random rng,
        HashSet<Vector2Int> taken)
    {
        List<SideCell> result = new List<SideCell>();

        if (roomCellSet == null || roomCellSet.Count == 0) return result;

        int owner = -1;

        foreach (Vector2Int probe in roomCellSet)
        {
            owner = cellOwner[probe];
            break;
        }

        List<RoomSide> sides = new List<RoomSide>
            { RoomSide.North, RoomSide.South, RoomSide.West, RoomSide.East };

        Shuffle(sides, rng);

        List<Vector2Int> sortedCells = new List<Vector2Int>(roomCellSet);
        sortedCells.Sort((a, b) => a.x != b.x
            ? a.x.CompareTo(b.x)
            : a.y.CompareTo(b.y));

        foreach (Vector2Int cell in sortedCells)
        {
            if (taken.Contains(cell)) continue;

            foreach (RoomSide side in sides)
            {
                Vector2Int neighbor = SideNeighbor(cell, side);

                bool isWall = !buildingCellSet.Contains(neighbor) ||
                              cellOwner[neighbor] != owner;

                if (isWall)
                {
                    result.Add(new SideCell { cell = cell, side = side });
                    break;
                }
            }
        }

        return result;
    }

    private static Vector2Int SideNeighbor(Vector2Int cell, RoomSide side)
    {
        if (side == RoomSide.North) return cell + Vector2Int.up;
        if (side == RoomSide.South) return cell + Vector2Int.down;
        if (side == RoomSide.West) return cell + Vector2Int.left;
        return cell + Vector2Int.right;
    }

    private static List<Vector2Int> CollectInteriorCells(HashSet<Vector2Int> roomCellSet)
    {
        List<Vector2Int> cells = new List<Vector2Int>(roomCellSet);
        cells.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        return cells;
    }

    private static void Shuffle<T>(List<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int swap = rng.Next(i + 1);
            T tmp = list[i];
            list[i] = list[swap];
            list[swap] = tmp;
        }
    }

    private static float ComputeStationYaw(BspSettings s, RoomSide side)
    {
        float facingYaw;

        if (side == RoomSide.North)
        {
            facingYaw = 180f;
        }
        else if (side == RoomSide.South)
        {
            facingYaw = 0f;
        }
        else if (side == RoomSide.West)
        {
            facingYaw = 90f;
        }
        else
        {
            facingYaw = 270f;
        }

        return NormalizeAngleTo360(facingYaw - FrontOffset(s.stationFront));
    }

    private static float FrontOffset(BspPrefabFront front)
    {
        if (front == BspPrefabFront.PlusX) return 90f;
        if (front == BspPrefabFront.MinusZ) return 180f;
        if (front == BspPrefabFront.MinusX) return 270f;
        return 0f;
    }

    private static int PlaceStationsInKitchen(
        BspSettings s,
        GridPositioningSystem grid,
        HashSet<Vector2Int> kitchenCells,
        HashSet<Vector2Int> buildingCellSet,
        Dictionary<Vector2Int, int> cellOwner,
        HashSet<Vector2Int> taken,
        Transform parent,
        System.Random rng,
        IBspFactory factory,
        out int missing)
    {
        missing = 0;

        List<BspFurnitureEntry> pending = new List<BspFurnitureEntry>();

        foreach (BspFurnitureEntry entry in s.stationEntries)
        {
            if (entry != null && entry.prefab != null && entry.count > 0)
            {
                pending.Add(entry);
            }
        }

        if (pending.Count == 0 || kitchenCells.Count == 0) return 0;

        int wanted = 0;
        int placed = 0;

        List<SideCell> wallCandidates = s.stationsAlongWalls
            ? BuildWallAdjacentCandidates(kitchenCells, buildingCellSet, cellOwner, rng, taken)
            : new List<SideCell>();

        List<Vector2Int> freeCells = CollectInteriorCells(kitchenCells);
        freeCells.RemoveAll(cell => taken.Contains(cell));
        Shuffle(freeCells, rng);

        int wallCursor = 0;
        int freeCursor = 0;

        foreach (BspFurnitureEntry entry in pending)
        {
            wanted += entry.count;

            for (int i = 0; i < entry.count; i++)
            {
                while (wallCursor < wallCandidates.Count &&
                       taken.Contains(wallCandidates[wallCursor].cell))
                {
                    wallCursor++;
                }

                if (wallCursor < wallCandidates.Count)
                {
                    SideCell candidate = wallCandidates[wallCursor];
                    wallCursor++;

                    PlaceOneStation(grid, entry.prefab, parent, factory,
                        candidate.cell, ComputeStationYaw(s, candidate.side));

                    taken.Add(candidate.cell);
                    placed++;
                    continue;
                }

                while (freeCursor < freeCells.Count && taken.Contains(freeCells[freeCursor]))
                {
                    freeCursor++;
                }

                if (freeCursor >= freeCells.Count) break;

                Vector2Int cell = freeCells[freeCursor];
                freeCursor++;

                PlaceOneStation(grid, entry.prefab, parent, factory, cell, rng.Next(4) * 90f);

                taken.Add(cell);
                placed++;
            }
        }

        missing = wanted - placed;
        return placed;
    }

    private static void PlaceOneStation(
        GridPositioningSystem grid,
        GameObject prefab,
        Transform parent,
        IBspFactory factory,
        Vector2Int cell,
        float yaw)
    {
        GameObject instance = factory.Instantiate(prefab, parent, "BSP station");

        Vector3 center = grid.GetWorldPosition(cell);
        instance.transform.SetPositionAndRotation(
            new Vector3(center.x, instance.transform.position.y, center.z),
            Quaternion.Euler(0f, yaw, 0f));
    }

    private static int PlaceTablesInDiningRooms(
        BspSettings s,
        GridPositioningSystem grid,
        List<HashSet<Vector2Int>> diningRooms,
        HashSet<Vector2Int> taken,
        Transform parent,
        System.Random rng,
        IBspFactory factory,
        out int missing)
    {
        missing = 0;

        List<BspFurnitureEntry> pending = new List<BspFurnitureEntry>();

        foreach (BspFurnitureEntry entry in s.tableEntries)
        {
            if (entry != null && entry.prefab != null && entry.count > 0)
            {
                pending.Add(entry);
            }
        }

        if (pending.Count == 0 || diningRooms.Count == 0) return 0;

        List<Vector2Int> freestandingAll = new List<Vector2Int>();
        List<Vector2Int> restAll = new List<Vector2Int>();

        foreach (HashSet<Vector2Int> roomCellSet in diningRooms)
        {
            List<Vector2Int> roomCells = CollectInteriorCells(roomCellSet);
            roomCells.RemoveAll(cell => taken.Contains(cell));

            freestandingAll.AddRange(roomCells.FindAll(
                cell => HasFreeNeighbors(cell, roomCellSet, taken)));
            restAll.AddRange(roomCells.FindAll(
                cell => !HasFreeNeighbors(cell, roomCellSet, taken)));
        }

        Shuffle(freestandingAll, rng);
        Shuffle(restAll, rng);

        List<Vector2Int> queue = new List<Vector2Int>();
        queue.AddRange(freestandingAll);
        queue.AddRange(restAll);

        int wanted = 0;
        int placed = 0;
        int cursor = 0;

        foreach (BspFurnitureEntry entry in pending)
        {
            wanted += entry.count;

            for (int i = 0; i < entry.count; i++)
            {
                while (cursor < queue.Count && taken.Contains(queue[cursor]))
                {
                    cursor++;
                }

                if (cursor >= queue.Count) break;

                Vector2Int cell = queue[cursor];
                cursor++;

                GameObject instance = factory.Instantiate(entry.prefab, parent, "BSP table");

                Vector3 center = grid.GetWorldPosition(cell);
                instance.transform.position = new Vector3(
                    center.x, instance.transform.position.y, center.z);

                taken.Add(cell);
                placed++;
            }
        }

        missing = wanted - placed;
        return placed;
    }

    private static bool HasFreeNeighbors(
        Vector2Int cell, HashSet<Vector2Int> roomCellSet, HashSet<Vector2Int> taken)
    {
        Vector2Int[] neighbors =
        {
            cell + Vector2Int.right,
            cell + Vector2Int.left,
            cell + Vector2Int.up,
            cell + Vector2Int.down
        };

        foreach (Vector2Int neighbor in neighbors)
        {
            if (!roomCellSet.Contains(neighbor)) return false;
            if (taken.Contains(neighbor)) return false;
        }

        return true;
    }

    private static bool HasPendingEntries(List<BspFurnitureEntry> entries)
    {
        foreach (BspFurnitureEntry entry in entries)
        {
            if (entry != null && entry.prefab != null && entry.count > 0) return true;
        }

        return false;
    }
}
