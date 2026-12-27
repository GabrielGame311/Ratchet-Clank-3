using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class WeaponUICanvas : MonoBehaviour
{
    public static WeaponUICanvas Instance;
    public static WeaponUICanvas weaponcanvas_ => Instance; // Bakåtkompatibilitet

    [Header("UI Wheel Elements")]
    public List<Image> images = new List<Image>();
    public List<WeaponsUI> weaponsInWheel = new List<WeaponsUI>();

    [Header("Referens till Spelarens Vapen-objekt")]
    [Tooltip("Dra in 'Weapons' eller 'Hand' från Hierarchy här!")]
    public Transform weaponHolder;

    public int weaponSelect = 0;
    private int highlighted = -1; // Markerat med handkontrollen

    private const float MaxStickAngle = 50f;
    private const float HighlightScale = 1.35f;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        SetupWeaponWheel();
    }

    public void SetupWeaponWheel()
    {
        weaponsInWheel.Clear();

        // 1. Dölj alla platser i hjulet från början
        for (int i = 0; i < images.Count; i++)
        {
            if (images[i] != null) images[i].enabled = false;
        }

        // Försök hitta weaponHolder automatiskt om den inte är manuellt insatt
        if (weaponHolder == null && WeaponSwitcher.WeaponSwitcher_ != null)
        {
            weaponHolder = WeaponSwitcher.WeaponSwitcher_.transform;
        }

        if (weaponHolder == null)
        {
            Debug.LogError("[WeaponUICanvas] Du måste dra in ditt 'Weapons'-objekt till 'Weapon Holder' i Inspector!");
            return;
        }

        // 2. Hämta BARA vapen som ligger under spelaren (även inaktiva)
        WeaponsUI[] playerWeapons = weaponHolder.GetComponentsInChildren<WeaponsUI>(true);

        // 3. Lägg till vapnen i hjulet och koppla klick-funktioner
        foreach (WeaponsUI ui in playerWeapons)
        {
            weaponsInWheel.Add(ui);

            Sprite icon = ui.weaponImg;
            int targetID = ui.weaponID;

            if (icon != null && targetID >= 0 && targetID < images.Count)
            {
                images[targetID].sprite = icon;
                images[targetID].enabled = true;

                Button btn = images[targetID].GetComponent<Button>();
                if (btn == null)
                {
                    btn = images[targetID].gameObject.AddComponent<Button>();
                }

                // Koppla klicket direkt till SwitchWeapon
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => SwitchWeapon(targetID));
            }
        }
    }

    /// <summary>
    /// Byter till vald vapen-slot och meddelar WeaponSwitcher
    /// </summary>
    public void SwitchWeapon(int wpIndex)
    {
        if (wpIndex < 0 || wpIndex >= images.Count) return;

        weaponSelect = wpIndex;

        // Samma vapen kan väljas igen, t.ex. när skiftnyckeln varit framme
        if (WeaponSwitcher.WeaponSwitcher_ != null)
        {
            WeaponSwitcher.WeaponSwitcher_.WeaponSelecter = weaponSelect;
            WeaponSwitcher.WeaponSwitcher_.WeaponSwitch();
        }
    }

    // --- HANDKONTROLL (QuickSelect.cs) ---

    /// <summary>Förstorar vapnet som spaken pekar på. Valet ligger kvar när spaken släpps.</summary>
    public void Highlight(Vector2 stick)
    {
        if (stick.magnitude < 0.5f) return;

        Vector2 center = Vector2.zero;
        int count = 0;
        foreach (Image image in images)
        {
            if (image == null) continue;
            center += image.rectTransform.anchoredPosition;
            count++;
        }
        if (count == 0) return;
        center /= count;

        int best = -1;
        float smallest = MaxStickAngle;
        for (int i = 0; i < images.Count; i++)
        {
            if (images[i] == null || !images[i].enabled) continue; // Tom plats

            float angle = Vector2.Angle(stick, images[i].rectTransform.anchoredPosition - center);
            if (angle >= smallest) continue;
            smallest = angle;
            best = i;
        }
        if (best >= 0) SetHighlight(best);
    }

    /// <summary>Tar fram det markerade vapnet. Returnerar false om inget är markerat.</summary>
    public bool ConfirmHighlight()
    {
        if (highlighted < 0) return false;
        SwitchWeapon(highlighted);
        return true;
    }

    public void ClearHighlight() { SetHighlight(-1); }

    private void SetHighlight(int index)
    {
        if (index == highlighted) return;
        if (highlighted >= 0 && images[highlighted] != null) images[highlighted].rectTransform.localScale = Vector3.one;
        highlighted = index;
        if (highlighted >= 0) images[highlighted].rectTransform.localScale = Vector3.one * HighlightScale;
    }
}