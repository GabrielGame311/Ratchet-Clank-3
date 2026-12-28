using UnityEngine;

/// <summary>Vapnen i butikens lista med handkontroll: markera för att se priset, kryss köper. Läggs till av VendingShop.cs.</summary>
public class ShopWeaponButton : MonoBehaviour, IPadMenuItem
{
    public WeaponAmmos weapon;

    public void OnPadFocus()
    {
        if (VendingShop.Instance != null) VendingShop.Instance.SelectWeapon(weapon);
    }

    public void OnPadPress()
    {
        if (VendingShop.Instance != null) VendingShop.Instance.BuySingleWeaponAmmo(weapon);
    }
}
