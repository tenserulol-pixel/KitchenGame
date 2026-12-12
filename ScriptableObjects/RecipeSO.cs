using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
[CreateAssetMenu()]
public class RecipeSO : ScriptableObject
{
public List<KitchenObjectSO> kitchenObjectSOList;
public string RecipeName;
public int Cost;

[Tooltip("true (по умолчанию) — блюдо подаётся клиенту только на тарелке. " +
         "false — блюдо можно подать «голыми руками», без тарелки (зелья, напитки и т.п.). " +
         "Подача без тарелки работает только для рецептов ровно с ОДНИМ ингредиентом: " +
         "сам предмет в руках и есть блюдо. На тарелке такой рецепт тоже принимается.")]
public bool needsPlate = true;

[Header("Гость за столом (еда и грязь)")]
[Tooltip("Сколько секунд гость ест ЭТО блюдо, после чего уходит со стола.\n" +
         "0 = использовать общий eatingTime из префаба клиента (старое поведение).\n" +
         "Множитель «уютного стола» (eatingTimeMultiplier) применяется поверх этого числа.")]
public float eatTime = 0f;

[Tooltip("Шанс (0..1), что после того, как гость съест это блюдо, стол испачкается: " +
         "на столешнице появится префаб грязи (dirtVisualPrefab у DiningTable), который " +
         "нужно оттереть зажатием F рядом со столом. Пока грязь не оттерта — стол не " +
         "принимает новых гостей. 0 = блюдо никогда не пачкает стол.")]
[Range(0f, 1f)] public float dirtChance = 0f;

// ============================================================================
// ★ Шаг 4 (метапрогрессия): условие открытия рецепта.
//
// По умолчанию None — блюдо заказывают с первого забега (старый контент работает
// как раньше, ничего не сломано). Чтобы рецепт «открывался» по ходу метапрогресса,
// выберите условие и порог в инспекторе: например, для дорогого зелья поставить
// unlockCondition = PotionsServed, unlockThreshold = 15 — гости перестанут его
// заказывать, пока игрок не подаст 15 зелий за все забеги.
//
// Регистрацию делает CustomerAI.Awake (в GameScene) и GrimoireCollectionUI.Awake
// (в MainMenuScene, если в гримуар назначен Recipe Catalog) — оба пробегают список
// RecipeListSO и зовут MetaProgress.RegisterUnlockable(Recipe, GetRecipeId(), ...).
//
// Фильтр заказов: CustomerAI.SelectRecipe выбирает ТОЛЬКО из открытых рецептов —
// закрытое блюдо гости не заказывают, для игрока его как будто не существует.
// Рецепт, открывшийся посреди дня, начинает заказываться сразу же со следующего
// гостя (пул пересобирается при каждом заказе). Первый раз, когда условие
// выполнится, стреляет MetaProgress.OnUnlocked — UnlockToastUI покажет тост
// «Новое открытие: <RecipeName>».
//
// КАРТА «Алхимический хаос» (AlchemyChaos): пул её мутаций тоже строится из
// открытых рецептов — мутация дня не может «сгореть», выбрав жертвой закрытый
// рецепт, который никто не закажет.
//
// Для условия ChallengeCompleted в unlockChallengeId пишется id челленджа (шаг 5);
// пока челленджей нет, поле остаётся пустым.
// ============================================================================

[Header("★ Шаг 4: Открытие рецепта")]
[Tooltip("Условие открытия. None = блюдо заказывают с самого начала (старый контент).")]
public UnlockConditionType unlockCondition = UnlockConditionType.None;
[Tooltip("Порог условия. Например, для PotionsServed = 15 рецепт откроется после 15 поданных зелий за все забеги.")]
public int unlockThreshold = 0;
[Tooltip("Только для условия ChallengeCompleted — id ковен-челленджа, прохождение которого открывает рецепт. Шаг 5.")]
public string unlockChallengeId;

/// <summary>
/// Канонический идентификатор рецепта в реестре MetaProgress. RecipeName —
/// человекочитаемое имя; если оно пустое, берётся имя ассета. Важно использовать
/// ОДИН тот же id и в реестре открытий (CustomerAI, GrimoireCollectionUI), и в
/// фильтре заказов — иначе они не сойдутся.
/// ВНИМАНИЕ: RecipeName должен быть УНИКАЛЬНЫМ среди всех рецептов — два ассета
/// с одинаковым RecipeName открывались бы вместе (один id на двоих).
/// </summary>
public string GetRecipeId()
{
    return !string.IsNullOrEmpty(RecipeName) ? RecipeName : name;
}

/// <summary>
/// ★ Шаг 4: сводка рецепта для гримуара — «Лягушка + Мухомор → 40g». Состав
/// читается из тех же полей, по которым DeliveryManager принимает подачу, поэтому
/// текст не разойдётся с реальными требованиями тарелки.
/// </summary>
public string GetRecipeSummary()
{
    System.Text.StringBuilder sb = new System.Text.StringBuilder();

    if (kitchenObjectSOList != null)
    {
        for (int i = 0; i < kitchenObjectSOList.Count; i++)
        {
            KitchenObjectSO ingredient = kitchenObjectSOList[i];
            if (ingredient == null) continue;
            if (sb.Length > 0) sb.Append(" + ");
            sb.Append(!string.IsNullOrEmpty(ingredient.objectName) ? ingredient.objectName : ingredient.name);
        }
    }

    if (sb.Length == 0) return $"Награда: {Cost}g";
    return $"{sb.ToString()} → {Cost}g";
}

/// <summary>
/// ★ Шаг 4: человекочитаемое описание условия открытия — для гримуара.
/// Текст строит общий UnlockConditionText.Describe (один словарь на все SO).
/// </summary>
public string GetUnlockDescription()
{
    return UnlockConditionText.Describe(unlockCondition, unlockThreshold, unlockChallengeId);
}
}
