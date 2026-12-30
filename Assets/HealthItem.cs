using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class HealthItem : MonoBehaviour
{

    int health = 1;
    int maxhealth;

    public GameObject healthparticle;
    public GameObject crackedobj;
    public GameObject ParticleFollow;

    public GameObject spawn;
    bool broken;
    // Start is called before the first frame update
    void Start()
    {
        health = maxhealth;
       
    }

    // Update is called once per frame
    void Update()
    {

    }

   

    public void Break(int damage)
    {
        if (broken) return;
       health -= damage;


        if (health <= 0)
        {
            broken = true;
            ParticleFollow.transform.parent = null;

            Destroy(gameObject);
           // Instantiate(Cracked, transform.position, transform.rotation);
            Instantiate(healthparticle, spawn.transform.position, transform.rotation);

        }


    }
}
