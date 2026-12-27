using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plasma Whip: ett brett svep med en lång plasmasnärt, varannan gång från höger och varannan från vänster.
/// På marken står Ratchet stilla medan han slår, i luften slår han i farten. Håll in skjut för att fortsätta slå.
/// </summary>
public class PlasmaWheep : MonoBehaviour
{
    [Header("Träff")]
    public int damage = 50;
    [Tooltip("Snärtens längd")]
    public float reach = 4.5f;
    [Tooltip("Så långt åt varje sida når svepet, i grader")]
    public float sweepAngle = 90f;
    [Tooltip("Hur mycket högre eller lägre än Ratchet ett mål får vara")]
    public float hitHeight = 1.6f;
    [Tooltip("Vänder sig mot fiender och lådor inom den här vinkeln")]
    public float autoAimAngle = 30f;
    [Tooltip("Väggar som stoppar snärten")]
    public LayerMask wallLayers = (1 << 6) | (1 << 7);

    [Header("Snärt")]
    public Material lashMaterial;
    public Color lashColor = new Color(0.45f, 0.35f, 1f, 1f);
    public float lashWidth = 0.35f;
    [Tooltip("Handtagets spets i modellens egna koordinater")]
    public Vector3 tipOffset = new Vector3(-0.0095f, -0.0046f, -0.0019f);

    [Header("Ljud")]
    public AudioClip swingSound;
    [Range(0f, 1f)] public float swingVolume = 0.7f;
    public AudioClip hitSound;
    [Range(0f, 1f)] public float hitVolume = 0.6f;

    // Tider i sekunder. Handen svänger i samma takt i respektive animationsklipp
    struct Swing
    {
        public string State;
        public float Start, Duration, Side; // Side 1 = från höger, -1 = från vänster
    }

    static readonly Swing[] GroundSwings =
    {
        new Swing { State = "StartWrench",  Start = 0.03f, Duration = 0.2f, Side = 1f },
        new Swing { State = "WrenchSwing2", Start = 0.02f, Duration = 0.2f, Side = -1f },
    };
    static readonly Swing AirSwing = new Swing { State = "WhipAir", Start = 0.08f, Duration = 0.22f, Side = 1f };

    const float TipLag = 0.12f;       // Så långt efter handen kommer spetsen
    const float GrowTime = 0.08f;
    const float FadeTime = 0.12f;
    const float JumpAt = 0.36f;       // Svepet är klart, härifrån får ett hopp avbryta
    const float NextAt = 0.42f;
    const float EndAt = 0.5f;
    const float InputBuffer = 0.25f;
    const float CloseRange = 0.7f;    // Så nära träffar snärten oavsett vinkel
    const float BodyHeight = 0.6f;
    const int LashPoints = 24;

    static readonly Collider[] Overlaps = new Collider[128];

    RatchetController controller;
    WeaponAmmos ammo;
    Animator anime;
    AudioSource sound;
    LineRenderer glow, core;

    Swing swing;
    bool swinging, onGround, unlocked;
    float swingTime, bufferTimer;
    int nextSwing;
    readonly HashSet<Component> alreadyHit = new HashSet<Component>();
    readonly Vector3[] points = new Vector3[LashPoints];

    void Awake()
    {
        ammo = GetComponent<WeaponAmmos>();

        // Egen källa på Ratchets hand, så att tonhöjden inte påverkar andra ljud
        sound = gameObject.AddComponent<AudioSource>();
        sound.playOnAwake = false;
        sound.spatialBlend = 0f;

        // Ligger utanför handen, annars följer handens skala med
        glow = CreateLash("PlasmaLash", lashColor, 1f);
        core = CreateLash("PlasmaLashCore", Color.white, 0.35f);
    }

    void OnDisable()
    {
        StopSwing();
        nextSwing = 0;
        bufferTimer = 0f;
    }

    void OnDestroy()
    {
        DestroyLash(glow);
        DestroyLash(core);
    }

    void Update()
    {
        if (controller == null) controller = RatchetController.RatchetController_;
        if (controller == null || controller.anime == null) return;
        anime = controller.anime;

        // Död, uppdrag, lina, klättring och så vidare
        if (!controller.CanAttack)
        {
            StopSwing();
            bufferTimer = 0f;
            return;
        }

        bufferTimer -= Time.deltaTime;
        bool held = ReadFire();

        if (swinging) UpdateSwing(held);
        if (!swinging && !controller.JumpWaiting && (held || bufferTimer > 0f)) TryStartSwing();
    }

