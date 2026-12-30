using UnityEngine;

/// <summary>
/// Hur elden ser ut när MiniThyrra och ThyrraNoid2 brinner upp. Ändras i Ratchet and Clank 3/Resources/ThyrraFire.asset.
/// Det går att ändra medan spelet körs, och värdena är kvar när du trycker på Stop.
/// </summary>
public class ThyrraFire : ScriptableObject
{
    [Header("Kroppen som brinner")]
    [ColorUsage(false)] public Color Dark = new Color(0.567f, 0.087f, 0.007f);
    [ColorUsage(false)] public Color Middle = new Color(0.833f, 0.333f, 0.04f);
    [ColorUsage(false)] public Color Hot = new Color(1f, 0.767f, 0.3f);
    [Tooltip("Högre = ljusare och gulare")] [Range(0.2f, 4f)] public float Brightness = 1.5f;
    [Tooltip("0 = lyser igenom marken bakom, 1 = helt tät")] [Range(0f, 1f)] public float Solid = 0.55f;
    [Tooltip("Hur mycket av kroppens egen bild som syns genom elden")] [Range(0f, 1f)] public float BodyShows = 0.25f;
    [Tooltip("Hur långt utanför kroppen elden slickar")] [Range(0f, 5f)] public float Lick = 1f;

    [Header("Lågorna som stiger")]
    public Color FlameYellow = new Color(1f, 0.8f, 0.32f);
    public Color FlameOrange = new Color(1f, 0.42f, 0.07f);
    [Tooltip("Lågor per sekund")] [Range(0f, 800f)] public float FlameAmount = 190f;
    [Range(0.2f, 4f)] public float FlameSize = 1f;
    [Tooltip("Hur högt lågorna stiger")] [Range(0f, 5f)] public float FlameHeight = 1f;

    [Header("Tid")]
    [Tooltip("Sekunder tills allt har tonat ut")] [Range(0.3f, 6f)] public float Seconds = 1.3f;
    [Tooltip("När den börjar tona ut: 0 = direkt, 0.9 = precis på slutet")] [Range(0f, 0.9f)] public float FadeFrom = 0.3f;

    [Header("Ljuset på marken")]
    public Color GroundColor = new Color(1f, 0.42f, 0.07f);
    [Range(0f, 20f)] public float GroundLight = 5f;

    static ThyrraFire loaded;
    public static ThyrraFire Asset => loaded != null ? loaded : (loaded = Resources.Load<ThyrraFire>("ThyrraFire")) != null ? loaded : loaded = CreateInstance<ThyrraFire>();

    /// <summary>Tänder elden på den närmaste lilla Thyrraguisen utan att den dör, så att ändringarna syns direkt.</summary>
    [ContextMenu("Testa elden (i Play)")]
    void Try()
    {
        if (!Application.isPlaying) return;
        Vector3 from = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        HopBack best = null;
        foreach (HopBack one in FindObjectsByType<HopBack>(FindObjectsSortMode.None))
            if (best == null || (one.transform.position - from).sqrMagnitude < (best.transform.position - from).sqrMagnitude) best = one;
        if (best != null) RC3Fx.Burn(best.gameObject);
        else Debug.Log("Ingen MiniThyrra eller ThyrraNoid2 i scenen.");
    }
}
