using System.Collections;
using UnityEngine;

/// <summary>
/// Sitter på en fiende som hoppar ur ett dropship och låter den växa till rätt storlek.
/// Ligger på fienden, så att den blir klar även om skeppet skjuts ner under tiden.
/// </summary>
public class DropshipPassenger : MonoBehaviour
{
    /// <summary>En fiende har just hoppat ur ett skepp (skeppet, fienden).</summary>
    public static event System.Action<GameObject, GameObject> Launched;

    public static void Launch(GameObject enemy, Transform ship, Collider[] shipColliders, float force, float startScale, float duration)
    {
        // Lasersoldaten har flera kollisionsytor, så ta med alla
        Collider[] body = System.Array.FindAll(enemy.GetComponentsInChildren<Collider>(), part => part.enabled);

        if (enemy.TryGetComponent(out Rigidbody rb))
        {
            rb.linearVelocity = Vector3.zero;
            rb.AddForce((ship.forward * 1.9f + Vector3.down * 0.1f).normalized * force, ForceMode.Impulse);
        }

        enemy.AddComponent<DropshipPassenger>().StartCoroutine(Grow(enemy.transform, body, shipColliders, startScale, duration));
        Launched?.Invoke(ship.gameObject, enemy);
    }

    static IEnumerator Grow(Transform enemy, Collider[] body, Collider[] shipColliders, float startScale, float duration)
    {
        Vector3 fullSize = enemy.localScale;
        foreach (Collider own in body) own.enabled = false;

        for (float time = 0f; time < duration; time += Time.deltaTime)
        {
            enemy.localScale = fullSize * Mathf.Lerp(startScale, 1f, time / duration);
            yield return null;
        }

        enemy.localScale = fullSize;
        foreach (Collider own in body)
        {
            if (own == null) continue;
            own.enabled = true;
            // Efter att kollisionen slagits på, annars glömmer Unity det
            foreach (Collider part in shipColliders)
                if (part != null && part.enabled) Physics.IgnoreCollision(own, part, true);
        }
        Destroy(enemy.GetComponent<DropshipPassenger>());
    }
}
