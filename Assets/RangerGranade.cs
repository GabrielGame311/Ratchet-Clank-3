using UnityEngine;

/// <summary>
/// Granaten som en ranger kastar. Den flyger i en båge till målet, slår upp en blå våg och spränger fienderna där.
/// GalacticRangerGame lägger till skriptet i kastet.
/// </summary>
public class RangerGranade : MonoBehaviour
{
    public float Radius = 7f;
    public int Damage = 1000;

    Vector3 from, way;
    float age, seconds;
    bool gone;

    public void Throw(Vector3 to, float time)
    {
        from = transform.position;
        seconds = time;
        way = (to - from) / time - Physics.gravity * (time * 0.5f);
        if (TryGetComponent(out Rigidbody body)) body.isKinematic = true;
        // Banan är redan uträknad, den ska inte fastna i lådorna som rangers står bakom
        foreach (Collider part in GetComponentsInChildren<Collider>()) part.enabled = false;
    }

    void Update()
    {
        if (gone || seconds <= 0f) return;
        age = Mathf.Min(age + Time.deltaTime, seconds);
        transform.position = from + way * age + Physics.gravity * (0.5f * age * age);
        if (age >= seconds) Burst();
    }

    void Burst()
    {
        gone = true;
        RC3Fx.GrenadeWave(transform.position, Radius);
        foreach (EnemiesHealth enemy in FindObjectsByType<EnemiesHealth>(FindObjectsSortMode.None))
        {
            Vector3 far = enemy.transform.position - transform.position;
            if (Mathf.Abs(far.y) > 5f || new Vector2(far.x, far.z).magnitude > Radius || enemy.health <= 0) continue;
            enemy.LevelXp = 0f; // rangern tog den, inte Ratchets vapen
            enemy.ExplodeTime = Random.Range(0.02f, 0.15f);
            enemy.TakeDamage(Damage);
        }

        Destroy(gameObject);
    }
}
