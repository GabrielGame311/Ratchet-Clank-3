using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Markerar var Ratchet kan hoppa på väggarna. Själva hoppet sköts av RatchetController.
/// Lägg skriptet antingen:
///  1. På en vägg (eller dess förälder). Då går det att hoppa på alla väggar under objektet.
///  2. På ett tomt GameObject. Då skapas en ruta, och alla väggar går att hoppa på medan Ratchet är i rutan.
/// </summary>
public class WallJump : MonoBehaviour
{
    static readonly List<WallJump> zones = new List<WallJump>();

    BoxCollider zone;

    /// <summary>Får Ratchet hoppa på den här väggen när han är på den här platsen?</summary>
    public static bool Allows(Collider wall, Vector3 position)
    {
        WallJump marker = wall.GetComponentInParent<WallJump>();
        if (marker != null && marker.isActiveAndEnabled && marker.zone == null) return true;

        foreach (WallJump area in zones)
            if (area.Contains(position)) return true;

        return false;
    }

    void Awake()
    {
        zone = FindZone();
        // Rutan används bara för måtten, annars skulle skott och andra triggers reagera på den
        if (zone != null) zone.enabled = false;
    }

    void OnEnable() { if (zone != null) zones.Add(this); }
    void OnDisable() { zones.Remove(this); }

    BoxCollider FindZone()
    {
        foreach (BoxCollider box in GetComponents<BoxCollider>())
            if (box.isTrigger) return box;
        return null;
    }

    bool Contains(Vector3 position)
    {
        Vector3 local = transform.InverseTransformPoint(position) - zone.center;
        Vector3 half = zone.size * 0.5f;
        return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
    }

#if UNITY_EDITOR
    // Körs när skriptet läggs till i editorn
    void Reset()
    {
        if (GetComponentInChildren<Collider>() != null) return;

        BoxCollider box = gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(6f, 10f, 6f);
        box.center = new Vector3(0f, 5f, 0f);
    }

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
#endif
}
