using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Markerar var Ratchet kan hoppa på väggarna. Själva hoppet sköts av RatchetController.
/// Lägg skriptet antingen:
///  1. På en vägg (eller dess förälder). Då går det att hoppa på alla väggar under objektet.
///  2. På ett tomt GameObject. Då skapas en ruta, och alla väggar i eller intill rutan går att hoppa på.
/// Väggar med taggen eller lagret "Wall" fungerar också, utan skript.
/// </summary>
public class WallJump : MonoBehaviour
{
    const string WallName = "Wall";
    const float ZoneMargin = 0.75f; // Meter utanför rutan som fortfarande räknas

    static readonly List<WallJump> active = new List<WallJump>();

    BoxCollider zone;

    /// <summary>Får Ratchet hoppa på den här väggen?</summary>
    public static bool Allows(Collider wall, Vector3 contact, Vector3 player)
    {
        if (wall.CompareTag(WallName) || wall.gameObject.layer == LayerMask.NameToLayer(WallName)) return true;

        WallJump marker = wall.GetComponentInParent<WallJump>();
        if (marker != null && marker.isActiveAndEnabled) return true;

        foreach (WallJump area in active)
            if (area.zone != null && (area.Contains(contact) || area.Contains(player))) return true;

        ReportUnmarked(wall);
        return false;
    }

    void Awake()
    {
        zone = FindZone();
        // Rutan används bara för måtten, annars skulle skott och andra triggers reagera på den
        if (zone != null) zone.enabled = false;
    }

    void OnEnable() { active.Add(this); }
    void OnDisable() { active.Remove(this); }

    void Start()
    {
        if (zone == null && !HasSolidCollider())
            Debug.LogWarning($"[WallJump] {name} har ingen Collider, så Ratchet kan inte ta i väggen. Lägg till en Mesh Collider.", this);
    }

    bool HasSolidCollider()
    {
        foreach (Collider part in GetComponentsInChildren<Collider>())
            if (part.enabled && !part.isTrigger) return true;
        return false;
    }

    BoxCollider FindZone()
    {
        foreach (BoxCollider box in GetComponents<BoxCollider>())
            if (box.isTrigger) return box;
        return null;
    }

    bool Contains(Vector3 position)
    {
        // Räknas i meter, så att marginalen stämmer även om objektet är skalat
        Vector3 scale = transform.lossyScale;
        Vector3 local = Vector3.Scale(transform.InverseTransformPoint(position) - zone.center, scale);
        Vector3 half = Vector3.Scale(zone.size, scale) * 0.5f;
        return Mathf.Abs(local.x) <= Mathf.Abs(half.x) + ZoneMargin
            && Mathf.Abs(local.y) <= Mathf.Abs(half.y) + ZoneMargin
            && Mathf.Abs(local.z) <= Mathf.Abs(half.z) + ZoneMargin;
    }

#if UNITY_EDITOR
    static readonly HashSet<string> reported = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ClearReports() { reported.Clear(); }

    // Hjälper till att hitta rätt vägg: visas en gång per objekt, och bara i banor som använder vägghopp
    static void ReportUnmarked(Collider wall)
    {
        if (active.Count > 0 && reported.Add(wall.name))
            Debug.Log($"[WallJump] Ratchet tog i \"{wall.name}\", men den väggen är inte märkt för vägghopp.", wall);
    }

    // Körs när skriptet läggs till i editorn
    void Reset()
    {
        if (GetComponentInChildren<Collider>() != null) return;

        // En vägg utan Collider går att springa rakt igenom
        if (GetComponent<MeshFilter>() != null)
        {
            gameObject.AddComponent<MeshCollider>();
            return;
        }

        // Rutan blir 6 x 10 x 6 meter även om objektet är skalat
        Vector3 scale = transform.lossyScale;
        BoxCollider box = gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(6f / Safe(scale.x), 10f / Safe(scale.y), 6f / Safe(scale.z));
        box.center = new Vector3(0f, box.size.y * 0.5f, 0f);
    }

    static float Safe(float scale) { return Mathf.Max(Mathf.Abs(scale), 0.0001f); }

    void OnDrawGizmos()
    {
        BoxCollider box = zone != null ? zone : FindZone();
        if (box == null) return;

        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(1f, 0.6f, 0f, 0.15f);
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(1f, 0.6f, 0f, 1f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
#else
    static void ReportUnmarked(Collider wall) { }
#endif
}
