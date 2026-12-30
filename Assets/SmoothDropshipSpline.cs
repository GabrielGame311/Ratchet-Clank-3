using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

public class SmoothDropshipSpline : MonoBehaviour
{
    [Header("Spline Settings")]
    [Tooltip("Spline-banan som skeppet följer (skickas oftast från Spawner-skriptet)")]
    public SplineContainer splinePath;

    [Tooltip("När på splinen skeppet ska stanna och släppa av fiender (0.5 = halvvägs på kurvan)")]
    [Range(0f, 1f)]
    public float dropPointTime = 0.5f;

    [Header("Movement Settings")]
    public float entrySpeed = 35f;
    public float turnSpeed = 8f;
    [Tooltip("Hur mycket skeppet lutar i kurvorna")]
    public float bankingAmount = 45f;

    [Header("R&C 3 Exit Boost Settings")]
    [Tooltip("Hur snabbt skeppet accelererar när det flyr längs slutet av splinen")]
    public float accelerationRate = 55f;
    [Tooltip("Toppfarten när skeppet dundrar iväg i rymden")]
    public float maxExitSpeed = 95f;

    [Header("Braking & Weight (Overshoot)")]
    [Tooltip("Hur mycket skeppet glider förbi landningspunkten innan det fjädrar tillbaka")]
    public float brakeOvershootAmount = 3.5f;
    [Tooltip("Hur snabbt skeppet fjädrar tillbaka till landningspunkten")]
    public float brakeSettleSpeed = 3f;

    [Header("Spawn Settings")]
    public GameObject[] enemyPrefabs = new GameObject[0];
    public Transform spawnPoint; // Var under skeppet fienderna ramlar ut
    public float timeBetweenEnemies = 0.4f;
    public float enemyLaunchForce = 14f;

    [Header("Scaling & Spawn Fix Settings")]
    public float scaleUpDuration = 0.5f;
    public float startScaleFactor = 0.15f;

    [Header("VFX & Juice")]
    public ParticleSystem[] thrusterParticles;

    private enum ShipState { Incoming, Braking, Dropping, Exiting, Finished }
    private ShipState currentState = ShipState.Incoming;

    private Animator anim;
    private DropshipReaction reaction;
    private float currentSpeed;
    private float currentDistanceAlongSpline = 0f;
    private float totalSplineLength = 1f;
    private Spline route;

    private DropshipBrake brake;
    private float brakeStartDistance;
    private float exitTime;

    private Collider[] shipColliders;
    private DropshipRoute place; // Bara när skeppet flyger till en plats med egen stoppunkt

    void Start()
    {
        anim = GetComponentInChildren<Animator>();
        currentSpeed = entrySpeed;

        reaction = DropshipReaction.Attach(gameObject);
        reaction.maxBank = bankingAmount;
        shipColliders = GetComponentsInChildren<Collider>();

        if (splinePath != null)
        {
            InitSpline(splinePath);
        }

        SetThrustersEmission(1f);
    }

    // Denna anropas automatiskt när spawner-objektet skapar skeppet
    public void InitSpline(SplineContainer path)
    {
        splinePath = path;

        // En SplineContainer kan ha flera banor, och en av dem kan vara en ensam punkt. Flyg den längsta
        route = null;
        foreach (Spline spline in splinePath.Splines)
        {
            if (route == null || spline.GetLength() > route.GetLength()) route = spline;
        }
        if (route == null)
        {
            splinePath = null;
            return;
        }
        totalSplineLength = Mathf.Max(route.GetLength(), 0.01f);
        currentDistanceAlongSpline = 0f;

        // Stäng av fysik/gravitation om skeppet har Rigidbody
        if (TryGetComponent<Rigidbody>(out var rb))
        {
            rb.isKinematic = true;
            rb.useGravity = false;
        }

        // Tvinga positionen till startpunkten på splinen direkt
        Vector3 startPos = GetSplineWorldPosition(0f);
        Vector3 startTangent = GetSplineWorldTangent(0f);

        transform.position = startPos;
        if (startTangent != Vector3.zero)
        {
            transform.rotation = Quaternion.LookRotation(startTangent);
        }
    }

