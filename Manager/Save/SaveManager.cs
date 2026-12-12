using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Persistent-менеджер сохранений. Единственный, кто имеет право читать/писать
/// сохранение игры. Все остальные системы ходят к нему с запросами: "дай текущее
/// сохранение", "сохрани вот это состояние", "есть ли сохранение вообще".
///
/// Persistent: создаётся в BootScene через BootStrapper, DontDestroyOnLoad.
///
/// Формат хранения: JSON в PlayerPrefs. Это простейший способ, который переживает
/// перезапуск Unity-приложения. Если в будущем понадобится несколько слотов сохранений
/// или большие объёмы данных — стоит перейти на файлы в Application.persistentDataPath.
/// Сейчас же PlayerPrefs достаточно, и API у него простой.
///
/// ★ Шаг 5 (размеры карт): схема 2. В GameSaveData добавлены mapSizeId + mapSeed —
/// по ним RuntimeMapGenerator при «Продолжить» восстанавливает ТО ЖЕ здание,
/// что было в сохранённом забеге. Сохранения схемы 1 (до системы размеров карт)
/// НЕЗАГОВОРИМО несовместимы: в них нет карты, а генерация теперь заменяет
/// авторскую расстановку сцены — LoadSaveFromDisk отбраковывает их с пояснением,
/// и «Продолжить» просто недоступно, пока игрок не начнёт новую игру.
/// </summary>
public class SaveManager : MonoBehaviour
{
    public static SaveManager Instance { get; private set; }

    private const string SaveKey = "kitchen_game_save_v1";

    /// <summary>
    /// Актуальная версия схемы. Поднимается на 1 при ломающих изменениях.
    /// ★ Шаг 5: 2 — добавлены mapSizeId/mapSeed (генерация карты по размеру).
    /// </summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>
    /// Текущее сохранение в памяти. Читается из PlayerPrefs в Awake, обновляется
    /// через Save(). Если null — сохранения нет, "Continue" в главном меню должен
    /// быть неактивен.
    /// </summary>
    private GameSaveData currentSave;

    public event EventHandler OnSaveChanged;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        LoadSaveFromDisk();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    /// <summary>True, если есть сохранение, которое можно загрузить.</summary>
    public bool HasSave() => currentSave != null;

    /// <summary>Возвращает текущее сохранение (null, если его нет).</summary>
    public GameSaveData GetCurrentSave() => currentSave;

    /// <summary>
    /// Сохраняет переданное состояние в память и в PlayerPrefs.
    /// Не вызывает автоматического OnSaveChanged для самой сцены, которая данные
    /// предоставила — обычно эта сцена уже в согласованном состоянии. Если нужна
    /// подписка — вызывающий сам стреляет OnSaveChanged через NotifySaveChanged().
    /// </summary>
    public void Save(GameSaveData data)
    {
        currentSave = data;
        string json = JsonUtility.ToJson(data, prettyPrint: true);

        try
        {
            PlayerPrefs.SetString(SaveKey, json);
            PlayerPrefs.Save();
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveManager] Не удалось записать сохранение в PlayerPrefs: {e.Message}");
            return;
        }

