using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Eld, rök och splitter för skeppsstriderna, byggt efter originalspelets Hovership-uppdrag.
/// Material, ljud och skeppsbitar hämtas från DropshipEffects.
/// </summary>
public static class ShipEffects
{
    static readonly Color Yellow = new Color(1f, 0.85f, 0.35f, 1f);
    static readonly Color Orange = new Color(1f, 0.45f, 0.1f, 1f);
    static readonly Color DarkSmoke = new Color(0.2f, 0.17f, 0.15f, 0.7f);

    const int DebrisLayer = 16;
    const int PlayerLayer = 3;
    const float DebrisLife = 4f;

    /// <summary>Eldklotet där en raket slår in. Skeppet lever vidare.</summary>
    public static void Hit(Vector3 point)
    {
        DropshipEffects effects = DropshipEffects.Instance;
        if (effects == null) return;

        Burst(point, effects.fireMaterial, 10, 0.35f, 2.6f, 2.5f, 0f, Yellow, Orange);
        Burst(point, effects.fireMaterial, 14, 0.7f, 0.35f, 9f, 0.6f, Yellow, Orange);
        Burst(point, effects.smokeMaterial, 5, 1.1f, 2f, 1.5f, -0.05f, DarkSmoke, DarkSmoke);
    }

    /// <summary>Hela skeppet sprängs i luften: eldklot, ring, gnistregn och brinnande bitar.</summary>
    public static void ExplodeShip(Transform ship, Vector3 velocity, Transform debrisPrefab)
    {
        DropshipEffects effects = DropshipEffects.Instance;
        if (effects == null) return;

        Vector3 center = ship.position + Vector3.up * 1.5f;
        Burst(center, effects.fireMaterial, 28, 0.55f, 6f, 7f, 0f, Yellow, Orange);
        Burst(center, effects.fireMaterial, 70, 1.3f, 0.5f, 15f, 0.5f, Yellow, Orange);
        Burst(center, effects.smokeMaterial, 10, 1.8f, 4f, 3f, -0.03f, DarkSmoke, DarkSmoke);
        Ring(center, effects.fireMaterial);

        if (effects.explosionPrefab != null)
        {
            GameObject flash = Object.Instantiate(effects.explosionPrefab, center, Quaternion.identity);
            foreach (ParticleSystem part in flash.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = part.main;
                main.loop = false;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            flash.transform.localScale *= effects.explosionScale;
            Object.Destroy(flash, 4f);
        }

        Sound(center, effects.explosionSounds, effects.explosionVolume, 15f, 180f);
        ThrowDebris(ship, center, velocity, debrisPrefab != null ? debrisPrefab : effects.debrisPrefab, effects);
    }

    static void ThrowDebris(Transform ship, Vector3 center, Vector3 velocity, Transform prefab, DropshipEffects effects)
    {
        if (prefab == null) return;

        Transform debris = Object.Instantiate(prefab, ship.position, ship.rotation);
        Object.Destroy(debris.gameObject, DebrisLife);

        // Bitarnas fart sätts här nedanför. Cracked sköter bara borttoningen
        foreach (Cracked cracked in debris.GetComponentsInChildren<Cracked>()) cracked.explosionForce = 0f;

        foreach (Renderer part in debris.GetComponentsInChildren<Renderer>())
            foreach (Material material in part.materials) material.color = new Color(0.22f, 0.2f, 0.18f, 1f);

        int burning = 0;
        foreach (Rigidbody piece in debris.GetComponentsInChildren<Rigidbody>())
        {
            piece.gameObject.layer = DebrisLayer;
            piece.excludeLayers = 1 << PlayerLayer; // Bitarna ska inte knuffa bort spelarens skepp

            // Samma modell kan ha alla bitar i samma punkt, så mät från bitens egen mitt
            Vector3 outward = piece.worldCenterOfMass - center;
            outward = (outward.normalized + Random.insideUnitSphere * 0.6f).normalized;
            piece.linearVelocity = velocity * 0.5f + outward * Random.Range(5f, 11f) + Vector3.up * Random.Range(3f, 8f);
            piece.angularVelocity = Random.insideUnitSphere * 6f;

            if (burning++ >= 4) continue;
            Trail(piece.transform, piece.worldCenterOfMass, effects.fireMaterial, Yellow, 0.45f, 0.9f, 45f);
            Trail(piece.transform, piece.worldCenterOfMass, effects.smokeMaterial, DarkSmoke, 1f, 0.9f, 25f);
        }
    }

    /// <summary>Spår som följer ett föremål och hänger kvar i luften bakom det.</summary>
    public static ParticleSystem Trail(Transform parent, Vector3 position, Material material, Color color, float life, float size, float rate)
    {
        if (material == null) return null;

        ParticleSystem particles = Create("Spår", position, material, color, color, life, size, 0.3f, -0.03f);
        particles.transform.SetParent(parent, true);
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = rate;
        return particles;
    }

    public static ParticleSystem RocketTrail(Transform rocket)
    {
        DropshipEffects effects = DropshipEffects.Instance;
        return effects == null ? null : Trail(rocket, rocket.position, effects.smokeMaterial, new Color(0.45f, 0.36f, 0.28f, 0.6f), 0.9f, 0.8f, 90f);
    }

    /// <summary>Släpper spåret så att det tonar ut i luften i stället för att försvinna med föremålet.</summary>
    public static void Release(ParticleSystem trail)
    {
        if (trail == null) return;
        trail.transform.SetParent(null, true);
        trail.Stop();
        Object.Destroy(trail.gameObject, 3f);
    }

    static void Burst(Vector3 position, Material material, int count, float life, float size, float speed, float gravity, Color from, Color to)
    {
        if (material == null) return;
        ParticleSystem particles = Create("Smäll", position, material, from, to, life, size, speed, gravity);
        particles.Emit(count);
        Object.Destroy(particles.gameObject, life * 2f);
    }

    static void Ring(Vector3 position, Material material)
    {
        if (material == null) return;
        ParticleSystem particles = Create("Ring", position, material, Yellow, Orange, 0.45f, 1.1f, 24f, 0f);

        ParticleSystem.MainModule main = particles.main;
        main.startSpeed = 24f; // Alla lika fort, annars blir det ingen ring
        main.startLifetime = 0.45f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 1f;
        shape.radiusThickness = 0f;
        particles.transform.rotation = Quaternion.Euler(90f + Random.Range(-35f, 35f), Random.Range(0f, 360f), 0f);

        particles.Emit(160);
        Object.Destroy(particles.gameObject, 1f);
    }

    static ParticleSystem Create(string label, Vector3 position, Material material, Color from, Color to, float life, float size, float speed, float gravity)
    {
        GameObject holder = new GameObject(label);
        holder.transform.position = position;
        ParticleSystem particles = holder.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = particles.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life * 1.3f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed * 1.2f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;
        main.gravityModifier = gravity;
        main.maxParticles = 300;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.3f;

        ParticleSystem.ColorOverLifetimeModule fade = particles.colorOverLifetime;
        fade.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(from, 0f), new GradientColorKey(to, 0.6f) },
                         new[] { new GradientAlphaKey(from.a, 0f), new GradientAlphaKey(to.a * 0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        holder.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
        return particles;
    }

    public static void Sound(Vector3 position, AudioClip[] clips, float volume, float near, float far)
    {
        if (clips == null || clips.Length == 0) return;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null) return;

        // Egen ljudkälla, för skeppets försvinner med skeppet
        GameObject speaker = new GameObject("Skeppsljud");
        speaker.transform.position = position;
        AudioSource source = speaker.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = near;
        source.maxDistance = far;
        source.dopplerLevel = 0f;
        source.pitch = Random.Range(0.94f, 1.06f);
        source.PlayOneShot(clip, volume);
        Object.Destroy(speaker, clip.length * 1.2f + 0.2f);
    }
}
