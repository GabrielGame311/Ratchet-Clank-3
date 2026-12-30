using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Uppgraderingsscenen som i spelet: svart, vapnet snurrar i blålila blixtar, en vit blixt, och så är det uppgraderat
/// i rött med sina nya delar. Startas av LevelWeapon. Går i verklig tid eftersom spelet är pausat.
/// </summary>
public class UpgradeWeapons : MonoBehaviour
{
    public Transform[] Weapons;
    public int WeaponSelect = 0;

    public GameObject whitescene;

    public GameObject Blue;
    public GameObject Red;

    [Tooltip("Varv: grader per sekund")] public float Spin = 115f;
    [Tooltip("Hur stor del av bildens höjd vapnet tar")] public float Size = 0.36f;

    /// <summary>Vapnet som gick upp i nivå. Tomt: det som är valt.</summary>
    [HideInInspector] public WeaponsUI Weapon;

    /// <summary>Svart 0.3 s, blått, vitt vid 1.3 s, rött, svart vid 2.9 s. Taget från inspelningen.</summary>
    public const float FadeIn = 0.3f, Flash = 1.15f, White = 1.35f, WhiteEnd = 1.57f, Dark = 2.9f, Length = 3.1f;

    const int Layer = 31;

    Transform stage, turn, shown;
    Camera eye;
    Image cover;
    float clock, distance;
    bool changed;
    int level;
    bool fog;
    readonly List<Canvas> hidden = new List<Canvas>();

    void OnEnable()
    {
        clock = 0f;
        changed = false;
        eye = GetComponentInChildren<Camera>(true);
        if (Weapon == null) Weapon = Selected();
        level = Weapon != null ? Weapon.level : 2;

        foreach (Transform one in Weapons)
            if (one != null) one.gameObject.SetActive(false);
        Transform black = transform.Find("Weapons/black screen");
        if (black != null) black.gameObject.SetActive(false);

        BuildStage();
        HideHud();
        fog = RenderSettings.fog;
        RenderSettings.fog = false;

        Blue.SetActive(false);
        Red.SetActive(false);
        whitescene.SetActive(false);
        Frame();
    }

    void OnDisable()
    {
        Weapon = null;
        if (stage != null) Destroy(stage.gameObject);
        if (cover != null) Destroy(cover.transform.parent.gameObject);
        RenderSettings.fog = fog;
        foreach (Canvas one in hidden)
            if (one != null) one.enabled = true;
        hidden.Clear();
        whitescene.SetActive(false);
        Red.SetActive(false);
        Blue.SetActive(true);
    }

    static WeaponsUI Selected()
    {
        WeaponSwitcher hand = FindObjectOfType<WeaponSwitcher>();
        return hand != null && hand.WeaponSelecter >= 0 && hand.WeaponSelecter < hand.WeaponsUI_.Count ? hand.WeaponsUI_[hand.WeaponSelecter] : null;
    }

    /// <summary>En egen scen framför kameran: bara den syns, inte banan.</summary>
    void BuildStage()
    {
        stage = new GameObject("Uppgradering").transform;
        eye.gameObject.SetActive(true);
        eye.enabled = true;
        eye.depth = 90f;
        eye.clearFlags = CameraClearFlags.SolidColor;
        eye.backgroundColor = Color.black;
        eye.cullingMask = 1 << Layer;
        distance = 10f;
        eye.nearClipPlane = Mathf.Min(eye.nearClipPlane, 0.3f);
        stage.SetPositionAndRotation(eye.transform.position + eye.transform.forward * distance, eye.transform.rotation);

        turn = new GameObject("Vapen").transform;
        turn.SetParent(stage, false);
        shown = Copy();

        var light = new GameObject("Ljus").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.9f;
        light.cullingMask = 1 << Layer;
        light.transform.SetParent(stage, false);
        light.transform.localRotation = Quaternion.Euler(35f, -25f, 0f);

        // Effekterna sitter bakom vapnet, mitt i bild
        Effect(Blue);
        Tint(Blue, new Color(0.95f, 0.3f, 1f), 0.42f);
        Effect(Red);
        Effect(whitescene);

        var canvas = new GameObject("Blixt").AddComponent<Canvas>();
        canvas.gameObject.layer = Layer;
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = eye;
        canvas.planeDistance = eye.nearClipPlane * 1.5f;
        canvas.sortingOrder = 30000;
        cover = new GameObject("Bild").AddComponent<Image>();
        cover.gameObject.layer = Layer;
        cover.transform.SetParent(canvas.transform, false);
        cover.raycastTarget = false;
        cover.rectTransform.anchorMin = Vector2.zero;
        cover.rectTransform.anchorMax = Vector2.one;
        cover.rectTransform.offsetMin = cover.rectTransform.offsetMax = Vector2.zero;
    }

