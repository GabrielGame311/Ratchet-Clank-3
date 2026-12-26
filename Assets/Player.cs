using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.SceneManagement;

public class Player : MonoBehaviour
{
    public int maxHealth;
    public int currentHealth;

  
    
    public static Player Player_;
    public Animator anime;
    public Animator fade;
    private CharacterController controller;
    public string SceneLoad;
    float st = 0;
    public bool Dielava = false;

    [Header("Träffreaktion")]
    [Tooltip("Så länge Ratchet är odödlig efter en träff (sekunder)")]
    public float hurtInvulnerability = 0.8f;
    public Color hurtColor = new Color(1f, 0.25f, 0.2f);
    public AudioClip[] hurtSounds;
    [Tooltip("Skada från och med det här värdet dödar alltid (lava, fisk, stup)")]
    public int unblockableDamage = 100;

    public bool IsDead { get; private set; }

    const float FlinchTime = 0.3f;
    const float FlinchAngle = 28f;
    const float BlinkInterval = 0.08f;
    const string SpinePath = "Armature/Skel0/Skel1/Skel2/Skel3";

    float hurtTimer;
    float flinchTimer;
    Transform spine;
    AudioSource audioSource;
    Renderer[] bodyRenderers;
    MaterialPropertyBlock hurtBlock;
    bool tinted;

    private void Start()
    {

       

        Player_ = GetComponent<Player>();

        fade = GameObject.Find("fade").GetComponent<Animator>();



        maxHealth = currentHealth;

        audioSource = GetComponent<AudioSource>();
        hurtBlock = new MaterialPropertyBlock();
        if (anime != null)
        {
            spine = anime.transform.Find(SpinePath);
            bodyRenderers = anime.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        }
        



       
        

        controller = GetComponent<CharacterController>();
        CharacterController cc = controller;
        

        Debug.Log($"[PLAYER START] TempCheckpoint.HasCheckpoint = {TempCheckpoint.HasCheckpoint}");

        if (TempCheckpoint.HasCheckpoint)
        {
            if (cc != null) cc.enabled = false;
            transform.position = TempCheckpoint.CheckpointPos;
            transform.rotation = TempCheckpoint.CheckpointRot;
            Debug.Log($"[PLAYER] Flyttad till TempCheckpoint: {TempCheckpoint.CheckpointPos}");
        }
        else
        {
            // Om du har en SpawnPoint i scenen:
            GameObject spawnPoint = GameObject.FindWithTag("SpawnPoint");
            if (spawnPoint != null)
            {
                transform.position = spawnPoint.transform.position;
                transform.rotation = spawnPoint.transform.rotation;
                Debug.Log($"[PLAYER] Flyttad till Start SpawnPoint: {spawnPoint.transform.position}");
            }
            else
            {
                Debug.Log($"[PLAYER] Ingen SpawnPoint hittades, står kvar på scenens placering: {transform.position}");
            }
        }

        Physics.SyncTransforms();

        if (cc != null) cc.enabled = true;
    }






    private void Update()
    {
        UpdateHurtBlink();

       HealthBar.HealthBar_.SetMaxHealth(maxHealth);
        HealthBar.HealthBar_.SetHealth(currentHealth);
       // HealthBar.HealthBar_.HealthText_.text = currentHealth.ToString() + " / " + maxHealth.ToString();


       HealthBar.HealthBar_.HealthText_.text =
        $"<size={HealthBar.HealthBar_.Front_HPSize}>{currentHealth.ToString("D")}</size> " +
        $"<size={HealthBar.HealthBar_.Front_MaxHPSize}>/{maxHealth.ToString("D")}</size>";


        




        if (transform.position.y < -1 && !IsDead)
        {
            Fall();
        }


        float threshold = GetHealthWarningThreshold(maxHealth);

        if (currentHealth < threshold)
        {
            HealthBar.HealthBar_.GetComponent<Animation>().Play();
        }


    }

    private void LateUpdate()
    {
        // Ryck i överkroppen ovanpå den animation som spelas, så att Ratchet kan fortsätta springa
        if (flinchTimer <= 0f || Time.deltaTime <= 0f) return;
        flinchTimer -= Time.deltaTime;
        if (spine == null || IsDead) return;

        float t = 1f - Mathf.Clamp01(flinchTimer / FlinchTime);
        float angle = FlinchAngle * Mathf.Sin(Mathf.Sqrt(t) * Mathf.PI); // Snabbt bakåt, mjukt tillbaka
        spine.rotation = Quaternion.AngleAxis(-angle, transform.right) * spine.rotation;
    }