    void LateUpdate()
    {
        if (swinging) DrawLash(); // Efter animationen, så att snärten sitter fast i handen
    }

    // --- KNAPPAR ---

    bool ReadFire()
    {
        if (ammo != null && !ammo.enabled) return false; // Vapenhjulet är öppet

        bool held = false;
        if (IOSController.IosController_ == null)
        {
            if (Input.GetKeyDown(KeyCode.Mouse0)) bufferTimer = InputBuffer;
            held = Input.GetKey(KeyCode.Mouse0);
        }

        if (controller.controls != null)
        {
            if (controller.controls.PlaystationControlls.Shoot.WasPressedThisFrame()) bufferTimer = InputBuffer;
            held |= controller.controls.PlaystationControlls.Shoot.IsPressed();
        }
        return held;
    }

    /// <summary>Skjutknappen på mobil (IOSController.cs).</summary>
    public void Attack() { bufferTimer = InputBuffer; }

    // --- SVEP ---

    void TryStartSwing()
    {
        bufferTimer = 0f;
        if (ammo != null && (ammo.Ammo <= 0 || !ammo.TryShoot())) return;

        onGround = controller.IsGrounded;
        swing = onGround ? GroundSwings[nextSwing] : AirSwing;
        nextSwing = onGround ? (nextSwing + 1) % GroundSwings.Length : 0;

        swinging = true;
        unlocked = false;
        swingTime = 0f;
        alreadyHit.Clear();

        if (onGround) controller.BeginGroundAttack(AimDirection(), 0f, 0f);

        int state = Animator.StringToHash(swing.State);
        if (anime.HasState(0, state)) anime.CrossFadeInFixedTime(state, 0.05f, 0, 0f);

        if (swingSound != null)
        {
            sound.pitch = Random.Range(0.9f, 1.05f);
            sound.PlayOneShot(swingSound, swingVolume);
        }
    }

    void UpdateSwing(bool held)
    {
        swingTime += Time.deltaTime;
        HitTargets();

        bool jump = onGround && controller.JumpWaiting;
        if (swingTime < (jump ? JumpAt : NextAt)) return;

        if (!unlocked)
        {
            unlocked = true;
            if (onGround) controller.EndAttack();
            if (!jump && (held || bufferTimer > 0f) && HasAmmo())
            {
                TryStartSwing();
                return;
            }
        }

        bool leaving = jump || !onGround || controller.HasMoveInput || !controller.IsGrounded;
        if (!leaving && swingTime < EndAt) return;

        // I luften spelar kontrollern själv landningen, här behövs bara fall eller spring
        if (onGround ? controller.IsGrounded : !controller.IsGrounded && IsPlaying(AirSwing.State)) controller.PlayLocomotion();
        StopSwing();
    }

    bool HasAmmo() { return ammo == null || ammo.Ammo > 0; }

    bool IsPlaying(string state)
    {
        AnimatorStateInfo info = anime.IsInTransition(0) ? anime.GetNextAnimatorStateInfo(0) : anime.GetCurrentAnimatorStateInfo(0);
        return info.shortNameHash == Animator.StringToHash(state);
    }

    void StopSwing()
    {
        if (!swinging) return;
        swinging = false;
        if (onGround && !unlocked && controller != null) controller.EndAttack();
        if (glow != null) glow.enabled = false;
        if (core != null) core.enabled = false;
    }

    /// <summary>Slår åt styrriktningen, eller mot närmaste mål i närheten av den.</summary>
    Vector3 AimDirection()
    {
        Transform player = controller.transform;
        Vector3 wanted = controller.HasMoveInput ? controller.MoveInput.normalized : Flat(player.forward);
        Vector3 best = wanted;
        float nearest = float.MaxValue;

        int count = Physics.OverlapSphereNonAlloc(player.position + Vector3.up * BodyHeight, reach, Overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (Wrench.FindTarget(Overlaps[i]) == null) continue;

            Vector3 to = Overlaps[i].bounds.center - player.position;
            to.y = 0f;
            float distance = to.magnitude;
            if (distance < 0.05f || distance >= nearest || Vector3.Angle(wanted, to) > autoAimAngle) continue;

            nearest = distance;
            best = to / distance;
        }
        return best;
    }

