using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX; // Kom ihåg att importera denna!

public class EnemiesDamage : MonoBehaviour
{
    [Header("Laser Settings")]
    public int laserDamage = 10;       // Skada som lasern gör
    public float laserRange = 20f;     // Hur långt lasern når
    public LayerMask hitLayers;        // Kom ihåg att bocka i både Player och Enemie-lagren i Unity!
    public float laserDuration = 0.1f; // Hur länge lasereffekten ska vara aktiv

    [Header("VFX Graph Settings")]
    private VisualEffect vfxLaser;     // Referens till din Visual Effect-komponent
    
    // Sträng-namnen måste matcha exakt det du har döpt dem till i din VFX Graph (Blackboard)
    public string startPosName = "LaserStart";
    public string endPosName = "LaserEnd";

    private float laserTimer;         
    private bool laserHitTarget = false; 

    [Header("Strålen")]
    [Tooltip("Sekunder som mynningen laddar innan strålen kommer. Under tiden går det att hoppa undan")]
    public float chargeTime = 0.25f;
    public float beamWidth = 0.42f;
    [Tooltip("Så långt ifrån strålens mitt den ändå träffar Ratchet")] public float hitRadius = 0.2f;
    [Tooltip("Strålen siktar så här högt över marken där Ratchet är, även när han är i luften. Lågt = lätt att hoppa över")] public float aimHeight = 0.45f;
    [Tooltip("Sekunder innan skottet som siktet låses. Högre = lättare att hinna undan")] public float lockTime = 0.25f;
    private Transform shooter, muzzle, chased;
    private bool aimed, beam;

    /// <summary>Har strålen kommit, eller laddar mynningen fortfarande?</summary>
    public bool Fired { get; private set; }

    /// <summary>Vem som skjuter, från vilken arm och på vem. Siktet följer målet medan mynningen laddar.</summary>
    public void Aim(Transform from, Transform arm, Transform target, float charge)
    {
        shooter = from;
        muzzle = arm;
        chased = target;
        chargeTime = charge;
        aimed = true;
    }

    /// <summary>Mitt på kroppen. Ratchets kollision sitter i hans CharacterController.</summary>
    public static Vector3 Middle(Transform target)
    {
        CharacterController body = target.GetComponentInChildren<CharacterController>();
        if (body != null) return body.bounds.center;
        foreach (Collider part in target.GetComponentsInChildren<Collider>())
            if (!part.isTrigger && part.enabled) return part.bounds.center;
        return target.position + Vector3.up;
    }

    /// <summary>Stoppar det här en stråle eller en robot? Banans osynliga väggar som bara är till för spelaren gör det inte.</summary>
    public static bool Stops(Collider part, Transform self)
    {
        return (self == null || !part.transform.IsChildOf(self)) && !part.isTrigger && !part.name.Contains("PlayerOnly");
    }

    void Start()
    {
        vfxLaser = GetComponent<VisualEffect>(); 
        laserTimer = laserDuration;

        // Laser-effekten saknar LaserStart och LaserEnd, så den kan inte sikta. Då ritas strålen i koden
        beam = name.IndexOf("laser", System.StringComparison.OrdinalIgnoreCase) >= 0 && (vfxLaser == null || !vfxLaser.HasVector3(startPosName));
        if (beam)
        {
            if (vfxLaser != null) vfxLaser.enabled = false;
            foreach (Collider part in GetComponents<Collider>()) part.enabled = false;
            StartCoroutine(ShootBeam());
            return;
        }

        if (vfxLaser != null)
        {
            vfxLaser.Play(); // Starta eller aktivera VFX-effekten
        }
    }