    void UpdateHurtBlink()
    {
        if (hurtTimer > 0f) hurtTimer -= Time.deltaTime;

        bool tint = hurtTimer > 0f && Mathf.FloorToInt((hurtInvulnerability - hurtTimer) / BlinkInterval) % 2 == 0;
        if (tint == tinted || bodyRenderers == null) return;
        tinted = tint;

        hurtBlock.SetColor("_BaseColor", hurtColor);
        hurtBlock.SetColor("_Color", hurtColor);
        foreach (Renderer body in bodyRenderers)
            if (body != null) body.SetPropertyBlock(tint ? hurtBlock : null);
    }

    float GetHealthWarningThreshold(float maxHealth)
    {
        if (maxHealth >= 50)
            return 20; // Fixed value for most cases
        else
            return maxHealth * 0.6f; // 50% for very low max health
    }

    void Fall()
    {


        Deads();
        
        anime.SetTrigger("Fall");
    }

    public void TakeDamage(int damage)
    {
        if (IsDead) return;

        // Kort odödlighet, annars tar fiender som träffar varje bildruta all hälsa på en gång
        bool deadly = Dielava || damage >= unblockableDamage;
        if (hurtTimer > 0f && !deadly) return;

        int reducedDamage = damage;
        AllGameData gameData = GameObject.FindObjectOfType<AllGameData>();

        switch (gameData != null ? gameData.Armor : 0)
        {
            case 1:
                reducedDamage -= 2;
                break;
            case 2:
                reducedDamage -= 4;
                break;
            case 3:
                reducedDamage -= 6;
                break;
            case 4:
                reducedDamage -= 8;
                break;
            default:
                // Armor 0 = ingen reduktion
                break;
        }

        // Skadan f�r aldrig vara mindre �n 1
        reducedDamage = Mathf.Max(reducedDamage, 1);

        currentHealth -= reducedDamage;

        if (currentHealth > 0)
        {
            hurtTimer = hurtInvulnerability;
            flinchTimer = FlinchTime;
            if (audioSource != null && hurtSounds != null && hurtSounds.Length > 0)
                audioSource.PlayOneShot(hurtSounds[Random.Range(0, hurtSounds.Length)]);
        }

        deadanime();
    }

    private int CalculateDamage(int baseDamage, int armorLevel)
    {
        // Enkel exempel-logik: varje armor-niv� minskar skadan med t.ex. 10%
        float reductionFactor = 1f - (armorLevel * 0.1f); // Armor 1 = 10%, Armor 2 = 20%, osv
        reductionFactor = Mathf.Clamp(reductionFactor, 0.1f, 1f); // undvik att reducera helt till 0

        return Mathf.CeilToInt(baseDamage * reductionFactor);
    }


    public void  GetHealth(int health)
    {
        currentHealth += health;
        HealthBar.HealthBar_.SetHealth(currentHealth);
        HealthBar.HealthBar_.HealthText_.text = currentHealth.ToString();
    }

    void deadanime()
    {
        if (currentHealth <= 0)
        {
            currentHealth = 0;
            
            if(Dielava)
            {
                anime.SetTrigger("LavaDead");
            }
            else
            {
                controller.enabled = false;
                PlayDeath();
            }
            Deads();
        }


        
    }

    void PlayDeath()
    {
        // Direkt till dödsanimationen, triggern fungerar bara från vissa lägen
        int state = Animator.StringToHash("Dead");
        if (anime.HasState(0, state)) anime.CrossFadeInFixedTime(state, 0.1f, 0, 0f);
        else anime.SetTrigger("Dead");
    }

    public void Deads()
    {
        if (IsDead) return;
        IsDead = true;
        StartCoroutine(dead());
       
    }



    IEnumerator dead()
    {
        
        
        yield return new WaitForSeconds(3);

        fade.SetBool("Fade", true);
        yield return new WaitForSeconds(1.1f);

        ShipMenuTrigger.ReloadSceneOnDeath();
       UnityEngine.SceneManagement.SceneManager.LoadScene(
            UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex
        );
        fade.SetBool("Fade", false);

    }


}
