using UnityEngine;

public class WeaponsUI : MonoBehaviour
{
    [Header("Weapon Info")]
    public string weaponName;
    public int weaponID;
    public Sprite weaponImg;

    [Header("Level Settings")]
    public int level = 1;
    public int maxLevel = 5;
    public float currentXP;
    public float xpRequiredForNextLevel = 100f;
    public Sprite WeaponImg => weaponImg;
    [Header("Upgrade Bonuses")]
    public int maxAmmoPerLevel = 20;
    public int ammoBonusOnLevelUp = 80;
    public string[] upgradeInfoLevel;

    private WeaponAmmos weaponAmmos;

    private void Awake()
    {
        weaponAmmos = GetComponent<WeaponAmmos>();
    }

    private void Start()
    {
        if (string.IsNullOrEmpty(weaponName))
        {
            weaponName = gameObject.name;
        }

        // Ladda sparad progresstext och level
        level = PlayerPrefs.GetInt($"WeaponLevel_{weaponID}", 1);

        // De högre nivåernas större magasin gäller även nästa gång spelet startas
        if (weaponAmmos != null && level > 1)
        {
            weaponAmmos.MaxAmmo += maxAmmoPerLevel * (level - 1);
            weaponAmmos.Ammo = weaponAmmos.MaxAmmo;
        }
    }

    private int shownLevel;

    private void Update()
    {
        // Nivån kan ändras av XP, av sparfilen eller i Inspector. Vapnet får de delar nivån har i spelet
        if (shownLevel == level) return;
        shownLevel = level;
        WeaponLevels.Show(gameObject, level);
    }

    private void OnEnable()
    {
        // Registrera detta vapen som det aktiva i HUD:en när det tas fram
        if (WeaponAmmoCount.Instance != null && weaponAmmos != null)
        {
            WeaponAmmoCount.Instance.SetActiveWeapon(weaponAmmos);
        }
    }

    /// <summary>
    /// Anropas när vapnet delar ut skada eller dödar fiender för att ge XP.
    /// </summary>
    public void AddXP(float amount)
    {
        if (level >= maxLevel) return;

        // Fienderna ger en del av en nivå: 0.5 är en halv nivå, 0.03 en trettiondel
        currentXP += amount * xpRequiredForNextLevel;

        // Uppdatera Level-slidern i UI om den finns
        if (LevelWeapon.levelWeapon_ != null && LevelWeapon.levelWeapon_.Level_Slider != null)
        {
            LevelWeapon.levelWeapon_.Level_Slider.fillAmount = currentXP / xpRequiredForNextLevel;
        }

        // Kontrollera om vapnet går upp i level
        if (currentXP >= xpRequiredForNextLevel)
        {
            LevelUp();
        }
    }

    private void LevelUp()
    {
        if (level >= maxLevel) return;

        level++;
        currentXP = 0f;

        // Återställ XP-slidern
        if (LevelWeapon.levelWeapon_ != null && LevelWeapon.levelWeapon_.Level_Slider != null)
        {
            LevelWeapon.levelWeapon_.Level_Slider.fillAmount = (level >= maxLevel) ? 1f : 0f;
        }

        // Höj max ammo och ge bonusammunition
        if (weaponAmmos != null)
        {
            weaponAmmos.MaxAmmo += maxAmmoPerLevel;
            weaponAmmos.Ammo = Mathf.Min(weaponAmmos.Ammo + ammoBonusOnLevelUp, weaponAmmos.MaxAmmo);
        }

        // Spara ny level
        PlayerPrefs.SetInt($"WeaponLevel_{weaponID}", level);
        PlayerPrefs.Save();

        // Uppgraderingsscenen, ljuset runt Ratchet och texten. Körs i HUD:en så att den inte avbryts om vapnet byts
        if (LevelWeapon.levelWeapon_ != null) LevelWeapon.levelWeapon_.ShowLevelUp(this, UpgradeText());
    }

    /// <summary>Sista nivåns namn i spelet.</summary>
    private static readonly string[,] FinalNames =
    {
        { "Shock Blaster", "Shock Cannon" }, { "Nitro Launcher", "Nitro Eruptor" }, { "N60 Storm", "N90 Hurricane" }, { "Infector", "Infecto Bomb" },
        { "Plasma Whip", "Quantum Whip" }, { "Suck Cannon", "Vortex Cannon" }, { "Spitting Hydra", "Tempest" }, { "Agents of Doom", "Agents of Dread" },
        { "Annihilator", "Decimator" }, { "Flux Rifle", "Splitter Rifle" }, { "Rift Inducer", "Rift Ripper" }, { "Holoshield Glove", "Ultrashield Glove" },
        { "Disk Blade Gun", "Multi Disk Gun" }, { "Qwack-O-Ray", "Qwack-O-Blitzer" },
        { "Bouncer", "Heavy Bouncer" }, { "Miniturret Glove", "Megaturret Glove" }
    };

    /// <summary>Objektens namn och vad vapnen heter i spelet.</summary>
    private static readonly string[,] GameNames =
    {
        { "soutgun", "Shock Blaster" }, { "Granade_shooter", "Nitro Launcher" }, { "Shooter", "N60 Storm" }, { "InfectorObj", "Infector" },
        { "Gun_Ball", "Bouncer" }, { "TorretsHand", "Miniturret Glove" }
    };

    private string GameName()
    {
        for (int i = 0; i < GameNames.GetLength(0); i++)
            if (weaponName == GameNames[i, 0]) return GameNames[i, 1];
        return weaponName.Replace('_', ' ');
    }

    private string UpgradeText()
    {
        const string Start = "You upgraded to the ";
        int line = level - 2;
        string text = upgradeInfoLevel != null && line >= 0 && line < upgradeInfoLevel.Length && !string.IsNullOrEmpty(upgradeInfoLevel[line])
            ? upgradeInfoLevel[line].Trim()
            : Start + GameName();

        if (level >= maxLevel)
        {
            for (int i = 0; i < FinalNames.GetLength(0); i++)
                if (text.EndsWith(FinalNames[i, 0], System.StringComparison.OrdinalIgnoreCase)) return $"You got the {FinalNames[i, 1]} Upgrade!";
        }

        return $"{text} V{level}!";
    }
}
