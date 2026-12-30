using System.Collections.Generic;
using UnityEngine;
using Cinemachine;

/// <summary>
/// Vapenhjulet. B öppnar och stänger det på tangentbordet, triangel på handkontrollen.
/// Handkontroll: peka med någon av spakarna eller styrkorset. Vapnet tas fram när triangel släpps, eller med kryss. Cirkel stänger utan att byta.
/// </summary>
[DefaultExecutionOrder(1000)] // Efter allt som kan användas med triangel, det går före hjulet
public class QuickSelect : MonoBehaviour
{
    public GameObject QuickSelects;
    public CinemachineFreeLook cine;

    public static bool IsOpen { get; private set; }

    private bool isOpen;
    private bool holdingTriangle; // Samma tryck som öppnade hjulet
    private float openedTime;
    private const float TapTime = 0.2f; // Kortare tryck än så lämnar hjulet öppet
    private WeaponUICanvas wheel;
    private readonly List<WeaponAmmos> pausedWeapons = new List<WeaponAmmos>();

    void Start()
    {
        IsOpen = false;
        QuickSelects.SetActive(false);
        wheel = QuickSelects.GetComponentInChildren<WeaponUICanvas>(true);
        if (cine == null) cine = FindFirstObjectByType<CinemachineFreeLook>();
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.B))
        {
            if (isOpen) Close();
            else Open(false);
            return;
        }

        if (!isOpen)
        {
            if (Time.timeScale > 0f && GameInput.TriangleDown && !GameInput.NearInteractable) Open(true);
            return;
        }

        PauseWeapon(); // Vapnet kan ha bytts med ett klick i hjulet
        UpdatePad();
    }

    void UpdatePad()
    {
        PlayerControlls.PlaystationControllsActions pad = GameInput.Pad;
        if (wheel != null)
        {
            wheel.Highlight(pad.Movment.ReadValue<Vector2>());
            wheel.Highlight(GameInput.Look);
        }

        if (holdingTriangle && !pad.QuickSelect.IsPressed())
        {
            // Efter ett kort tryck, eller om spaken inte pekat på något, ligger hjulet kvar
            holdingTriangle = false;
            if (Time.unscaledTime - openedTime > TapTime && Confirm()) Close();
        }
        else if (pad.Jump.WasPressedThisFrame())
        {
            if (Confirm()) Close();
        }
        else if (pad.QuickSelect.WasPressedThisFrame())
        {
            Confirm();
            Close();
        }
        else if (pad.Shoot.WasPressedThisFrame())
        {
            Close();
        }
    }

    bool Confirm() { return wheel != null && wheel.ConfirmHighlight(); }

    void Open(bool withPad)
    {
        isOpen = IsOpen = true;
        holdingTriangle = withPad;
        openedTime = Time.unscaledTime;
        if (MenuMouseLocked.instance != null) MenuMouseLocked.instance.Unlocked();
        else Time.timeScale = 0f;
        PauseWeapon();
        QuickSelects.SetActive(true);
    }

    void Close()
    {
        isOpen = IsOpen = false;
        holdingTriangle = false;
        if (wheel != null) wheel.ClearHighlight();
        QuickSelects.SetActive(false);

        // Alla vapen, även det man bytte från. Annars går det inte att skjuta med det nästa gång
        foreach (WeaponAmmos weapon in pausedWeapons)
        {
            if (weapon != null) weapon.enabled = true;
        }
        pausedWeapons.Clear();

        if (MenuMouseLocked.instance != null) MenuMouseLocked.instance.Locked();
        else Time.timeScale = 1f;
    }

    // Vapnet skjuter inte medan hjulet är öppet
    void PauseWeapon()
    {
        WeaponAmmos weapon = FindFirstObjectByType<WeaponAmmos>();
        if (weapon == null || !weapon.enabled) return;
        weapon.enabled = false;
        pausedWeapons.Add(weapon);
    }
}
