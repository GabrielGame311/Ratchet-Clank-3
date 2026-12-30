using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class LevelWeapon : MonoBehaviour
{
    public static LevelWeapon Instance;
    public static LevelWeapon levelWeapon_ => Instance; // Bakåtkompatibilitet

    [Header("UI Elements")]
    public Image Level_Slider;
    public TMP_Text levelcount;
    public GameObject upgrade;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        if (Level_Slider != null)
        {
            Level_Slider.fillAmount = 0f;
        }

        if (upgrade != null)
        {
            upgrade.SetActive(false);
        }
    }

    private void Update()
    {
        UpdateLevelUI();
    }

    /// <summary>
    /// Uppdaterar UI-stapeln och texten för det aktuella aktivt valda vapnet
    /// </summary>
    private void UpdateLevelUI()
    {
        // Hämta det aktiva vapnet från HUD-hanteraren
        if (WeaponAmmoCount.Instance == null || WeaponAmmoCount.Instance.currentWeapon == null)
            return;

        WeaponsUI activeWeaponUI = WeaponAmmoCount.Instance.currentWeapon.GetComponent<WeaponsUI>();
        if (activeWeaponUI == null) return;

        // Uppdatera level-text (t.ex. "V1", "V2")
        if (levelcount != null)
        {
            levelcount.text = $"V{activeWeaponUI.level}";
        }

        // Uppdatera XP-slidern
        if (Level_Slider != null && activeWeaponUI.xpRequiredForNextLevel > 0)
        {
            Level_Slider.fillAmount = activeWeaponUI.currentXP / activeWeaponUI.xpRequiredForNextLevel;
        }
    }

    private readonly System.Collections.Generic.Queue<(WeaponsUI weapon, string text)> waiting = new System.Collections.Generic.Queue<(WeaponsUI, string)>();
    private bool showing;

    /// <summary>Ett vapen har gått upp i nivå. Går två upp samtidigt visas de efter varandra.</summary>
    public void ShowLevelUp(WeaponsUI weapon, string text)
    {
        waiting.Enqueue((weapon, text));
        if (!showing) StartCoroutine(LevelUpRoutine());
    }

    private IEnumerator LevelUpRoutine()
    {
        showing = true;
        while (waiting.Count > 0)
        {
            (WeaponsUI weapon, string text) = waiting.Dequeue();
            // Fienden hinner explodera först. En pausad meny eller vapenhjulet får stängas innan
            yield return new WaitForSeconds(0.7f);
            if (weapon == null) continue;
            if (upgrade != null)
            {
                if (upgrade.TryGetComponent(out UpgradeWeapons scene)) scene.Weapon = weapon;
                yield return UpgradeRoutine();
            }

            if (UpgradeInfo.UpgradeInfo_ != null) UpgradeInfo.UpgradeInfo_.Show(text);
            yield return new WaitForSeconds(0.6f);
            Help(weapon);
        }

        showing = false;
    }

    /// <summary>Spelets hjälptext: första gången ett vapen går upp, och när det når högsta nivån.</summary>
    private static void Help(WeaponsUI weapon)
    {
        InfoInstructionsUI box = InfoInstructionsUI.instance;
        if (weapon == null || box == null || box.Instruction == null || box.Instruction.activeSelf || box.sound == null || box.sound.isPlaying) return;
        bool top = weapon.level >= weapon.maxLevel;
        if (!top && PlayerPrefs.GetInt("WeaponUpgradeHelp", 0) == 1) return;
        PlayerPrefs.SetInt("WeaponUpgradeHelp", 1);
        box.SetInstruction(top ? "You've upgraded this weapon to its maximum power!" : "Your weapon has upgraded! Weapons upgrade automatically when they are used frequently.");
    }

    /// <summary>
    /// Visar uppgraderings-popup och pausar spelet tillfälligt
    /// </summary>
    public void TriggerUpgradeEffect()
    {
        StartCoroutine(UpgradeRoutine());
    }

    private IEnumerator UpgradeRoutine()
    {
        if (upgrade != null) upgrade.SetActive(true);

        Time.timeScale = 0f;
        float clock = 0f;
        yield return new WaitUntil(() => (clock += Mathf.Min(Time.unscaledDeltaTime, 0.1f)) >= UpgradeWeapons.Length);
        Time.timeScale = 1f;

        if (upgrade != null) upgrade.SetActive(false);
    }
}