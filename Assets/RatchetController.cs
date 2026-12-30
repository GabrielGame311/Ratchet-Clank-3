using UnityEngine;
using UnityEngine.InputSystem;
using Cinemachine;

/// <summary>
/// Ratchets rörelse: spring, hopp, dubbelhopp, högt hopp, långhopp, helikopterglid, klättring och Charge Boots.
/// All förflyttning samlas till ETT Move()-anrop per bildruta, annars blir CharacterController.isGrounded opålitlig.
/// </summary>
public class RatchetController : MonoBehaviour
{
    public static RatchetController RatchetController_;

    [Header("Referenser")]
    public CharacterController MyController;
    public Animator anime;
    public Camera MyCam;
    public Transform cameraTransform;
    public CinemachineFreeLook cine; // Används av IOSController.cs
    public GameObject particle_boot;
    public PlayerControlls controls;

    [Header("Spring")]
    public float Speed = 7f;
    public float groundAcceleration = 70f;
    public float airAcceleration = 40f;
    [Tooltip("Hur snabbt Ratchet vänder sig mot styrriktningen")]
    public float turnSpeed = 16f;

    [Header("Hopp")]
    public float Gravity = 32f;
    public float JumpSpeed = 10.2f;
    [Tooltip("Dubbelhoppets kraft = JumpSpeed * detta värde")]
    public float doublejumpMultiple = 1f;
    [Tooltip("Extra gravitation när man släpper hoppknappen tidigt (kort tryck = lågt hopp)")]
    public float jumpCutGravityMultiplier = 1.35f;
    [Tooltip("Så länge efter en kant kan man fortfarande hoppa")]
    public float coyoteTime = 0.12f;
    [Tooltip("Så tidigt före landning registreras ett hopptryck")]
    public float jumpBufferTime = 0.12f;
    public float maxFallSpeed = 8.5f;

    [Header("Specialhopp (håll crouch + hopp)")]
    public KeyCode crouchKey = KeyCode.C;
    [Tooltip("Crouch + hopp stillastående")]
    public float highJumpMultiple = 1.35f;
    [Tooltip("Crouch + hopp i fart: ett lågt, långt hopp där helikoptern bär honom framåt")]
    public float longJumpSpeed = 12f;
    public float longJumpHeightMultiple = 0.39f;
    [Tooltip("Gravitationen medan helikoptern bär honom i långhoppet")]
    public float longJumpGravity = 6.5f;
    [Tooltip("Så mycket fart tappar han per sekund i långhoppet, ner till vanlig springfart")]
    public float longJumpSlowdown = 3f;

    [Header("Vägghopp (väggar med WallJump.cs)")]
    [Tooltip("Farten bort från väggen")]
    public float wallJumpSpeed = 9f;
    [Tooltip("Vägghoppets kraft = JumpSpeed * detta värde")]
    public float wallJumpHeightMultiple = 1.1f;
    [Tooltip("Så länge hänger Ratchet kvar på väggen innan han faller")]
    public float wallHoldTime = 0.6f;
    public float wallSlideSpeed = 1f;
    [Tooltip("Så länge efter ett vägghopp går det inte att styra")]
    public float wallJumpLockTime = 0.3f;

    [Header("Lina (Zipline.cs)")]
    [Tooltip("Höjd från fötterna till linan. Justeras mot skiftnyckeln under åkturen")]
    public float ziplineHangHeight = 1.5f;

    [Header("Helikopter (håll hopp i luften)")]
    public float glideDescentSpeed = 1.5f;
    public float glideSmoothness = 8f;

    [Header("Ljud (helikopterns ljud ligger i HelikopterController)")]
    public AudioClip jumpSound;
    [Range(0f, 1f)] public float jumpVolume = 0.3f;
    public AudioClip doubleJumpSound;
    [Range(0f, 1f)] public float doubleJumpVolume = 0.4f;
    public AudioClip landSound;
    [Range(0f, 1f)] public float landVolume = 0.8f;
    [Tooltip("Originalspelet spelar ljuden lite långsammare än ljudfilerna")]
    public float soundPitch = 0.92f;

    [Header("Charge Boots")]
    public float bootsspeed = 15f;
    public float bootsDuration = 2f;
    [Tooltip("Så länge efter att skorna slocknat blir hoppet fortfarande ett bootshopp")]
    public float bootsJumpGrace = 0.25f;
    [Tooltip("Så länge hukar han sig medan skorna tänds")]
    public float bootsStartTime = 0.12f;
    public float bootsAcceleration = 160f;
    [Tooltip("Dubbelklick på R1 startar skorna. Så lång tid får det gå mellan klicken")]
    public float bootsDoubleTapTime = 0.3f;
    public AudioClip bootsStartSound;
    [Range(0f, 1f)] public float bootsStartVolume = 0.4f;
    public AudioClip bootsLoopSound;
    [Range(0f, 1f)] public float bootsLoopVolume = 0.25f;

    [Header("Skott med tunga vapen och piskan (WeaponAmmos.cs, PlasmaWheep.cs)")]
    [Tooltip("Hur länge farten hänger kvar när han skjuter. Högre värde = han glider längre")]
    public float shootSlideTime = 0.5f;
    [Tooltip("Så länge efter skottet blir hoppet ett volthopp åt det håll man styr")]
    public float shootJumpWindow = 0.7f;

    [Header("Volthopp (hopp med skorna, efter ett skott, L1 + hopp, eller crouch + hopp åt sidan)")]
    [Tooltip("Fart rakt fram")]
    public float bootsJumpSpeed = 14f;
    public float bootsJumpHeightMultiple = 1.3f;
    [Tooltip("Fart åt sidan och bakåt")]
    public float bootsFlipSpeed = 12.5f;
    public float bootsFlipHeightMultiple = 1.3f;
    [Tooltip("Så länge efter ett klick på L1 blir hoppet ett volthopp")]
    public float flipTapTime = 0.4f;

    [Header("Klättring")]
    public float climbHorizontalSpeed = 3f;

