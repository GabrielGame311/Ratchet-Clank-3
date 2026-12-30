using System;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Gör ett dropship levande: det gungar, lutar sig i svängarna, rycker till av träffar
/// och sprängs i luften när det dör, som i originalspelet.
/// Läggs till automatiskt av skeppens flygskript. Skriptet flyttar bara modellen, aldrig själva skeppet,
/// så banor och uppdrag påverkas inte.
/// </summary>
[DefaultExecutionOrder(-50)]
public class DropshipReaction : MonoBehaviour
{
    [Header("Svävning")]
    public float hoverHeight = 0.3f;
    public float hoverTilt = 2.5f;
    [Tooltip("Hur mycket skeppet lutar sig åt sidan när det glider i sidled")]
    public float maxBank = 22f;
    [Tooltip("Hur mycket nosen dyker vid gas och reser sig vid inbromsning")]
    public float maxPitch = 14f;

    [Header("Träffar")]
    [Tooltip("1 = normalt ryck. 0 stänger av")]
    public float hitStrength = 1f;

    /// <summary>Skeppet blev träffat men lever.</summary>
    public event Action Hit;
    public bool Exploded { get; private set; }

    const float SpringStiffness = 90f;
    const float SpringDamping = 9f;
    const float MaxShakeAngle = 22f;
    const float MaxShakeOffset = 1.2f;
    const float MaxTurnRate = 130f;
    const int EnemyLayer = 8;

    EnemiesHealth health;
    Transform visual;
    Vector3 basePosition;
    Quaternion baseRotation;
    bool applied;

    Vector3 lastPosition, velocity, acceleration;
    float bank, pitch, seed;
    Vector3 shake, shakeVelocity, offset, offsetVelocity;

    float nextHitSound;

    public static DropshipReaction Attach(GameObject ship)
    {
        return ship.TryGetComponent(out DropshipReaction reaction) ? reaction : ship.AddComponent<DropshipReaction>();
    }

    /// <summary>Vrider skeppet mjukt mot en riktning, men aldrig snabbare än ett tungt skepp klarar.</summary>
    public static void Turn(Transform ship, Quaternion rotation, float speed)
    {
        float angle = Quaternion.Angle(ship.rotation, rotation);
        if (angle < 0.01f) return;
        float share = Mathf.Min(1f - Mathf.Exp(-speed * Time.deltaTime), MaxTurnRate * Time.deltaTime / angle);
        ship.rotation = Quaternion.Slerp(ship.rotation, rotation, share);
    }

    void Awake()
    {
        health = GetComponent<EnemiesHealth>();
        seed = Random.value * 100f;
        lastPosition = transform.position;

        Animator animator = GetComponentInChildren<Animator>();
        Renderer body = GetComponentInChildren<Renderer>();
        visual = animator != null ? animator.transform : body != null ? body.transform : transform;

        if (health != null)
        {
            MakeHittable();
            health.Damaged += OnDamaged;
        }
    }

    void OnDestroy()
    {
        if (health != null) health.Damaged -= OnDamaged;
    }