    IEnumerator ShootBeam()
    {
        bool red = name.IndexOf("red", System.StringComparison.OrdinalIgnoreCase) >= 0;
        Color color = red ? new Color(1f, 0.16f, 0.1f, 1f) : new Color(0.2f, 1f, 0.3f, 1f);
        foreach (AudioSource old in GetComponents<AudioSource>()) old.Stop(); // ljudet spelas när strålen kommer
        RC3Fx.Charge(muzzle != null ? muzzle : transform, color, chargeTime, this);

        // Siktar mot marken vid Ratchet medan den laddar och låser en stund innan. Den följer inte med upp i ett hopp,
        // och gissar bara ungefär vart han är på väg
        float guess = Random.Range(0f, 1f);
        Vector3 aim = transform.position + transform.forward * 10f, speed = Vector3.zero, last = aim;
        if (chased != null) last = aim = AimAt(chased);
        for (float t = 0f; t < chargeTime; t += Time.deltaTime)
        {
            yield return null;
            if (chased == null || t > chargeTime - lockTime) continue;
            Vector3 now = AimAt(chased);
            if (Time.deltaTime > 0f) speed = Vector3.Lerp(speed, (now - last) / Time.deltaTime, 0.35f);
            last = now;
            aim = now + new Vector3(speed.x, 0f, speed.z) * (lockTime * guess);
        }

        if (aimed && (shooter == null || !shooter.gameObject.activeInHierarchy)) yield break; // sprängd innan den hann skjuta
        Fired = true;
        Vector3 from = muzzle != null ? muzzle.position : transform.position;
        Vector3 way = aimed && chased != null ? (aim - from).normalized : transform.forward;
        float range = Mathf.Max(laserRange, aimed ? Vector3.Distance(from, aim) + 6f : 0f);
        Vector3 end = from + way * range;
        Collider struck = null;
        float nearest = range;
        foreach (RaycastHit hit in Physics.RaycastAll(from, way, range, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearest || !Stops(hit.collider, shooter)) continue;
            if (Ratchet() != null && hit.collider.GetComponentInParent<Player>() == Ratchet()) continue; // hans egen kropp prövas i Grazes, inte det som sitter löst runt honom
            if (aimed && hit.collider.GetComponentInParent<EnemiesHealth>() != null) continue; // robotarna skjuter förbi varandra
            nearest = hit.distance;
            struck = hit.collider;
            end = hit.point;
        }

        // Strålen är tjock, så det räcker att den snuddar vid Ratchet
        Player player = struck != null ? struck.GetComponentInParent<Player>() : null;
        if (player == null && Grazes(from, way, nearest, out float where))
        {
            player = Ratchet();
            end = from + way * where;
        }

        RC3Fx.Beam(from, end, color, struck != null || player != null, beamWidth);
        RC3Sounds.Play("Laser", from);
        if (player != null)
        {
            player.TakeDamage(laserDamage);
            yield break;
        }

        if (struck != null)
        {
            if (struck.GetComponentInParent<EnemiesHealth>() is EnemiesHealth enemy) enemy.TakeDamage(laserDamage);
            else if (struck.GetComponentInParent<RangerCover>() is RangerCover cover) cover.TakeDamage(laserDamage);
            else if (struck.GetComponentInParent<RangerHealth>() is RangerHealth ranger) ranger.TakeDamage(laserDamage);
        }

        // Den som springer in i strålen medan den lyser blir också träffad
        float length = Vector3.Distance(from, end);
        for (float t = 0f; t < 0.15f; t += Time.deltaTime)
        {
            yield return null;
            if (!Grazes(from, way, length, out _)) continue;
            Ratchet().TakeDamage(laserDamage);
            yield break;
        }
    }

    /// <summary>Nere vid Ratchets ben, räknat från marken under honom. Andra mål siktar den mitt på.</summary>
    Vector3 AimAt(Transform target)
    {
        Vector3 middle = Middle(target);
        if (target.GetComponentInParent<RatchetController>() == null || !target.TryGetComponent(out CharacterController body)) return middle;
        float ground = float.MinValue;
        foreach (RaycastHit hit in Physics.RaycastAll(middle, Vector3.down, 7f, ~0, QueryTriggerInteraction.Ignore))
            if (Stops(hit.collider, target) && hit.rigidbody == null && !(hit.collider is CharacterController)) ground = Mathf.Max(ground, hit.point.y);
        if (ground == float.MinValue) ground = body.bounds.min.y;

        // Lite högre om en gupp i marken är i vägen, men aldrig så högt att ett hopp inte räcker
        Vector3 from = muzzle != null ? muzzle.position : transform.position;
        foreach (float higher in new[] { 0f, 0.25f, 0.5f })
        {
            Vector3 at = new Vector3(middle.x, ground + aimHeight + higher, middle.z);
            if (Open(from, at, target)) return at;
        }

        return new Vector3(middle.x, ground + aimHeight, middle.z);
    }

