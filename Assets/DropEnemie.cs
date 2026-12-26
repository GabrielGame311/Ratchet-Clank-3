using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public class SmoothDropship : MonoBehaviour
{
    public enum FinalTurn { Left, Right }

    [Header("Waypoints")]
    [Tooltip("Där skeppet ska stanna och släppa av fiender")]
    public Transform dropPoint;
    [Tooltip("En valfri punkt på vägen ut, eller lämna tom för att flyga rakt ut i rymden")]
    public Transform exitWayPoint;

    [Header("R&C 3 Exit Settings")]
    public FinalTurn finalTurnDirection = FinalTurn.Right;
    public float finalExitDistance = 250f;
    [Tooltip("Hur snabbt skeppet accelererar när det flyr")]
    public float accelerationRate = 55f; 
    [Tooltip("Toppfarten när skeppet dundrar iväg")]
    public float maxExitSpeed = 95f;     

    [Header("Movement Settings")]
    public float entrySpeed = 35f;
    public float turnSpeed = 5f;
    [Tooltip("Hur mycket skeppet lutar i svängarna")]
    public float bankingAmount = 50f; 

    [Header("Braking & Weight (Overshoot)")]
    [Tooltip("Hur mycket skeppet glider förbi drop-punkten innan det fjädrar tillbaka (ger tyngd!)")]
    public float brakeOvershootAmount = 4f;
    [Tooltip("Hur snabbt skeppet fjädrar tillbaka efter inbromsningen")]
    public float brakeSettleSpeed = 3f;

    [Header("Spawn Settings")]
    [FormerlySerializedAs("enemies")] // Äldre prefabar, t.ex. laserskeppet i Markedia
    public GameObject[] enemyPrefabs = new GameObject[0];
    [FormerlySerializedAs("SpawnPoint")]
    public Transform spawnPoint;
    public float timeBetweenEnemies = 0.4f;
    [Tooltip("Kraften fienderna skjuts ut med (båge framåt/nedåt)")]
    public float enemyLaunchForce = 14f;

    [Header("Scaling & Spawn Fix Settings")]
    public float scaleUpDuration = 0.5f;
    public float startScaleFactor = 0.15f;

    [Header("VFX & Juice (Valfritt)")]
    [Tooltip("Partikelsystem för motorerna som blir större när skeppet gasar")]
    public ParticleSystem[] thrusterParticles;
    [Tooltip("Ljudkälla för motorvrål")]
    private AudioSource audioSource;

    private enum ShipState { Incoming, Braking, Dropping, Exiting, Finished }
    private ShipState currentState = ShipState.Incoming;
    private Animator anim;
    private DropshipReaction reaction;
    private Vector3 currentTarget;
    private float currentSpeed;
    private DropshipBrake brake;
    private Vector3 brakeStart;
    private Vector3 brakeDirection;
    private Vector3 heading;
    private float exitTime;
    private bool goingToWayPoint;

    private Collider[] shipColliders;

    void Start()
    {
        anim = GetComponentInChildren<Animator>();
        audioSource = GetComponent<AudioSource>();
        currentSpeed = entrySpeed;

        reaction = DropshipReaction.Attach(gameObject);
        reaction.maxBank = bankingAmount;
        shipColliders = GetComponentsInChildren<Collider>();

        if (dropPoint == null)
        {
            Debug.LogWarning("Drop Point saknas på " + gameObject.name + ", skeppet svävar kvar där det står");
        }

        SetThrustersEmission(1f); // Normala motorpartiklar vid start
    }

    void Update()
    {
        switch (currentState)
        {
            case ShipState.Incoming:
                if (dropPoint != null) FlyIn();
                break;

            case ShipState.Braking:
                HandleBraking();
                break;

            case ShipState.Dropping:
                // Själva svävandet sköts av DropshipReaction
                if (dropPoint != null) TurnTo(dropPoint.rotation);
                break;

            case ShipState.Exiting:
                FlyOut();
                break;
        }
    }

    void FlyIn()
    {
        Vector3 toDrop = dropPoint.position - transform.position;
        float distance = toDrop.magnitude;

        if (distance <= DropshipBrake.Distance(currentSpeed) + currentSpeed * Time.deltaTime)
        {
            currentState = ShipState.Braking;
            brakeStart = transform.position;
            brakeDirection = distance > 0.01f ? toDrop / distance : transform.forward;
            brake = DropshipBrake.Begin(currentSpeed, distance, brakeOvershootAmount, brakeSettleSpeed);
            HandleBraking();
            return;
        }

        transform.position += toDrop / distance * (currentSpeed * Time.deltaTime);
        TurnTo(LookAlong(toDrop));
    }

    void HandleBraking()
    {
        transform.position = brakeStart + brakeDirection * brake.Step(Time.deltaTime);
        if (dropPoint != null) TurnTo(dropPoint.rotation);

        if (brake.Done) StartCoroutine(DropSequence());
    }

    void StartExitSequence()
    {
        currentState = ShipState.Exiting;
        SetThrustersEmission(2.5f); // Gör eld-effekten mycket större!

        // Skeppet börjar stillastående, gasar åt det håll nosen pekar och svänger sedan ut
        currentSpeed = 0f;
        exitTime = 0f;
        heading = transform.forward;

        goingToWayPoint = exitWayPoint != null;
        if (goingToWayPoint) currentTarget = exitWayPoint.position;
        else CalculateEscapeVector();
    }

    void FlyOut()
    {
        float dt = Time.deltaTime;
        exitTime += dt;

        Vector3 toTarget = currentTarget - transform.position;
        float angle = Vector3.Angle(heading, toTarget);

        // Gasa mjukt i början, och full fart först när nosen pekar ungefär rätt
        float throttle = Mathf.Lerp(0.3f, 1f, exitTime / 0.6f);
        float topSpeed = maxExitSpeed * Mathf.Lerp(1f, 0.35f, (angle - 20f) / 70f);
        currentSpeed = Mathf.MoveTowards(currentSpeed, topSpeed, accelerationRate * throttle * dt);

        // Svänger skarpare ju längre det tar, så att skeppet aldrig fastnar i en cirkel runt målet
        float turnRate = 50f + 25f * exitTime;
        heading = Vector3.RotateTowards(heading, toTarget.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);

        transform.position += heading * (currentSpeed * dt);
        TurnTo(LookAlong(heading));

        if (Vector3.Distance(transform.position, currentTarget) > Mathf.Max(5f, currentSpeed * dt * 2f)) return;

        if (goingToWayPoint)
        {
            goingToWayPoint = false;
            CalculateEscapeVector();
        }
        else
        {
            currentState = ShipState.Finished;
            if (TryGetComponent(out EnemiesHealth health)) health.Escaped = true;
            Destroy(gameObject);
        }
    }

    void CalculateEscapeVector()
    {
        Vector3 sideDir = (finalTurnDirection == FinalTurn.Right) ? transform.right : -transform.right;
        Vector3 forwardDir = transform.forward;

        // Skjut skeppet snett framåt/sidan och uppåt i rymden
        Vector3 escapeDirection = (sideDir + forwardDir + Vector3.up * 0.4f).normalized;
        currentTarget = transform.position + escapeDirection * finalExitDistance;
    }

    void TurnTo(Quaternion rotation)
    {
        DropshipReaction.Turn(transform, rotation, turnSpeed);
    }

    // Nosen följer färden, men skeppet ställer sig aldrig på högkant
    Quaternion LookAlong(Vector3 direction)
    {
        Vector3 flat = new Vector3(direction.x, 0f, direction.z);
        if (flat.sqrMagnitude < 0.0001f) return transform.rotation;
        float climb = Mathf.Atan2(direction.y, flat.magnitude) * Mathf.Rad2Deg;
        return Quaternion.LookRotation(flat) * Quaternion.Euler(-Mathf.Clamp(climb, -20f, 20f), 0f, 0f);
    }

    IEnumerator DropSequence()
    {
        currentState = ShipState.Dropping;
        SetThrustersEmission(0.3f); // Minska eld-effekten under hovring
        
        if (anim) anim.SetBool("Open", true);
        yield return new WaitForSeconds(0.8f);

        foreach (GameObject prefab in enemyPrefabs)
        {
            if (prefab != null)
            {
                Vector3 position = spawnPoint != null ? spawnPoint.position : transform.TransformPoint(0f, 1.642f, -3.248f);
                Quaternion rotation = spawnPoint != null ? spawnPoint.rotation : transform.rotation * Quaternion.Euler(0f, 180f, 0f);
                GameObject enemy = Instantiate(prefab, position, rotation);
                DropshipPassenger.Launch(enemy, transform, shipColliders, enemyLaunchForce, startScaleFactor, scaleUpDuration);
                reaction.Nudge(Vector3.up * 1.2f, 25f); // Skeppet gungar till när tyngden försvinner
                yield return new WaitForSeconds(timeBetweenEnemies);
            }
        }

        yield return new WaitForSeconds(0.4f);
        if (anim) anim.SetBool("Open", false);
        yield return new WaitForSeconds(0.8f);

        StartExitSequence();
    }

    // Ändrar partiklarnas storlek dynamiskt beroende på om vi bromsar, hovrar eller flyr!
    void SetThrustersEmission(float multiplier)
    {
        if (thrusterParticles == null) return;

        foreach (ParticleSystem ps in thrusterParticles)
        {
            if (ps != null)
            {
                var main = ps.main;
                main.startSizeMultiplier = multiplier;
            }
        }
    }
}