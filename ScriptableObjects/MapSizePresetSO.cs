using System.Collections.Generic;
using UnityEngine;

// ============================================================================
// ★ Шаг 5 (размеры карт): ПРЕСЕТ РАЗМЕРА КАРТЫ — ScriptableObject.
//
// Создание ассета: Project → Create → Witch Shop → Map Size Preset.
// Для каждого размера (Маленькая / Средняя / Большая) создаётся свой ассет.
// Панель выбора размера в главном меню («Новая игра») строится из списка
// этих пресетов, а RuntimeMapGenerator в GameScene собирает BspSettings
// из выбранного пресета + сида.
//
// ЧТО ЗДЕСЬ НАСТРАИВАЕТСЯ:
// - идентификация: presetId (пишется в сейв, должен быть УНИКАЛЬНЫМ и не
//   меняться после того, как игроки начали копить сохранения), название и
//   описание для карточки в меню;
// - габариты здания в клетках сетки и смещение от угла — ТЫ задаёшь границы
//   сам под свою сетку (подсказка валидности — в окне Building Generator:
//   там видны границы активной сетки);
// - все BSP-параметры окна (мин./макс. комната, ранний стоп, ломаные стены,
//   срез углов, шанс доп. проёма) — по умолчанию повторяют окно;
// - мебель: список «префаб станции + сколько» для кухни и «префаб стола +
//   сколько» для залов — масштабируется под размер карты;
// - сид: случайный каждый забег или фиксированный (для отладки);
// - префабы стены/двери можно переопределить ПРЕСЕТОМ (например, другая
//   фактура стен у большой карты) — если пусто, берутся дефолты из
//   RuntimeMapGenerator (обычно те же, что в окне генератора).
//
// ТРЕБОВАНИЯ К ПРЕФАБАМ — те же, что у editor-окна:
// - префаб стены: WallPiece на КОРНЕ;
// - префаб станции: BaseCounter на корне;
// - префаб стола: DiningTable на корне.
// ============================================================================

[CreateAssetMenu(fileName = "MapSize_New", menuName = "Witch Shop/Map Size Preset")]
public class MapSizePresetSO : ScriptableObject
{
    [Header("Идентификация")]
    [Tooltip("Стабильный идентификатор пресета — пишется в сохранение (mapSizeId) и по нему «Продолжить» находит пресет. Не меняй после релиза! Должен быть уникальным: small / medium / large...")]
    public string presetId = "medium";

    [Tooltip("Название на карточке выбора: «Маленькая», «Средняя», «Большая»...")]
    public string displayName = "Средняя";

    [Tooltip("Описание на карточке: «4 станции, 3 стола — быстрый забег на 8×6 клеток».")]
    [TextArea(2, 4)]
    public string description = "";

    [Tooltip("Иконка размера для карточки (опционально — без иконки карточка текстовая).")]
    public Sprite icon;

    [Header("Габариты здания (в клетках сетки)")]
    [Tooltip("Размер здания X × Z в клетках. Валидность видна в окне Building Generator: оно показывает границы активной сетки.")]
    public Vector2Int buildingCells = new Vector2Int(12, 9);

    [Tooltip("Смещение здания от угла сетки (в клетках). Обычно (0,0) — с юго-западного угла.")]
    public Vector2Int buildingOffset = Vector2Int.zero;

    [Header("BSP-настройки (как в окне генератора)")]
    [Tooltip("Минимальная сторона комнаты в клетках.")]
    public int minRoomCells = 3;

    [Tooltip("Максимальная сторона комнаты в клетках (ранний стоп может оставить и меньше).")]
    public int maxRoomCells = 6;

    [Range(0f, 1f)] public float earlyStopChance = 0.1f;

    [Tooltip("Внутренние перегородки. Выключено — один большой зал без комнат.")]
    public bool buildInteriorWalls = true;

    [Range(0f, 1f)] public float extraDoorChance = 0.25f;

    public bool streetEntrance = true;

    [Header("Форма стен (v1.7)")]
    public bool jaggedWalls = true;
    [Range(0.05f, 1f)] public float jaggedStrength = 0.4f;
    public bool cutCorners = false;

    [Header("Сид")]
    [Tooltip("true — каждый забег новый случайный сид (карта каждый раз другая).\nfalse — фиксированный сид ниже (одна и та же карта, удобно для отладки).")]
    public bool randomSeedEachRun = true;

    [Tooltip("Фиксированный сид (используется при randomSeedEachRun = false и как сид по умолчанию).")]
    public int fixedSeed = 12345;

    [Header("Мебель: кухня (станции)")]
    [Tooltip("Как выбирается комната-кухня: самая большая / случайная / первая (зал у входа никогда не кухня).")]
    public BspKitchenPickMode kitchenMode = BspKitchenPickMode.LargestRoom;

    [Tooltip("«Лицо» префаба станции: куда смотрит фронт при yaw 0.")]
    public BspPrefabFront stationFront = BspPrefabFront.PlusZ;

    public bool stationsAlongWalls = true;
    public bool keepDoorCellsFree = true;

    [Tooltip("Станции кухни: префаб (BaseCounter на корне) + сколько штук.")]
    public List<BspFurnitureEntry> stationEntries = new List<BspFurnitureEntry>();

    [Header("Мебель: залы (столы)")]
    [Tooltip("Столы для залов (всё здание, кроме кухни): префаб (DiningTable на корне) + сколько штук.")]
    public List<BspFurnitureEntry> tableEntries = new List<BspFurnitureEntry>();

    [Header("Переопределение префабов (опционально)")]
    [Tooltip("Префаб стены ДЛЯ ЭТОГО пресета (WallPiece на корне). Пусто — дефолт из RuntimeMapGenerator.")]
    public GameObject wallPrefabOverride;

    [Tooltip("Префаб створки двери ДЛЯ ЭТОГО пресета (PhysicalDoor на корне). Пусто — дефолт из RuntimeMapGenerator.")]
    public GameObject doorPrefabOverride;

    /// <summary>Нормализованный id для сейва: пустой presetId → имя ассета.</summary>
    public string GetPresetId()
    {
        return !string.IsNullOrEmpty(presetId) ? presetId : name;
    }

    /// <summary>Короткая сводка для карточки меню: «12×9 клеток · 5 станций · 4 стола».</summary>
    public string GetStatsLine()
    {
        int stations = 0;
        if (stationEntries != null)
        {
            foreach (BspFurnitureEntry entry in stationEntries)
            {
                if (entry != null && entry.prefab != null) stations += Mathf.Max(0, entry.count);
            }
        }

        int tables = 0;
        if (tableEntries != null)
        {
            foreach (BspFurnitureEntry entry in tableEntries)
            {
                if (entry != null && entry.prefab != null) tables += Mathf.Max(0, entry.count);
            }
        }

        return buildingCells.x + "×" + buildingCells.y + " клеток · станций: " + stations +
               " · столов: " + tables;
    }
}