    /// <summary>Flyg till en plats: stanna vid dess stoppunkt med nosen åt platsens håll.</summary>
    public void InitRoute(DropshipRoute route)
    {
        dropPointTime = route.StopTime;
        InitSpline(route.Path);
        place = route;
        // Farten och väntetiderna ställs in på platsen
        entrySpeed = currentSpeed = route.ArrivalSpeed;
        maxExitSpeed = route.LeaveSpeed;
        accelerationRate = route.LeaveAcceleration;
        timeBetweenEnemies = route.TimeBetweenEnemies;
    }

    // Så långt flyger skeppet vidare rakt fram efter ut-banan, så att det inte försvinner mitt framför en
    const float FlyOn = 60f;
    Vector3 legOffset;    // glappet mellan där skeppet står och där ut-banan börjar
    bool leavingStraight; // platsen har ingen ut-bana

    void StartDeparture()
    {
        if (place == null || !place.Separate) return;
        if (place.Departure == null || place.Departure.Spline == null || place.Departure.Spline.Count < 2)
        {
            leavingStraight = true;
            legOffset = transform.position;
            currentDistanceAlongSpline = 0f;
            return;
        }

        splinePath = place.Departure;
        route = splinePath.Spline;
        totalSplineLength = Mathf.Max(route.GetLength(), 0.01f);
        currentDistanceAlongSpline = 0f;
        dropPointTime = 0f;
        legOffset = transform.position - GetSplineWorldPosition(0f);
    }

    void LeaveStraight()
    {
        Vector3 way = (Quaternion.Euler(0f, place.Yaw, 0f) * Vector3.forward + Vector3.up * 0.35f).normalized;
        transform.position = legOffset + way * currentDistanceAlongSpline;
        DropshipReaction.Turn(transform, Quaternion.LookRotation(new Vector3(way.x, 0f, way.z)) * Quaternion.Euler(-12f, 0f, 0f), turnSpeed);
    }

    void Update()
    {
        if (splinePath == null) return;

        switch (currentState)
        {
            case ShipState.Incoming:
                FlyIn();
                break;

            case ShipState.Braking:
                HandleBraking();
                break;

            case ShipState.Dropping:
                // Själva svävandet sköts av DropshipReaction
                FollowSpline();
                break;

            case ShipState.Exiting:
                FlyOut();
                break;
        }
    }

    void FlyIn()
    {
        currentDistanceAlongSpline += currentSpeed * Time.deltaTime;

        // Börja bromsa i god tid, så att skeppet stannar mjukt vid drop-punkten
        float distanceLeft = dropPointTime * totalSplineLength - currentDistanceAlongSpline;
        if (distanceLeft <= (place != null ? place.BrakeDistance : DropshipBrake.Distance(currentSpeed)))
        {
            currentState = ShipState.Braking;
            brakeStartDistance = currentDistanceAlongSpline;
            brake = DropshipBrake.Begin(currentSpeed, distanceLeft, brakeOvershootAmount, brakeSettleSpeed);
        }

        FollowSpline();
    }

    void HandleBraking()
    {
        currentDistanceAlongSpline = brakeStartDistance + brake.Step(Time.deltaTime);
        FollowSpline();

        if (brake.Done) StartCoroutine(DropSequence());
    }

    void FlyOut()
    {
        // Rocket Boost! Gasar mjukt från stillastående och accelererar sedan längs sista delen av splinen
        exitTime += Time.deltaTime;
        float throttle = Mathf.Lerp(0.3f, 1f, exitTime / 0.6f);
        currentSpeed = Mathf.MoveTowards(currentSpeed, maxExitSpeed, accelerationRate * throttle * Time.deltaTime);
        currentDistanceAlongSpline += currentSpeed * Time.deltaTime;
        if (leavingStraight) LeaveStraight();
        else FollowSpline();

        // När skeppet nått slutet på splinen -> Försvinn
        float end = leavingStraight ? 200f : place != null ? totalSplineLength + FlyOn : totalSplineLength * 0.99f;
        if (currentDistanceAlongSpline >= end)
        {
            currentState = ShipState.Finished;
            if (TryGetComponent(out EnemiesHealth health)) health.Escaped = true;
            Destroy(gameObject);
        }
    }