    [Header("Status (läses/skrivs av andra skript)")]
    public bool CanMove = true;
    public bool gravity = true;
    public bool isSwimming = false;   // Swiming.cs
    public bool collision = false;    // Gliding.cs
    public bool Ground = false;       // YellowTransfer.cs
    public bool IsJump = false;       // Kameraskripten
    public bool ISHelikopter = false; // Kameraskripten
    public bool isGliding = false;    // Trappa.cs
    public bool isClimbing = false;   // Trappa.cs
    public float climbCooldown = 0f;  // Trappa.cs
    public bool doublejump = false;   // true = dubbelhoppet är fortfarande oanvänt
    public bool Boots = false;
    public float lastClickTime;       // Tid kvar på Charge Boots
    public float _directionY;         // Vertikal hastighet

    const float GroundStickSpeed = 2f;
    const float FallAnimDelay = 0.1f;
    const float DoubleJumpAnimTime = 0.5f;
    const float JumpAnimAirTime = 0.6f;   // Så länge räcker hoppanimationens luftdel
    const float MinLandingAirTime = 0.15f;
    const float GlideStartSpeed = 3f;     // Annars fälls helikoptern ut på toppen av varje hopp man håller in

    // Klippen börjar med stillastående rutor, de hoppas över så att animationen följer knapptryck och landning
    const float JumpAnimStart = 0.12f;
    const float DoubleJumpAnimStart = 0.08f;
    const float LandAnimStart = 0.2f;
    const float WallJumpAnimStart = 0.12f;

    const float FlipTime = 0.55f;         // Så länge pågår volten, sedan går det att styra igen
    const float FlipAnimTime = 0.85f;     // Så länge räcker volten i animationen, sedan börjar landningen
    const float FlipSideAngle = 30f;      // Styr man mer än så här åt sidan är det inte längre ett hopp rakt fram
    const float FlipRollAngle = 5f;
    const float FlipBackAngle = 135f;
    const float BootsHeadingSpeed = 2.5f; // Hur snabbt "rakt fram" följer med när man svänger med skorna

    const float CrouchDelay = 0.1f;       // Så att ett dubbelklick på R1 inte bromsar honom
    const float CrouchBrake = 25f;
    const float CrouchTurnSpeed = 3f;     // Långsamt, så att crouch + spak åt sidan + hopp blir en sidovolt
    const float CrouchSideAngle = 45f;
    const float LongJumpMaxTime = 1.6f;   // Längre än så bär inte helikoptern, t.ex. ut över ett stup

    static readonly int JumpState = Animator.StringToHash("Jump1");
    static readonly int DoubleJumpState = Animator.StringToHash("DuobleJump");
    static readonly int FallState = Animator.StringToHash("Fall");
    static readonly int FlyState = Animator.StringToHash("FlyingAnime");
    static readonly int LongJumpState = Animator.StringToHash("LongJump");
    static readonly int LandState = Animator.StringToHash("JumpLandex");
    static readonly int RunState = Animator.StringToHash("Run");
    static readonly int RunGunState = Animator.StringToHash("RunGun 0");
    static readonly int BootsState = Animator.StringToHash("SpeedBots");
    static readonly int WallHoldState = Animator.StringToHash("WallHold");
    static readonly int WallJumpState = Animator.StringToHash("WallJump");
    static readonly int ZiplineState = Animator.StringToHash("Zipline");
    static readonly int IdleState = Animator.StringToHash("Idle");
    static readonly int GunIdleState = Animator.StringToHash("GunHold");
    static readonly int CrouchState = Animator.StringToHash("Crouch");
    static readonly int CrouchGunState = Animator.StringToHash("CrouchGun");
    static readonly int FlipLeftState = Animator.StringToHash("FlipLeft");
    static readonly int FlipRightState = Animator.StringToHash("FlipRight");
    static readonly int FlipBackState = Animator.StringToHash("FlipBack");
    static readonly int WhipAirState = Animator.StringToHash("WhipAir");

    Vector3 moveInput;       // Styrriktning i världen, längd 0-1
    float climbInput;
    bool jumpPressed, jumpHeld, crouchHeld;
    bool bootsPressed;
    float bootsTapTimer;       // Tid kvar för det andra klicket på R1
    float flipJumpTimer;       // L1 hålls in eller klickades nyss
    bool externalJumpRequest;

    Vector3 planarVelocity;
    bool grounded;
    public bool IsGrounded => grounded; // CameraFreeLokController.cs
    bool canCutJump;
    bool isLongJump;
    float longJumpTopSpeed;
    bool heliJump;             // Långhoppet där helikoptern bär honom
    bool gliding;              // Håller in hopp och svävar ner
    float coyoteTimer;
    float jumpBufferTimer;
    float airTime;
    float doubleJumpAnimTimer;
    bool fallAnimPlayed;
    float orginalStepOffset;

    const float WallGraceTime = 0.15f;  // Hoppet räknas även om man trycker lite för tidigt eller sent
    const float WallGrabSpeed = 5f;     // Tar tag i väggen strax före hoppets topp, inte redan nere vid marken
    const float WallMaxSlope = 0.5f;    // Väggen får luta upp till 30 grader
    const float WallTurnTime = 0.15f;   // Så lång tid tar det att vända sig från väggen
    const float WallFaceSpeed = 25f;
    Vector3 wallNormal;        // Vägrätt ut från väggen
    bool touchedWall;          // Nuddade en vägg under senaste Move()
    bool onWall;               // Hänger kvar på väggen
    bool keepsMomentum;        // Flyger fritt efter ett vägghopp eller en åktur på en lina
    bool wallHoldUsed;
    float wallHoldTimer;
    float wallTouchTimer;
    float wallTurn;            // Grader kvar att vända efter avstampet
    float earlyWallJumpTimer;

    const float ZiplineStartSpeed = 5f;
    Zipline zipline;
    Zipline leftZipline;       // Linan han hoppade av. Den går inte att ta igen förrän han landat
    float zipDistance, zipSpeed, hangHeight;
    Vector3 zipOffset;         // Mjuk övergång från hoppet till linan
    Vector3 zipPosition;
    Renderer wrenchModel;
    public bool IsOnZipline => zipline != null;

    Vector3 bootsHeading;      // Riktningen skorna haft den senaste stunden
    float bootsGraceTimer;
    float bootsStartTimer;     // Hukar sig medan skorna tänds
    ChargeBootsEffects bootsEffects;
    float flipTimer;
    bool flipping;             // Tittar åt samma håll under hela volten
    bool rollLeft;

