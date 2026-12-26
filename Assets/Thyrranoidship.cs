using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ThyrranoidArcShip : MonoBehaviour
{
    [Header("Weapon Settings")]
    public Transform Point1;
    public Transform Point2;
    public GameObject BulletPrefab;
    public float ShootForce = 70f;
    public float fireRate = 0.25f;           // Tid mellan varje skott (i sekunder)
    public float burstPause = 1.5f;           // Paus mellan skjut-salvor
    public int shotsPerBurst = 6;            // Hur många skott per salva

    [Header("Audio & FX")]
    public AudioClip shootSound;
    public GameObject muzzleFlashPrefab;

    [Header("Flight - Player (Flying)")]
    public float playerOrbitRadius = 30f;
    public float playerFlyHeight = 2f;

    [Header("Flight - Rangers (Ground)")]
    public float rangerOrbitRadius = 15f;
    public float rangerFlyHeight = 10f;

    [Header("Global Flight Settings")]
    public float moveSpeed = 20f;
    public float rotationSpeed = 3.0f;
    public float orbitSpeedMultiplier = 0.5f;
    public float bankingAmount = 55f;

    [Header("Undanmanöver")]
    [Tooltip("Hur mycket fortare skeppet flyger när det väjer efter en träff")]
    public float evadeBoost = 1.3f;
    public float evadeTime = 0.8f;
    [Tooltip("Minsta tid mellan undanmanövrar")]
    public float evadeCooldown = 2.5f;

    [Header("AI Logic")]
    [Tooltip("Så långt från startplatsen skeppet flyger när det inte ser något mål")]
    public float patrolRange = 80f;
    public float detectionRange = 60f;
    public LayerMask playerLayer;
    public LayerMask rangerLayer;

    private GameObject currentTarget;
    private bool hasTarget = false;
    private bool targetIsPlayer = false;
    private Collider targetCollider;
    private DropshipReaction reaction;

    // Flygning
    private Vector3 home;
    private Vector3 velocity;
    private float orbitDirection = 1f;
    private float nextManeuver;
    private float heightOffset;
    private float radiusScale = 1f;
    private float evadeUntil;
    private float nextEvade;
    private bool circling;

    // Alla beväpnade skepp i scenen, så att de kan hålla avstånd till varandra
    private static readonly List<ThyrranoidArcShip> ships = new List<ThyrranoidArcShip>();
    private const float ShipSpacing = 14f;

    // rotationSpeed är 50 i prefaben, och då vrider sig skeppet på en bildruta
    private const float MaxTurnSpeed = 4f;
    private static readonly int ShootState = Animator.StringToHash("Shoot");

    private Animator anime;
    private AudioSource audioSource;

    // Skjut-timers
    private float nextFireTime;
    private int currentBurstCount;

    void Start()
    {
        anime = GetComponentInChildren<Animator>();
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();

        home = transform.position;
        orbitDirection = Random.value < 0.5f ? -1f : 1f;

        ships.Add(this);
        reaction = DropshipReaction.Attach(gameObject);
        reaction.maxBank = bankingAmount;
        reaction.Hit += Evade;
    }

    void OnDestroy()
    {
        ships.Remove(this);
        if (reaction != null) reaction.Hit -= Evade;
    }

    void Update()
    {
        ManageTargeting();

        if (hasTarget && currentTarget != null)
        {
            HandleCombatFlight();
            HandleShootingTimer(); // Hanterar automatisk skjutning
        }
        else
        {
            Patrol();
        }
    }

    void ManageTargeting()
    {
        if (hasTarget && currentTarget != null)
        {
            float dist = Vector3.Distance(transform.position, currentTarget.transform.position);
            if (!currentTarget.activeInHierarchy || dist > detectionRange + 15f)
            {
                hasTarget = false;
                currentTarget = null;
            }
            else return;
        }

        // Prioritera Spelaren
        Collider[] players = Physics.OverlapSphere(transform.position, detectionRange, playerLayer);
        if (players.Length > 0)
        {
            currentTarget = players[0].gameObject;
            targetCollider = players[0];
            hasTarget = true;
            targetIsPlayer = true;
            return;
        }

        // Annars Rangers
        Collider[] rangers = Physics.OverlapSphere(transform.position, detectionRange, rangerLayer);
        if (rangers.Length > 0)
        {
            currentTarget = rangers[0].gameObject;
            targetCollider = rangers[0];
            hasTarget = true;
            targetIsPlayer = false;
        }
    }

    void HandleCombatFlight()
    {
        float radius = targetIsPlayer ? playerOrbitRadius : rangerOrbitRadius;
        float height = targetIsPlayer ? playerFlyHeight : rangerFlyHeight;

        if (Time.time >= nextManeuver) ChooseManeuver();

        bool evading = Time.time < evadeUntil;
        float topSpeed = moveSpeed * (evading ? evadeBoost : 1f);
        float circleSpeed = Mathf.Min(orbitSpeedMultiplier * radius, moveSpeed) * (evading ? evadeBoost : 1f);

        Circle(currentTarget.transform.position + Vector3.up * (height + heightOffset), radius * radiusScale, circleSpeed, topSpeed);
        TurnTo(currentTarget.transform.position - transform.position, rotationSpeed);
        circling = true;
    }

    // Byter håll, höjd och avstånd då och då, så att skeppet inte går som på räls
    void ChooseManeuver()
    {
        nextManeuver = Time.time + Random.Range(2.5f, 5f);
        if (Random.value < 0.4f) orbitDirection = -orbitDirection;
        heightOffset = Random.Range(-0.5f, 3.5f);
        radiusScale = Random.Range(0.8f, 1.1f);
    }

    void Evade()
    {
        if (Time.time < nextEvade) return;
        nextEvade = Time.time + evadeCooldown;
        evadeUntil = Time.time + evadeTime;
        nextManeuver = Time.time + Random.Range(1.5f, 3f);
        if (Random.value < 0.5f) orbitDirection = -orbitDirection;
        heightOffset = Random.Range(1f, 4f);
    }

    /// <summary>Flyger runt en punkt med tröghet: skeppet gasar, bromsar och glider i stället för att byta fart direkt.</summary>
    void Circle(Vector3 center, float radius, float circleSpeed, float topSpeed)
    {
        Vector3 outward = transform.position - center;
        float above = outward.y;
        outward.y = 0f;
        float distance = outward.magnitude;
        outward = distance > 0.1f ? outward / distance : transform.right;

        Vector3 wanted = Vector3.Cross(Vector3.up, outward) * (orbitDirection * circleSpeed)
                       + outward * Mathf.Clamp(radius - distance, -topSpeed, topSpeed)
                       + Vector3.down * Mathf.Clamp(above, -topSpeed * 0.6f, topSpeed * 0.6f);

        foreach (ThyrranoidArcShip other in ships)
        {
            Vector3 apart = transform.position - other.transform.position;
            float gap = apart.magnitude;
            if (other != this && gap < ShipSpacing && gap > 0.01f) wanted += apart / gap * (topSpeed * (1f - gap / ShipSpacing) * 1.5f);
        }
        Fly(Vector3.ClampMagnitude(wanted, topSpeed), topSpeed);
    }

    void Fly(Vector3 wanted, float topSpeed)
    {
        velocity = Vector3.MoveTowards(velocity, wanted, topSpeed * 1.4f * Time.deltaTime);
        transform.position += velocity * Time.deltaTime;
    }

    void TurnTo(Vector3 direction, float speed)
    {
        if (direction.sqrMagnitude < 0.01f) return;
        DropshipReaction.Turn(transform, Quaternion.LookRotation(direction), Mathf.Min(speed, MaxTurnSpeed));
    }

    // Utan mål: fortsätt framåt, men cirkla runt startplatsen i stället för att flyga bort för alltid
    void Patrol()
    {
        float speed = moveSpeed * 0.4f;
        if (!circling && (transform.position - home).sqrMagnitude < patrolRange * patrolRange)
        {
            Fly(transform.forward * speed, moveSpeed);
            return;
        }

        circling = true;
        Circle(home, patrolRange * 0.4f, speed, moveSpeed * 0.7f);
        TurnTo(new Vector3(velocity.x, 0f, velocity.z), 1.5f);
    }

    void HandleShootingTimer()
    {
        // Skjut bara när nosen pekar ungefär mot målet
        if (Time.time < nextFireTime || !FacesTarget()) return;

        Shooting();
        currentBurstCount++;

        if (currentBurstCount >= shotsPerBurst)
        {
            // Ta en paus mellan salvorna
            currentBurstCount = 0;
            nextFireTime = Time.time + burstPause;
        }
        else
        {
            // Nästa skott i samma salva
            nextFireTime = Time.time + fireRate;
        }
    }

    bool FacesTarget()
    {
        return Vector3.Angle(transform.forward, currentTarget.transform.position - transform.position) < 30f;
    }

    public void Shooting()
    {
        if (Point1) Fire(Point1);
        if (Point2) Fire(Point2);

        // Kanonerna slår bakåt och skeppet rycker till
        if (anime != null && anime.HasState(0, ShootState)) anime.Play(ShootState, 0, 0f);
        if (reaction != null) reaction.Nudge(-transform.forward * 1.2f, 10f);

        if (shootSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(shootSound);
        }
    }

    void Fire(Transform p)
    {
        if (BulletPrefab == null || p == null) return;

        Quaternion aim = p.rotation;
        if (currentTarget != null && FacesTarget())
        {
            // Sikta på målet även när skeppet gungar, med lite spridning
            Vector3 center = targetCollider != null ? targetCollider.bounds.center : currentTarget.transform.position;
            aim = Quaternion.LookRotation(center - p.position) * Quaternion.Euler(Random.Range(-1.5f, 1.5f), Random.Range(-1.5f, 1.5f), 0f);
        }

        GameObject b = Instantiate(BulletPrefab, p.position, aim);
        
        Rigidbody rb = b.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.linearVelocity = aim * Vector3.forward * ShootForce;
        }

        if (muzzleFlashPrefab != null)
        {
            GameObject flash = Instantiate(muzzleFlashPrefab, p.position, aim);
            Destroy(flash, 0.5f);
        }

        Destroy(b, 4f);
    }
}