    bool Open(Vector3 from, Vector3 to, Transform target)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(from, to - from, Vector3.Distance(from, to), ~0, QueryTriggerInteraction.Ignore))
            if (Stops(hit.collider, shooter) && !hit.collider.transform.IsChildOf(target) && hit.collider.GetComponentInParent<EnemiesHealth>() == null) return false;
        return true;
    }

    static Player Ratchet()
    {
        RatchetController body = RatchetController.RatchetController_;
        return body != null ? body.GetComponentInChildren<Player>() : null;
    }

    /// <summary>Går strålen genom Ratchets kropp?</summary>
    bool Grazes(Vector3 from, Vector3 way, float length, out float where)
    {
        where = 0f;
        RatchetController ratchet = RatchetController.RatchetController_;
        if (ratchet == null || !ratchet.TryGetComponent(out CharacterController body) || !body.enabled || Ratchet() == null) return false;
        if (shooter != null && ratchet.transform.IsChildOf(shooter)) return false;
        Vector3 middle = body.bounds.center, half = Vector3.up * Mathf.Max(0f, body.bounds.extents.y - body.bounds.extents.x);
        foreach (Vector3 part in new[] { middle, middle + half, middle - half })
        {
            where = Vector3.Dot(part - from, way);
            if (where > 0f && where < length && Vector3.Distance(from + way * where, part) < body.bounds.extents.x + hitRadius) return true;
        }

        return false;
    }

    void Update()
    {
        if (!beam) ShootLaser();
    }

    void ShootLaser()
    {
        RaycastHit hit;
        laserHitTarget = false; 

        // Sätt alltid startpunkten till vapnets/skriptets position
        Vector3 startPosition = transform.position;
        Vector3 endPosition;

        // Skjut lasern rakt framåt med Raycast
        if (Physics.Raycast(startPosition, transform.forward, out hit, laserRange, hitLayers))
        {
            // Träffpunkt blir laserns slutdestination
            endPosition = hit.point;

            // Se till att lasern inte träffar den fiende som faktiskt skjuter den!
            if (hit.transform.root != transform.root)
            {
                // Skicka positionerna direkt till din VFX Graph!
                UpdateVFXPositions(startPosition, endPosition);

                // 1. TRÄFFAR SPELAREN
                if (hit.collider.CompareTag("Player") && !laserHitTarget)
                {
                    Player playerScript = hit.collider.GetComponent<Player>();
                    if (playerScript != null)
                    {
                        playerScript.TakeDamage(laserDamage);
                        laserHitTarget = true;
                        
                        // Ta bort skadeskriptet så den inte skadar mer (behåller VFX-objektet vid liv)
                        Destroy(GetComponent<EnemiesDamage>()); 
                    }
                }
                // 2. TRÄFFAR EN FIENDE
                else if (hit.collider.CompareTag("Enemie") && !laserHitTarget)
                {
                    EnemiesHealth enemyHealth = hit.collider.GetComponent<EnemiesHealth>();
                    if (enemyHealth != null)
                    {
                        enemyHealth.TakeDamage(laserDamage);
                        laserHitTarget = true;
                        
                        Destroy(GetComponent<EnemiesDamage>()); 
                    }
                }
                else if(hit.collider.CompareTag("RangerCover") && !laserHitTarget)
                {
                    RangerCover rangerCover = hit.collider.GetComponent<RangerCover>();
                    if (rangerCover != null)
                    {
                        rangerCover.TakeDamage(laserDamage);
                        laserHitTarget = true;
                        
                        Destroy(GetComponent<EnemiesDamage>()); 
                    }
                }
                 else if(hit.collider.CompareTag("Ranger") && !laserHitTarget)
                {
                    RangerHealth rangerCover = hit.collider.GetComponent<RangerHealth>();
                    if (rangerCover != null)
                    {
                        rangerCover.TakeDamage(laserDamage);
                        laserHitTarget = true;
                        
                        Destroy(GetComponent<EnemiesDamage>()); 
                    }
                }
            }
        }
        else
        {
            // Om vi inte träffar något, sätt slutpunkten till max räckvidd rakt framåt
            endPosition = startPosition + (transform.forward * laserRange);
            UpdateVFXPositions(startPosition, endPosition);
        }

        // Timer för att stänga av VFX-lasern efter dess duration
        laserTimer -= Time.deltaTime;
        if (laserTimer <= 0)
        {
            if (vfxLaser != null)
            {
                vfxLaser.Stop(); // Stoppar partikelutsläppet i VFX Graphen
            }
        }
    }

    // Hjälpmetod för att säkert skicka koordinater till grafikkortet (VFX Graph)
    void UpdateVFXPositions(Vector3 start, Vector3 end)
    {
        if (vfxLaser != null && vfxLaser.HasVector3(startPosName) && vfxLaser.HasVector3(endPosName))
        {
            vfxLaser.SetVector3(startPosName, start);
            vfxLaser.SetVector3(endPosName, end);
        }
    }
}