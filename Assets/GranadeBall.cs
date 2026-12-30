using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class GranadeBall : MonoBehaviour
{

    public GameObject particle2;
    public float rotateSpeed;
    public AudioSource sound;
    public AudioClip soundexp;
    
    // Start is called before the first frame update
    void Start()
    {
        sound.transform.SetParent(null);
    }

    private void OnDestroy()
    {
        Instantiate(particle2, transform.position, transform.rotation);
        sound.PlayOneShot(soundexp);
       
        Destroy(sound.gameObject, 3f);
        // Finns bara när Ratchet har granatkastaren framme, inte när en ranger kastar
        GranadeShooter shooter = GameObject.FindObjectOfType<GranadeShooter>();
        if (shooter != null) shooter.shoot = true;
    }


    // Update is called once per frame
    void Update()
    {
        transform.Rotate(+rotateSpeed, 0, +rotateSpeed);
    }


    private void OnCollisionEnter(Collision collision)
    {
        
        Destroy(gameObject);
        
    }



    
}
