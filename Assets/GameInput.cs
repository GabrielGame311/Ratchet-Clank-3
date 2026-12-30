using UnityEngine;
using Cinemachine;

/// <summary>
/// Gemensamma knappar för tangentbord och handkontroll. Handkontrollens knappar ställs in i PlayerControlls.inputactions.
/// Cirkel = skjut, triangel = E när man står vid något användbart, annars vapenhjulet.
/// </summary>
public static class GameInput
{
    const float NearTime = 0.1f;          // OnTriggerStay frågar inte varje bildruta
    const float CameraHeightSpeed = 0.35f; // Annars far kameran upp och ner för snabbt med spaken

    static PlayerControlls controls;
    static float lastNearTime = -1f;
    static int blockedFrame = -1; // Trycket som tog fram vapnet, det skjuter inte

    // Statiska värden lever kvar mellan körningar i editorn
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        controls = null;
        lastNearTime = -1f;
        blockedFrame = -1;
        CinemachineCore.GetInputAxis = CameraAxis;
    }

    public static PlayerControlls.PlaystationControllsActions Pad
    {
        get
        {
            if (controls == null) controls = new PlayerControlls();
            if (!controls.PlaystationControlls.enabled) controls.Enable();
            return controls.PlaystationControlls;
        }
    }

    // --- SKJUTA (vänsterklick eller cirkel) ---

    public static bool ShootDown => Time.timeScale > 0f && ShootPressed && !ShootBlocked;
    public static bool ShootHeld => Time.timeScale > 0f && (Input.GetKey(KeyCode.Mouse0) || PadHeld) && !ShootBlocked;
    public static bool ShootUp => Input.GetKeyUp(KeyCode.Mouse0) || Pad.Shoot.WasReleasedThisFrame();
    public static bool PadShootHeld => Time.timeScale > 0f && PadHeld && !ShootBlocked;

    /// <summary>Trycket som pågår skjuter inte, först nästa gör det. Används när knappen tog fram vapnet (WeaponSwitcher.cs).</summary>
    public static void BlockShoot() { blockedFrame = Time.frameCount; }

    static bool ShootPressed => Input.GetKeyDown(KeyCode.Mouse0) || Pad.Shoot.WasPressedThisFrame();
    static bool PadHeld => Pad.Shoot.IsPressed();

    static bool ShootBlocked
    {
        get
        {
            if (blockedFrame < 0) return false;
            bool held = Input.GetKey(KeyCode.Mouse0) || PadHeld;
            if (Time.frameCount != blockedFrame && (ShootPressed || !held)) blockedFrame = -1;
            return blockedFrame >= 0;
        }
    }

    // --- ANVÄNDA (E eller triangel) ---

    /// <summary>Får bara anropas när spelaren står vid något som går att använda, då öppnar triangel inte vapenhjulet.</summary>
    public static bool InteractDown()
    {
        lastNearTime = Time.unscaledTime;
        return Input.GetKeyDown(KeyCode.E) || TriangleDown;
    }

    public static bool NearInteractable => lastNearTime >= 0f && Time.unscaledTime - lastNearTime < NearTime;
    public static bool TriangleDown => Pad.QuickSelect.WasPressedThisFrame();

    // --- GÅ, HOPPA OCH MENYER ---

    /// <summary>Piltangenter/WASD, annars vänster spak eller styrkorset.</summary>
    public static Vector2 Move
    {
        get
        {
            Vector2 keys = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            return keys.sqrMagnitude >= 0.01f ? keys : Stick;
        }
    }

    /// <summary>Som Move, men tangenterna ökar mjukt.</summary>
    public static Vector2 SmoothMove
    {
        get
        {
            Vector2 stick = Stick;
            return stick != Vector2.zero ? stick : new Vector2(Input.GetAxis("Horizontal"), Input.GetAxis("Vertical"));
        }
    }

    static Vector2 Stick
    {
        get
        {
            Vector2 stick = Pad.Movment.ReadValue<Vector2>();
            return stick.sqrMagnitude >= 0.01f ? stick : Vector2.zero;
        }
    }

    /// <summary>Mellanslag eller kryss. Hoppar även över filmer.</summary>
    public static bool JumpDown => Input.GetKeyDown(KeyCode.Space) || Pad.Jump.WasPressedThisFrame();

    /// <summary>Options på handkontrollen.</summary>
    public static bool OptionsDown => Pad.Menu.WasPressedThisFrame();

    /// <summary>Cirkel, i menyer.</summary>
    public static bool BackDown => Pad.Shoot.WasPressedThisFrame();

    // --- KNAPPSPELET MED THYRRANOIDERNA ---

    /// <summary>Tangenten, eller knappen som sitter på samma plats på handkontrollen: E = triangel, S = kryss, D = cirkel, A = fyrkant.</summary>
    public static bool KeyDown(KeyCode key)
    {
        lastNearTime = Time.unscaledTime; // Triangel öppnar inte vapenhjulet
        if (Input.GetKeyDown(key)) return true;
        switch (key)
        {
            case KeyCode.E:
            case KeyCode.W: return TriangleDown;
            case KeyCode.S: return Pad.Jump.WasPressedThisFrame();
            case KeyCode.D: return Pad.Shoot.WasPressedThisFrame();
            case KeyCode.A: return Pad.Wrench.WasPressedThisFrame();
            default: return false;
        }
    }

    /// <summary>Det som ska stå på knappen, för tangentbord eller handkontroll.</summary>
    public static string KeyLabel(string key)
    {
        if (!MenuPad.UsingPad) return key;
        switch (key)
        {
            case "E":
            case "W": return "\u25B2"; // Triangel
            case "S": return "X";
            case "D": return "O";
            case "A": return "\u25A1"; // Fyrkant
            default: return key;
        }
    }

    // --- HÖGER SPAK ---

    public static Vector2 Look => Pad.Look.ReadValue<Vector2>();

    // Kameran styrs med musen eller höger spak
    static float CameraAxis(string axis)
    {
        float value = Input.GetAxis(axis);
        if (axis == "Mouse X") value += Look.x;
        else if (axis == "Mouse Y") value += Look.y * CameraHeightSpeed;
        return value;
    }
}
