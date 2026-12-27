using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;


public class Shoutgun : MonoBehaviour
{

    public ParticleSystem particle;
    private Animator anime;
   
    public float NextFireTime;
    
    public bool isfiring = true;
    public Transform spawn;
    public bool IsAmmo = false;

    private WeaponAmmos weaponAmmo;

    private void Start()
    {

        weaponAmmo = GetComponent<WeaponAmmos>();
        anime = GameObject.FindGameObjectWithTag("Ratchet").GetComponent<Animator>();
       
        

        Debug.Log("soutgun");
    }



    private void OnDisable()
    {
        // Pausen mellan skotten avbryts när vapnet läggs undan
        isfiring = true;
    }


    void Update()
    {
        if (!IsAmmo || weaponAmmo == null || !weaponAmmo.enabled) return;

        if (IOSController.IosController_ == null)
        {
            if (GameInput.ShootDown || (GameInput.Pad.Shoot.IsPressed() && weaponAmmo.Ammo > 0))
            {
                Shoots();
            }
        }
    }

    public void Shoots()
    {
        if(IsAmmo == true)

        if (isfiring == true)
        {
            if (weaponAmmo != null && weaponAmmo.TryShoot())
            {
                anime.SetTrigger("Shoot");
                
                particle.Play();
                StartCoroutine(shoot());
            }

        }
    }

    // Kopplas från PlayerInput i inspektorn, knappen läses i Update()
    public void Fire(InputAction.CallbackContext context) { }

    IEnumerator shoot()
    {

        particle.Play();
        isfiring = false;

       

        yield return new WaitForSeconds(1f);
      
        isfiring = true;
      


    }


   

}