    // --- TRÄFFAR ---

    /// <summary>Riktningen i grader från rakt fram för en punkt på snärten. 0 = vid handen, 1 = spetsen.</summary>
    float LashAngle(float along)
    {
        float t = Mathf.Clamp01((swingTime - swing.Start - TipLag * along) / swing.Duration);
        return Mathf.Lerp(sweepAngle, -sweepAngle, Mathf.SmoothStep(0f, 1f, t)) * swing.Side;
    }

    void HitTargets()
    {
        if (swingTime < swing.Start) return;

        Transform player = controller.transform;
        Vector3 body = player.position + Vector3.up * BodyHeight;
        Vector3 forward = Flat(player.forward);

        int count = Physics.OverlapSphereNonAlloc(body, reach, Overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider other = Overlaps[i];
            Component target = Wrench.FindTarget(other);
            if (target == null || alreadyHit.Contains(target)) continue;

            Vector3 point = other.bounds.ClosestPoint(body);
            Vector3 to = point - body;
            if (Mathf.Abs(to.y) > hitHeight) continue;
            to.y = 0f;
            float distance = to.magnitude;

            if (distance > CloseRange)
            {
                Vector3 center = other.bounds.center - body;
                center.y = 0f;
                float angle = Vector3.SignedAngle(forward, center, Vector3.up);
                if (Mathf.Abs(angle) > sweepAngle) continue;

                // Snärten ska ha hunnit svepa förbi målet
                if (LashAngle(distance / reach) * swing.Side > angle * swing.Side) continue;
                if (Physics.Linecast(body, point, out RaycastHit wall, wallLayers, QueryTriggerInteraction.Ignore)
                    && wall.collider != other && Wrench.FindTarget(wall.collider) != target) continue;
            }

            alreadyHit.Add(target);
            Wrench.ApplyHit(target, damage);
            if (hitSound != null) sound.PlayOneShot(hitSound, hitVolume);
        }
    }

    // --- SNÄRTEN ---

    void DrawLash()
    {
        float end = swing.Start + swing.Duration + TipLag;
        float length = Mathf.Clamp01((swingTime - swing.Start) / GrowTime);
        float fade = 1f - Mathf.Clamp01((swingTime - end + FadeTime * 0.5f) / FadeTime);
        bool visible = length > 0f && fade > 0f;
        glow.enabled = core.enabled = visible;
        if (!visible) return;

        Transform player = controller.transform;
        Quaternion facing = Quaternion.LookRotation(Flat(player.forward));
        Vector3 tip = transform.TransformPoint(tipOffset);
        float tipHeight = tip.y - player.position.y;

        for (int i = 0; i < LashPoints; i++)
        {
            float along = i / (LashPoints - 1f);
            Vector3 direction = facing * Quaternion.Euler(0f, LashAngle(along), 0f) * Vector3.forward;
            float height = Mathf.Lerp(tipHeight, BodyHeight, along) + Mathf.Sin(along * 11f - swingTime * 45f) * 0.12f * along;
            Vector3 point = player.position + direction * (reach * along * length) + Vector3.up * height;
            points[i] = Vector3.Lerp(tip, point, Mathf.SmoothStep(0f, 1f, along * 4f));
        }

        UpdateLash(glow, lashColor, fade);
        UpdateLash(core, Color.white, fade);
    }

    void UpdateLash(LineRenderer line, Color color, float fade)
    {
        line.SetPositions(points);
        color.a *= fade;
        line.startColor = color;
        line.endColor = color;
        line.material.mainTextureOffset = new Vector2(-swingTime * 4f, 0f); // Plasman rinner utåt
    }

    LineRenderer CreateLash(string lashName, Color color, float widthScale)
    {
        LineRenderer line = new GameObject(lashName).AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = LashPoints;
        line.textureMode = LineTextureMode.Tile;
        line.numCornerVertices = 2;
        line.numCapVertices = 2;
        line.widthMultiplier = lashWidth * widthScale;
        line.widthCurve = new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.25f));
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        if (lashMaterial != null) line.sharedMaterial = lashMaterial;
        line.startColor = line.endColor = color;
        line.enabled = false;
        return line;
    }

    static void DestroyLash(LineRenderer line)
    {
        if (line == null) return;
        Destroy(line.material);
        Destroy(line.gameObject);
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }
}
