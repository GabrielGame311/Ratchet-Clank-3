using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Thyrra-roboten som i spelet: får syn på Ratchet, går fram med tunga steg, stannar och skjuter en gång med varje arm
/// och byter sedan plats. Den går inte utför kanter eller in i väggar och håller avstånd till de andra robotarna.
/// </summary>
public class ThyrranoidLaser : MonoBehaviour
{
    [Tooltip("På: står kvar och skjuter på rangers")] public bool IsIdle = false;
    [Tooltip("Grader per sekund. 0 = spelets fart")] public float RotateSpeed;
    public GameObject Particle1;
    public GameObject Particle2;

    public Transform Point1;
    public Transform Point2;

    [Tooltip("Så fort går den. Den springer om målet är långt borta")] public float MoveSpeed;
    public bool IsShoot = false;

    [Tooltip("Sekunder mellan omgångarna")] public float ShootTime;
    [Tooltip("Så nära går den. Över 1000 = står kvar på sin plats")] public float PlayerDistance;
    [Tooltip("Så långt ser den")] public float ShootDistance;
    public bool SePlayer = false;

    public Animator anime;
    public int ShootCount = 0;

    [Header("Rörelse")]
    [Tooltip("Minsta synhåll, även om ShootDistance är kortare")] public float MinSight = 20f;
    [Tooltip("Går aldrig närmare än så här")] public float KeepAway = 5.5f;
    [Tooltip("Så långt från sin plats får den gå")] public float Leash = 28f;

    [Header("Träffad")]
    [Tooltip("Så långt bakåt kastas den av en träff")] public float HopBack = 2.8f;
    [Tooltip("Så högt lyfter den")] public float HopHeight = 0.8f;
    [Tooltip("Träffar som gör mindre skada än så här kastar den inte")] public int HopDamage = 3;
    [Tooltip("Så många träffar tål den minst, hur starkt vapnet än är. 4 = tre hopp och sedan sprängs den. 0 = vapnets hela skada")] public int HitsToKill = 4;

    const float ChargeTime = 0.35f;
    const float Radius = 1f;

    static readonly List<ThyrranoidLaser> all = new List<ThyrranoidLaser>();
    static float nextVolley;

    EnemiesHealth myHealth;
    Rigidbody rb;
    ThyrraRobot moves;
    AnimatorOverrideController clips;
    AnimationClip runSlot;
    float startShoot, stepClock, walkSpeed;
    bool running;
    Vector3 home;
    Transform ranger;
    float nextLook;
    Coroutine brain;
    float nextHitSound;
    int hitFrame = -1;
    int fullHealth, softFrame = -1, softTaken;
    float floor;
    bool hopping;

    /// <summary>I luften efter en träff.</summary>
    public bool Hopping => hopping;
    readonly List<EnemiesDamage> shots = new List<EnemiesDamage>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Forget()
    {
        all.Clear();
        nextVolley = 0f;
    }

    void OnEnable()
    {
        all.Add(this);
        if (myHealth == null) return;
        myHealth.Damaged += Hurt;
        brain = StartCoroutine(Think());
    }

    void OnDisable()
    {
        all.Remove(this);
        StopAllCoroutines();
        brain = null;
        if (myHealth != null) myHealth.Damaged -= Hurt;
        hopping = false;
        if (rb != null && !Ground(transform.position, 0.5f, out _)) rb.isKinematic = false;
    }

    void Start()
    {
        if (anime == null) anime = GetComponentInChildren<Animator>();
        myHealth = GetComponent<EnemiesHealth>();
        rb = GetComponent<Rigidbody>();
        startShoot = Mathf.Max(0.3f, ShootTime);
        home = transform.position;
        if (myHealth != null) fullHealth = myHealth.health;
        UseGameClips();
        if (myHealth != null) myHealth.Damaged += Hurt;
        brain = StartCoroutine(Think());
    }

