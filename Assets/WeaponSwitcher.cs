using System.Collections.Generic;
using UnityEngine;

public class WeaponSwitcher : MonoBehaviour
{
    public static WeaponSwitcher Instance;
    public static WeaponSwitcher WeaponSwitcher_ => Instance; // Bakåtkompatibilitet

    [Header("Weapon List")]
    public List<Transform> Weapons = new List<Transform>();
    public List<WeaponsUI> WeaponsUI_ = new List<WeaponsUI>();
    public int WeaponSelecter = 0;

    [Header("Special Tools")]
    public Transform Wrench_;
    public Transform HackerItem;
    public Transform Hypershot_;

    private const float DrawBuffer = 0.7f; // Så länge väntar trycket på att slaget ska bli klart
    private float drawTimer;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        InitializeWeapons();
        WeaponSwitch();
    }

    private void InitializeWeapons()
    {
        Weapons.Clear();
        WeaponsUI_.Clear();

        // Hämta alla WeaponsUI i spelarens hand/barnobjekt (även inaktiva)
        WeaponsUI[] foundUI = GetComponentsInChildren<WeaponsUI>(true);

        foreach (WeaponsUI wUI in foundUI)
        {
            if (wUI != null)
            {
                WeaponsUI_.Add(wUI);
                Weapons.Add(wUI.transform);
            }
        }
    }

    private void Update()
    {
        // Vapenval via siffertangenter (1-7)
        for (int i = 0; i < 7; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i)) SelectWeaponIndex(i);
        }

        // Skiftnyckel (F eller fyrkant): tas fram och slår med samma tryck
        if (WrenchPressed())
        {
            drawTimer = 0f;
            WrenchEnable();
            if (Wrench_ != null && Wrench_.TryGetComponent(out Wrench wrench)) wrench.RequestAttack();
            return;
        }

        UpdateDraw();
    }

    // Med skiftnyckeln framme tar cirkel eller vänsterklick fram det senaste vapnet
    void UpdateDraw()
    {
        RatchetController ratchet = RatchetController.RatchetController_;
        bool wrenchOut = Wrench_ != null && Wrench_.gameObject.activeInHierarchy &&
                         (Hypershot_ == null || !Hypershot_.gameObject.activeInHierarchy);

        // T.ex. skruvuppdrag och lina, där används skiftnyckeln
        if (!wrenchOut || !HasSelectedWeapon() || (ratchet != null && !ratchet.CanAttack))
        {
            drawTimer = 0f;
            return;
        }

        drawTimer -= Time.deltaTime;
        if (GameInput.ShootDown) drawTimer = DrawBuffer;
        if (drawTimer <= 0f || (ratchet != null && ratchet.AttackLocked)) return;

        drawTimer = 0f;
        bool swinging = Wrench_.TryGetComponent(out Wrench wrench) && wrench.Isplaying;
        WeaponSwitch();
        GameInput.BlockShoot();
        if (swinging && ratchet != null && ratchet.IsGrounded) ratchet.PlayLocomotion();
    }

    bool HasSelectedWeapon()
    {
        return WeaponSelecter >= 0 && WeaponSelecter < Weapons.Count && Weapons[WeaponSelecter] != null;
    }

    bool WrenchPressed()
    {
        if (Time.timeScale <= 0f) return false; // Vapenhjulet eller en meny är öppen
        if (Input.GetKeyDown(KeyCode.F)) return true;
        RatchetController ratchet = RatchetController.RatchetController_;
        return ratchet != null && ratchet.controls != null &&
               ratchet.controls.PlaystationControlls.Wrench.WasPressedThisFrame();
    }

    public void SelectWeaponIndex(int index)
    {
        if (index >= 0 && index < Weapons.Count)
        {
            WeaponSelecter = index;
            WeaponSwitch();
        }
    }

    public void WeaponSwitch()
    {
        // Dölj specialverktyg
        if (Wrench_ != null) Wrench_.gameObject.SetActive(false);
        if (HackerItem != null) HackerItem.gameObject.SetActive(false);
        if (Hypershot_ != null) Hypershot_.gameObject.SetActive(false);

        // Aktivera endast det valda vapnet
        for (int i = 0; i < Weapons.Count; i++)
        {
            if (Weapons[i] != null)
            {
                bool isSelected = (i == WeaponSelecter);
                Weapons[i].gameObject.SetActive(isSelected);
            }
        }

        // Uppdatera sikte om UISight3D finns i scenen
        UISight3D sight = FindObjectOfType<UISight3D>();
        if (sight != null)
        {
            sight.UseSight(WeaponSelecter);
        }
    }

    // --- Specialverktyg ---

    public void WrenchEnable()
    {
        DeactivateWeapons();
        if (Wrench_ != null) Wrench_.gameObject.SetActive(true);
    }

    public void HackerItemEnable()
    {
        DeactivateWeapons();
        if (HackerItem != null) HackerItem.gameObject.SetActive(true);
    }

    public void HypershotEnable()
    {
        DeactivateWeapons();
        if (Hypershot_ != null) Hypershot_.gameObject.SetActive(true);
    }

    public void DeactivateWeapons()
    {
        // Siktet hör till vapnen och försvinner med dem
        UISight3D sight = FindObjectOfType<UISight3D>();
        if (sight != null) sight.UseSight(-1);

        foreach (Transform weapon in Weapons)
        {
            if (weapon != null)
            {
                weapon.gameObject.SetActive(false);
            }
        }
    }

    public void ActivateWeapons()
    {
        WeaponSwitch();
    }
}