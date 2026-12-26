using System;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Gör ett dropship levande: det gungar, lutar sig i svängarna, rycker till av träffar,
/// börjar ryka när det är skadat och störtar när det dör.
/// Läggs till automatiskt av skeppens flygskript. Skriptet flyttar bara modellen, aldrig själva skeppet
/// (förutom när det störtar), så banor och uppdrag påverkas inte.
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

    [Header("Störtning")]
    public float crashTime = 2.2f;
    public float crashGravity = 12f;

    /// <summary>Skeppet blev träffat men lever.</summary>
    public event Action Hit;
    public bool Crashing { get; private set; }
    public Vector3 Velocity => velocity;

    const float SpringStiffness = 90f;
    const float SpringDamping = 9f;
    const float MaxShakeAngle = 22f;
    const float MaxShakeOffset = 1.2f;
    const float MaxTurnRate = 130f;
    const float SmokeBelow = 0.65f;
    const float FireBelow = 0.35f;
    const int EnemyLayer = 8;
    // Spelare, fiender, rangers och skräp stoppar inte ett störtande skepp
    const int CrashMask = ~(1 << 2 | 1 << 3 | 1 << 8 | 1 << 11 | 1 << 16 | 1 << 18);

    EnemiesHealth health;
    Transform visual;
    Vector3 basePosition;
    Quaternion baseRotation;
    bool applied;

    Vector3 lastPosition, velocity, acceleration;
    float bank, pitch, seed;
    Vector3 shake, shakeVelocity, offset, offsetVelocity;

    ParticleSystem smoke, fire;
    AudioSource effectAudio, engine;
    float nextHitSound, enginePitch;

    float crashTimer, spin;
    Vector3 crashVelocity;
    float crashRoll;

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
        engine = GetComponent<AudioSource>();
        if (engine != null) enginePitch = engine.pitch;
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

        if (Crashing) UpdateCrash(Time.deltaTime);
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

        Vector3 angles = sway + shake + new Vector3(pitch, 0f, bank + crashRoll);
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
        if (Crashing || health.health <= 0) return;

        float power = Mathf.Clamp(damage / 25f, 0.6f, 1.6f) * hitStrength;
        Vector3 away = -transform.forward;
        Camera view = Camera.main;
        if (view != null) away = (transform.position - view.transform.position).normalized;
        Nudge(away * (7f * power), 130f * power);

        if (health.SoundDamage == null && Time.time >= nextHitSound)
        {
            nextHitSound = Time.time + 0.12f;
            PlayEffect(DropshipEffects.Instance ? DropshipEffects.Instance.hitSounds : null,
                       DropshipEffects.Instance ? DropshipEffects.Instance.hitVolume : 0f);
        }

        UpdateSmoke();
        Hit?.Invoke();
    }

    void UpdateSmoke()
    {
        DropshipEffects effects = DropshipEffects.Instance;
        if (effects == null) return;

        float left = Crashing ? 0f : health.health / (float)Mathf.Max(health.maxHealth, 1);
        if (left < SmokeBelow)
        {
            if (smoke == null) smoke = CreateTrail("Rök", effects.smokeMaterial, new Color(0.18f, 0.18f, 0.18f, 0.75f), 1.6f, 1.5f, 1.5f);
            SetRate(smoke, Mathf.Lerp(45f, 12f, left / SmokeBelow));
        }
        if (left < FireBelow)
        {
            if (fire == null) fire = CreateTrail("Eld", effects.fireMaterial, new Color(1f, 0.5f, 0.12f, 0.9f), 0.45f, 1.1f, 2.5f);
            SetRate(fire, Mathf.Lerp(50f, 20f, left / FireBelow));
        }
    }

    ParticleSystem CreateTrail(string label, Material material, Color color, float lifetime, float size, float rise)
    {
        if (material == null) return null;

        GameObject holder = new GameObject(label);
        holder.transform.SetParent(visual, false);
        holder.transform.position = transform.TransformPoint(new Vector3(0f, 2.5f, -1f));

        ParticleSystem particles = holder.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.7f, lifetime * 1.3f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size * 1.4f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startSpeed = 0.4f;
        main.startColor = color;
        main.gravityModifier = -0.04f * rise;
        main.maxParticles = 200;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.7f;

        ParticleSystem.SizeOverLifetimeModule grow = particles.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 1.8f));

        ParticleSystem.ColorOverLifetimeModule fade = particles.colorOverLifetime;
        fade.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        holder.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
        return particles;
    }

    static void SetRate(ParticleSystem particles, float rate)
    {
        if (particles == null) return;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = rate;
    }

    // --- STÖRTNING ---

    /// <summary>Anropas av EnemiesHealth när skeppet dör. Skeppet snurrar mot marken och exploderar.</summary>
    public void Crash()
    {
        if (Crashing) return;
        Crashing = true;

        foreach (MonoBehaviour script in GetComponents<MonoBehaviour>())
        {
            if (script == this || script == health) continue;
            script.StopAllCoroutines();
            script.enabled = false;
        }

        spin = Random.value < 0.5f ? -1f : 1f;
        crashVelocity = Vector3.ClampMagnitude(velocity, 22f) + Vector3.up * 2.5f;
        Nudge(Vector3.zero, 160f);
        UpdateSmoke();
        Explode(0.5f, 0.5f);
    }

    void UpdateCrash(float dt)
    {
        if (dt <= 0f) return;
        crashTimer += dt;

        crashVelocity += Vector3.down * (crashGravity * dt);
        Vector3 step = crashVelocity * dt;
        Vector3 center = transform.position + Vector3.up * 1.5f;

        float turn = Mathf.Min(crashTimer * 140f, 190f) * spin;
        transform.Rotate(0f, turn * dt, 0f, Space.World);
        crashRoll = Mathf.Lerp(crashRoll, 28f * spin, 1f - Mathf.Exp(-1.8f * dt));
        if (engine != null) engine.pitch = Mathf.Lerp(enginePitch, enginePitch * 0.55f, crashTimer / crashTime);

        bool ground = crashTimer > 0.3f &&
                      Physics.Raycast(center, step.normalized, out RaycastHit hit, step.magnitude + 2.5f, CrashMask, QueryTriggerInteraction.Ignore) &&
                      !hit.transform.IsChildOf(transform);
        if (!ground) transform.position += step;
        if (!ground && crashTimer < crashTime) return;

        Explode(1f, 1f);
        // EnemiesHealth.OnDestroy skapar skeppsbitarna, bultarna och räknar av uppdraget
        if (health.ExplodePrefab == null && DropshipEffects.Instance != null) health.ExplodePrefab = DropshipEffects.Instance.debrisPrefab;
        LeaveSmoke(smoke);
        LeaveSmoke(fire);
        Destroy(gameObject);
    }

    // Röken ska tona ut i luften, inte försvinna med skeppet
    static void LeaveSmoke(ParticleSystem particles)
    {
        if (particles == null) return;
        particles.transform.SetParent(null, true);
        particles.Stop();
        Destroy(particles.gameObject, 3f);
    }

    void Explode(float scale, float volume)
    {
        DropshipEffects effects = DropshipEffects.Instance;
        if (effects == null) return;

        Vector3 center = transform.position + Vector3.up * 1.5f;
        if (effects.explosionPrefab != null)
        {
            GameObject explosion = Instantiate(effects.explosionPrefab, center, Quaternion.identity);
            explosion.SetActive(true);
            foreach (ParticleSystem part in explosion.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = part.main;
                main.loop = false;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            explosion.transform.localScale *= effects.explosionScale * scale;
            foreach (ParticleSystem part in explosion.GetComponentsInChildren<ParticleSystem>()) part.Play(false);
            Destroy(explosion, 4f);
        }

        // Egen ljudkälla, för skeppets försvinner med skeppet
        AudioClip clip = Pick(effects.explosionSounds);
        if (clip == null) return;
        GameObject speaker = new GameObject("Dropship explosion");
        speaker.transform.position = center;
        Setup3D(speaker.AddComponent<AudioSource>(), 15f, 150f).PlayOneShot(clip, effects.explosionVolume * volume);
        Destroy(speaker, clip.length + 0.5f);
    }

    void PlayEffect(AudioClip[] clips, float volume)
    {
        AudioClip clip = Pick(clips);
        if (clip == null) return;
        if (effectAudio == null)
        {
            // På ett eget barn, så att skeppets egna GetComponent<AudioSource>() inte påverkas
            GameObject holder = new GameObject("Träffljud");
            holder.transform.SetParent(transform, false);
            effectAudio = Setup3D(holder.AddComponent<AudioSource>(), 10f, 90f);
        }
        effectAudio.pitch = Random.Range(0.92f, 1.08f);
        effectAudio.PlayOneShot(clip, volume);
    }

    static AudioClip Pick(AudioClip[] clips)
    {
        return clips != null && clips.Length > 0 ? clips[Random.Range(0, clips.Length)] : null;
    }

    static AudioSource Setup3D(AudioSource source, float near, float far)
    {
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = near;
        source.maxDistance = far;
        source.dopplerLevel = 0f;
        return source;
    }
}