    bool tinted;

    /// <summary>Spelets blixtar drar åt lila.</summary>
    void Tint(GameObject effect, Color color, float amount)
    {
        if (tinted || effect == null) return;
        tinted = true;
        foreach (ParticleSystem one in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            var setup = one.main;
            Color was = setup.startColor.color, mixed = Color.Lerp(was, color, amount);
            mixed.a = was.a;
            setup.startColor = mixed;
        }
    }

    static void Effect(GameObject effect)
    {
        if (effect == null) return;
        foreach (ParticleSystem one in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            var setup = one.main;
            setup.useUnscaledTime = true;
        }

        foreach (Transform one in effect.GetComponentsInChildren<Transform>(true)) one.gameObject.layer = Layer;
    }

    void Center(GameObject effect)
    {
        if (effect == null || !effect.activeSelf) return;
        Vector3 at = eye.WorldToViewportPoint(effect.transform.position);
        effect.transform.position = eye.ViewportToWorldPoint(new Vector3(0.5f, 0.47f, at.z));
    }

    /// <summary>Samma modell och material som i handen.</summary>
    Transform Copy()
    {
        if (Weapon == null) return null;
        Renderer best = null;
        Mesh mesh = null;
        foreach (Renderer part in Weapon.GetComponentsInChildren<Renderer>(true))
        {
            Mesh found = part is SkinnedMeshRenderer skin ? skin.sharedMesh : part is MeshRenderer && part.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (found == null || part.name.StartsWith("Nivå") || mesh != null && found.vertexCount <= mesh.vertexCount) continue;
            mesh = found;
            best = part;
        }

        if (mesh == null) return null;
        var copy = new GameObject(Weapon.name).transform;
        copy.SetParent(turn, false);
        copy.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        copy.gameObject.AddComponent<MeshRenderer>().sharedMaterials = best.sharedMaterials;

        // Modellerna har pipan längs -Y och -X uppåt. Här: pipan åt höger och handtaget nedåt
        copy.localRotation = Quaternion.LookRotation(Vector3.back, Vector3.left);
        return copy;
    }

    void Look(int as_)
    {
        if (shown == null) return;
        WeaponLevels.Show(shown.gameObject, as_);
        foreach (Transform one in shown.GetComponentsInChildren<Transform>(true)) one.gameObject.layer = Layer;

        // Lika stort i bild och mitt i, vilken skala modellen än har
        shown.localPosition = Vector3.zero;
        shown.localScale = Vector3.one;
        turn.localRotation = Quaternion.identity;
        Mesh mesh = shown.GetComponent<MeshFilter>().sharedMesh;
        float longest = Mathf.Max(0.00001f, Mathf.Max(mesh.bounds.size.x, Mathf.Max(mesh.bounds.size.y, mesh.bounds.size.z)));
        float height = 2f * distance * Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad);
        shown.localScale = Vector3.one * (height * Size / longest);
        shown.localPosition = -(shown.localRotation * (mesh.bounds.center * shown.localScale.x));
    }

    void HideHud()
    {
        foreach (Canvas one in FindObjectsOfType<Canvas>())
        {
            if (!one.isRootCanvas || !one.enabled || one.renderMode == RenderMode.WorldSpace || cover != null && one.transform == cover.transform.parent) continue;
            one.enabled = false;
            hidden.Add(one);
        }
    }

    void LateUpdate()
    {
        // Ett hack vid start får inte äta upp scenen
        clock += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        Frame();
    }

    void Frame()
    {
        bool after = clock >= White;
        if (clock == 0f) Look(level - 1);
        if (after && !changed)
        {
            changed = true;
            Look(level);
        }

        Blue.SetActive(clock >= FadeIn && !after);
        Red.SetActive(after && clock < Dark);
        whitescene.SetActive(clock >= Flash - 0.15f && clock < WhiteEnd);
        Center(Blue);
        Center(Red);
        Center(whitescene);

        // Från sidan, och ett kvarts varv till blixten. Efter den från andra sidan
        float since = after ? clock - White : clock - FadeIn;
        turn.localRotation = Quaternion.Euler(0f, (after ? 180f : 0f) - (after ? Spin : Spin * 0.75f) * Mathf.Max(0f, since), 0f);
        turn.gameObject.SetActive(clock >= FadeIn * 0.8f && clock < Dark);

        float white = clock < Flash ? 0f : !after ? Mathf.InverseLerp(Flash, White, clock) : 1f - Mathf.InverseLerp(White + 0.08f, WhiteEnd + 0.1f, clock);
        cover.color = new Color(1f, 1f, 1f, white * white);
    }

    void OnDestroy()
    {
        if (stage != null) Destroy(stage.gameObject);
    }
}
