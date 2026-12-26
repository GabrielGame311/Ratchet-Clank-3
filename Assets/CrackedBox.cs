using UnityEngine;

/// <summary>Bitarna av en trasig låda: flyger ut från mitten, bort från spelaren, och försvinner.</summary>
public class CrackedBox : MonoBehaviour
{
    public float lifetime = 2f;
    public float burstSpeed = 1.5f;
    public float pushSpeed = 2.5f;
    public float upSpeed = 2.5f;

    void Start()
    {
        Vector3 push = Vector3.zero;
        if (Player.Player_ != null)
        {
            push = transform.position - Player.Player_.transform.position;
            push.y = 0f;
            // Bara när Ratchet står nära, annars sköts lådan på håll
            push = push.magnitude < 3f ? push.normalized * pushSpeed : Vector3.zero;
        }

        foreach (Rigidbody piece in GetComponentsInChildren<Rigidbody>())
        {
            Vector3 outward = (piece.worldCenterOfMass - transform.position).normalized;
            Vector3 velocity = outward * burstSpeed + push + Vector3.up * upSpeed;
            piece.AddForce(velocity * Random.Range(0.7f, 1.3f), ForceMode.VelocityChange);
            piece.AddTorque(Random.insideUnitSphere * 8f, ForceMode.VelocityChange);
        }

        Destroy(gameObject, lifetime);
    }
}
