using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

public class CuttingCounter : BaseCounter, IHasProgress
{
    public event EventHandler<IHasProgress.OnProgressChangedEventArgs> OnProgressChanged;
    public event EventHandler OnCut;

    [SerializeField] private CuttingRecipeSO[] cuttingRecipeSOarray;

    [Header("Нестабильная магия (лужа на полу)")]
    [Tooltip("Префаб лужи — спавнится в свободной соседней ячейке при провале резки")]
    [SerializeField] private GameObject puddlePrefab;

    [Header("Магазинный апгрейд «Руническая ступка» (RunicMortar)")]
    [Tooltip("Во сколько раз быстрее резка после покупки апгрейда в лавке")]
    [SerializeField] private float runicSpeedMultiplier = 2f;

    private float cuttingProgress; // Используем float для плавного удержания
    private bool isPlayerCutting = false;

    // ★ Магазинный апгрейд: флаг (а не умножение поля) — метод UpgradeToRunic()
    // идемпотентен, поэтому безопасно вызывать его повторно при восстановлении сохранения.
    private bool isRunicUpgraded = false;

    private void Update()
    {
        // Проверяем, зажата ли кнопка и лежит ли на столе объект
        if (isPlayerCutting && HasKitchenObject())
        {
            // Проверяем, можно ли этот объект вообще резать дальше
            if (HasRecipeWithInput(GetKitchenObject().GetKitchenObjectSo()))
            {
                CuttingRecipeSO cuttingRecipeSO = GetCuttingRecipeSOWithInput(GetKitchenObject().GetKitchenObjectSo());

                // Плавно увеличиваем прогресс:
                // - множитель от карт вроде "Нестабильная магия" (по умолчанию 1);
                // - ★ множитель магазинного апгрейда «Руническая ступка» (1 или runicSpeedMultiplier);
                // - ★ v7 множитель карты «Сила ведьмы» (WitchPower) — усиливает ВСЕ
                //   станции обработки: ступку, мойку и котёл.
                float speedMultiplier = Player.Instance != null ? Player.Instance.GetCuttingSpeedMultiplier() : 1f;
                cuttingProgress += Time.deltaTime * speedMultiplier * GetShopSpeedMultiplier() * GetWitchPowerMultiplier();

                // Отправляем текущий прогресс в полоску UI
                OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs
                {
                    progressNormalized = cuttingProgress / cuttingRecipeSO.cuttingProgressMax
                });

                // Если время удержания закончилось — объект нарезался!
                if (cuttingProgress >= cuttingRecipeSO.cuttingProgressMax)
                {
                    // КРИТИЧЕСКИЙ МОМЕНТ: Сбрасываем резку и обнуляем прогресс — до любого из
                    // двух исходов ниже, обоим он одинаково нужен.
                    isPlayerCutting = false;
                    cuttingProgress = 0f;

                    float ruinChance = Player.Instance != null
                        ? Mathf.Clamp01(Player.Instance.GetCuttingRuinChance())
                        : 0f;

                    if (ruinChance > 0f && UnityEngine.Random.value < ruinChance)
                    {
                        // Магия подвела — ингредиент теряется, а рядом на полу появляется
                        // физическая лужа (см. TrySpawnPuddle) — сама станция резки при этом
                        // остаётся доступной сразу же, помеха теперь отдельно на полу.
                        GetKitchenObject().DestroySelf();
                        TrySpawnPuddle();

                        Debug.Log($"[CuttingCounter] '{name}': магия испортила ингредиент.");
                    }
                    else
                    {
                        KitchenObjectSO outputKitchenObjectSO = GetOutputForInput(GetKitchenObject().GetKitchenObjectSo());

                        GetKitchenObject().DestroySelf();
                        KitchenObject.SpawnKitchenObject(outputKitchenObjectSO, this);
                    }

                    // Принудительно отправляем 0f, чтобы ProgressBarUI вызвал свой метод Hide()
                    OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs
                    {
                        progressNormalized = 0f
                    });
                }
            }
            else
            {
                // Если объект на столе ЕСТЬ, но его больше НЕЛЬЗЯ нарезать (например, он уже нарезан)
                // Сбрасываем состояние резки и прячем UI
                isPlayerCutting = false;
                cuttingProgress = 0f;
                OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs { progressNormalized = 0f });
            }
        }
    }

    public override void Interact(Player player)
    {
        if (!HasKitchenObject())
        {
            if (player.HasKitchenObject())
            {
                if (HasRecipeWithInput(player.GetKitchenObject().GetKitchenObjectSo()))
                {
                    player.GetKitchenObject().SetKitchenObjectParent(this);
                    cuttingProgress = 0f; // Сброс прогресса под новый предмет

                    CuttingRecipeSO cuttingRecipeSO = GetCuttingRecipeSOWithInput(GetKitchenObject().GetKitchenObjectSo());
                    OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs
                    {
                        progressNormalized = cuttingProgress / cuttingRecipeSO.cuttingProgressMax
                    });
                }
            }
        }
        else
        {
            // Если на столе уже что-то лежит и игрок нажимает Е
            if (player.HasKitchenObject())
            {
                if (player.GetKitchenObject().TryGetPlate(out PlateKitchenObject plateKitchenObject))
                {
                    if (plateKitchenObject.AddIngredient(GetKitchenObject().GetKitchenObjectSo()))
                    {
                        GetKitchenObject().DestroySelf();

                        // Забрали ингредиент на тарелку — прячем UI
                        isPlayerCutting = false;
                        cuttingProgress = 0f;
                        OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs { progressNormalized = 0f });
                    }
                }
            }
            else
            {
                // Если у игрока пустые руки — он забирает предмет со стола
                GetKitchenObject().SetKitchenObjectParent(player);

                // Предмет забрали — полностью сбрасываем и прячем полоску
                isPlayerCutting = false;
                cuttingProgress = 0f;
                OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs
                {
                    progressNormalized = 0f
                });
            }
        }
    }

    /// <summary>
    /// Ищет свободную соседнюю (по сетке) ячейку и спавнит там префаб лужи. Если все четыре
    /// соседние ячейки заняты — просто ничего не спавнит, ингредиент всё равно уже потерян.
    /// </summary>
    private void TrySpawnPuddle()
    {
        if (puddlePrefab == null || GridPositioningSystem.Instance == null) return;

        Vector2Int myCell = GridPositioningSystem.Instance.GetGridPosition(transform.position);
        Vector2Int[] neighborOffsets = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        foreach (Vector2Int offset in neighborOffsets)
        {
            Vector2Int candidateCell = myCell + offset;

            if (!GridPositioningSystem.Instance.IsCellOccupied(candidateCell))
            {
                Vector3 spawnPosition = GridPositioningSystem.Instance.GetWorldPosition(candidateCell);
                Instantiate(puddlePrefab, spawnPosition, Quaternion.identity);
                return;
            }
        }

        Debug.Log($"[CuttingCounter] '{name}': не нашлось свободной соседней ячейки для лужи.");
    }

    // Вызывается из Player.cs каждый кадр.
    // ★ Player.cs (багфикс): при уходе игрока от стола SetCuttingState(false) теперь
    // гарантированно приходит — стол больше не режет «сам по себе» после отхода игрока.
    public void SetCuttingState(bool isCutting)
    {
        // Начинаем резать только если зажата кнопка И на столе лежит то, что можно нарезать
        if (isCutting && HasKitchenObject() && HasRecipeWithInput(GetKitchenObject().GetKitchenObjectSo()))
        {
            if (!isPlayerCutting)
            {
                OnCut?.Invoke(this, EventArgs.Empty); // Эвент для анимации ножа
            }
            isPlayerCutting = true;
        }
        else
        {
            // Если кнопку отпустили (или условия не подходят), плавно гасим процесс
            isPlayerCutting = false;

            // Если игрок просто отошел или отпустил кнопку на полпути,
            // мы НЕ сбрасываем cuttingProgress в 0, чтобы сохранить прогресс нарезки,
            // но если нарезка завершена, UI должен скрыться.
            if (!HasKitchenObject() || !HasRecipeWithInput(GetKitchenObject().GetKitchenObjectSo()))
            {
                cuttingProgress = 0f;
                OnProgressChanged?.Invoke(this, new IHasProgress.OnProgressChangedEventArgs { progressNormalized = 0f });
            }
        }
    }

    /// <summary>
    /// ★ Магазинный апгрейд «Руническая ступка» (ShopManager → UpgradeEffect.RunicMortar).
    /// Идемпотентен: повторный вызов (восстановление сохранения) ничего не ломает.
    /// </summary>
    public void UpgradeToRunic()
    {
        if (isRunicUpgraded)
        {
            Debug.Log($"[CuttingCounter] '{name}': «Руническая ступка» уже установлена.");
            return;
        }

        isRunicUpgraded = true;
        Debug.Log($"[CuttingCounter] '{name}': куплена «Руническая ступка» — резка быстрее в {runicSpeedMultiplier}x.");
    }

    private float GetShopSpeedMultiplier() => isRunicUpgraded ? runicSpeedMultiplier : 1f;

    /// <summary>★ v7: множитель карты «Сила ведьмы» (WitchPower). Без UpgradeManager (тестовые сцены) — 1.</summary>
    private float GetWitchPowerMultiplier() =>
        UpgradeManager.Instance != null ? UpgradeManager.Instance.GetWitchPowerMultiplier() : 1f;

    private bool HasRecipeWithInput(KitchenObjectSO inputkitchenObjectSO)
    {
        CuttingRecipeSO cuttingRecipeSO = GetCuttingRecipeSOWithInput(inputkitchenObjectSO);
        return cuttingRecipeSO != null;
    }

    private KitchenObjectSO GetOutputForInput(KitchenObjectSO inputkitchenObjectSO)
    {
        CuttingRecipeSO cuttingRecipeSO = GetCuttingRecipeSOWithInput(inputkitchenObjectSO);
        return cuttingRecipeSO != null ? cuttingRecipeSO.output : null;
    }

    private CuttingRecipeSO GetCuttingRecipeSOWithInput(KitchenObjectSO inputkitchenObjectSO)
    {
        foreach (CuttingRecipeSO cuttingRecipeSO in cuttingRecipeSOarray)
        {
            if (cuttingRecipeSO.input == inputkitchenObjectSO)
            {
                return cuttingRecipeSO;
            }
        }
        return null;
    }
}