    /// <summary>Byter Run och Shoot i robotens Animator mot spelets, med rätt takt.</summary>
    void UseGameClips()
    {
        moves = ThyrraRobot.Asset;
        if (moves == null || anime == null || anime.runtimeAnimatorController == null) return;
        clips = new AnimatorOverrideController(anime.runtimeAnimatorController);
        foreach (AnimationClip clip in anime.runtimeAnimatorController.animationClips)
        {
            if (clip.name == "Run")
            {
                runSlot = clip;
                clips[clip] = moves.Walk;
            }
            else if (clip.name == "Shoot" && moves.Shoot != null) clips[clip] = moves.Shoot;
        }

        anime.runtimeAnimatorController = clips;
    }

    void Update()
    {
        transform.eulerAngles = new Vector3(0, transform.eulerAngles.y, 0);

        Footing();

        // Robotar som trycks ihop ska inte flyga iväg
        if (rb != null && !rb.isKinematic && rb.linearVelocity.y > 3f) rb.linearVelocity = new Vector3(rb.linearVelocity.x, 3f, rb.linearVelocity.z);
    }

    // --- MÅL ---
    /// <summary>Hela Ratchet, inte den kroppsdel som råkade ligga i lagret.</summary>
    Transform Target()
    {
        Transform found = IsIdle && ranger != null ? ranger : myHealth != null ? myHealth.currentTarget : null;
        if (found == null) return null;
        RatchetController player = found.GetComponentInParent<RatchetController>();
        if (player == null && found.GetComponentInParent<Player>() != null) player = RatchetController.RatchetController_;
        return player != null ? player.transform : found;
    }

    static Vector3 Flat(Vector3 way)
    {
        way.y = 0f;
        return way;
    }

    Transform NearestRanger()
    {
        Transform best = null;
        float nearest = 30f;
        foreach (RangerHealth one in FindObjectsByType<RangerHealth>(FindObjectsSortMode.None))
        {
            float far = Vector3.Distance(one.transform.position, transform.position);
            if (far >= nearest) continue;
            nearest = far;
            best = one.transform;
        }

        return best;
    }

    // --- BETEENDE ---
    IEnumerator Think()
    {
        yield return null;
        float side = Random.value < 0.5f ? 1f : -1f;
        while (true)
        {
            if (IsIdle)
            {
                yield return Guard();
                continue;
            }

            Transform target = Target();
            float sight = Mathf.Max(ShootDistance, MinSight);
            SePlayer = target != null && Vector3.Distance(target.position, transform.position) < sight;
            if (!SePlayer)
            {
                // Tillbaka till sin plats
                if (Flat(home - transform.position).magnitude > 2f && PlayerDistance < 1000f) yield return Walk(() => home, 1.2f, 1.5f);
                Halt();
                yield return new WaitForSeconds(0.15f);
                continue;
            }

            if (!noticed)
            {
                noticed = true;
                RC3Sounds.Play("Robot notice", transform.position + Vector3.up * 2f);
                yield return Face(1.2f);
                yield return new WaitForSeconds(Random.Range(0f, 0.35f));
            }

            bool stays = PlayerDistance > 1000f;
            float near = Mathf.Clamp(PlayerDistance, KeepAway + 1.5f, 9f);

            // 1. Fram tills den ser Ratchet och är nära nog
            if (!stays && (Distance() > near + 3f || !Clear())) yield return Walk(Ahead, near, 2.6f);

            // 2. Skjuter
            if (Distance() < sight && Clear())
            {
                float wait = nextVolley - Time.time;
                nextVolley = Mathf.Max(Time.time, nextVolley) + 0.45f; // robotarna turas om
                if (wait > 0f) yield return FaceFor(Mathf.Min(wait, 1.5f));
                yield return Face(0.9f);
                yield return Volley();
            }
            else yield return FaceFor(0.4f);

            // 3. Byter plats, oftast åt samma håll runt Ratchet
            if (!stays && Target() != null)
            {
                if (Random.value < 0.3f) side = -side;
                float turn = Random.Range(35f, 65f) * side;
                Vector3 centre = Target().position, out_ = Flat(transform.position - centre).normalized;
                Vector3 spot = centre + Quaternion.Euler(0f, turn, 0f) * out_ * Random.Range(near - 0.5f, near + 1.5f);
                float before = walked;
                yield return Walk(() => spot, 1f, Random.Range(1.3f, 2.2f));
                if (walked - before < 0.8f) side = -side; // vägg eller kant åt det hållet
            }

            yield return FaceFor(startShoot * Random.Range(0.35f, 0.7f));
        }
    }

