// ============================================================================
// ★ Шаг 5 (размеры карт): транспорт выбранного размера карты между сценами.
//
// MainMenuScene: MapSizeSelectUI / MainMenuManager кладут сюда выбранный
// пресет и сид ПЕРЕД загрузкой GameScene.
// GameScene: RuntimeMapGenerator.Awake забирает (Consume) выбор и генерирует
// здание. Static переживает загрузку сцены; после Consume очищается, чтобы
// повторный Play GameScene в редакторе не тянул старый выбор.
// ============================================================================

public static class MapSizeSelection
{
    private static MapSizePresetSO pendingPreset;
    private static int pendingSeed;

    /// <summary>Положить выбор (вызывается из главного меню перед загрузкой сцены).</summary>
    public static void Set(MapSizePresetSO preset, int seed)
    {
        pendingPreset = preset;
        pendingSeed = seed;
    }

    /// <summary>Есть ли ожидающий выбор новой игры.</summary>
    public static bool HasSelection()
    {
        return pendingPreset != null;
    }

    /// <summary>
    /// Забрать выбор и очистить. Возвращает false, если выбора нет
    /// (продолжение игры или запуск GameScene напрямую в редакторе).
    /// </summary>
    public static bool TryConsume(out MapSizePresetSO preset, out int seed)
    {
        if (pendingPreset == null)
        {
            preset = null;
            seed = 0;
            return false;
        }

        preset = pendingPreset;
        seed = pendingSeed;

        pendingPreset = null;
        pendingSeed = 0;

        return true;
    }

    /// <summary>Сброс (страховка при выходе в меню без старта забега).</summary>
    public static void Clear()
    {
        pendingPreset = null;
        pendingSeed = 0;
    }
}
