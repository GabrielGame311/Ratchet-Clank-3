using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ratchets skiftnyckel: kombo med tre slag på marken, hyperslag i luften och kast som kommer tillbaka.
/// Träffar mäts runt spelaren i stället för med nyckelns kolliderare, som lätt missar i snabba svingar.
/// </summary>
public class Wrench : MonoBehaviour
{
    [Header("References")]
    public Transform player;
    public Transform handPosition;
    public Transform Object; // Själva modellen som snurrar vid kast. Tom = hela nyckeln
    public RatchetController controller;
    public Animator anime; // Ratchet Animator
    public Animator animeWrench; // Wrench Animator
    public AudioSource wrnechsound;
    public AudioSource hitSound;
    [Tooltip("När hyperslaget träffar marken. Tom = samma ljud som ett vanligt slag")]
    public AudioClip slamSound;
    [Tooltip("Tonhöjden varierar mellan de här värdena, som i originalet")]
    public Vector2 swingPitch = new Vector2(0.9f, 1.05f);
    public ParticleSystem particleSplash;
    public LayerMask enemyLayer;

    [Header("Melee Settings")]
    public float moveSpeed = 5f;
    [Tooltip("Hur långt Ratchet kliver fram per slag")]
    public float attackMoveDistance = 1f;
    [Tooltip("Vänder sig mot fiender och lådor inom den här radien")]
    public float autoAimRadius = 2.5f;
    public float autoAimAngle = 60f;
    public float lungeDistance = 1f;
    public int damage = 1;
    [Tooltip("Räckvidd framåt för slag 1 och 2")]
    public float hitReach = 1.6f;
    [Tooltip("Radie runt Ratchet för slag 3 (snurren) och hyperslaget")]
    public float spinRadius = 1.6f;
    public float thirdHitMultiplier = 1.5f;
    public float hyperStrikeMultiplier = 2f;

    [Header("Hyper Strike (slag i luften)")]
    public float hyperHop = 5.5f;
    public float hyperFallSpeed = 14f;

    [Header("Throw Settings")]
    public KeyCode crouchKey = KeyCode.C; // Crouch + slag = kast
    public float throwSpeed = 20f;
    public float returnDelay = 0.3f;
    public float throwDuration = 0.6f;

    /// <summary>true medan ett slag eller kast pågår.</summary>
    public bool Isplaying => move != Move.None;

    enum Move { None, Swing, Hyper, Throw }

    // Tider i sekunder i respektive animationsklipp
    struct Swing
    {
        public string State;
        public float HitStart, HitEnd, NextAt, UnlockAt, End, LungeAt;
        public bool Spin;
    }

    static readonly Swing[] Combo =
    {
        new Swing { State = "StartWrench",   HitStart = 0.03f, HitEnd = 0.20f, NextAt = 0.26f, UnlockAt = 0.36f, End = 0.50f },
        new Swing { State = "WrenchSwing2",  HitStart = 0.05f, HitEnd = 0.20f, NextAt = 0.28f, UnlockAt = 0.38f, End = 0.55f },
        new Swing { State = "Second Wrench", HitStart = 0.18f, HitEnd = 0.45f, NextAt = 0.75f, UnlockAt = 0.62f, End = 0.95f, LungeAt = 0.12f, Spin = true },
    };

    const string HyperState = "HyperStrike";
    const string ThrowState = "ThrowWrench";
    const string HyperSpeedParameter = "WrenchSpeed";
    const float HyperWindup = 0.36f;      // Nyckeln är höjd, här fryses klippet tills Ratchet landar
    const float HyperImpactStart = 0.44f; // Nyckeln slår i marken
    const float HyperImpactHit = 0.12f;
    const float HyperUnlock = 0.25f;
    const float HyperEnd = 0.35f;
    const float HyperMaxFall = 2f;
    const float ThrowReleaseAt = 0.17f;   // Reserv om animationshändelsen (Throw.cs) saknas
    const float ThrowCatchStart = 1.75f;
    const float ThrowCatchUnlock = 0.3f;
    const float ThrowHitRadius = 0.6f;
    const float ThrowMaxReturn = 3f;
    const float InputBuffer = 0.3f;
    const float ComboGrace = 0.15f;       // Så länge efter ett slag fortsätter kombon

