using UnityEngine;

/// <summary>
/// Blå lågor under båda fötterna och ljudet från Charge Boots. Läggs till av RatchetController när spelet startar.
/// </summary>
public class ChargeBootsEffects : MonoBehaviour
{
    const string LeftFoot = "Skel96";
    const string RightFoot = "Skel102";
    const float FadeIn = 0.08f;
    const float FadeOut = 0.15f;

    static readonly Color Hot = new Color(0.75f, 0.95f, 1f, 1f);
    static readonly Color Blue = new Color(0.1f, 0.45f, 1f, 1f);

    AudioSource startAudio, loopAudio;
    float loopVolume;
    Material flameMaterial;
    readonly Transform[] feet = new Transform[2];
    readonly ParticleSystem[] flames = new ParticleSystem[2];
    bool burning;

    public void Setup(Material flame, AudioClip loop, float volume)
    {
        flameMaterial = flame;
        loopVolume = volume;
        startAudio = CreateSource(null);
        loopAudio = CreateSource(loop);
        loopAudio.volume = 0f;
    }

    AudioSource CreateSource(AudioClip clip)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.clip = clip;
        source.loop = clip != null;
        return source;
    }

    /// <summary>Anropas varje bildruta. Skorna tänds när on går från false till true.</summary>
    public void SetBurning(bool on, AudioClip startSound, float startVolume)
    {
        if (on == burning) return;
        burning = on;

        if (on)
        {
            FindFeet();
            if (startSound != null) startAudio.PlayOneShot(startSound, startVolume);
        }

        for (int i = 0; i < flames.Length; i++)
        {
            if (on && feet[i] != null)
            {
                if (flames[i] == null) flames[i] = CreateFlame();
                flames[i].transform.position = feet[i].position;
                flames[i].Play();
            }
            else if (flames[i] != null)
            {
                flames[i].Stop(); // Det som redan brinner får tona ut
            }
        }
    }

    // Rustningen kan ha bytts sedan sist, så fötterna letas upp på den modell som syns
    void FindFeet()
    {
        feet[0] = feet[1] = null;
        foreach (Transform bone in GetComponentsInChildren<Transform>())
        {
            if (feet[0] == null && bone.name == LeftFoot) feet[0] = bone;
            if (feet[1] == null && bone.name == RightFoot) feet[1] = bone;
        }
    }

    void LateUpdate()
    {
        for (int i = 0; i < flames.Length; i++)
            if (flames[i] != null && feet[i] != null) flames[i].transform.position = feet[i].position;

        UpdateLoop();
    }

    void UpdateLoop()
    {
        if (loopAudio == null || loopAudio.clip == null) return;

        // Tyst när spelet är pausat
        bool on = burning && Time.timeScale > 0f;
        float step = loopVolume * Time.unscaledDeltaTime / (on ? FadeIn : FadeOut);
        loopAudio.volume = Mathf.MoveTowards(loopAudio.volume, on ? loopVolume : 0f, step);

        if (on && !loopAudio.isPlaying) loopAudio.Play();
        else if (!on && loopAudio.isPlaying && loopAudio.volume <= 0f) loopAudio.Stop();
    }

    void OnDisable()
    {
        burning = false;
        if (loopAudio != null) loopAudio.Stop();
        foreach (ParticleSystem flame in flames)
            if (flame != null) flame.Stop();
    }

    void OnDestroy()
    {
        foreach (ParticleSystem flame in flames)
            if (flame != null) Destroy(flame.gameObject);
    }

    // Ligger fritt i scenen, för fotens ben har en helt annan skala än världen
    ParticleSystem CreateFlame()
    {
        GameObject holder = new GameObject("Charge Boots-låga");
        ParticleSystem particles = holder.AddComponent<ParticleSystem>();
        particles.Stop();

        ParticleSystem.MainModule main = particles.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.38f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;
        main.maxParticles = 400;

        // Per meter i farten, så att spåret hänger ihop, och per sekund medan han tar sats
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 40f;
        emission.rateOverDistance = 6f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.06f;

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.25f));

        ParticleSystem.ColorOverLifetimeModule fade = particles.colorOverLifetime;
        fade.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Hot, 0f), new GradientColorKey(Blue, 0.35f) },
                         new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.6f, 0.4f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        if (flameMaterial != null) holder.GetComponent<ParticleSystemRenderer>().sharedMaterial = flameMaterial;
        return particles;
    }
}