        NotifySaveChanged();
    }

    /// <summary>
    /// Удаляет сохранение полностью. Используется при "Новой игре" из главного меню
    /// и при выходе в меню с явным решением не сохранять (если такая опция будет).
    /// </summary>
    public void ClearSave()
    {
        currentSave = null;
        PlayerPrefs.DeleteKey(SaveKey);
        PlayerPrefs.Save();
        NotifySaveChanged();
    }

    /// <summary>Перечитывает сохранение из PlayerPrefs. На случай внешней правки.</summary>
    public void LoadSaveFromDisk()
    {
        if (!PlayerPrefs.HasKey(SaveKey))
        {
            currentSave = null;
            return;
        }

        string json = PlayerPrefs.GetString(SaveKey, "");
        if (string.IsNullOrEmpty(json))
        {
            currentSave = null;
            return;
        }

        try
        {
            currentSave = JsonUtility.FromJson<GameSaveData>(json);
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveManager] Сохранение повреждено, не удалось распарсить JSON: {e.Message}");
            currentSave = null;
        }

        // ★ Шаг 5: отбраковка сейвов ДО системы размеров карт. В схеме 1 нет
        // mapSizeId/mapSeed — здание такого забега восстановить нельзя (генератор
        // теперь заменяет авторскую расстановку сцены), а молча подсунуть другую
        // карту значило бы честно потерянные стены/мебель. Решение по дизайну:
        // старый сейв несовместим, игрок начинает новую игру с выбором размера.
        if (currentSave != null && currentSave.schemaVersion < CurrentSchemaVersion)
        {
            Debug.LogWarning("[SaveManager] Сохранение сделано до обновления размеров карт " +
                             "(схема " + currentSave.schemaVersion + " < " + CurrentSchemaVersion +
                             ") — оно несовместимо и отброшено. Начни новую игру.");
            currentSave = null;
        }
    }

    private void NotifySaveChanged()
    {
        OnSaveChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Полное состояние игры в один момент времени. Сериализуется в JSON через JsonUtility.
///
/// ВАЖНО: JsonUtility не поддерживает Dictionary и polymorphism. Все коллекции —
/// List&lt;&gt; и массивы. Все типы полей — либо сериализуемые Unity (Vector3, int, string,
/// List&lt;T&gt;), либо [Serializable] классы с публичными полями.
///
/// При добавлении новых подсистем добавляем сюда поля. При изменении схемы старые
/// сохранения будут терять новые поля (JsonUtility выставит их в default) — это
/// приемлемо для раннего прототипа, для релиза стоит версионирование (поле schemaVersion).
/// </summary>
[Serializable]
public class GameSaveData
{
    /// <summary>
    /// Версия схемы сохранения. Поднимаем на 1 при ЛОМАЮЩИХ изменениях.
    /// ★ Шаг 5: 2 — добавлены mapSizeId + mapSeed (схема 1 сейвами несовместима,
    /// SaveManager их отбраковывает при чтении).
    /// </summary>
    public int schemaVersion = 2;

    // === Прогресс игры ===
    public int currentDay = 1;
    public int totalGold = 0;

    // === ★ Шаг 5: карта забега ===
    /// <summary>Id пресета размера карты (MapSizePresetSO.GetPresetId). По нему
    /// RuntimeMapGenerator при «Продолжить» находит пресет в библиотеке.</summary>
    public string mapSizeId = "";

    /// <summary>Сид генерации здания забега. Тот же (пресет + сид) = то же здание.</summary>
    public int mapSeed = 0;

    // === Апгрейды ===
    /// <summary>Список cardName (string) из UpgradeCardSO. Сохраняем по имени, а не по
    /// ссылке — ScriptableObject'ы не сериализуются в JSON через JsonUtility напрямую,
    /// а имя достаточно уникально для нашего каталога карт.</summary>
    public List<string> ownedUpgradeCardNames = new List<string>();

    // === Черновик карт (гримуар) ===
    /// <summary>★ v1.2 (фикс выхода в момент завершения дня): последний день, для
    /// которого черновик карт уже РЕШЁН — карта взята или черновик пропущен.
    /// 0 = черновик ещё не решался ни для одного дня.
    /// Без этого поля черновик текущего дня после каждого перезапуска предлагался
    /// бы заново: игрок мог бы выходить-заходить и собирать по одной карте за каждый
    /// перезапуск (бесплатный фарма карт). Старые сейвы без поля читаются как 0 —
    /// после обновления черновик один раз перепредложится, это приемлемо.</summary>
    public int lastDraftDay = 0;

    // === Магазин: счётчики покупок ===
    /// <summary>★ v1.1 (багфикс): сколько раз куплен каждый товар магазина (по itemId).
    /// Без этого поля после «Продолжить» счётчики сбрасывались — лимитированные товары
    /// (maxPurchaseCount) можно было покупать заново. Заполняется ShopManager через
    /// GameLoopManager.SaveCurrentProgress, восстанавливается ShopManager.RestorePurchaseCounts
    /// (он же повторно применяет эффекты купленных апгрейдов).
    /// Старые сейвы без этого поля совместимы: JsonUtility оставит список пустым.</summary>
    public List<PurchaseCountSaveData> purchaseCounts = new List<PurchaseCountSaveData>();

    // === Расстановка столов и мебели ===
    /// <summary>Список всех купленных/перемещённых объектов мебели. При загрузке сцены
    /// GameScene должна пройти по этому списку и либо заспавнить новый объект (если его
    /// не было на старте), либо переместить существующий на сохранённую позицию.
    /// ★ Заполняется FurnitureSaveUtility.CollectPlacedObjects() (через
    /// GameLoopManager.SaveCurrentProgress), применяется при загрузке сцены
    /// FurnitureSaveUtility.ApplySavedLayout().
    /// ★ Шаг 5: самодельная (сгенерированная) мебель восстанавливается генератором
    /// по (mapSizeId, mapSeed) ДО этого шага; сюда попадают лишь позиции, куда
    /// игрок её ПЕРЕСТАВИЛ относительно сгенерированной.</summary>
    public List<PlacedObjectSaveData> placedObjects = new List<PlacedObjectSaveData>();

    // === Полы по зонам ===
    /// <summary>★ v1.3 (фича «Полы по зонам»): какой скин пола назначен каждой зоне
    /// (кухня / обеденный зал / вход). zoneId — идентификатор зоны из FloorManager,
    /// skinItemId — skinId FloorSkinSO (он же itemId продавца-товара в лавке).
    /// Зоны «По умолчанию» в списке отсутствуют — их отсутствие и означает дефолт.
    /// Заполняется FloorManager.GetFloorSaveData() через GameLoopManager.SaveCurrentProgress,
    /// восстанавливается FloorManager.RestoreFromSave при старте сцены.
    /// Старые сейвы без этого поля совместимы: JsonUtility оставит список пустым —
    /// все зоны останутся с исходными материалами.</summary>
    public List<FloorZoneSkinSaveData> floorZones = new List<FloorZoneSkinSaveData>();

    // === Настройки (опционально — можно вынести в отдельный SettingsSaveData) ===
    public float masterVolume = 1f;
    public float musicVolume = 0.7f;
    public float sfxVolume = 1f;
}

/// <summary>
/// Один размещённый на сетке объект. itemId — идентификатор префаба (string), по
/// которому ShopManager или загрузчик сцены найдёт нужный префаб. Position и rotation
/// сохраняем раздельно по компонентам, потому что JsonUtility не сериализует Vector3
/// напрямую в читаемый JSON — он делает {"x":1,"y":2,"z":3}, что норм, но явные float
/// поля дают контроль над форматом. Здесь используем Vector3 — JsonUtility с ним
/// справляется корректно.
///
/// ★ objectName (v1.1): имя объекта без суффикса «(Clone)». По нему FurnitureSaveUtility
/// при загрузке сопоставляет запись сохранения с объектом СЦЕНЫ (авторская мебель —
/// у неё itemId пустой, спавнить её нечем). Для купленных предметов itemId заполнен,
/// и если объект сцены с таким именем не нашёлся — предмет спавнится из каталога.
/// Старые сохранения без objectName загрузятся: поле станет пустым, записи с пустым
/// именем и пустым itemId будут пропущены с Warning'ом.
/// </summary>
[Serializable]
public class PlacedObjectSaveData
{
    public string objectName;
    public string itemId;
    public Vector3 position;
    public Quaternion rotation;
}

/// <summary>
/// ★ v1.1 (багфикс): одна запись «сколько раз куплен товар itemId».
/// Dictionary&lt;string,int&gt; через JsonUtility не сериализуется — поэтому плоский список
/// пар (тот же приём, что у placedObjects).
/// </summary>
[Serializable]
public class PurchaseCountSaveData
{
    public string itemId;
    public int count;
}

/// <summary>
/// ★ v1.3 (фича «Полы по зонам»): одна запись «какой скин назначен зоне пола».
/// zoneId — id зоны из FloorManager (например «kitchen»), skinItemId — строковый
/// идентификатор скина (FloorSkinSO.skinId == itemId продавца-товара).
/// Тот же приём плоских пар, что и у PurchaseCountSaveData.
/// </summary>
[Serializable]
public class FloorZoneSkinSaveData
{
    public string zoneId;
    public string skinItemId;
}