    bool noticed;
    float walked;

    float Distance()
    {
        Transform target = Target();
        return target != null ? Vector3.Distance(target.position, transform.position) : 999f;
    }

    Vector3 Ahead()
    {
        Transform target = Target();
        return target != null ? target.position : transform.position;
    }

    /// <summary>Står på sin plats och skjuter på rangers, i öppningen av banan.</summary>
    IEnumerator Guard()
    {
        if (Time.time > nextLook)
        {
            nextLook = Time.time + 0.5f;
            ranger = NearestRanger();
        }

        Transform target = Target();
        ShootTime -= Time.deltaTime;
        if (target != null) Turn(Flat(target.position - transform.position), 180f);
        if (ShootTime < 0f && target != null)
        {
            ShootTime = startShoot;
            yield return Volley();
        }

        yield return null;
    }

    /// <summary>En stråle från varje arm.</summary>
    IEnumerator Volley()
    {
        if (anime == null) yield break;
        Halt();
        IsShoot = true;
        float[] shots = moves != null && moves.Shots.Length > 1 ? moves.Shots : new[] { 0.77f, 1.73f };
        float length = moves != null && moves.Shoot != null ? moves.Shoot.length : 2.4f;
        ShootCount = 0;

        // Första armen laddar innan animationen börjar, den andra under den
        Fire(ChargeTime + shots[0] + 0.05f);
        for (float t = 0f; t < ChargeTime; t += Time.deltaTime) yield return Aiming();
        anime.CrossFadeInFixedTime("Shoot", 0.06f, 0);
        float at = 0f;
        for (; at < shots[1] - ChargeTime; at += Time.deltaTime) yield return Aiming();
        Fire(ChargeTime + 0.05f);
        for (; at < length - 0.1f; at += Time.deltaTime) yield return Aiming();
        IsShoot = false;
    }

    object Aiming()
    {
        Transform target = Target();
        if (target != null) Turn(Flat(target.position - transform.position), 75f);
        return null;
    }

    /// <summary>Anropas från gamla skjutanimationen, varannan gång från varje arm.</summary>
    public void Shoot()
    {
        if (moves == null) Fire(0.25f);
    }

    void Fire(float charge)
    {
        Transform target = Target();
        if (target == null) return;
        bool first = ShootCount == 0;
        ShootCount = first ? 1 : 0;
        Transform point = first ? Point1 : Point2;
        GameObject shot = Instantiate(first ? Particle1 : Particle2, point.position, point.rotation);
        if (shot.TryGetComponent(out EnemiesDamage laser))
        {
            laser.Aim(transform, point, target, charge);
            shots.RemoveAll(one => one == null);
            shots.Add(laser);
        }

        Destroy(shot, 3f);
    }

    /// <summary>Fri väg mellan roboten och målet?</summary>
    bool Clear()
    {
        Transform target = Target();
        if (target == null) return false;
        Vector3 to = EnemiesDamage.Middle(target);
        Vector3 side = Vector3.Cross(Vector3.up, Flat(to - transform.position).normalized) * 1.5f;
        return Free(transform.position + Vector3.up * 2.1f + side, to, target) && Free(transform.position + Vector3.up * 2.1f - side, to, target);
    }

