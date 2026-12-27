using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class GranadeShooter : MonoBehaviour
{
    public GameObject GranadeBall;
    public Transform Spawn;
    public float ForceBall = 360;
    public AudioSource sound;
    public AudioClip ThrowSound;
    public bool shoot = false;
    PlayerControlls controlls;
    public Transform Sight_;
    private WeaponAmmos weaponAmmo;
    const float MinFlightTime = 0.35f;

    // Start is called before the first frame update
    void Start()
    {
        weaponAmmo = GetComponent<WeaponAmmos>();
        sound = GameObject.FindGameObjectWithTag("Bolt").GetComponent<AudioSource>();
    }

    private void Awake()
    {
        controlls = new PlayerControlls();
    }

    private void OnEnable()
    {
        controlls.PlaystationControlls.Shoot.performed += Fire;
        controlls.Enable();
    }

    private void OnDisable()
    {
        controlls.PlaystationControlls.Shoot.performed -= Fire;
        controlls.Disable();
    }


    // Update is called once per frame
    void Update()
    {

        if (weaponAmmo != null && weaponAmmo.Ammo > 0)
        {
            shoot = true;
        }
        else
        {
            shoot = false;
        }

        if (GetComponent<WeaponAmmos>().enabled)
        {
            if (IOSController.IosController_ == null)
            {
                if (Input.GetKeyDown(KeyCode.Mouse0))
                {
                    ThrowBall();
                }
            }
        }


         

        


    }

    public void Fire(InputAction.CallbackContext context)
    {
        ThrowBall();
    }

    public void ThrowBall()
    {
        if (shoot == true && weaponAmmo != null && weaponAmmo.TryShoot())
        {
            GameObject ball = Instantiate(GranadeBall, Spawn.transform.position, Spawn.transform.rotation);
            ball.GetComponent<Rigidbody>().linearVelocity = LaunchVelocity();
            ball.GetComponent<Rigidbody>().useGravity = true;

            sound.PlayOneShot(ThrowSound);
            Destroy(ball, 2);
            shoot = false;
        }
    }

    // Båge som landar i siktet. ForceBall är farten framåt
    Vector3 LaunchVelocity()
    {
        if (Sight_ == null) return Spawn.root.forward * ForceBall + Vector3.up * (ForceBall / 2f);

        Vector3 target = Sight_.TryGetComponent(out AimTarget3D aim) && aim.isActiveAndEnabled ? aim.AimPoint : Sight_.position;
        Vector3 path = target - Spawn.position;
        float flightTime = Mathf.Max(new Vector2(path.x, path.z).magnitude / ForceBall, MinFlightTime);
        return path / flightTime - Physics.gravity * (flightTime * 0.5f);
    }

    IEnumerator wait()
    {

        shoot = false;
        yield return new WaitForSeconds(3);

        shoot = true;
    }
}
