using UnityEngine;

public class WeaponAmmos : MonoBehaviour
{
    [Header("Ammo Settings")]
    public int maxAmmo;
    public int ammo; // Sätts till maxAmmo som standard
    public int havePrice;

    [Header("Weapon Type")]
    public bool isGun = true;

    [Header("Stå stilla när man skjuter")]
    [Tooltip("Sekunder som Ratchet står stilla vid varje skott. 0 = han kan springa och skjuta")]
    public float standStillTime = 0f;
    [Tooltip("Läget i Ratchets Animator som spelas vid skottet, t.ex. ShotgunShoot")]
    public string shootState;

    // Egenskaper för bakåtkompatibilitet
    public int Ammo { get => ammo; set => ammo = value; }
    public int MaxAmmo { get => maxAmmo; set => maxAmmo = value; }

    private Animator anime;
    private WeaponsUI weaponsUI;
    private bool hasShootTrigger;

    /// <summary>true om det senaste skottet spelade shootState.</summary>
    public bool PlayedShootState { get; private set; }

    private void Awake()
    {
        anime = GetComponentInParent<Animator>();
        weaponsUI = GetComponent<WeaponsUI>();

        // Ladda sparad ammo från PlayerPrefs eller sätt till MaxAmmo
        LoadAmmoData();

        if (anime != null)
        {
            foreach (AnimatorControllerParameter parameter in anime.parameters)
            {
                if (parameter.name == "Shoot") hasShootTrigger = true;
            }
        }
    }

    private void OnEnable()
    {
        // Varje gång vapnet tas fram, eftersom skiftnyckeln och andra vapen ändrar hållningen
        if (anime != null) anime.SetBool("Gun", isGun);
    }

    /// <summary>
    /// Laddar sparad ammo från PlayerPrefs vid start
    /// </summary>
    public void LoadAmmoData()
    {
        if (weaponsUI != null)
        {
            if (PlayerPrefs.HasKey($"Ammo_{weaponsUI.weaponID}"))
            {
                //ammo = PlayerPrefs.GetInt($"Ammo_{weaponsUI.weaponID}");
                //maxAmmo = PlayerPrefs.GetInt($"MaxAmmo_{weaponsUI.weaponID}", maxAmmo);
                ammo = maxAmmo;
            }
            else
            {
                // Om inget finns sparat startar vapnet med fullt magasin
                ammo = maxAmmo;
            }
        }
        else
        {
            // Säkerhetskoll om WeaponsUI saknas
            if (ammo <= 0 && maxAmmo > 0)
            {
                ammo = maxAmmo;
            }
        }
    }

    /// <summary>
    /// Fyller på alla skott till MaxAmmo
    /// </summary>
    public void RefillAmmo()
    {
        ammo = maxAmmo;
        SaveAmmoData();
    }

    /// <summary>
    /// Avfyrar ett skott om det finns ammunition kvar
    /// </summary>
    public bool TryShoot()
    {
        if (ammo <= 0)
        {
            Debug.Log("Slut på ammo!");
            return false;
        }

        ammo--;

        if (anime != null && hasShootTrigger)
        {
            anime.SetTrigger("Shoot");
        }

        RatchetController ratchet = RatchetController.RatchetController_;
        PlayedShootState = standStillTime > 0f && ratchet != null && ratchet.StopToShoot(standStillTime, shootState);

        SaveAmmoData();
        return true;
    }

    /// <summary>
    /// Sparar ammo säkert i PlayerPrefs
    /// </summary>
    public void SaveAmmoData()
    {
        if (weaponsUI != null)
        {
            PlayerPrefs.SetInt($"MaxAmmo_{weaponsUI.weaponID}", maxAmmo);
            PlayerPrefs.SetInt($"Ammo_{weaponsUI.weaponID}", ammo);
            PlayerPrefs.Save();
        }
    }
}