    static readonly Collider[] Overlaps = new Collider[64];

    Move move;
    int swing;
    int nextSwing;
    float moveTime;
    float comboTimer;
    float bufferTimer;
    int lastRequestFrame = -1;
    bool lunged, unlocked;
    Vector3 attackDirection;
    float lungeLength;

    bool slamming, landed;
    float impactTime;

    enum Flight { InHand, Out, Wait, Return }
    Flight flight;
    float flightTime, spinAngle;
    Vector3 flightPosition, flightDirection;

    Vector3 restPosition, restScale;
    Quaternion restRotation;
    Quaternion modelRestRotation = Quaternion.identity;

    readonly HashSet<Component> alreadyHit = new HashSet<Component>();

    private void Awake()
    {
        restPosition = transform.localPosition;
        restRotation = transform.localRotation;
        restScale = transform.localScale;
        if (Object != null) modelRestRotation = Object.localRotation;

        if (anime == null)
        {
            GameObject ratchet = GameObject.FindGameObjectWithTag("Ratchet");
            if (ratchet != null) anime = ratchet.GetComponent<Animator>();
        }
        if (controller == null) controller = FindObjectOfType<RatchetController>();
        if (player == null && controller != null) player = controller.transform;
    }

    private void OnDisable()
    {
        // Vapenbyte mitt i ett slag eller kast
        if (flight != Flight.InHand) ReturnToHand();
        StopMove();
        comboTimer = 0f;
        bufferTimer = 0f;
        nextSwing = 0;
    }

    private void Update()
    {
        if (anime == null || controller == null) return;

        anime.SetBool("Gun", false);
        bufferTimer -= Time.deltaTime;
        comboTimer -= Time.deltaTime;

        if (AttackPressed()) RequestAttack();

        // T.ex. död, skruvuppdrag eller klättring
        if (!controller.CanAttack)
        {
            if (bufferTimer > 0f) Debug.LogWarning("[Wrench] Kan inte slå: " + controller.AttackBlockReason);
            if (flight != Flight.InHand) ReturnToHand();
            StopMove();
            bufferTimer = 0f;
            return;
        }

        moveTime += Time.deltaTime;

        switch (move)
        {
            case Move.Swing: UpdateSwing(); break;
            case Move.Hyper: UpdateHyper(); break;
            case Move.Throw: UpdateThrow(); break;
        }

        if (move != Move.None) return;

        if (Input.GetKeyDown(KeyCode.Mouse1) && controller.IsGrounded)
        {
            StartThrow();
        }
        else if (bufferTimer > 0f)
        {
            if (!controller.IsGrounded) StartHyper();
            else if (CrouchHeld()) StartThrow();
            else StartSwing(comboTimer > 0f ? nextSwing : 0);
        }
    }

    private void LateUpdate()
    {
        // Under kastet ligger nyckeln kvar i handen i hierarkin, men ritas där den flyger
        if (flight == Flight.InHand) return;

        transform.position = flightPosition;
        if (Object != null) Object.localRotation = modelRestRotation * Quaternion.Euler(0f, spinAngle, 0f);
        else transform.rotation = Quaternion.Euler(90f, spinAngle, 0f);
    }

    // --- KNAPPAR ---

    bool AttackPressed()
    {
        if (Time.timeScale <= 0f) return false; // Vapenhjulet eller en meny är öppen
        return Input.GetKeyDown(KeyCode.F) ||
               (controller.controls != null && controller.controls.PlaystationControlls.Wrench.WasPressedThisFrame());
    }

    bool CrouchHeld()
    {
        return Input.GetKey(crouchKey) ||
               (controller.controls != null && controller.controls.PlaystationControlls.Crouch.IsPressed());
    }