    bool Free(Vector3 from, Vector3 to, Transform target)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(from, to - from, Vector3.Distance(from, to), ~0, QueryTriggerInteraction.Ignore))
            if (EnemiesDamage.Stops(hit.collider, transform) && !hit.collider.transform.IsChildOf(target) && hit.collider.GetComponentInParent<Player>() == null && hit.collider.GetComponentInParent<EnemiesHealth>() == null) return false;
        return true;
    }

    // --- RÖRELSE ---
    void Halt()
    {
        if (anime != null) anime.SetBool("Run", false);
    }

    void Turn(Vector3 way, float speed)
    {
        if (way.sqrMagnitude < 0.01f) return;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(way), speed * Time.deltaTime);
    }

    float TurnSpeed => RotateSpeed > 60f ? RotateSpeed : 170f;

    /// <summary>Vänder sig mot målet, med gående fötter om det är långt runt.</summary>
    IEnumerator Face(float longest)
    {
        for (float t = 0f; t < longest; t += Time.deltaTime)
        {
            Transform target = Target();
            if (target == null) break;
            Vector3 way = Flat(target.position - transform.position);
            float off = Vector3.Angle(transform.forward, way);
            if (off < 6f) break;
            if (anime != null) anime.SetBool("Run", off > 35f);
            Turn(way, TurnSpeed);
            yield return null;
        }

        Halt();
    }

    IEnumerator FaceFor(float seconds)
    {
        Halt();
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            yield return Aiming();
        }
    }

    IEnumerator Walk(System.Func<Vector3> goal, float near, float longest)
    {
        float stuck = 0f;
        Vector3 going = transform.forward;
        stepClock = 0f;
        for (float t = 0f; t < longest && stuck < 0.35f; t += Time.deltaTime)
        {
            Vector3 to = Flat(goal() - transform.position);
            if (to.magnitude < near) break;
            bool fast = to.magnitude > near + 9f;
            Gait(fast);

            // Undan från de andra robotarna och från Ratchet
            Vector3 way = to.normalized;
            foreach (ThyrranoidLaser other in all)
            {
                if (other == this) continue;
                Vector3 off = Flat(transform.position - other.transform.position);
                if (off.magnitude < 4.5f && off.sqrMagnitude > 0.01f) way += off.normalized * (1.4f * (1f - off.magnitude / 4.5f));
            }

            Transform target = Target();
            if (target != null)
            {
                Vector3 off = Flat(transform.position - target.position);
                if (off.magnitude < KeepAway && off.sqrMagnitude > 0.01f) way += off.normalized * 1.2f;
            }

            way = FreeWay(Flat(way).normalized);
            if (way == Vector3.zero)
            {
                stuck += Time.deltaTime;
                Halt();
                yield return null;
                continue;
            }

            going = way;
            Turn(going, TurnSpeed);
            float along = Mathf.Clamp01(Vector3.Dot(transform.forward, going));
            float speed = walkSpeed * along;
            if (anime != null) anime.SetBool("Run", true);
            Step(transform.forward * (speed * Time.deltaTime));
            walked += speed * Time.deltaTime;
            Steps(fast);
            yield return null;
        }

        Halt();
    }

    /// <summary>Gång eller språng, med farten som gör att fötterna inte glider.</summary>
    void Gait(bool fast)
    {
        if (moves == null)
        {
            walkSpeed = MoveSpeed > 0f ? MoveSpeed : 3f;
            return;
        }

        float size = transform.lossyScale.y;
        float feet = (fast ? moves.RunSpeed : moves.WalkSpeed) * size;
        walkSpeed = fast ? feet : Mathf.Max(feet, Mathf.Min(MoveSpeed, feet * 1.35f));
        if (anime != null && anime.GetCurrentAnimatorStateInfo(0).IsName("Run")) anime.speed = walkSpeed / Mathf.Max(0.1f, feet);
        else if (anime != null) anime.speed = 1f;
        if (fast == running || clips == null || runSlot == null) return;
        running = fast;
        clips[runSlot] = fast ? moves.Run : moves.Walk;
    }

    void Steps(bool fast)
    {
        if (moves == null) return;
        float[] beats = fast ? moves.RunSteps : moves.WalkSteps;
        float length = (fast ? moves.Run : moves.Walk).length, before = stepClock;
        stepClock += Time.deltaTime * (anime != null ? anime.speed : 1f);
        foreach (float beat in beats)
            if (before < beat && stepClock >= beat)
            {
                RC3Sounds.Play("Stomp", transform.position);
                RC3Sounds.Play("Step", transform.position + Vector3.up);
            }

        if (stepClock > length) stepClock -= length;
    }

    /// <summary>Riktningen dit den vill, eller den närmaste som varken leder in i en vägg, utför en kant eller för långt hemifrån.</summary>
    Vector3 FreeWay(Vector3 way)
    {
        foreach (float turn in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f })
        {
            Vector3 one = Quaternion.Euler(0f, turn, 0f) * way;
            if (Open(one)) return one;
        }

        return Vector3.zero;
    }

    bool Open(Vector3 way)
    {
        Vector3 next = transform.position + way * 1.6f;
        Vector3 fromHome = Flat(next - home);
        if (fromHome.magnitude > Leash && fromHome.magnitude > Flat(transform.position - home).magnitude) return false;
        foreach (ThyrranoidLaser other in all)
        {
            if (other == this) continue;
            float then = Flat(next - other.transform.position).magnitude;
            if (then < 4.4f && then < Flat(transform.position - other.transform.position).magnitude) return false;
        }

        if (!Ground(next, 1.3f, out Vector3 ground) || Mathf.Abs(ground.y - transform.position.y) > 1.1f) return false;
        foreach (RaycastHit hit in Physics.SphereCastAll(transform.position + Vector3.up * 1.9f, Radius * 0.7f, way, 1.8f, ~0, QueryTriggerInteraction.Ignore))
            if (EnemiesDamage.Stops(hit.collider, transform) && hit.distance > 0f && hit.normal.y < 0.6f && hit.collider.GetComponentInParent<Player>() == null) return false;
        return true;
    }

    bool Ground(Vector3 at, float reach, out Vector3 ground)
    {
        ground = at;
        float top = float.MinValue;
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * reach, Vector3.down, reach * 2f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!EnemiesDamage.Stops(hit.collider, transform) || hit.collider.attachedRigidbody != null || hit.collider is CharacterController || hit.point.y <= top) continue;
            top = hit.point.y;
            ground = hit.point;
        }

        return top > float.MinValue;
    }

    void Step(Vector3 move)
    {
        Vector3 next = transform.position + move;
        if (Ground(next, 0.8f, out Vector3 ground)) next.y = Mathf.MoveTowards(transform.position.y, ground.y, 4f * Time.deltaTime);
        if (rb != null)
        {
            rb.position = next;
            if (!rb.isKinematic) rb.linearVelocity = new Vector3(0f, Mathf.Min(0f, rb.linearVelocity.y), 0f);
        }

        transform.position = next;
    }

    // --- TRÄFFAD ---
    /// <summary>Ett skott tar högst sin del av hälsan, även om det träffar flera delar av roboten samtidigt.</summary>
    public int Soften(int damage)
    {
        if (HitsToKill <= 0 || fullHealth <= 0 || !isActiveAndEnabled) return damage;
        if (softFrame != Time.frameCount)
        {
            softFrame = Time.frameCount;
            softTaken = 0;
        }

        damage = Mathf.Min(damage, Mathf.CeilToInt((float)fullHealth / HitsToKill) - softTaken);
        softTaken += damage;
        return damage;
    }

    void Hurt(int damage)
    {
        if (!isActiveAndEnabled) return;
        noticed = true;
        bool hop = damage >= HopDamage;
        if (hop && hitFrame == Time.frameCount) return; // samma skott kan träffa flera delar av roboten
        if (hop) hitFrame = Time.frameCount;
        if (hop || Time.time > nextHitSound)
        {
            nextHitSound = Time.time + 1f;
            RC3Sounds.Play("Robot hit", transform.position + Vector3.up * 2f, hop ? 1f : 0.5f);
        }

        if (!hop || myHealth.health <= 0) return;
        if (!hopping && !Ground(transform.position, 1.2f, out _)) return; // faller från ett skepp: landa först
        // Avbryter det den höll på med, även mitt i ett skott. Bara hoppet styr roboten tills den har landat
        StopAllCoroutines();
        brain = StartCoroutine(Hop());
    }

    /// <summary>Kastas upp och bakåt, vänder sig mot Ratchet i luften och sjunker ihop när den landar. Damage-animationen är gjord för just den här banan.</summary>
    IEnumerator Hop()
    {
        const float Air = 0.5f, Settle = 0.34f, Lands = 0.54f;
        foreach (EnemiesDamage shot in shots)
            if (shot != null && !shot.Fired) Destroy(shot.gameObject);
        shots.Clear();
        IsShoot = false;
        ShootCount = 0;
        if (!hopping) floor = transform.position.y;
        hopping = true;
        Footing();

        Transform target = Target();
        Vector3 away = target != null ? Flat(transform.position - target.position).normalized : -transform.forward;
        if (away == Vector3.zero) away = -transform.forward;
        Vector3 from = transform.position, to = Landing(away);
        floor = to.y;

        // En träff i luften ger ny fart bakåt och en liten skjuts uppåt, men den klättrar aldrig högre och högre
        float gravity = 8f * HopHeight / (Air * Air), ground = Mathf.Max(from.y, to.y);
        float top = Mathf.Max(ground + 0.15f, Mathf.Min(ground + HopHeight, to.y + HopHeight * 1.4f));
        float up = Mathf.Sqrt(2f * gravity * (top - from.y)), air = up / gravity + Mathf.Sqrt(2f * (top - to.y) / gravity);
        if (anime != null)
        {
            anime.speed = 1f;
            Halt();
            anime.CrossFadeInFixedTime("Damage", 0.09f, 0, Mathf.Clamp(Lands - air, 0.04f, 0.2f)); // landar när animationen gör det
        }

        for (float t = Time.deltaTime; t < air; t += Time.deltaTime)
        {
            Vector3 at = Vector3.Lerp(from, to, t / air);
            at.y = from.y + up * t - gravity * 0.5f * t * t;
            Place(at);
            if (target != null) Turn(Flat(target.position - transform.position), 420f);
            yield return null;
        }

        Place(to);
        hopping = false;
        RC3Sounds.Play("Stomp", to);
        RC3Sounds.Play("Robot hurt", to + Vector3.up);
        for (float t = 0f; t < Settle; t += Time.deltaTime)
        {
            Place(transform.position);
            yield return Aiming();
        }

        // Reser sig klart innan den går eller skjuter igen
        for (float t = 0f; t < 0.4f && anime != null && (anime.IsInTransition(0) || !anime.GetCurrentAnimatorStateInfo(0).IsName("Idle")); t += Time.deltaTime) yield return Aiming();
        yield return Think();
    }

    /// <summary>På marken styr koden ensam. Kapseln når 9 cm under fötterna, så annars lyfter fysiken roboten medan gången drar ner den och den darrar.</summary>
    void Footing()
    {
        if (rb == null) return;
        bool ground = Ground(transform.position, 0.5f, out Vector3 floor), steady = hopping || ground;
        if (rb.isKinematic != steady)
        {
            if (steady) rb.linearVelocity = Vector3.zero;
            rb.isKinematic = steady;
        }

        if (hopping || !ground) return;
        Vector3 at = transform.position;
        at.y = Mathf.MoveTowards(at.y, floor.y, 4f * Time.deltaTime);
        if (at.y != transform.position.y) Place(at);
    }

    void Place(Vector3 at)
    {
        transform.position = at;
        if (rb == null) return;
        rb.position = at;
        if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
    }

    /// <summary>Så långt bakåt det finns mark och fritt, utan att hamna på en annan robot.</summary>
    Vector3 Landing(Vector3 away)
    {
        Vector3 start = transform.position;
        start.y = floor; // marken där hoppet började, även om den redan är i luften
        if (Ground(start, 1.5f, out Vector3 under)) start.y = under.y;
        float free = HopBack;
        foreach (RaycastHit hit in Physics.SphereCastAll(start + Vector3.up * 1.9f, Radius * 0.7f, away, HopBack + 0.3f, ~0, QueryTriggerInteraction.Ignore))
            if (EnemiesDamage.Stops(hit.collider, transform) && hit.distance > 0f && hit.normal.y < 0.6f && hit.collider.GetComponentInParent<Player>() == null) free = Mathf.Min(free, hit.distance - 0.3f);

        Vector3 best = start;
        for (float far = 0.4f; far <= free + 0.01f; far += 0.4f)
        {
            Vector3 next = start + away * far;
            next.y = best.y;
            if (!Ground(next, 1.1f, out Vector3 ground) || !Ground(next + away * 0.7f, 1.3f, out _)) break;
            bool crowded = false;
            foreach (ThyrranoidLaser other in all)
                if (other != this && Flat(next - other.transform.position).magnitude < Mathf.Min(3f, Flat(start - other.transform.position).magnitude)) crowded = true;
            if (crowded) break;
            best = ground;
        }

        return best;
    }
}
