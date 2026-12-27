using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class HelikopterController : MonoBehaviour
{

    public Animator anime;
    Animator skinanime;
    public static HelikopterController Instance;

    [Header("Ljud")]
    public AudioClip flySound; // Slinga som spelas medan rotorn snurrar
    [Range(0f, 1f)] public float flyVolume = 0.35f;
    public float flyPitch = 0.92f;

    const float FadeIn = 0.06f;
    const float FadeOut = 0.15f;

    AudioSource flyAudio;
    bool flying;


    // Start is called before the first frame update
    void Start()
    {

        Instance = this;
        skinanime = GameObject.FindGameObjectWithTag("Ratchet").GetComponent<Animator>();

        flyAudio = gameObject.AddComponent<AudioSource>();
        flyAudio.playOnAwake = false;
        flyAudio.clip = flySound;
        flyAudio.loop = true;
        flyAudio.spatialBlend = 0f;
        flyAudio.volume = 0f;
    }

    // Update is called once per frame
    void Update()
    {
        UpdateSound();
    }

    // StartHelikopter anropas varje bildruta, darfor startas och stoppas slingan har
    void UpdateSound()
    {
        if (flySound == null) return;

        // Tyst nar spelet ar pausat
        bool on = flying && Time.timeScale > 0f;
        float step = flyVolume * Time.unscaledDeltaTime / (on ? FadeIn : FadeOut);
        flyAudio.volume = Mathf.MoveTowards(flyAudio.volume, on ? flyVolume : 0f, step);
        flyAudio.pitch = flyPitch;

        if (on && !flyAudio.isPlaying) flyAudio.Play();
        else if (!on && flyAudio.isPlaying && flyAudio.volume <= 0f) flyAudio.Stop();
    }


    public void StartHelikopter(bool ishelikopter)
    {
        anime.SetBool("Start", ishelikopter);
        skinanime.SetBool("Fly", ishelikopter);
        flying = ishelikopter;
    }

    public void CancelHelikopter()
    {
        anime.SetBool("Start", false);
        skinanime.SetBool("Fly", false);
        flying = false;
    }
}
