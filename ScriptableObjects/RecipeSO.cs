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
}
