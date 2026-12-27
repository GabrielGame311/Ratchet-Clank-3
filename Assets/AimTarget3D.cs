using UnityEngine;

/// <summary>
/// Vita siktet på marken (Nitro Launcher och torn), som i originalet: ligger platt framför Ratchet,
/// låser under fiender och reser sig mot lådor och väggar.
/// </summary>
public class AimTarget3D : MonoBehaviour
{
    public Transform weaponTransform; // Ratchet. Siktet hamnar rakt framför honom
    [Tooltip("Så långt fram ligger siktet när inget är i vägen")]
    public float reticleDistance = 10f;
    public Vector3 reticleScale = Vector3.one * 2f; // Standardstorlek på siktet
    [Tooltip("Lager som siktet kan ligga på (mark, väggar, lådor)")]
    public LayerMask targetLayers;
    [Tooltip("Liten offset från ytan så att siktet inte sjunker in")]
    public float groundOffset = 0.1f;

    [Header("Målsökning")]
    [Tooltip("Siktet låser på fiender inom så här många grader framför Ratchet")]
    public float enemyAngle = 20f;
    [Tooltip("Hur mjukt siktet flyttar sig. Högre = snabbare")]
    public float smoothness = 18f;

    /// <summary>Punkten som siktet pekar på, utan utjämning.</summary>
    public Vector3 AimPoint { get; private set; }

    const float EyeHeight = 0.8f;
    const float MaxDrop = 12f;       // Djupare än så räknas som ett stup
    const float FlatGround = 0.6f;   // Ytans normal.y: över = mark, under = vägg
    const float LockBonus = 1.3f;    // Behåller helst samma fiende, så att siktet inte fladdrar

    static readonly Collider[] Found = new Collider[128];
    static readonly RaycastHit[] Hits = new RaycastHit[16];

    EnemiesHealth lockedEnemy;
    Vector3 offset; // Från Ratchet, så att siktet inte släpar efter när han springer
    bool placed;

    private void OnEnable() { placed = false; }

    // Efter att Ratchet har flyttat sig, annars skakar siktet
    void LateUpdate()
    {
        if (weaponTransform == null) return;

        FindAimPoint(out Vector3 point, out Vector3 normal);
        AimPoint = point;

        Vector3 wantedOffset = point + normal * groundOffset - weaponTransform.position;
        Quaternion wantedRotation = Quaternion.LookRotation(-normal, UpOnSurface(normal));

        float blend = placed ? 1f - Mathf.Exp(-smoothness * Time.deltaTime) : 1f;
        offset = Vector3.Lerp(offset, wantedOffset, blend);
        transform.rotation = placed ? Quaternion.Slerp(transform.rotation, wantedRotation, blend) : wantedRotation;
        transform.position = weaponTransform.position + offset;
        transform.localScale = reticleScale;
        placed = true;
    }

    void FindAimPoint(out Vector3 point, out Vector3 normal)
    {
        Vector3 origin = weaponTransform.position + Vector3.up * EyeHeight;
        Vector3 forward = new Vector3(weaponTransform.forward.x, 0f, weaponTransform.forward.z).normalized;

        lockedEnemy = FindEnemy(origin, forward, out Bounds bounds);
        if (lockedEnemy != null)
        {
            // Under fienden, eller vid dess underkant om den flyger högt
            if (!FindGround(bounds.center, bounds.extents.y + 3f, out point, out normal))
            {
                point = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                normal = Vector3.up;
            }
            return;
        }

        if (Physics.Raycast(origin, forward, out RaycastHit hit, reticleDistance, targetLayers, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            normal = hit.normal;
            return;
        }

        // Marken framför. Slutar marken tidigare stannar siktet vid kanten i stället för att hamna i avgrunden
        for (float part = 1f; part > 0.1f; part -= 0.1f)
        {
            if (FindGround(origin + forward * (reticleDistance * part), MaxDrop, out point, out normal)) return;
        }

        point = weaponTransform.position + forward * reticleDistance;
        normal = Vector3.up;
    }

    bool FindGround(Vector3 from, float depth, out Vector3 point, out Vector3 normal)
    {
        point = from;
        normal = Vector3.up;
        float nearest = float.MaxValue;

        int count = Physics.RaycastNonAlloc(from, Vector3.down, Hits, depth, targetLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            // Vissa fiender ligger på samma lager som marken
            if (Hits[i].distance >= nearest || Hits[i].collider.GetComponentInParent<EnemiesHealth>() != null) continue;
            nearest = Hits[i].distance;
            point = Hits[i].point;
            normal = Hits[i].normal;
        }
        return nearest < float.MaxValue;
    }

    EnemiesHealth FindEnemy(Vector3 origin, Vector3 forward, out Bounds bounds)
    {
        EnemiesHealth best = null;
        float bestScore = float.MaxValue;
        bounds = default;

        // Alla lager, för fienderna ligger inte på samma
        int count = Physics.OverlapSphereNonAlloc(origin, reticleDistance, Found, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            EnemiesHealth enemy = Found[i].GetComponentInParent<EnemiesHealth>();
            if (enemy == null || enemy.health <= 0) continue;

            Bounds body = Found[i].bounds;
            Vector3 to = body.center - origin;
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            float angle = Vector3.Angle(forward, flat);
            if (angle > enemyAngle) continue;

            float score = flat.magnitude * (1f + angle / enemyAngle);
            if (enemy == lockedEnemy) score /= LockBonus;
            if (score >= bestScore || IsHidden(origin, body.center, enemy)) continue;

            best = enemy;
            bestScore = score;
            bounds = body;
        }
        return best;
    }

    bool IsHidden(Vector3 origin, Vector3 target, EnemiesHealth enemy)
    {
        return Physics.Linecast(origin, target, out RaycastHit hit, targetLayers, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<EnemiesHealth>() != enemy;
    }

    // På marken pekar siktets ovansida bort från Ratchet, på en vägg pekar den uppåt
    Vector3 UpOnSurface(Vector3 normal)
    {
        return normal.y > FlatGround ? weaponTransform.forward : Vector3.up;
    }
}