    bool crouching;
    float crouchTimer;
    int crouchPose;
    public bool IsCrouching => crouching;

    float shootTimer;          // Skjuter och glider in (WeaponAmmos.cs)
    float shotJumpTimer;       // Sköt nyss, så hoppet blir ett volthopp
    bool shotFromBoots;
    Vector3 shotHeading;

    // Styrs av Wrench.cs och PlasmaWheep.cs medan ett slag pågår
    bool attackLocked;
    bool attackSlides;
    Vector3 lungeVelocity;
    float lungeTimer;
    float slamSpeed;
    AudioSource movementAudio;
    public bool AttackLocked => attackLocked;
    public bool HasMoveInput => moveInput != Vector3.zero;
    public Vector3 MoveInput => moveInput;
    /// <summary>Hoppknappen är tryckt men hoppet väntar på att ett slag ska släppa.</summary>
    public bool JumpWaiting => jumpBufferTimer > 0f && grounded;

    private void Awake()
    {
        controls = new PlayerControlls();
        MyController = GetComponent<CharacterController>();
        orginalStepOffset = MyController.stepOffset;

        // I vattnet är gravity av (Swiming.cs). Ett kvarglömt kryss i scenen spärrar annars slag, crouch och vägghopp
        if (gravity) isSwimming = false;

        // Egen källa, så att hopp och landning inte ändrar tonhöjden på spelarens andra ljud
        movementAudio = gameObject.AddComponent<AudioSource>();
        movementAudio.playOnAwake = false;
        movementAudio.spatialBlend = 0f;
        movementAudio.pitch = soundPitch;

        Renderer bootsRenderer = particle_boot != null ? particle_boot.GetComponent<Renderer>() : null;
        bootsEffects = gameObject.AddComponent<ChargeBootsEffects>();
        bootsEffects.Setup(bootsRenderer != null ? bootsRenderer.sharedMaterial : null, bootsLoopSound, bootsLoopVolume);
    }

    private void OnEnable() { controls.PlaystationControlls.Enable(); }

    private void OnDisable()
    {
        controls.PlaystationControlls.Disable();
        planarVelocity = Vector3.zero;
        EndAttack();
        LeaveWall();
        StopHelicopter();
        zipline = null;
        shootTimer = 0f;
        shotJumpTimer = 0f;
        StopBoots();
        bootsEffects.SetBurning(false, null, 0f);
        CancelCrouch();
    }

    void Start()
    {
        RatchetController_ = this;
        if (!cameraTransform) cameraTransform = Camera.main.transform;
        if (cine == null) cine = FindFirstObjectByType<CinemachineFreeLook>();
        Cursor.lockState = CursorLockMode.Locked;
    }

    // --- ANROPAS AV ANDRA SKRIPT ---

    /// <summary>Studsar upp Ratchet med given fart (t.ex. Lava.cs).</summary>
    public void Jump(float speed) { Launch(speed, false); }

    /// <summary>Hoppknappen på mobil (IOSController.cs). Samma regler som vanligt hopp.</summary>
    public void RatchetJump() { externalJumpRequest = true; }

    // --- SLAG (Wrench.cs) ---

    public bool CanAttack => enabled && CanMove && MyController.enabled && !IsOnZipline && !isClimbing && !isSwimming && gravity && Gravity > 0f;

    /// <summary>Vad som gör att CanAttack är false, för felsökning i Console.</summary>
    public string AttackBlockReason =>
        !enabled ? "RatchetController är avstängd" :
        !CanMove ? "CanMove är av" :
        !MyController.enabled ? "CharacterController är avstängd" :
        IsOnZipline ? "han åker på linan" :
        isClimbing ? "isClimbing är på" :
        isSwimming ? "isSwimming är på" :
        !gravity || Gravity <= 0f ? "gravitationen är av" : "";

    /// <summary>Låser styrningen och kliver framåt, som när Ratchet slår på marken.</summary>
    public void BeginGroundAttack(Vector3 direction, float speed, float duration)
    {
        attackLocked = true;
        attackSlides = false;
        StopBoots();
        shootTimer = 0f;
        slamSpeed = 0f;
        jumpBufferTimer = 0f;
        transform.rotation = Quaternion.LookRotation(direction);
        planarVelocity = Vector3.zero;
        lungeVelocity = direction * speed;
        lungeTimer = duration;
    }

    /// <summary>Låser styrningen som ett slag, men han glider vidare på farten han hade (PlasmaWheep.cs).</summary>
    public void BeginSlideAttack(Vector3 direction)
    {
        Vector3 slide = planarVelocity;
        RememberShot(direction, 0f);
        BeginGroundAttack(direction, 0f, 0f);
        planarVelocity = slide;
        attackSlides = true;
    }

    /// <summary>Luftslag: ett litet lyft innan nyckeln slås ner i marken.</summary>
    public void BeginAirAttack(float hop)
    {
        attackLocked = true;
        attackSlides = false;
        LeaveWall();
        StopBoots();
        slamSpeed = 0f;
        lungeTimer = 0f;
        canCutJump = false;
        isLongJump = false;
        heliJump = false;
        doublejump = false;
        fallAnimPlayed = true;
        _directionY = Mathf.Max(_directionY, hop);
        ISHelikopter = false;
        if (HelikopterController.Instance != null) HelikopterController.Instance.StartHelikopter(false);
    }

    /// <summary>Rusar rakt ner med given fart tills marken nås eller EndAttack() anropas.</summary>
    public void Slam(float speed) { slamSpeed = speed; }

    public void EndAttack()
    {
        attackLocked = false;
        attackSlides = false;
        lungeTimer = 0f;
        slamSpeed = 0f;
    }

    /// <summary>Avbryter slaganimationen när spelaren springer vidare.</summary>
    public void PlayLocomotion()
    {
        if (!grounded) { fallAnimPlayed = true; PlayState(FallState, 0.15f); }
        else if (moveInput != Vector3.zero) PlayState(anime.GetBool("Gun") ? RunGunState : RunState, 0.12f);
    }

    // --- SKJUTA STILLASTÅENDE (WeaponAmmos.cs) ---