    /// <summary>Slår nu, eller så fort det pågående slaget tillåter. Anropas även av WeaponSwitcher när nyckeln tas fram.</summary>
    public void RequestAttack()
    {
        if (lastRequestFrame == Time.frameCount) return;
        lastRequestFrame = Time.frameCount;
        bufferTimer = InputBuffer;
    }

    // --- KOMBO PÅ MARKEN ---

    void StartSwing(int index)
    {
        // Andra figurer med taggen "Ratchet" kan sakna slag 2
        if (!HasState(Combo[index].State)) index = 0;

        move = Move.Swing;
        swing = index;
        nextSwing = (index + 1) % Combo.Length;
        BeginMove();
        Aim();

        if (HasState(Combo[index].State)) anime.CrossFadeInFixedTime(Combo[index].State, 0.05f, 0, 0f);
        else anime.SetTrigger("Wrench");
        PlaySwingEffects();

        controller.BeginGroundAttack(attackDirection, 0f, 0f);
    }

    void UpdateSwing()
    {
        Swing current = Combo[swing];

        if (!lunged && moveTime >= current.LungeAt)
        {
            lunged = true;
            if (lungeLength > 0.05f && moveSpeed > 0f)
                controller.BeginGroundAttack(attackDirection, moveSpeed, lungeLength / moveSpeed);
        }

        // Prövas även rutan då fönstret stänger, så att låg FPS inte hoppar över träffen
        if (moveTime >= current.HitStart && moveTime - Time.deltaTime <= current.HitEnd)
        {
            int amount = swing == Combo.Length - 1 ? Scaled(thirdHitMultiplier) : damage;
            Vector3 body = player.position + Vector3.up * 0.6f;

            if (current.Spin) HitArea(body, spinRadius, amount);
            else HitArea(body + player.forward * (hitReach * 0.5f), hitReach * 0.55f, amount);
        }

        if (!unlocked && moveTime >= current.UnlockAt)
        {
            unlocked = true;
            controller.EndAttack();
        }

        if (bufferTimer > 0f && moveTime >= current.NextAt && controller.IsGrounded)
        {
            if (CrouchHeld()) StartThrow();
            else StartSwing(nextSwing);
            return;
        }

        bool leaving = unlocked && (controller.HasMoveInput || !controller.IsGrounded);
        if (leaving || moveTime >= current.End)
        {
            if (leaving && controller.IsGrounded) controller.PlayLocomotion();
            comboTimer = Mathf.Max(current.End - moveTime, 0f) + ComboGrace;
            StopMove();
        }
    }

    /// <summary>Slår åt styrriktningen, eller mot närmaste mål framför Ratchet.</summary>
    void Aim()
    {
        Vector3 wanted = controller.HasMoveInput ? controller.MoveInput.normalized : Flat(player.forward);
        attackDirection = wanted;
        lungeLength = controller.HasMoveInput ? Mathf.Max(attackMoveDistance, lungeDistance) : attackMoveDistance * 0.5f;

        float best = float.MaxValue;
        int count = Physics.OverlapSphereNonAlloc(player.position + Vector3.up * 0.6f, autoAimRadius, Overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (FindTarget(Overlaps[i]) == null) continue;

            Vector3 to = Overlaps[i].bounds.center - player.position;
            to.y = 0f;
            float distance = to.magnitude;
            if (distance < 0.05f || Vector3.Angle(wanted, to) > autoAimAngle || distance >= best) continue;

            best = distance;
            attackDirection = to / distance;

            // Stanna framför målet i stället för att kliva in i det
            Vector3 extents = Overlaps[i].bounds.extents;
            float gap = distance - Mathf.Max(extents.x, extents.z) - 0.5f;
            lungeLength = Mathf.Clamp(gap, 0f, attackMoveDistance);
        }
    }

    // --- HYPERSLAG I LUFTEN ---

