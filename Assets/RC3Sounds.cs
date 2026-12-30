using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Spelets egna ljud till vapnen och fienderna. Ligger i Resources/RC3Sounds.asset, där går de att byta eller ändra volymen.
/// Spela med RC3Sounds.Play("Laser", plats).
/// </summary>
public class RC3Sounds : ScriptableObject
{
    [System.Serializable]
    public class Sound
    {
        public string Name;
        public AudioClip[] Clips;
        [Tooltip("På: alla klipp spelas samtidigt. Av: ett av dem väljs slumpvis")] public bool Together;
        [Range(0f, 1f)] public float Volume = 1f;
        [Tooltip("Hur mycket tonhöjden varierar mellan gångerna")] [Range(0f, 0.2f)] public float Vary = 0.04f;
        [Tooltip("Hörs inte längre bort än så här")] public float Reach = 60f;
    }

    public List<Sound> Sounds = new List<Sound>();

    static RC3Sounds loaded;

    /// <summary>null om filen saknas, då är det bara tyst.</summary>
    public static RC3Sounds Asset => loaded != null ? loaded : loaded = Resources.Load<RC3Sounds>("RC3Sounds");

    public static void Play(string name, Vector3 at, float volume = 1f)
    {
        if (Asset == null) return;
        foreach (Sound sound in Asset.Sounds)
        {
            if (sound.Name != name || sound.Clips == null || sound.Clips.Length == 0) continue;
            float pitch = Random.Range(1f - sound.Vary, 1f + sound.Vary);
            if (!sound.Together) One(sound, sound.Clips[Random.Range(0, sound.Clips.Length)], at, volume, pitch);
            else foreach (AudioClip clip in sound.Clips) One(sound, clip, at, volume, pitch);
            return;
        }
    }

    static void One(Sound sound, AudioClip clip, Vector3 at, float volume, float pitch)
    {
        if (clip == null) return;
        var place = new GameObject("Sound " + sound.Name);
        place.transform.position = at;
        var source = place.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = sound.Volume * volume;
        source.pitch = pitch;
        source.spatialBlend = 0.85f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 7f;
        source.maxDistance = sound.Reach;
        source.Play();
        Destroy(place, clip.length / pitch + 0.1f);
    }
}
