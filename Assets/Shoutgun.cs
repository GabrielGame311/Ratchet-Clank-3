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

    [Header("Skjutningen")]
    [Tooltip("Sekunder mellan skotten. Lägre = snabbare")]
    public float FireDelay = 0.65f;
    [Tooltip("På: Ratchet stannar och spelar skjutanimationen. Av: han skjuter direkt och kan springa samtidigt")]
    public bool ShootAnimation = false;

    [Header("Hagelsvärmen")]
    public float Range = 13f;
    [Tooltip("Grader åt varje håll")]
    public float Spread = 27f;

    private WeaponAmmos weaponAmmo;
    private WeaponsUI weaponLevel;
    private readonly HashSet<GameObject> struck = new HashSet<GameObject>();

    private void Start()
    {

        weaponAmmo = GetComponent<WeaponAmmos>();
        weaponLevel = GetComponent<WeaponsUI>();
        anime = GameObject.FindGameObjectWithTag("Ratchet").GetComponent<Animator>();
        if (!ShootAnimation && weaponAmmo != null) weaponAmmo.standStillTime = 0f;
       
        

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
            if (GameInput.ShootDown || (GameInput.PadShootHeld && weaponAmmo.Ammo > 0))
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
                if (ShootAnimation) anime.SetTrigger("Shoot");
                Blast();
                StartCoroutine(shoot());
            }

        }
    }

    /// <summary>Allt i konen framför Ratchet träffas en gång per skott, hårdast på nära håll.</summary>
    private void Blast()
    {
        Transform ratchet = RatchetController.RatchetController_ != null ? RatchetController.RatchetController_.transform : anime.transform;
        Transform muzzle = particle != null ? particle.transform : spawn != null ? spawn : transform;
        Vector3 from = muzzle.position, way = ratchet.forward;
        int level = weaponLevel != null ? weaponLevel.level : 1;
        int damage = particle != null && particle.TryGetComponent(out ParticleShootgun shot) && shot.Damage > 0 ? shot.Damage : 20;
        RC3Fx.ShockBlast(from, way, level);
        RC3Sounds.Play(level >= 5 ? "Shock Cannon" : "Shock Blaster", from);

        struck.Clear();
        Vector3 start = from - way * 0.8f; // det som står tätt intill träffas också
        foreach (Collider part in Physics.OverlapSphere(start, Range, ~0, QueryTriggerInteraction.Collide))
        {
            Vector3 at = part.bounds.center, to = at - start;
            to.y *= 0.6f;
            if (part.transform.IsChildOf(ratchet) || Vector3.Angle(way, to) > Spread || struck.Contains(part.gameObject)) continue;
            if (Hidden(from, at, part.transform)) continue;
            struck.Add(part.gameObject);
            float near = 1f - Mathf.Clamp01((to.magnitude - 3f) / (Range - 3f));
            int hurt = Mathf.RoundToInt(damage * (1f + 2f * near) * (1f + 0.25f * (level - 1)));
            if (ParticleShootgun.Hit(part.gameObject, hurt)) RC3Fx.ShockHit(at - to.normalized * Mathf.Min(0.6f, to.magnitude * 0.3f), way);
        }

        // Gnistor i väggen eller marken om inget stod i vägen
        if (Physics.Raycast(from, way, out RaycastHit wall, Range * 0.8f, ~0, QueryTriggerInteraction.Ignore) && !wall.collider.transform.IsChildOf(ratchet) && !struck.Contains(wall.collider.gameObject))
            RC3Fx.ShockHit(wall.point, way);
    }

    /// <summary>Står en vägg emellan?</summary>
    private static bool Hidden(Vector3 from, Vector3 at, Transform target)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(from, at - from, Vector3.Distance(from, at), ~0, QueryTriggerInteraction.Ignore))
        {
            Collider part = hit.collider;
            if (part is CharacterController || part.attachedRigidbody != null || part.transform == target || part.transform.IsChildOf(target) || target.IsChildOf(part.transform)) continue;
            if (part.CompareTag("Enemie") || part.CompareTag("Box") || part.CompareTag("AmmoBox") || part.CompareTag("BoltCrate") || part.CompareTag("Player")) continue;
            return true;
        }

        return false;
    }

    // Kopplas från PlayerInput i inspektorn, knappen läses i Update()
    public void Fire(InputAction.CallbackContext context) { }

    IEnumerator shoot()
    {

        isfiring = false;

       

        yield return new WaitForSeconds(FireDelay);
      
        isfiring = true;
      


    }


   

}