    void FollowSpline()
    {
        float past = currentDistanceAlongSpline - dropPointTime * totalSplineLength;
        if (place != null && currentState != ShipState.Incoming && currentState != ShipState.Exiting)
        {
            // Glider det för långt fortsätter det rakt fram, inte in på vägen därifrån
            Vector3 stop = GetSplineWorldPosition(dropPointTime);
            Vector3 along = GetSplineWorldTangent(Mathf.Max(dropPointTime - 0.5f / totalSplineLength, 0f));
            transform.position = past > 0f ? stop + along * past : GetSplineWorldPosition(CurrentT);
            DropshipReaction.Turn(transform, Quaternion.Euler(0f, place.Yaw, 0f), turnSpeed);
            return;
        }
        transform.position = GetSplineWorldPosition(CurrentT);
        if (currentState == ShipState.Exiting && place != null)
        {
            // Mjukt från stoppet in på ut-banan, och rakt fram när den är slut
            transform.position += legOffset * Mathf.SmoothStep(1f, 0f, currentDistanceAlongSpline / 15f);
            float over = currentDistanceAlongSpline - totalSplineLength;
            if (over > 0f)
            {
                Vector3 onward = GetSplineWorldTangent(0.999f);
                onward.y = Mathf.Max(onward.y, 0.1f); // aldrig ner i marken
                transform.position += onward.normalized * over;
            }
        }
        TurnAlongSpline();
    }

    float CurrentT => Mathf.Clamp01(currentDistanceAlongSpline / totalSplineLength);

    void TurnAlongSpline()
    {
        Vector3 direction = GetSplineWorldTangent(Mathf.Min(CurrentT, 0.999f));
        Vector3 flat = new Vector3(direction.x, 0f, direction.z);
        if (flat.sqrMagnitude < 0.0001f) return;

        // Nosen följer banan, men skeppet ställer sig aldrig på högkant
        float climb = Mathf.Atan2(direction.y, flat.magnitude) * Mathf.Rad2Deg;
        Quaternion rotation = Quaternion.LookRotation(flat) * Quaternion.Euler(-Mathf.Clamp(climb, -20f, 20f), 0f, 0f);
        DropshipReaction.Turn(transform, rotation, turnSpeed);
    }

    IEnumerator DropSequence()
    {
        currentState = ShipState.Dropping;
        SetThrustersEmission(0.3f); // Minska motor-eld under hovring

        if (anim) anim.SetBool("Open", true);
        yield return new WaitForSeconds(place != null ? Mathf.Max(place.WaitBeforeDrop, 0.3f) : 0.8f);

        int number = 0;
        foreach (GameObject prefab in enemyPrefabs)
        {
            if (prefab != null)
            {
                Vector3 position = spawnPoint != null ? spawnPoint.position : transform.TransformPoint(0f, 1.642f, -3.248f);
                Quaternion rotation = spawnPoint != null ? spawnPoint.rotation : transform.rotation * Quaternion.Euler(0f, 180f, 0f);
                GameObject enemy = Instantiate(prefab, position, rotation);
                DropshipPassenger.Launch(enemy, transform, shipColliders, enemyLaunchForce, startScaleFactor, scaleUpDuration,
                    place != null ? place.Landing(position, number++) : null);
                reaction.Nudge(Vector3.up * 1.2f, 25f); // Skeppet gungar till när tyngden försvinner
                yield return new WaitForSeconds(timeBetweenEnemies);
            }
        }

        float after = place != null ? place.WaitAfterDrop : 1.2f;
        yield return new WaitForSeconds(after / 3f);
        if (anim) anim.SetBool("Open", false);
        yield return new WaitForSeconds(after * 2f / 3f);

        StartExitSequence();
    }

    void StartExitSequence()
    {
        currentState = ShipState.Exiting;
        currentSpeed = 0f;
        exitTime = 0f;
        StartDeparture();
        SetThrustersEmission(2.5f);
    }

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

    // --- Hjälpfunktioner för Unity Splines i World Space ---
    private Vector3 GetSplineWorldPosition(float t)
    {
        return splinePath.transform.TransformPoint((Vector3)SplineUtility.EvaluatePosition(route, t));
    }

    private Vector3 GetSplineWorldTangent(float t)
    {
        return splinePath.transform.TransformDirection((Vector3)SplineUtility.EvaluateTangent(route, t)).normalized;
    }
}
