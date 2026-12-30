using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ParticleShootgun : MonoBehaviour
{

    public int Damage;

    public  bool takedamage = false;
    
    // Start is called before the first frame update
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        


       
    }

    

    private void OnParticleCollision(GameObject other)
    {
        Hit(other, Damage);

        // Sitter partiklarna på själva vapnet ska de vara kvar, annars går det inte att skjuta mer
        if (GetComponentInParent<Shoutgun>(true) == null) Destroy(gameObject, 2);
    }

    /// <summary>Skadar det som träffas, vad det än är. Svarar true om det gick att skada.</summary>
    public static bool Hit(GameObject other, int damage)
    {
        if (other.CompareTag("BoltCrate"))
        {
            Destroy(other);
            return true;
        }

        if (other.CompareTag("Enemie") && other.TryGetComponent(out EnemiesHealth enemy)) enemy.TakeDamage(damage);
        else if (other.CompareTag("Box") && other.TryGetComponent(out Box box)) box.Break(damage);
        else if (other.CompareTag("AmmoBox") && other.TryGetComponent(out AmmoCrate ammo)) ammo.Break(damage);
        else if (other.CompareTag("Health") && other.TryGetComponent(out HealthItem health)) health.Break(damage);
        else if (other.CompareTag("RangerCover") && other.TryGetComponent(out RangerCover cover)) cover.TakeDamage(damage);
        else return false;
        return true;
    }
}
