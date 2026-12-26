using UnityEngine;
using System.Collections.Generic;

[RequireComponent(typeof(AudioSource))]
public class DropshipLoopAudio : MonoBehaviour
{
   
    public List<AudioClip> loopClips = new List<AudioClip>(); // Lägg in 2 (eller fler) klipp i Inspectorn
    [Range(0f, 1f)] public float volume = 1f;
    [Range(0f, 1f)] public float spatialBlend = 1f; // 1 = 3D-ljud, 0 = 2D-ljud

    private readonly List<AudioSource> audioSources = new List<AudioSource>();

    void Start()
    {
        foreach (AudioClip clip in loopClips)
        {
            if (clip == null) continue;

            AudioSource src = gameObject.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.volume = volume;
            src.spatialBlend = spatialBlend;
            src.Play();

            audioSources.Add(src);
        }
    }
}