    /// <summary>
    /// Ratchet slutar springa medan han skjuter med ett tungt vapen och glider framåt på farten han hade.
    /// Han kan fortfarande vrida sig, och ett hopp avbryter. Ett hopp direkt efter skottet blir ett volthopp.
    /// Returnerar false i luften och när han är upptagen, då spelas ingen skjutanimation.
    /// </summary>
    public bool StopToShoot(float duration, string state)
    {
        if (!CanAttack || attackLocked || !grounded) return false;

        RememberShot(transform.forward, duration);
        StopBoots();
        shootTimer = duration;
        if (anime == null || !anime.HasState(0, Animator.StringToHash(state))) return false;
        PlayState(Animator.StringToHash(state), 0.05f);
        return true;
    }

    // Ett hopp strax efter skottet blir ett volthopp
    void RememberShot(Vector3 heading, float duration)
    {
        shotFromBoots = Boots || bootsGraceTimer > 0f;
        shotHeading = shotFromBoots ? bootsHeading : heading;
        shotJumpTimer = Mathf.Max(shootJumpWindow, duration);
    }

    void UpdateShooting()
    {
        shotJumpTimer -= Time.deltaTime;
        if (shootTimer <= 0f) return;

        shootTimer -= Time.deltaTime;
        if (!grounded) shootTimer = 0f;
        else if (shootTimer <= 0f) PlayLocomotion();
    }

    // Kopplas från PlayerInput i inspektorn, rörelsen läses i ReadInput()
    public void moves(InputAction.CallbackContext cn) { }
    public void DoubleJump(InputAction.CallbackContext n) { }

    private void Update()
    {
        if (anime == null) anime = GameObject.FindGameObjectWithTag("Ratchet").GetComponent<Animator>();
        if (climbCooldown > 0) climbCooldown -= Time.deltaTime;

        if (!CanMove || !MyController.enabled)
        {
            StopHelicopter();
            planarVelocity = Vector3.zero;
            jumpBufferTimer = 0f;
            externalJumpRequest = false;
            LeaveWall();
            zipline = null;
            shootTimer = 0f;
            shotJumpTimer = 0f;
            StopBoots();
            UpdateBootsEffects();
            CancelCrouch();
            return;
        }

        // Pausat, t.ex. när vapenhjulet är öppet. Knapparna hör då till menyn
        if (Time.timeScale <= 0f) return;

        ReadInput();

        if (isClimbing)
        {
            zipline = null;
            HandleClimbingMovement();
        }
        else if (IsOnZipline)
        {
            RideZipline(Time.deltaTime);
        }
        else
        {
            anime.SetBool("IsHanging", false);
            anime.SetFloat("ClimbSpeed", 0);

            UpdateGroundState();
            UpdateShooting();
            HandleBoots();
            UpdateCrouch();
            HandleJump();
            HandleHelicopter();
            Move();
            TryGrabZipline();
        }

        UpdateBootsEffects();
        UpdateAnimator();
    }

