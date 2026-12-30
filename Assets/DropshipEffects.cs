using UnityEngine;

/// <summary>
/// Ljud och effekter som alla dropship delar. Ändras på ett ställe:
/// "Ratchet and Clank 3/Resources/DropshipEffects".
/// </summary>
public class DropshipEffects : ScriptableObject
{
    [Header("Ljud")]
    public AudioClip[] hitSounds;
    public AudioClip[] explosionSounds;
    [Range(0f, 1f)] public float hitVolume = 0.6f;
    [Range(0f, 1f)] public float explosionVolume = 1f;

    [Header("Effekter")]
    public Material smokeMaterial;
    public Material fireMaterial;
    public GameObject explosionPrefab;
    public float explosionScale = 5f;
    [Tooltip("Skeppsbitar för skepp som saknar Explode Prefab")]
    public Transform debrisPrefab;

    static DropshipEffects instance;

    /// <summary>null om filen saknas, då flyger skeppen utan extra ljud och effekter.</summary>
    public static DropshipEffects Instance
    {
        get
        {
            if (instance == null) instance = Resources.Load<DropshipEffects>("DropshipEffects");
            return instance;
        }
    }
}