    void StartHyper()
    {
        if (!HasState(HyperState)) { bufferTimer = 0f; return; }

        move = Move.Hyper;
        BeginMove();
        slamming = landed = false;
        impactTime = 0f;

        anime.SetFloat(HyperSpeedParameter, 1f);
        anime.CrossFadeInFixedTime(HyperState, 0.05f, 0, 0f);
        PlaySwingEffects();
        controller.BeginAirAttack(hyperHop);
    }

    void UpdateHyper()
    {
        if (!landed)
        {
            if (controller.IsGrounded)
            {
                landed = true;
                anime.SetFloat(HyperSpeedParameter, 1f);
                anime.CrossFadeInFixedTime(HyperState, 0.03f, 0, HyperImpactStart);
                if (wrnechsound && slamSound) wrnechsound.PlayOneShot(slamSound);
                else if (wrnechsound) wrnechsound.Play();
            }
            else if (!slamming && moveTime >= HyperWindup)
            {
                slamming = true;
                anime.SetFloat(HyperSpeedParameter, 0f);
                controller.Slam(hyperFallSpeed);
            }
            else if (moveTime > HyperWindup + HyperMaxFall)
            {
                // Väldigt högt fall: lämna tillbaka kontrollen
                StopMove();
                controller.PlayLocomotion();
            }
            if (!landed) return;
        }

        if (impactTime <= HyperImpactHit)
            HitArea(player.position + Vector3.up * 0.4f + player.forward * 0.5f, spinRadius, Scaled(hyperStrikeMultiplier));

        impactTime += Time.deltaTime;

        if (!unlocked && impactTime >= HyperUnlock)
        {
            unlocked = true;
            controller.EndAttack();
        }

        bool leaving = unlocked && (controller.HasMoveInput || !controller.IsGrounded);
        if (leaving || impactTime >= HyperEnd)
        {
            if (leaving && controller.IsGrounded) controller.PlayLocomotion();
            StopMove();
        }
    }

    // --- KAST ---

    void StartThrow()
    {
        move = Move.Throw;
        BeginMove();
        Aim();
        controller.BeginGroundAttack(attackDirection, 0f, 0f);

        if (HasState(ThrowState)) anime.CrossFadeInFixedTime(ThrowState, 0.05f, 0, 0f);
        else anime.SetTrigger("ThrowWrench");
    }

    /// <summary>Släpper nyckeln. Anropas av händelsen i ThrowWrench.anim via Throw.cs.</summary>
    public void Throw1()
    {
        if (move != Move.Throw || flight != Flight.InHand || unlocked || flightTime > 0f) return;

        flight = Flight.Out;
        flightTime = 0f;
        spinAngle = 0f;
        flightDirection = Flat(player.forward);
        flightPosition = player.position + Vector3.up * 0.6f + flightDirection * 0.5f;
        PlaySwingEffects();
    }

    void UpdateThrow()
    {
        float dt = Time.deltaTime;

        if (flight == Flight.InHand)
        {
            if (flightTime <= 0f)
            {
                if (moveTime >= ThrowReleaseAt) Throw1();
                return;
            }

            // Fångad: res på sig, men låt spelaren springa vidare
            flightTime += dt;
            if (!unlocked && flightTime >= ThrowCatchUnlock)
            {
                unlocked = true;
                controller.EndAttack();
            }
            if (unlocked)
            {
                if (controller.HasMoveInput && controller.IsGrounded) controller.PlayLocomotion();
                StopMove();
            }
            return;
        }

        flightTime += dt;
        spinAngle += 1440f * dt;

        if (flight == Flight.Out)
        {
            float step = throwSpeed * dt;
            bool blocked = BlockedAhead(step);
            if (!blocked) flightPosition += flightDirection * step;
            if (blocked || flightTime >= throwDuration) { flight = Flight.Wait; flightTime = 0f; }
        }
        else if (flight == Flight.Wait)
        {
            if (flightTime >= returnDelay)
            {
                flight = Flight.Return;
                flightTime = 0f;
                alreadyHit.Clear(); // Kan träffa igen på hemvägen
            }
        }
        else
        {
            Vector3 hand = handPosition != null ? handPosition.position : player.position + Vector3.up * 0.6f;
            flightPosition = Vector3.MoveTowards(flightPosition, hand, throwSpeed * dt);
            if (Vector3.Distance(flightPosition, hand) < 0.3f || flightTime > ThrowMaxReturn)
            {
                ReturnToHand();
                flightTime = 0.001f; // Markerar att nyckeln är fångad
                if (HasState(ThrowState)) anime.CrossFadeInFixedTime(ThrowState, 0.05f, 0, ThrowCatchStart);
                return;
            }
        }

        HitArea(flightPosition, ThrowHitRadius, damage);
    }

