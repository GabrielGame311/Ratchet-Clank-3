using System.Collections;
using UnityEngine;

/// <summary>
/// Sitter på en fiende som hoppar ur ett dropship och låter den växa till rätt storlek.
/// Fienden står still tills den är fullstor och har landat. Först då börjar den gå och skjuta.
/// Ligger på fienden, så att den blir klar även om skeppet skjuts ner under tiden.
/// </summary>
public class DropshipPassenger : MonoBehaviour
{
    /// <summary>En fiende har just hoppat ur ett skepp (skeppet, fienden).</summary>
    public static event System.Action<GameObject, GameObject> Launched;

    public static void Launch(GameObject enemy, Transform ship, Collider[] shipColliders, float force, float startScale, float duration, Vector3? landing = null)
    {
        // Lasersoldaten har flera kollisionsytor, så ta med alla
        Collider[] body = System.Array.FindAll(enemy.GetComponentsInChildren<Collider>(), part => part.enabled);

        if (enemy.TryGetComponent(out Rigidbody rb))
        {
            rb.linearVelocity = Vector3.zero;
            rb.AddForce((ship.forward * 1.9f + Vector3.down * 0.1f).normalized * force, ForceMode.Impulse);
        }

        var passenger = enemy.AddComponent<DropshipPassenger>();
        passenger.StartCoroutine(passenger.Wait(ship, landing.HasValue));
        passenger.StartCoroutine(passenger.Grow(enemy.transform, body, shipColliders, startScale, duration));
        if (landing.HasValue) passenger.StartCoroutine(passenger.Glide(enemy.transform, landing.Value));
        Launched?.Invoke(ship.gameObject, enemy);
    }

    bool grown, landed;

    // Fiendens egna skript vilar under hoppet. Skador räknas ändå, så den går att skjuta i luften
    IEnumerator Wait(Transform ship, bool guided)
    {
        yield return null; // Fiendens egna Start körs först
        TryGetComponent(out EnemiesHealth health);
        TryGetComponent(out HopBack hop);
        TryGetComponent(out Rigidbody rb);
        MonoBehaviour[] resting = System.Array.FindAll(GetComponents<MonoBehaviour>(),
            script => script.enabled && script != this && !(script is EnemiesHealth) && !(script is HopBack));
        foreach (MonoBehaviour script in resting) script.enabled = false;

        foreach (Animator anime in GetComponentsInChildren<Animator>())
        {
            if (anime.runtimeAnimatorController == null) continue;
            foreach (AnimatorControllerParameter one in anime.parameters)
                if (one.name == "Run" || one.name == "Walk") { if (one.type == AnimatorControllerParameterType.Bool) anime.SetBool(one.name, false); }
                else if (one.type == AnimatorControllerParameterType.Trigger) anime.ResetTrigger(one.name);
        }

        // Skepp utan bana släpper fienden fritt, då får den själv känna efter marken
        for (float time = 0f; !(grown && landed) || hop != null && hop.Busy; time += Time.deltaTime)
        {
            if (health != null && health.health <= 0) yield break; // skjuten i luften
            if (!guided && grown) landed |= time > 4f || rb == null || !rb.useGravity || OnGround(ship);
            foreach (MonoBehaviour script in resting)
                if (script != null && script.enabled) script.enabled = false;
            yield return null;
        }

        for (float time = 0f; time < 0.2f; time += Time.deltaTime) yield return null; // tar emot sig
        if (health != null && health.health <= 0) yield break;
        foreach (MonoBehaviour script in resting)
            if (script != null) script.enabled = true;
    }

    bool OnGround(Transform ship)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(transform.position + Vector3.up * 0.5f, Vector3.down, 0.9f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.rigidbody == null && !hit.transform.IsChildOf(transform) && (ship == null || !hit.transform.IsChildOf(ship))) return true;
        return false;
    }

    // Så högt över marken svävar de som inte har någon tyngd, till exempel Thyrra1
    const float HoverHeight = 3.5f;

    // Styr hela hoppet ner till en fri plats. Fienderna är inställda på olika sätt: några är låsta i sidled, andra faller inte alls
    IEnumerator Glide(Transform enemy, Vector3 landing)
    {
        yield return null; // Fiendens egna Start körs först
        if (enemy == null) yield break;
        enemy.TryGetComponent(out Rigidbody rb);
        enemy.TryGetComponent(out EnemiesHealth health);
        // Sista biten faller de själva. Slutar hoppet mitt i markytan kan fysiken trycka ner dem genom den
        landing.y += rb != null && !rb.useGravity ? HoverHeight : 0.2f;

        Vector3 from = enemy.position;
        float time = Mathf.Sqrt(2f * Mathf.Max(from.y - landing.y, 0.5f) / Mathf.Max(-Physics.gravity.y, 1f));
        for (float t = Time.deltaTime; enemy != null && (health == null || health.health > 0); t += Time.deltaTime)
        {
            float part = Mathf.Min(t / time, 1f);
            Vector3 at = Vector3.Lerp(from, landing, part);
            at.y = Mathf.Lerp(from.y, landing.y, part * part);
            enemy.position = at;
            if (rb != null)
            {
                rb.position = at;
                if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            }
            if (part >= 1f) break;
            yield return null;
        }

        landed = true;

        // Knuffas den ner i marken av de andra ska den upp igen
        for (float t = 0f; t < 5f && enemy != null && (health == null || health.health > 0); t += Time.deltaTime)
        {
            if (Physics.Raycast(enemy.position + Vector3.up * 2.5f, Vector3.down, out RaycastHit ground, 2.2f, ~0, QueryTriggerInteraction.Ignore)
                && ground.rigidbody == null && ground.normal.y > 0.6f && !(ground.collider is CharacterController) && !ground.transform.IsChildOf(enemy))
            {
                enemy.position = new Vector3(enemy.position.x, ground.point.y + 0.05f, enemy.position.z);
                if (rb != null && !rb.isKinematic) rb.linearVelocity = Vector3.zero;
            }
            yield return null;
        }
    }

    IEnumerator Grow(Transform enemy, Collider[] body, Collider[] shipColliders, float startScale, float duration)
    {
        Vector3 fullSize = enemy.localScale;
        foreach (Collider own in body) own.enabled = false;

        for (float time = 0f; time < duration; time += Time.deltaTime)
        {
            enemy.localScale = fullSize * Mathf.Lerp(startScale, 1f, time / duration);
            yield return null;
        }

        enemy.localScale = fullSize;
        grown = true;
        foreach (Collider own in body)
        {
            if (own == null) continue;
            own.enabled = true;
            // Efter att kollisionen slagits på, annars glömmer Unity det
            foreach (Collider part in shipColliders)
                if (part != null && part.enabled) Physics.IgnoreCollision(own, part, true);
        }
        Destroy(enemy.GetComponent<DropshipPassenger>(), 8f); // Hoppet ska hinna klart först
    }
}
