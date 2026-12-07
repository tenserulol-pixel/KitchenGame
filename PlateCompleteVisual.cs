using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
public class PlateCompleteVisual : MonoBehaviour
{
[Serializable]
public struct KitchenObjectSO_GameObject
    {
        public KitchenObjectSO kitchenObjectSO;
        public GameObject gameObject;
    }
[SerializeField] private PlateKitchenObject plateKitchenObject;
[SerializeField] private List<KitchenObjectSO_GameObject> kitchenObjectSOGameObjectList;

private void Start()
    {
        plateKitchenObject.OnIngredientAdded+=PlateKitchenObject_OnIngredientAdded;

    }
private void PlateKitchenObject_OnIngredientAdded(object sender,PlateKitchenObject.OnIngredientAddedEventArgs e)
    {
        foreach(KitchenObjectSO_GameObject kitchenObjectSOGameObject in kitchenObjectSOGameObjectList)
        {
            // ★ БАГФИКС: null-check — иконка может быть уничтожена (например, попала
            // под чужую очистку), и SetActive на уничтоженном объекте даёт
            // MissingReferenceException. Проверка в стиле ResetVisualForNewDay.
            if (kitchenObjectSOGameObject.kitchenObjectSO == e.kitchenObjectSO
                && kitchenObjectSOGameObject.gameObject != null)
            {
                kitchenObjectSOGameObject.gameObject.SetActive(true);
            }
        }
        //e.kitchenObjectSO
    }

    /// <summary>
    /// Конец дня: гасит ВСЕ визуальные иконки ингредиентов — тарелка снова чистая.
    /// Вызывается из PlateKitchenObject.ClearContentsForNewDay (список содержимого
    /// уже очищен там).
    /// </summary>
    public void ResetVisualForNewDay()
    {
        foreach(KitchenObjectSO_GameObject kitchenObjectSOGameObject in kitchenObjectSOGameObjectList)
        {
            if (kitchenObjectSOGameObject.gameObject != null)
            {
                kitchenObjectSOGameObject.gameObject.SetActive(false);
            }
        }
    }
}
