using UnityEngine;

/// <summary>
/// Sitter på raketerna från spelarens skepp. Känner av hela sträckan mellan två bildrutor, så att en snabb
/// raket aldrig går igenom målet, och ger rökspår och smäll där den slår in.
/// </summary>
public class HovershipRocket : MonoBehaviour
{
    const float Radius = 0.5f;
    const int Targets = ~(1 << 2 | 1 << 16); // Inte Ignore Raycast eller lösa skeppsbitar

    Transform owner;
    int damage;
    Vector3 last;
    ParticleSystem trail;

    public static void Attach(GameObject rocket, Transform owner)
    {
        ParticleDamage particles = rocket.GetComponent<ParticleDamage>();
        HovershipRocket script = rocket.AddComponent<HovershipRocket>();
        script.owner = owner;
        script.damage = particles != null ? particles.Damage : 50;
        script.last = owner.position; // Från skeppet, så att även det som är alldeles framför träffas
        script.trail = ShipEffects.RocketTrail(rocket.transform);

        // Partiklarna ska inte göra skada en gång till
        foreach (ParticleSystem part in rocket.GetComponentsInChildren<ParticleSystem>())
        {
            ParticleSystem.CollisionModule collision = part.collision;
            collision.enabled = false;
        }
    }

    void Update()
    {
        Vector3 path = transform.position - last;
        float length = path.magnitude;
        if (length < 0.001f) return;

        RaycastHit nearest = default;
        bool found = false;
        foreach (RaycastHit hit in Physics.SphereCastAll(last, Radius, path / length, length, Targets, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(owner) || hit.transform.IsChildOf(transform)) continue;
            if (found && hit.distance >= nearest.distance) continue;
            nearest = hit;
            found = true;
        }
        last = transform.position;
        if (!found) return;

        // SphereCast ger punkten noll när målet redan låg mot raketen
        Vector3 point = nearest.distance > 0f ? nearest.point : transform.position;
        ShipEffects.Hit(point);
        Damage(nearest.collider);
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        ShipEffects.Release(trail);
    }

    void Damage(Collider target)
    {
        EnemiesHealth enemy = target.GetComponentInParent<EnemiesHealth>();
        if (enemy != null) enemy.TakeDamage(damage);
        else if (target.CompareTag("RangerCover") && target.TryGetComponent(out RangerCover cover)) cover.TakeDamage(damage);
        else if (target.CompareTag("Ranger") && target.TryGetComponent(out RangerHealth ranger)) ranger.TakeDamage(damage);
        else if (target.CompareTag("Box") || target.CompareTag("AmmoBox") || target.CompareTag("BoltCrate")) Destroy(target.gameObject);
    }
}
