using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Explosiv låda: tänds när Ratchet rör den eller slår på den, och spränger det som står nära.</summary>
public class Bomb_box : MonoBehaviour
{
    public int Damage;
    [Tooltip("Hur långt explosionen når")]
    public float explosionRadius = 3f;
    [Tooltip("Tid från tändning till explosion, samma längd som ljudet och animationen")]
    public float fuseTime = 3.6f;
    [Tooltip("Skada på fiender inom räckvidden")]
    public int enemyDamage = 50;

    public ParticleSystem particle;
    public ParticleSystem particle1;
    public ParticleSystem particle2;

    public AudioSource sound;
    public GameObject player;

    // Lådor som står emot bomben, de sprängs även om de är utanför radien
    public List<GameObject> box = new List<GameObject>();

    Animator anime;
    bool lit = false;

    public Animator playeranime;
    public Animator player2;

    private void Start()
    {
        player = GameObject.FindGameObjectWithTag("Player");
        anime = GetComponent<Animator>();
    }

    private void OnTriggerEnter(Collider other) { Touch(other); }

    private void OnCollisionEnter(Collision collision) { Touch(collision.collider); }

    void Touch(Collider other)
    {
        if (other.CompareTag("Player")) StartFuse();
        if (other.CompareTag("Box") && !box.Contains(other.gameObject)) box.Add(other.gameObject);
    }

    /// <summary>Tänder stubinen. Anropas även av Wrench.cs och av andra bomber som sprängs.</summary>
    public void StartFuse()
    {
        if (!lit) StartCoroutine(Fuse());
    }

    IEnumerator Fuse()
    {
        lit = true;
        if (anime != null) anime.SetTrigger("Boom");
        if (sound != null) sound.Play();

        yield return new WaitForSeconds(fuseTime);

        Explode();

        yield return new WaitForSeconds(1);
        Destroy(gameObject);
    }

    void Explode()
    {
        particle.Play();
        particle1.Play();
        particle2.Play();

        // Lådan är borta, men objektet finns kvar tills partiklarna är klara
        foreach (Collider own in GetComponents<Collider>()) own.enabled = false;
        if (TryGetComponent(out MeshRenderer mesh)) mesh.enabled = false;

        foreach (GameObject near in box)
        {
            if (near != null && near.TryGetComponent(out Box touching)) touching.Break(2);
        }

        HashSet<EnemiesHealth> hitEnemies = new HashSet<EnemiesHealth>();
        foreach (Collider other in Physics.OverlapSphere(transform.position, explosionRadius, ~0, QueryTriggerInteraction.Ignore))
        {
            if (other.TryGetComponent(out Box crate)) crate.Break(2);
            else if (other.TryGetComponent(out AmmoCrate ammo)) ammo.Break(2);
            else if (other.TryGetComponent(out HealthItem health)) health.Break(2);
            else if (other.TryGetComponent(out Bomb_box bomb) && bomb != this) bomb.StartFuse();
            else
            {
                EnemiesHealth enemy = other.GetComponentInParent<EnemiesHealth>();
                if (enemy != null && enemy.health > 0 && hitEnemies.Add(enemy)) enemy.TakeDamage(enemyDamage);
            }
        }

        if (player != null && Vector3.Distance(player.transform.position, transform.position) <= explosionRadius)
            player.GetComponent<Player>().TakeDamage(Damage);
    }
}
