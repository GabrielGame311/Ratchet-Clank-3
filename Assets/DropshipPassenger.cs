using System.Collections;
using UnityEngine;

/// <summary>
/// Sitter på en fiende som hoppar ur ett dropship och låter den växa till rätt storlek.
/// Ligger på fienden, så att den blir klar även om skeppet skjuts ner under tiden.
/// </summary>
public class DropshipPassenger : MonoBehaviour
{
    public static void Launch(GameObject enemy, Transform ship, Collider[] shipColliders, float force, float startScale, float duration)
    {
        Collider body = enemy.GetComponent<Collider>();

        if (enemy.TryGetComponent(out Rigidbody rb))
        {
            rb.linearVelocity = Vector3.zero;
            rb.AddForce((ship.forward * 1.9f + Vector3.down * 0.1f).normalized * force, ForceMode.Impulse);
        }

        enemy.AddComponent<DropshipPassenger>().StartCoroutine(Grow(enemy.transform, body, shipColliders, startScale, duration));
    }

    static IEnumerator Grow(Transform enemy, Collider body, Collider[] shipColliders, float startScale, float duration)
    {
        Vector3 fullSize = enemy.localScale;
        if (body != null) body.enabled = false;

        for (float time = 0f; time < duration; time += Time.deltaTime)
        {
            enemy.localScale = fullSize * Mathf.Lerp(startScale, 1f, time / duration);
            yield return null;
        }

        enemy.localScale = fullSize;
        if (body != null)
        {
            body.enabled = true;
            // Efter att kollisionen slagits på, annars glömmer Unity det
            foreach (Collider part in shipColliders)
                if (part != null && part.enabled) Physics.IgnoreCollision(body, part, true);
        }
        Destroy(enemy.GetComponent<DropshipPassenger>());
    }
}
