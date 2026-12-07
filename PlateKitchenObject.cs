using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
public class PlateKitchenObject : KitchenObject
{
public event EventHandler<OnIngredientAddedEventArgs> OnIngredientAdded;
public class OnIngredientAddedEventArgs: EventArgs
    {
        public KitchenObjectSO kitchenObjectSO;
    }
[SerializeField] private List<KitchenObjectSO> validKitchenObjectSOList;

private List<KitchenObjectSO> kitchenObjectSOList;
private void Awake()
    {
        kitchenObjectSOList=new List<KitchenObjectSO>();
    }
public bool AddIngredient(KitchenObjectSO kitchenObjectSO)
    {
        if (!validKitchenObjectSOList.Contains(kitchenObjectSO))
        {
            return false;
        }
        if (kitchenObjectSOList.Contains(kitchenObjectSO))
        {
            //already has this type
            return false;
        }
        else
        {
            kitchenObjectSOList.Add(kitchenObjectSO);
            OnIngredientAdded?.Invoke(this, new OnIngredientAddedEventArgs
            {
               kitchenObjectSO=kitchenObjectSO 
            });
            return true;
        }
        
               
    }
    public List<KitchenObjectSO> GetKitchenObjectSOList()
    {
        return kitchenObjectSOList;
    }

    /// <summary>
    /// Конец дня: содержимое тарелки (готовое блюдо) пропадает, сама тарелка
    /// (посуда) остаётся и возвращается в «чистое» состояние.
    /// Вызывается из GameLoopManager.ResetDishesForNewDay (шаг 5).
    /// </summary>
    public void ClearContentsForNewDay()
    {
        if (kitchenObjectSOList == null || kitchenObjectSOList.Count == 0) return;

        kitchenObjectSOList.Clear();

        // Визуальные «иконки» ингредиентов на тарелке: события снятия ингредиента
        // у тарелки нет, поэтому гасим все иконки напрямую через PlateCompleteVisual.
        foreach (PlateCompleteVisual visual in GetComponentsInChildren<PlateCompleteVisual>(true))
        {
            visual.ResetVisualForNewDay();
        }
    }
}