    bool BlockedAhead(float step)
    {
        if (!Physics.Raycast(flightPosition, flightDirection, out RaycastHit hit, step + 0.3f, ~0, QueryTriggerInteraction.Ignore)) return false;
        return !hit.collider.transform.IsChildOf(player) && FindTarget(hit.collider) == null;
    }

    void ReturnToHand()
    {
        flight = Flight.InHand;
        transform.localPosition = restPosition;
        transform.localRotation = restRotation;
        transform.localScale = restScale;
        if (Object != null) Object.localRotation = modelRestRotation;
    }

    // --- TRÄFFAR ---

    void HitArea(Vector3 center, float radius, int amount)
    {
        int count = Physics.OverlapSphereNonAlloc(center, radius, Overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Component target = FindTarget(Overlaps[i]);
            if (target == null || !alreadyHit.Add(target)) continue;

            Vector3 point = Overlaps[i].bounds.ClosestPoint(center);
            ApplyHit(target, amount);
            SpawnEffect(point);
        }
    }

    /// <summary>Det nyckeln och Plasma Whip kan slå på: lådor och levande fiender.</summary>
    public static Component FindTarget(Collider other)
    {
        EnemiesHealth enemy = other.GetComponentInParent<EnemiesHealth>();
        if (enemy != null) return enemy.health > 0 ? enemy : null;

        if (other.TryGetComponent(out Box box)) return box;
        if (other.TryGetComponent(out AmmoCrate ammo)) return ammo;
        if (other.TryGetComponent(out HealthItem health)) return health;
        if (other.TryGetComponent(out BonusBoltCrate bonus)) return bonus;
        if (other.TryGetComponent(out Bomb_box bomb)) return bomb;
        return null;
    }

    public static void ApplyHit(Component target, int amount)
    {
        switch (target)
        {
            case EnemiesHealth enemy: enemy.TakeDamage(amount); break;
            case Box box: box.Break(amount); break;
            case AmmoCrate ammo: ammo.Break(amount); break;
            case HealthItem health: health.Break(amount); break;
            case BonusBoltCrate bonus: bonus.Break(amount); break;
            case Bomb_box bomb: bomb.StartFuse(); break;
        }
    }

    void SpawnEffect(Vector3 point)
    {
        if (hitSound) hitSound.Play();
        if (particleSplash == null) return;
        particleSplash.transform.position = point;
        particleSplash.Play();
    }

    // --- HJÄLP ---

    void BeginMove()
    {
        moveTime = 0f;
        bufferTimer = 0f;
        flightTime = 0f;
        lunged = false;
        unlocked = false;
        alreadyHit.Clear();
    }

    void StopMove()
    {
        if (move == Move.None) return;
        if (move == Move.Hyper && anime != null) anime.SetFloat(HyperSpeedParameter, 1f);
        move = Move.None;
        if (controller != null) controller.EndAttack();
    }

    void PlaySwingEffects()
    {
        if (wrnechsound)
        {
            wrnechsound.pitch = Random.Range(swingPitch.x, swingPitch.y);
            wrnechsound.Play();
        }
        if (animeWrench) animeWrench.SetTrigger("Hit");
    }

    int Scaled(float multiplier) { return Mathf.RoundToInt(damage * multiplier); }

    bool HasState(string state) { return anime.HasState(0, Animator.StringToHash(state)); }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }
}