    /// <summary>Vapnen letar efter taggen Enemie och EnemiesHealth på samma objekt som träffytan.</summary>
    void MakeHittable()
    {
        if (CompareTag("Untagged")) gameObject.tag = "Enemie";
        if (gameObject.layer == 0) gameObject.layer = EnemyLayer;

        bool solid = false;
        foreach (Collider own in GetComponents<Collider>())
            if (own.enabled && !own.isTrigger) solid = true;

        // Stora triggerzoner på skeppet stoppar skott långt innan de når fram
        foreach (Collider own in GetComponents<Collider>())
            if (own.isTrigger) own.enabled = false;

        if (solid) return;

        foreach (BoxCollider box in GetComponentsInChildren<BoxCollider>())
        {
            if (box.isTrigger) continue;

            Vector3 half = box.size * 0.5f;
            Bounds bounds = new Bounds(transform.InverseTransformPoint(box.transform.TransformPoint(box.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = box.center + new Vector3((i & 1) == 0 ? half.x : -half.x, (i & 2) == 0 ? half.y : -half.y, (i & 4) == 0 ? half.z : -half.z);
                bounds.Encapsulate(transform.InverseTransformPoint(box.transform.TransformPoint(corner)));
            }

            BoxCollider target = gameObject.AddComponent<BoxCollider>();
            target.center = bounds.center;
            target.size = bounds.size;
            box.enabled = false;
            if (GetComponent<Rigidbody>() == null) gameObject.AddComponent<Rigidbody>().isKinematic = true;
            return;
        }
    }

    void Update()
    {
        // Ta bort förra bildens gungning innan animation och flygskript kör, så att den inte adderas på sig själv
        if (applied)
        {
            visual.localPosition = basePosition;
            visual.localRotation = baseRotation;
            applied = false;
        }
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        MeasureMotion(dt);
        StepSpring(dt);

        // Lugnare gungning i hög fart
        float calm = Mathf.Lerp(1f, 0.35f, velocity.magnitude / 25f);
        float t = Time.time;
        Vector3 hover = new Vector3(Noise(t * 0.45f, 0f) * 0.5f, Noise(t * 0.6f, 10f), Noise(t * 0.4f, 20f) * 0.5f) * (hoverHeight * calm);
        Vector3 sway = new Vector3(Noise(t * 0.5f, 30f), Noise(t * 0.35f, 40f) * 0.6f, Noise(t * 0.55f, 50f)) * (hoverTilt * calm);

        Vector3 angles = sway + shake + new Vector3(pitch, 0f, bank);
        Quaternion tilt = transform.rotation * Quaternion.Euler(angles) * Quaternion.Inverse(transform.rotation);
        Vector3 move = transform.rotation * hover + offset;

        basePosition = visual.localPosition;
        baseRotation = visual.localRotation;
        applied = true;
        Vector3 pivot = transform.position;
        visual.position = pivot + tilt * (visual.position - pivot) + move;
        visual.rotation = tilt * visual.rotation;
    }

    // -1..1, mjukt och aldrig exakt likadant
    float Noise(float time, float channel) { return Mathf.PerlinNoise(seed + time, channel) * 2f - 1f; }

    void MeasureMotion(float dt)
    {
        Vector3 raw = (transform.position - lastPosition) / dt;
        lastPosition = transform.position;
        if (raw.magnitude > 200f) return; // Skeppet flyttades, det flög inte

        Vector3 before = velocity;
        velocity = Vector3.Lerp(velocity, raw, 1f - Mathf.Exp(-10f * dt));
        acceleration = Vector3.Lerp(acceleration, (velocity - before) / dt, 1f - Mathf.Exp(-6f * dt));

        Quaternion inverse = Quaternion.Inverse(transform.rotation);
        Vector3 localVelocity = inverse * velocity;
        Vector3 localAcceleration = inverse * acceleration;

        float follow = 1f - Mathf.Exp(-5f * dt);
        bank = Mathf.Lerp(bank, Mathf.Clamp(-localVelocity.x * 1.3f - localAcceleration.x * 0.3f, -maxBank, maxBank), follow);
        pitch = Mathf.Lerp(pitch, Mathf.Clamp(localAcceleration.z * 0.6f, -maxPitch, maxPitch), follow);
    }

    void StepSpring(float dt)
    {
        // Små steg så att fjädern beter sig lika i låg bildhastighet
        for (float left = Mathf.Min(dt, 0.1f); left > 0f; left -= 0.01f)
        {
            float step = Mathf.Min(left, 0.01f);
            shakeVelocity += (-SpringStiffness * shake - SpringDamping * shakeVelocity) * step;
            shake += shakeVelocity * step;
            offsetVelocity += (-SpringStiffness * offset - SpringDamping * offsetVelocity) * step;
            offset += offsetVelocity * step;
        }
        shake = Vector3.ClampMagnitude(shake, MaxShakeAngle);
        offset = Vector3.ClampMagnitude(offset, MaxShakeOffset);
    }

    /// <summary>Knuffar till modellen, t.ex. rekyl från kanonerna eller när en fiende hoppar ut.</summary>
    public void Nudge(Vector3 worldPush, float turn)
    {
        offsetVelocity += worldPush;
        shakeVelocity += new Vector3(Random.Range(-0.5f, 0.5f), Random.Range(-0.4f, 0.4f), Random.value < 0.5f ? -1f : 1f) * turn;
    }

    // --- TRÄFFAR ---

    void OnDamaged(int damage)
    {
        if (Exploded || health.health <= 0) return;

        float power = Mathf.Clamp(damage / 25f, 0.6f, 1.6f) * hitStrength;
        Vector3 away = -transform.forward;
        Camera view = Camera.main;
        if (view != null) away = (transform.position - view.transform.position).normalized;
        Nudge(away * (7f * power), 130f * power);

        DropshipEffects effects = DropshipEffects.Instance;
        if (effects != null && health.SoundDamage == null && Time.time >= nextHitSound)
        {
            nextHitSound = Time.time + 0.12f;
            ShipEffects.Sound(transform.position, effects.hitSounds, effects.hitVolume, 10f, 90f);
        }

        Hit?.Invoke();
    }

    /// <summary>Anropas av EnemiesHealth när skeppet dör. Bultar, XP och uppdrag sköts i EnemiesHealth.OnDestroy.</summary>
    public void Explode()
    {
        if (Exploded) return;
        Exploded = true;

        ShipEffects.ExplodeShip(transform, velocity, health.ExplodePrefab);
        if (DropshipEffects.Instance != null) health.ExplodePrefab = null; // Bitarna är redan utslängda
        Destroy(gameObject);
    }
}