    void ReadInput()
    {
        Vector2 stick = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));

        if (stick.sqrMagnitude < 0.01f)
            stick = controls.PlaystationControlls.Movment.ReadValue<Vector2>();

        IOSController ios = IOSController.IosController_;
        if (stick.sqrMagnitude < 0.01f && ios != null && ios.JoyStick_ != null)
            stick = new Vector2(ios.JoyStick_.Horizontal, ios.JoyStick_.Vertical);

        if (stick.sqrMagnitude < 0.01f) stick = Vector2.zero;
        climbInput = stick.x;

        Quaternion cameraYaw = Quaternion.Euler(0, cameraTransform.eulerAngles.y, 0);
        moveInput = cameraYaw * Vector3.ClampMagnitude(new Vector3(stick.x, 0, stick.y), 1f);

        InputAction padJump = controls.PlaystationControlls.Jump;
        jumpPressed = Input.GetKeyDown(KeyCode.Space) || padJump.WasPressedThisFrame() || externalJumpRequest;
        jumpHeld = Input.GetKey(KeyCode.Space) || padJump.IsPressed();

        InputAction padCrouch = controls.PlaystationControlls.Crouch;
        crouchHeld = Input.GetKey(crouchKey) || padCrouch.IsPressed();

        // Vänster shift, eller dubbelklick på R1
        bootsTapTimer -= Time.deltaTime;
        bool secondTap = padCrouch.WasPressedThisFrame() && bootsTapTimer > 0f;
        if (secondTap) bootsTapTimer = 0f;
        else if (padCrouch.WasPressedThisFrame()) bootsTapTimer = bootsDoubleTapTime;
        bootsPressed = Input.GetKeyDown(KeyCode.LeftShift) || secondTap;

        InputAction padFlip = controls.PlaystationControlls.FlipJump;
        flipJumpTimer = padFlip.IsPressed() || padFlip.WasPressedThisFrame() ? flipTapTime : flipJumpTimer - Time.deltaTime;
    }

    void UpdateGroundState()
    {
        if (grounded && _directionY <= 0f)
        {
            coyoteTimer = coyoteTime;
            doublejump = true;
            IsJump = false;
            isLongJump = false;
            heliJump = false;
            canCutJump = false;
            LeaveWall();
        }
        else
        {
            coyoteTimer -= Time.deltaTime;
        }
    }

    // --- HOPP ---

    void HandleJump()
    {
        if (jumpPressed) jumpBufferTimer = jumpBufferTime;
        else jumpBufferTimer -= Time.deltaTime;

        // Mobilknappen kan inte hållas in, så dess hopp ska inte kapas
        bool cuttable = !externalJumpRequest;
        externalJumpRequest = false;

        // Hopptrycket sparas i bufferten och används när slaget släpper
        if (attackLocked) return;

        // Tryckte man strax före väggen blev det ett dubbelhopp, men man menade ett vägghopp
        bool onTime = jumpBufferTimer > 0f || earlyWallJumpTimer > 0f;
        earlyWallJumpTimer -= Time.deltaTime;
        if (wallTouchTimer > 0f && onTime && coyoteTimer <= 0f)
        {
            JumpFromWall();
            return;
        }

        // Gravity = 0 betyder att FreeFallTrigger styr spelaren
        if (Gravity <= 0f || jumpBufferTimer <= 0f) return;

        if (coyoteTimer > 0f)
        {
            GroundJump(cuttable);
        }
        else if (doublejump && jumpPressed)
        {
            doublejump = false;
            Launch(JumpSpeed * doublejumpMultiple, cuttable);
            earlyWallJumpTimer = WallGraceTime;

            // Dubbelhoppet kan byta riktning direkt
            if (moveInput != Vector3.zero) planarVelocity = moveInput * planarVelocity.magnitude;

            doubleJumpAnimTimer = DoubleJumpAnimTime;
            PlayState(DoubleJumpState, 0.05f, DoubleJumpAnimStart);
            PlaySound(doubleJumpSound, doubleJumpVolume);
        }
    }

    void GroundJump(bool cuttable)
    {
        if (Boots || bootsGraceTimer > 0f)
        {
            FlipJump(bootsHeading);
            return;
        }

        // Utan spak och utan skor blir det ett vanligt hopp
        if (shotJumpTimer > 0f && (shotFromBoots || moveInput != Vector3.zero))
        {
            FlipJump(shotHeading);
            return;
        }

        if (flipJumpTimer > 0f)
        {
            // Rakt fram är dit kameran tittar
            FlipJump(Quaternion.Euler(0f, cameraTransform.eulerAngles.y, 0f) * Vector3.forward);
            return;
        }

        if (crouchHeld && moveInput != Vector3.zero)
        {
            if (Vector3.Angle(transform.forward, moveInput) > CrouchSideAngle) FlipJump(transform.forward);
            else HelicopterLongJump();
            return;
        }

        if (crouchHeld)
        {
            Launch(JumpSpeed * highJumpMultiple, false);
            doublejump = false;
        }
        else
        {
            Launch(JumpSpeed, cuttable);
        }

        PlayState(JumpState, 0.05f, JumpAnimStart);
        PlaySound(jumpSound, jumpVolume);
    }

    /// <summary>Lågt och långt: helikoptern fälls ut direkt och bär honom framåt.</summary>
    void HelicopterLongJump()
    {
        Vector3 direction = moveInput.normalized;
        transform.rotation = Quaternion.LookRotation(direction);
        planarVelocity = direction * Mathf.Max(longJumpSpeed, planarVelocity.magnitude);
        Launch(JumpSpeed * longJumpHeightMultiple, false);
        isLongJump = true;
        heliJump = true;
        longJumpTopSpeed = longJumpSpeed;
        doublejump = false;
        airTime = 0f;

        PlayState(anime.HasState(0, LongJumpState) ? LongJumpState : FlyState, 0.1f);
        PlaySound(jumpSound, jumpVolume);
    }

    /// <summary>En hög volt åt det håll man styr. heading är rakt fram, dit tittar han under hela volten.</summary>
    void FlipJump(Vector3 heading)
    {
        Vector3 direction = moveInput != Vector3.zero ? moveInput.normalized : heading;
        float angle = Vector3.SignedAngle(heading, direction, Vector3.up);
        bool forward = Mathf.Abs(angle) <= FlipSideAngle;
        StopBoots();
        flipJumpTimer = 0f;

        Launch(JumpSpeed * (forward ? bootsJumpHeightMultiple : bootsFlipHeightMultiple), false);
        longJumpTopSpeed = forward ? bootsJumpSpeed : bootsFlipSpeed;
        planarVelocity = direction * longJumpTopSpeed;
        isLongJump = true;
        keepsMomentum = true;
        doublejump = false;
        airTime = 0f;

        flipping = true;
        flipTimer = FlipTime;
        wallTurn = angle; // Han fortsätter titta rakt fram fast han far åt sidan

        // Rullar åt det håll han styr, och varannan gång åt vänster och höger när det är rakt fram
        bool back = Mathf.Abs(angle) > FlipBackAngle;
        rollLeft = Mathf.Abs(angle) > FlipRollAngle ? angle < 0f : !rollLeft;
        int state = back ? FlipBackState : rollLeft ? FlipLeftState : FlipRightState;

        doubleJumpAnimTimer = FlipAnimTime;
        if (anime.HasState(0, state)) PlayState(state, 0.05f, DoubleJumpAnimStart);
        else PlayState(JumpState, 0.05f, JumpAnimStart);
        PlaySound(doubleJumpSound, doubleJumpVolume);
    }

    void Launch(float speed, bool cuttable)
    {
        shootTimer = 0f;
        shotJumpTimer = 0f;
        _directionY = speed;
        canCutJump = cuttable;
        grounded = false;
        IsJump = true;
        isLongJump = false;
        heliJump = false;
        CancelCrouch();
        LeaveWall();
        zipline = null;
        ISHelikopter = false;
        coyoteTimer = 0f;
        jumpBufferTimer = 0f;
        doubleJumpAnimTimer = 0f;
        fallAnimPlayed = true; // Hoppanimationen går själv över till fall
    }

    // --- VÄGGHOPP ---

    void JumpFromWall()
    {
        Vector3 away = wallNormal;
        Launch(JumpSpeed * wallJumpHeightMultiple, false);

        planarVelocity = away * wallJumpSpeed;
        keepsMomentum = true;

        // Han tittar över höger axel i animationen, så han vänder sig åt det hållet
        wallTurn = Vector3.SignedAngle(transform.forward, away, Vector3.up);
        if (wallTurn < -90f) wallTurn += 360f;
        doublejump = false;
        StopBoots();
        airTime = 0f;

        if (anime.HasState(0, WallJumpState)) PlayState(WallJumpState, 0.05f, WallJumpAnimStart);
        else PlayState(JumpState, 0.05f, JumpAnimStart);
        PlaySound(jumpSound, jumpVolume);
    }

    void LeaveWall()
    {
        onWall = false;
        keepsMomentum = false;
        flipping = false;
        flipTimer = 0f;
        wallHoldUsed = false;
        wallTouchTimer = 0f;
        earlyWallJumpTimer = 0f;
    }

    // Anropas av Unity under MyController.Move()
    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (grounded || isClimbing || attackLocked || isSwimming || !gravity || Gravity <= 0f) return;
        if (Mathf.Abs(hit.normal.y) > WallMaxSlope) return; // Golv, tak och branta backar

        Vector3 normal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
        if (Vector3.Dot(planarVelocity, normal) > -0.5f) return; // Bara om han är på väg in i väggen
        if (!WallJump.Allows(hit.collider, hit.point, MyController.bounds.center)) return;

        wallNormal = normal;
        touchedWall = true;
    }

    void UpdateWall(float dt)
    {
        wallTouchTimer = touchedWall && !grounded ? WallGraceTime : wallTouchTimer - dt;

        if (onWall)
        {
            wallHoldTimer -= dt;
            if (grounded || !touchedWall || wallHoldTimer <= 0f)
            {
                onWall = false;
                if (!grounded) PlayState(FallState, 0.15f);
            }
        }
        else if (touchedWall && !grounded && !wallHoldUsed && (_directionY <= WallGrabSpeed || keepsMomentum))
        {
            onWall = true;
            wallHoldUsed = true;
            keepsMomentum = false;
            isLongJump = false;
            heliJump = false;
            StopBoots();
            canCutJump = false;
            wallHoldTimer = wallHoldTime;
            fallAnimPlayed = true;
            PlayState(anime.HasState(0, WallHoldState) ? WallHoldState : FallState, 0.06f);
        }
    }

    // --- LINA ---

    void TryGrabZipline()
    {
        if (grounded) leftZipline = null;
        if (grounded || onWall || isSwimming || !gravity || Gravity <= 0f) return;
        if (!Zipline.TryFind(transform.position + Vector3.up * ziplineHangHeight, out Zipline line, out float distance) || line == leftZipline) return;

        EndAttack(); // Ett slag i luften avbryts, nyckeln hakar i linan i stället
        LeaveWall();
        zipline = line;
        zipDistance = distance;
        zipSpeed = Mathf.Clamp(Vector3.Dot(planarVelocity, line.DirectionAt(distance)), Mathf.Min(ZiplineStartSpeed, line.Speed), line.Speed);
        hangHeight = ziplineHangHeight;
        zipOffset = transform.position - (line.PointAt(distance) - Vector3.up * hangHeight);
        zipPosition = transform.position;

        planarVelocity = Vector3.zero;
        _directionY = 0f;
        jumpBufferTimer = 0f;
        StopBoots();
        IsJump = false;
        isLongJump = false;
        heliJump = false;
        canCutJump = false;
        ISHelikopter = false;
        if (HelikopterController.Instance != null) HelikopterController.Instance.StartHelikopter(false);

        // Han hänger i skiftnyckeln
        WeaponSwitcher weapons = FindFirstObjectByType<WeaponSwitcher>();
        if (weapons != null)
        {
            weapons.WrenchEnable();
            if (weapons.Wrench_ != null) wrenchModel = weapons.Wrench_.GetComponentInChildren<Renderer>();
        }

        fallAnimPlayed = true;
        PlayState(anime.HasState(0, ZiplineState) ? ZiplineState : FallState, 0.12f);
    }

    void RideZipline(float dt)
    {
        externalJumpRequest = false;
        zipSpeed = Mathf.MoveTowards(zipSpeed, zipline.Speed, zipline.Acceleration * dt);
        zipDistance += zipSpeed * dt;

        // Nyckelns överkant ska ligga på linan, hur han än gungar
        if (wrenchModel != null)
        {
            float reach = Mathf.Clamp(wrenchModel.bounds.max.y - transform.position.y - 0.1f, ziplineHangHeight - 0.3f, ziplineHangHeight + 0.6f);
            hangHeight = Mathf.Lerp(hangHeight, reach, 1f - Mathf.Exp(-6f * dt));
        }

        Vector3 direction = zipline.DirectionAt(zipDistance);
        Vector3 flat = new Vector3(direction.x, 0f, direction.z);
        zipOffset = zipOffset * Mathf.Exp(-10f * dt);
        zipPosition = zipline.PointAt(zipDistance) - Vector3.up * hangHeight + zipOffset;
        PlaceOnZipline();
        if (flat.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 1f - Mathf.Exp(-turnSpeed * dt));

        // Det går inte att hoppa av själv, han kastas av när linan tar slut
        if (zipDistance >= zipline.Length) LeaveZipline();
    }

    void PlaceOnZipline()
    {
        transform.position = zipPosition;

        // Animatorn (Apply Root Motion) flyttar honom via CharacterController, som annars drar tillbaka honom till platsen där han tog tag
        Physics.SyncTransforms();
    }

    private void LateUpdate()
    {
        if (IsOnZipline) PlaceOnZipline();
    }

    void LeaveZipline()
    {
        Vector3 direction = zipline.DirectionAt(zipDistance);
        Vector3 forward = new Vector3(direction.x, 0f, direction.z);
        forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : transform.forward;

        leftZipline = zipline;
        Launch(JumpSpeed * 0.6f, false);
        transform.rotation = Quaternion.LookRotation(forward);
        planarVelocity = forward * Mathf.Max(zipSpeed, Speed);
        keepsMomentum = true;
        wallTurn = 0f;
        doublejump = true;
        airTime = MinLandingAirTime;
        PlayState(JumpState, 0.08f, JumpAnimStart);
        PlaySound(jumpSound, jumpVolume);
    }

    void HandleHelicopter()
    {
        bool canFly = !attackLocked && !grounded && !onWall && Gravity > 0f;
        gliding = canFly && jumpHeld && _directionY < (gliding ? 0f : -GlideStartSpeed);
        if (heliJump && airTime > LongJumpMaxTime)
        {
            heliJump = false;
            if (gliding) PlayState(FlyState, 0.2f); // Annars tar fallet över i Animatorn
        }
        ISHelikopter = gliding || (heliJump && canFly);
        if (gliding && !heliJump) isLongJump = false;

        if (HelikopterController.Instance != null)
            HelikopterController.Instance.StartHelikopter(ISHelikopter);
    }

    // Annars snurrar rotorn vidare när spelaren låses eller stängs av mitt i flygningen
    void StopHelicopter()
    {
        if (!ISHelikopter) return;
        ISHelikopter = false;
        if (HelikopterController.Instance != null) HelikopterController.Instance.StartHelikopter(false);
    }

    // --- FÖRFLYTTNING ---

    void Move()
    {
        float dt = Time.deltaTime;

        // Efter ett vägghopp eller en lina flyger han rakt fram tills man styrt om
        bool freeFlight = keepsMomentum && (airTime < wallJumpLockTime || flipTimer > 0f || moveInput == Vector3.zero);
        flipTimer -= dt;

        if (onWall)
        {
            // Händerna och foten mot väggen
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(-wallNormal),
                1f - Mathf.Exp(-WallFaceSpeed * dt));
        }
        else if (freeFlight && flipping)
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(planarVelocity) * Quaternion.Euler(0f, -wallTurn, 0f),
                1f - Mathf.Exp(-WallFaceSpeed * dt));
        }
        else if (freeFlight)
        {
            wallTurn = Mathf.MoveTowards(wallTurn, 0f, 180f / WallTurnTime * dt);
            transform.rotation = Quaternion.LookRotation(planarVelocity) * Quaternion.Euler(0f, -wallTurn, 0f);
        }
        else if (moveInput != Vector3.zero && !attackLocked)
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveInput),
                1f - Mathf.Exp(-(crouching ? CrouchTurnSpeed : turnSpeed) * dt));
        }

        if (attackLocked)
        {
            if (lungeTimer > 0f) planarVelocity = lungeVelocity;
            else if (attackSlides && grounded) Slide(dt);
            else planarVelocity = Vector3.MoveTowards(planarVelocity, Vector3.zero, (grounded ? groundAcceleration : airAcceleration * 0.25f) * dt);
            lungeTimer -= dt;
        }
        else if (onWall)
        {
            planarVelocity = -wallNormal; // Trycker lätt mot väggen för att behålla kontakten
        }
        else if (freeFlight)
        {
            // Farten från avstampet behålls
        }
        else if (shootTimer > 0f)
        {
            Slide(dt);
        }
        else if (crouching)
        {
            planarVelocity = Vector3.MoveTowards(planarVelocity, Vector3.zero, CrouchBrake * dt);
        }
        else if (Boots)
        {
            float target = bootsStartTimer > 0f ? Speed : bootsspeed + Speed * moveInput.magnitude;
            planarVelocity = transform.forward * Mathf.MoveTowards(planarVelocity.magnitude, target, bootsAcceleration * dt);
        }
        else
        {
            if (heliJump) longJumpTopSpeed = Mathf.MoveTowards(longJumpTopSpeed, Speed, longJumpSlowdown * dt);
            float topSpeed = isLongJump ? longJumpTopSpeed : Speed;
            float acceleration = grounded ? groundAcceleration : airAcceleration;
            planarVelocity = Vector3.MoveTowards(planarVelocity, moveInput * topSpeed, acceleration * dt);
        }

        float startY = _directionY;
        if (grounded)
        {
            // Trycker ner mot marken så att Ratchet inte studsar i nedförsbackar
            startY = _directionY = -(GroundStickSpeed + planarVelocity.magnitude);
        }
        else if (slamSpeed > 0f)
        {
            startY = _directionY = -slamSpeed;
        }
        else if (onWall)
        {
            startY = _directionY = -wallSlideSpeed;
        }
        else if (gliding)
        {
            _directionY = Mathf.Lerp(_directionY, -glideDescentSpeed, 1f - Mathf.Exp(-glideSmoothness * dt));
        }
        else if (heliJump)
        {
            _directionY -= longJumpGravity * dt;
        }
        else if (gravity)
        {
            bool cut = canCutJump && !jumpHeld && _directionY > 0f;
            _directionY -= Gravity * (cut ? jumpCutGravityMultiplier : 1f) * dt;
            _directionY = Mathf.Max(_directionY, -maxFallSpeed);
        }

        MyController.stepOffset = grounded ? orginalStepOffset : 0f;

        // Medelvärdet av start- och sluthastighet ger samma hopphöjd oavsett FPS
        Vector3 velocity = planarVelocity + Vector3.up * ((startY + _directionY) * 0.5f);
        touchedWall = false;
        CollisionFlags hit = MyController.Move(velocity * dt);

        if ((hit & CollisionFlags.Above) != 0 && _directionY > 0f) _directionY = 0f;

        bool wasGrounded = grounded;
        grounded = (hit & CollisionFlags.Below) != 0 && _directionY <= 0f;

        // Gick över en kant: börja falla från 0, inte från nedåttrycket
        if (wasGrounded && !grounded) _directionY = 0f;

        UpdateWall(dt);

        if (grounded)
        {
            if (!wasGrounded && airTime > MinLandingAirTime && Gravity > 0f)
            {
                PlayLanding();
                if (slamSpeed <= 0f) PlaySound(landSound, landVolume); // Hyperslaget har ett eget ljud
            }
            airTime = 0f;
            fallAnimPlayed = false;
        }
        else
        {
            airTime += dt;
        }
    }

    // Farten tonar ut mjukt efter ett skott, i stället för att han tvärstannar
    void Slide(float dt)
    {
        planarVelocity *= Mathf.Exp(-dt / Mathf.Max(shootSlideTime, 0.01f));
    }

    void HandleClimbingMovement()
    {
        LeaveWall();
        CancelCrouch();
        heliJump = false;
        _directionY = 0f;
        planarVelocity = Vector3.zero;
        grounded = false;
        StopBoots();
        shootTimer = 0f;
        ISHelikopter = false;
        externalJumpRequest = false;
        jumpBufferTimer = 0f;
        fallAnimPlayed = true;
        anime.SetBool("IsHanging", true);
        if (HelikopterController.Instance != null) HelikopterController.Instance.StartHelikopter(false);

        // Hoppa av
        if (jumpPressed)
        {
            isClimbing = false;
            climbCooldown = 0.3f;
            Launch(JumpSpeed, true);
            PlaySound(jumpSound, jumpVolume);
            doublejump = true;
            return;
        }

        // Rörelse i sidled så länge det finns en "Trappa" framför
        anime.SetFloat("ClimbSpeed", climbInput);
        if (Mathf.Abs(climbInput) > 0.1f)
        {
            Vector3 rayOrigin = transform.position + Vector3.up * 1.2f + (transform.right * climbInput * 0.2f);
            Debug.DrawRay(rayOrigin, transform.forward * 1.5f, Color.red);

            if (Physics.Raycast(rayOrigin, transform.forward, out RaycastHit hit, 1.5f) && hit.collider.CompareTag("Trappa"))
                MyController.Move(transform.right * climbInput * climbHorizontalSpeed * Time.deltaTime);
        }
    }

    void HandleBoots()
    {
        bootsGraceTimer -= Time.deltaTime;

        if (bootsPressed && !attackLocked && shootTimer <= 0f)
        {
            if (!Boots)
            {
                bootsHeading = transform.forward;
                if (grounded)
                {
                    bootsStartTimer = bootsStartTime;
                    PlayState(anime.GetBool("Gun") ? CrouchGunState : CrouchState, 0.05f);
                }
            }
            Boots = true;
            lastClickTime = bootsDuration + Mathf.Max(bootsStartTimer, 0f);
        }

        if (Boots)
        {
            lastClickTime -= Time.deltaTime;
            if (bootsStartTimer > 0f)
            {
                bootsStartTimer -= Time.deltaTime;
                if (bootsStartTimer <= 0f && grounded) PlayState(BootsState, 0.1f);
            }
            if (lastClickTime < 0f)
            {
                Boots = false;
                bootsGraceTimer = bootsJumpGrace;
            }
        }

        // Släpar efter lite i svängarna, så att ett hopp direkt efter en sväng räknas som ett sidohopp
        if (Boots || bootsGraceTimer > 0f)
            bootsHeading = Vector3.Slerp(bootsHeading, transform.forward, 1f - Mathf.Exp(-BootsHeadingSpeed * Time.deltaTime));
    }

    // --- CROUCH ---

    /// <summary>Hukar sig och bromsar in så länge crouch hålls in. Han kan vrida sig, slå, skjuta och hoppa därifrån.</summary>
    void UpdateCrouch()
    {
        bool allowed = crouchHeld && grounded && !Boots && !attackLocked && shootTimer <= 0f && !isSwimming && gravity && Gravity > 0f;
        crouchTimer = allowed ? crouchTimer + Time.deltaTime : 0f;

        if (crouchTimer > CrouchDelay)
        {
            // Posen byts också om han byter vapen
            int pose = anime.GetBool("Gun") ? CrouchGunState : CrouchState;
            if (crouching && pose == crouchPose && !IsStandingIdle()) return;
            crouching = true;
            crouchPose = pose;
            PlayState(pose, 0.1f);
        }
        else if (crouching)
        {
            crouching = false;
            if (attackLocked || shootTimer > 0f || Boots) return; // Har redan en egen animation
            if (grounded && moveInput == Vector3.zero) PlayState(anime.GetBool("Gun") ? GunIdleState : IdleState, 0.15f);
            else PlayLocomotion();
        }
    }

    // T.ex. en träff eller ett kast har spelat klart och gått över till stående
    bool IsStandingIdle()
    {
        if (anime.IsInTransition(0)) return false;
        int state = anime.GetCurrentAnimatorStateInfo(0).shortNameHash;
        return state == IdleState || state == GunIdleState;
    }

    void CancelCrouch()
    {
        crouching = false;
        crouchTimer = 0f;
    }

    void StopBoots()
    {
        Boots = false;
        bootsGraceTimer = 0f;
        bootsStartTimer = 0f;
    }

    void UpdateBootsEffects()
    {
        // Lågorna tänds direkt, men han lägger sig ner i luften först när han tagit sats
        bool flying = Boots && bootsStartTimer <= 0f;
        anime.SetBool("Boots", flying);
        if (particle_boot != null) particle_boot.SetActive(flying);
        bootsEffects.SetBurning(Boots, bootsStartSound, bootsStartVolume);
    }

    // --- ANIMATION ---

    void UpdateAnimator()
    {
        doubleJumpAnimTimer -= Time.deltaTime;
        bool falling = !grounded && !isClimbing && !IsOnZipline && _directionY < 0f;

        // I vatten (gravity = false) styr Run simanimationen även utan markkontakt
        anime.SetBool("Run", moveInput != Vector3.zero && !isClimbing && !attackLocked && !crouching && shootTimer <= 0f && (grounded || !gravity));
        anime.SetBool("IsGrounded", grounded);
        anime.SetBool("IsJumping", IsJump && !grounded && _directionY > -1f);
        anime.SetBool("ItsFalling", falling && (!IsJump || airTime > JumpAnimAirTime));
        anime.SetBool("IsDoubleJump", doubleJumpAnimTimer > 0f && !grounded && !ISHelikopter);

        // Gick över en kant utan att hoppa
        if (falling && !fallAnimPlayed && !attackLocked && !ISHelikopter && gravity && Gravity > 0f && airTime > FallAnimDelay)
        {
            fallAnimPlayed = true;
            PlayState(FallState, 0.15f);
        }
    }

    /// <summary>Startar landningen samma bildruta som fötterna tar i marken, i stället för att vänta ut luftanimationen.</summary>
    void PlayLanding()
    {
        if (!IsPlayingAirState()) return; // T.ex. skada eller attack får spela klart

        if (Boots) PlayState(BootsState, 0.1f);
        else if (moveInput != Vector3.zero && !isLongJump) PlayState(anime.GetBool("Gun") ? RunGunState : RunState, 0.12f);
        else PlayState(LandState, 0.05f, LandAnimStart); // Efter en volt eller ett långhopp går han djupt ner även i fart
    }

    bool IsPlayingAirState()
    {
        AnimatorStateInfo info = anime.IsInTransition(0) ? anime.GetNextAnimatorStateInfo(0) : anime.GetCurrentAnimatorStateInfo(0);
        int state = info.shortNameHash;
        return state == JumpState || state == DoubleJumpState || state == FallState || state == FlyState || state == LongJumpState
            || state == WallHoldState || state == WallJumpState || state == ZiplineState
            || state == FlipLeftState || state == FlipRightState || state == FlipBackState || state == WhipAirState;
    }

    void PlaySound(AudioClip clip, float volume)
    {
        if (clip != null) movementAudio.PlayOneShot(clip, volume);
    }

    void PlayState(int state, float fade, float startTime = 0f)
    {
        // Andra figurer med taggen "Ratchet" kan ha en annan Animator utan de här lägena
        if (anime.HasState(0, state)) anime.CrossFadeInFixedTime(state, fade, 0, startTime);
    }
}
