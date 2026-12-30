using System.Collections;
using System.Collections.Generic;
using RatchetImport;
using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class GalacticRangerGame : MonoBehaviour
{
    [Header("Waypoint-rutt (Flera punkter)")]
    public List<Transform> Waypoints;
    private int currentWaypointIndex = 0;
    private bool movingForward = true;

    [Header("Instanser & Prefabs")]
    public GameObject Granade;
    public Transform Point;

    public Animator HeadAnime;
    public Animator FootAnime;

    [Header("Rörelse")]
    public float MoveSpeed = 5f;
    public float TurnSpeed = 6f;
    public float ForceBall = 300f;

    [Header("DEDIKERADE LAGER")]
    public LayerMask WallLayer;
    public LayerMask JumpableLayer;   // Denna används även för att känna av marken under honom

    [Header("Sensorer inställningar")]
    public float RayDistance = 4f;
    public float SideRayDistance = 3f;
    public float LowRayHeight = 0.3f;
    public float MidRayHeight = 1.2f;

    [Header("Character Controller Fysik")]
    public float Gravity = -20f;
    public float JumpHeightNormal = 2f;
    public float JumpHeightHigh = 4f;

    [Header("State")]
    public bool StartRun;
    public float WaitForstart;

    private CharacterController controller;
    private GalacticRangers instance;
    private bool isJumping = false;
    private bool isThrowing = false;
    private bool sequenceStarted = false;
    private Vector3 verticalVelocity;

    [Header("NYTT: Idle Loop Inställningar")]
    public float IdleWalkTime = 3f;      // Hur länge han ska gå (i sekunder)
    public float WalkSpeed = 2.5f;       // Hur snabbt han går under promenaden (långsammare än MoveSpeed)
    public float IdleWaitTime = 4f;      // Hur många sekunder han ska stå stilla
    private bool isIdleLooping = false;
    private bool idleShouldWalk = false;
    private Vector3 idleTargetPos;
    private Coroutine idleCoroutine;
    public Transform ThrowToPoint;

    [Header("Cutscenen där han springer till")]
    [Tooltip("Lämna tom så tas den närmaste cutscenen vid sista punkten")]
    public RCCutscenePlayer Scene;
    [Tooltip("Efter cutscenen: springer tillbaka samma väg. Har han bara en punkt hoppar han ut över den i stället")]
    public bool RunBackAfterScene = true;
    [Tooltip("När han har sprungit tillbaka patrullerar han längs sina punkter, med Walk Speed och Idle Wait Time. Av: han försvinner")]
    public bool PatrolAfterScene = true;

    private RangerHealth rangerHealth;
    private bool sceneRunning, sceneOver, thrown, leaving;
    private Vector3 sceneSpot;
    private Transform sceneRanger;
    private readonly List<Renderer> hidden = new List<Renderer>();
    private static readonly List<Transform> taken = new List<Transform>();
    private float blocked;
    private static readonly List<GalacticRangerGame> all = new List<GalacticRangerGame>();

    void OnEnable() => all.Add(this);
    void OnDisable() => all.Remove(this);

    /// <summary>Ena rangern har bara en punkt: där hoppar han ut när cutscenen är klar.</summary>
    private bool JumpsOut => Scene != null && RunBackAfterScene && Waypoints != null && Waypoints.Count == 1;

    // Räknare för att hålla koll på hur många gånger han sprungit klart
    private int completedRunsCount = 0;

    void Start()
    {
        instance = GetComponent<GalacticRangers>();
        rangerHealth = GetComponent<RangerHealth>();
        controller = GetComponent<CharacterController>();
        if (Scene == null) Scene = NearestScene();

        // RangersAfterScene sköter rangers vid den cutscenen
        if (RangersAfterScene.Handles(Scene))
        {
            enabled = false;
            return;
        }

        // Animatorn på själva rangern är tom, de som rör honom sitter på huvudet och benen
        if (rangerHealth != null)
        {
            if (HeadAnime == null || HeadAnime.runtimeAnimatorController == null) HeadAnime = rangerHealth.animeHead;
            if (FootAnime == null || FootAnime.runtimeAnimatorController == null) FootAnime = rangerHealth.animeFoot;
        }

        // Han som ska hoppa ut efter cutscenen kan vara avstängd i scenen, så att han inte springer för tidigt
        if (Scene == null || JumpsOut) return;
        foreach (GalacticRangerGame other in FindObjectsByType<GalacticRangerGame>(FindObjectsSortMode.None))
            if (!other.enabled && other.Waypoints != null && other.Waypoints.Count == 1 && other.NearestScene() == Scene) other.enabled = true;
    }

    RCCutscenePlayer NearestScene()
    {
        if (Waypoints == null || Waypoints.Count == 0 || Waypoints[Waypoints.Count - 1] == null) return null;
        Vector3 last = Waypoints[Waypoints.Count - 1].position;
        RCCutscenePlayer best = null;
        float nearest = 20f;
        foreach (RCCutscenePlayer one in FindObjectsByType<RCCutscenePlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            // Skeppens cutscener har inga rangers som pratar
            foreach (Transform cast in one.transform)
            {
                if (!cast.name.Contains("Ranger")) continue;
                Renderer body = cast.GetComponentInChildren<Renderer>(true);
                float far = Vector3.Distance(body != null && body.gameObject.activeInHierarchy ? body.bounds.center : cast.position, last);
                if (far >= nearest) continue;
                nearest = far;
                best = one;
            }
        }

        return best;
    }

    void Update()
    {
        if (leaving) return;
        if (FollowScene()) return;
        // Han som hoppar ut väntar tills de har pratat klart
        if (JumpsOut && !sceneOver)
        {
            StartRun = false;
            controller.Move(new Vector3(0f, -4f, 0f) * Time.deltaTime);
            return;
        }

        if (StartRun && !sequenceStarted)
        {
            // Om vi startar en ny rutt, stäng av idle-loopen ifall den är igång
            if (isIdleLooping)
            {
                if (idleCoroutine != null) StopCoroutine(idleCoroutine);
                isIdleLooping = false;
                idleShouldWalk = false;
                HeadAnime.SetBool("Walk", false);
                FootAnime.SetBool("Walk", false);
            }

            if (currentWaypointIndex >= Waypoints.Count - 1)
            {
                movingForward = false;
                currentWaypointIndex = Waypoints.Count - 1;
            }
            else
            {
                movingForward = true;
                currentWaypointIndex = 0;
            }
            if (WaitForstart < 0)
            {
                StartCoroutine(GrenadeAndRunSequence());
            }
        }

        if (!StartRun && sequenceStarted)
        {
            ResetRanger();
        }

        if (!controller.enabled) return; // mitt i ett hopp

        // --- GRAVITATION & AVKÄNNING FÖR ATT HOPPA NERÅT ---
        if (controller.isGrounded && verticalVelocity.y < 0)
        {
            verticalVelocity.y = -2f;
            isJumping = false;
        }
        else
        {
            // UTÖKAD: Kolla om han behöver hoppa neråt antingen under löpning ELLER under walk-loopen
            bool canJumpDown = (StartRun && sequenceStarted && !isThrowing) || (isIdleLooping && idleShouldWalk);

            if (!isJumping && canJumpDown && !isIdleLooping)
            {
                if (!Physics.Raycast(transform.position + Vector3.up * 0.1f, Vector3.down, 0.8f, JumpableLayer))
                {
                    isJumping = true;
                    HeadAnime.SetTrigger("Jump");
                    FootAnime.SetTrigger("Jump");
                    verticalVelocity.y = Mathf.Sqrt(JumpHeightNormal * 0.4f * -2f * Gravity);
                }
            }

            verticalVelocity.y += Gravity * Time.deltaTime;
        }

        // --- RÖRELSEHANTERING ---
        if (StartRun && sequenceStarted && !isThrowing)
        {
            if (WaitForstart < 0)
            {
                MoveAndAvoidObstacles();
            }
        }
        else if (isIdleLooping && idleShouldWalk)
        {
            // NYTT: Beräkna målorientering och lägg till lasersensorer för promenaden
            Vector3 targetDirection = (idleTargetPos - transform.position).normalized;
            targetDirection.y = 0;
            Vector3 moveDirection = targetDirection;

            // Lasersensorer (Framåt) vid Walk
            Vector3 startOffset = transform.forward * 0.6f;
            Vector3 rayStartLow = transform.position + startOffset + Vector3.up * LowRayHeight;
            Vector3 rayStartMid = transform.position + startOffset + Vector3.up * MidRayHeight;

            Vector3 leftWhiskerDir = (transform.forward - transform.right * 0.6f).normalized;
            Vector3 rightWhiskerDir = (transform.forward + transform.right * 0.6f).normalized;

            RaycastHit wallHit;
            bool hitWallLow = Physics.Raycast(rayStartLow, transform.forward, out wallHit, RayDistance, WallLayer);
            bool hitWallLeft = Physics.Raycast(rayStartMid, leftWhiskerDir, SideRayDistance, WallLayer);
            bool hitWallRight = Physics.Raycast(rayStartMid, rightWhiskerDir, SideRayDistance, WallLayer);

            bool hitJumpLow = Physics.Raycast(rayStartLow, transform.forward, RayDistance, JumpableLayer);
            bool hitJumpMid = Physics.Raycast(rayStartMid, transform.forward, RayDistance, JumpableLayer);

            Debug.DrawRay(rayStartLow, transform.forward * RayDistance, hitWallLow ? Color.red : Color.green);
            Debug.DrawRay(rayStartMid, leftWhiskerDir * SideRayDistance, hitWallLeft ? Color.red : Color.cyan);
            Debug.DrawRay(rayStartMid, rightWhiskerDir * SideRayDistance, hitWallRight ? Color.red : Color.cyan);

            if (hitWallLow)
            {
                Vector3 avoidDir = Vector3.Cross(wallHit.normal, Vector3.up).normalized;
                if (Vector3.Dot(avoidDir, targetDirection) < 0) avoidDir = -avoidDir;
                moveDirection = Vector3.Lerp(moveDirection, avoidDir, 0.8f);
            }
            else if (hitJumpLow && controller.isGrounded && !isJumping)
            {
                if (hitJumpMid) CalculateJumpVelocity(JumpHeightHigh);
                else CalculateJumpVelocity(JumpHeightNormal);
            }

            if (hitWallLeft && !hitWallLow) moveDirection += transform.right * 2f;
            if (hitWallRight && !hitWallLow) moveDirection -= transform.right * 2f;

            moveDirection.Normalize();
            if (moveDirection != Vector3.zero)
            {
                Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, TurnSpeed * Time.deltaTime);
            }

            // Gå framåt med WalkSpeed baserat på den justerade riktningen (transform.forward)
            Vector3 finalMotion = transform.forward * WalkSpeed;
            finalMotion.y = verticalVelocity.y;
            controller.Move(finalMotion * Time.deltaTime);
        }
        else
        {
            // Står stilla (men påverkas av gravitationen)
            controller.Move(verticalVelocity * Time.deltaTime);
        }

        if (StartRun)
        {
            WaitForstart -= Time.deltaTime;
        }
    }

    IEnumerator GrenadeAndRunSequence()
    {
        sequenceStarted = true;

        if (movingForward && Granade != null)
        {
            isThrowing = true;
            if (instance != null) instance.enabled = false;

            thrown = false;
            HeadAnime.SetTrigger("Throw");
            FootAnime.SetTrigger("Throw");

            // Animationen släpper granaten via FindShoot.Throw(). Gör den inte det kastas den här
            yield return new WaitForSeconds(0.6f);
            if (!thrown) ThrowGranade();

            yield return new WaitForSeconds(0.4f);
            isThrowing = false;
        }
        else
        {
            isThrowing = false;
        }
        StopFighting();
        HeadAnime.SetBool("Crouch", false);
        FootAnime.SetBool("Crouch", false);
        HeadAnime.SetBool("ShootPos", false);
        FootAnime.SetBool("ShootPos", false);
        HeadAnime.SetBool("Run", true);
        FootAnime.SetBool("Run", true);
    }

    IEnumerator IdleLoopSequence()
    {
        isIdleLooping = true;
        Vector3 startPos = transform.position;

        while (isIdleLooping)
        {
            // 1. Gå framåt i valt antal sekunder
            idleTargetPos = startPos + transform.forward * (WalkSpeed * IdleWalkTime);
            idleShouldWalk = true;
            HeadAnime.SetBool("Walk", true);
            FootAnime.SetBool("Walk", true);

            yield return new WaitForSeconds(IdleWalkTime);

            // 2. Stanna och stå i några sekunder
            idleShouldWalk = false;
            HeadAnime.SetBool("Walk", false);
            FootAnime.SetBool("Walk", false);
            yield return new WaitForSeconds(IdleWaitTime);

            // 3. Gå tillbaka till startpositionen
            idleTargetPos = startPos;
            idleShouldWalk = true;
            HeadAnime.SetBool("Walk", true);
            FootAnime.SetBool("Walk", true);

            yield return new WaitForSeconds(IdleWalkTime);

            // 4. Stanna och stå i några sekunder igen innan loopen börjar om
            idleShouldWalk = false;
            HeadAnime.SetBool("Walk", false);
            FootAnime.SetBool("Walk", false);
            yield return new WaitForSeconds(IdleWaitTime);
        }
    }

    void MoveAndAvoidObstacles()
    {
        if (Waypoints == null || Waypoints.Count == 0) return;

        Transform currentTarget = Waypoints[currentWaypointIndex];
        Vector3 toTarget = currentTarget.position - transform.position;
        toTarget.y = 0f; // punkterna ligger ibland en bit över eller under marken
        float distanceToTarget = toTarget.magnitude;

        if (distanceToTarget < 1.5f)
        {
            if (movingForward)
            {
                currentWaypointIndex++;
                if (currentWaypointIndex >= Waypoints.Count)
                {
                    currentWaypointIndex = Waypoints.Count - 1;
                    completedRunsCount++;

                    ResetRanger();
                    StartRun = false;

                    if (completedRunsCount > 1)
                    {
                        idleCoroutine = StartCoroutine(IdleLoopSequence());
                    }
                    return;
                }
            }
            else
            {
                currentWaypointIndex--;
                if (currentWaypointIndex < 0)
                {
                    currentWaypointIndex = 0;
                    completedRunsCount++;

                    ResetRanger();
                    StartRun = false;

                    if (completedRunsCount > 1)
                    {
                        idleCoroutine = StartCoroutine(IdleLoopSequence());
                    }
                    return;
                }
            }
            return;
        }

        Vector3 targetDirection = (currentTarget.position - transform.position).normalized;
        targetDirection.y = 0;
        Vector3 moveDirection = targetDirection;

        // Lasersensorer (Framåt) vid löpning
        Vector3 startOffset = transform.forward * 0.6f;
        Vector3 rayStartLow = transform.position + startOffset + Vector3.up * LowRayHeight;
        Vector3 rayStartMid = transform.position + startOffset + Vector3.up * MidRayHeight;

        Vector3 leftWhiskerDir = (transform.forward - transform.right * 0.6f).normalized;
        Vector3 rightWhiskerDir = (transform.forward + transform.right * 0.6f).normalized;

        RaycastHit wallHit;
        bool hitWallLow = Physics.Raycast(rayStartLow, transform.forward, out wallHit, RayDistance, WallLayer);
        bool hitWallLeft = Physics.Raycast(rayStartMid, leftWhiskerDir, SideRayDistance, WallLayer);
        bool hitWallRight = Physics.Raycast(rayStartMid, rightWhiskerDir, SideRayDistance, WallLayer);

        bool hitJumpLow = Physics.Raycast(rayStartLow, transform.forward, RayDistance, JumpableLayer);
        bool hitJumpMid = Physics.Raycast(rayStartMid, transform.forward, RayDistance, JumpableLayer);

        Debug.DrawRay(rayStartLow, transform.forward * RayDistance, hitWallLow ? Color.red : Color.green);
        Debug.DrawRay(rayStartMid, leftWhiskerDir * SideRayDistance, hitWallLeft ? Color.red : Color.cyan);
        Debug.DrawRay(rayStartMid, rightWhiskerDir * SideRayDistance, hitWallRight ? Color.red : Color.cyan);

        if (hitWallLow)
        {
            Vector3 avoidDir = Vector3.Cross(wallHit.normal, Vector3.up).normalized;
            if (Vector3.Dot(avoidDir, targetDirection) < 0) avoidDir = -avoidDir;
            moveDirection = Vector3.Lerp(moveDirection, avoidDir, 0.8f);
        }
        else if (hitJumpLow && controller.isGrounded && !isJumping)
        {
            if (hitJumpMid) CalculateJumpVelocity(JumpHeightHigh);
            else CalculateJumpVelocity(JumpHeightNormal);
        }

        if (hitWallLeft && !hitWallLow) moveDirection += transform.right * 2f;
        if (hitWallRight && !hitWallLow) moveDirection -= transform.right * 2f;

        moveDirection.Normalize();
        if (moveDirection != Vector3.zero)
        {
            Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, TurnSpeed * Time.deltaTime);
        }

        Vector3 finalMotion = transform.forward * MoveSpeed;
        finalMotion.y = verticalVelocity.y;

        Vector3 before = transform.position;
        controller.Move(finalMotion * Time.deltaTime);
        Vector3 moved = transform.position - before;
        moved.y = 0f;

        // Fastnar han hoppar han över det som är i vägen, i en båge till nästa punkt
        bool closer = Vector3.Dot(moved, toTarget.normalized) > MoveSpeed * 0.3f * Time.deltaTime;
        blocked = closer ? Mathf.Max(0f, blocked - Time.deltaTime) : blocked + Time.deltaTime;
        if (blocked > 0.35f)
        {
            blocked = 0f;
            StartCoroutine(Leap(Ground(currentTarget.position), 1.6f));
        }
    }

    void CalculateJumpVelocity(float height)
    {
        isJumping = true;
        HeadAnime.SetTrigger("Jump");
        FootAnime.SetTrigger("Jump");
        verticalVelocity.y = Mathf.Sqrt(height * -2f * Gravity);
    }

    public void ThrowGranade()
    {
        if (thrown || Granade == null || Point == null) return;
        thrown = true;
        GameObject prefab = Instantiate(Granade, Point.position, Point.rotation);
        prefab.AddComponent<RangerGranade>().Throw(ThrowTarget(), 0.85f);
    }

    /// <summary>Mitt emellan fienderna vid ThrowToPoint, annars själva punkten.</summary>
    Vector3 ThrowTarget()
    {
        Vector3 aim = ThrowToPoint != null ? ThrowToPoint.position : transform.position + transform.forward * 10f;
        Vector3 sum = Vector3.zero;
        int count = 0;
        foreach (ThyrranoidLaser enemy in FindObjectsByType<ThyrranoidLaser>(FindObjectsSortMode.None))
        {
            if (Vector3.Distance(enemy.transform.position, aim) > 9f) continue;
            sum += enemy.transform.position;
            count++;
        }

        return Ground(count > 0 ? sum / count : aim);
    }

    // ---------------------------------------------------------------- cutscenen

    /// <summary>Under cutscenen syns filmens rangers i stället. Efteråt fortsätter den här där filmens ranger stod.</summary>
    bool FollowScene()
    {
        if (Scene == null || sceneOver) return false;
        bool playing = Scene.isActiveAndEnabled && Scene.IsPlaying;
        if (playing)
        {
            if (!sceneRunning)
            {
                sceneRunning = true;
                if (JumpsOut) taken.Clear();
                StopAllCoroutines();
                StopFighting();
                ResetRanger();
                StartRun = false;
                foreach (Renderer part in GetComponentsInChildren<Renderer>())
                {
                    if (part.forceRenderingOff) continue;
                    part.forceRenderingOff = true;
                    hidden.Add(part);
                }
            }

            if (sceneRanger != null) sceneSpot = Middle(sceneRanger);
            return true;
        }

        if (!sceneRunning) return false;
        sceneRunning = false;
        sceneOver = true;
        if (sceneRanger != null)
        {
            controller.enabled = false;
            transform.position = Ground(sceneSpot) + Vector3.up * (transform.position.y - Feet());
            controller.enabled = true;
        }

        foreach (Renderer part in hidden)
            if (part != null) part.forceRenderingOff = false;
        hidden.Clear();
        if (RunBackAfterScene) StartCoroutine(JumpsOut ? JumpOut() : RunBack());
        return true;
    }

    void LateUpdate()
    {
        // Alla har gömt sig nu: han som hoppar ut väljer först, de andra tar de rangers som blir över
        if (!sceneRunning || sceneRanger != null) return;
        if (!JumpsOut && taken.Count == 0 && AnyJumper()) return;
        Vector3 near = JumpsOut ? Waypoints[0].position : transform.position;
        float nearest = float.MaxValue;
        foreach (Transform cast in Scene.transform)
        {
            if (!cast.name.Contains("Ranger") || taken.Contains(cast)) continue;
            float far = (Middle(cast) - near).sqrMagnitude;
            if (far >= nearest) continue;
            nearest = far;
            sceneRanger = cast;
        }

        if (sceneRanger == null) return;
        taken.Add(sceneRanger);
        sceneSpot = Middle(sceneRanger);
    }

    bool AnyJumper()
    {
        foreach (GalacticRangerGame other in FindObjectsByType<GalacticRangerGame>(FindObjectsSortMode.None))
            if (other != this && other.Scene == Scene && other.JumpsOut) return true;
        return false;
    }

    static Vector3 Middle(Transform cast)
    {
        Renderer body = cast.GetComponentInChildren<Renderer>();
        return body != null ? body.bounds.center : cast.position;
    }

    /// <summary>Samma väg tillbaka, förbi Ratchet. Sedan patrullerar han där.</summary>
    IEnumerator RunBack()
    {
        leaving = true;
        SetRun(true);
        var way = new List<Vector3>();
        for (int i = Waypoints.Count - 2; i >= 0; i--)
            if (Waypoints[i] != null) way.Add(Waypoints[i].position);
        Transform player = RatchetController.RatchetController_ != null ? RatchetController.RatchetController_.transform : null;
        float fall = 0f, stuck = 0f;
        foreach (Vector3 point in way)
        {
            for (float t = 0f; t < 8f; t += Time.deltaTime)
            {
                Vector3 to = point - transform.position;
                to.y = 0f;
                if (to.magnitude < 1.2f) break;
                Vector3 go = to.normalized;

                // Runt Ratchet, inte genom
                if (player != null)
                {
                    Vector3 off = transform.position - player.position;
                    off.y = 0f;
                    if (off.magnitude < 3f && Vector3.Dot(off, go) < 0f)
                    {
                        Vector3 side = Vector3.Cross(Vector3.up, go);
                        go = (go + side * (Vector3.Dot(off, side) >= 0f ? 1.2f : -1.2f)).normalized;
                    }
                }

                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(go), 10f * Time.deltaTime);
                fall = controller.isGrounded ? -2f : fall + Gravity * Time.deltaTime;
                Vector3 before = transform.position;
                controller.Move((go * (MoveSpeed * 1.5f) + Vector3.up * fall) * Time.deltaTime);
                Vector3 moved = transform.position - before;
                moved.y = 0f;
                stuck = moved.magnitude > MoveSpeed * 0.4f * Time.deltaTime ? 0f : stuck + Time.deltaTime;
                if (stuck > 0.3f)
                {
                    stuck = 0f;
                    yield return Leap(Ground(point), 1.6f);
                    fall = 0f;
                    SetRun(true);
                }

                yield return null;
            }

            if (!PatrolAfterScene && player != null && Vector3.Distance(player.position, transform.position) > 28f && !Seen()) break;
        }

        SetRun(false);
        if (PatrolAfterScene) yield return Patrol();
        else gameObject.SetActive(false);
    }

    /// <summary>Går fram och tillbaka längs sina punkter och står still en stund i var ände.</summary>
    IEnumerator Patrol()
    {
        var way = new List<Vector3>();
        foreach (Transform point in Waypoints)
            if (point != null) way.Add(point.position);

        int next = Mathf.Min(1, way.Count - 1), step = 1, stops = 0;
        float fall = -2f;
        while (true)
        {
            SetWalk(false);
            float wait = IdleWaitTime * Random.Range(0.7f, 1.3f);
            for (float t = 0f; t < wait; t += Time.deltaTime)
            {
                fall = controller.isGrounded ? -2f : fall + Gravity * Time.deltaTime;
                controller.Move(Vector3.up * (fall * Time.deltaTime));
                yield return null;
            }

            if (way.Count < 2) continue;
            SetWalk(true);
            Vector3 began = transform.position;
            float stuck = 0f;
            while (next >= 0 && next < way.Count && stuck < 0.6f)
            {
                Vector3 to = way[next] - transform.position;
                to.y = 0f;
                if (to.magnitude < 1f)
                {
                    next += step;
                    continue;
                }

                // Går dit han tittar, så att han svänger i stället för att glida i sidled
                Vector3 go = Around(to.normalized);
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(go), 4f * Time.deltaTime);
                float ahead = Mathf.Clamp01(Vector3.Dot(transform.forward, go));
                fall = controller.isGrounded ? -2f : fall + Gravity * Time.deltaTime;
                Vector3 before = transform.position;
                controller.Move((transform.forward * (WalkSpeed * ahead) + Vector3.up * fall) * Time.deltaTime);
                Vector3 moved = transform.position - before;
                moved.y = 0f;
                if (ahead > 0.8f) stuck = moved.magnitude > WalkSpeed * 0.35f * Time.deltaTime ? 0f : stuck + Time.deltaTime;
                yield return null;
            }

            // Något i vägen: han vänder där. Kommer han ingenstans åt något håll hoppar han över det
            bool still = stuck >= 0.6f && Vector3.Distance(began, transform.position) < 1f;
            stops = still ? stops + 1 : 0;
            if (stops >= 2)
            {
                stops = 0;
                SetWalk(false);
                yield return Leap(Ground(way[next]), 1.6f);
                fall = -2f;
                continue;
            }

            step = -step;
            next = Mathf.Clamp(next + step, 0, way.Count - 1);
        }
    }

    /// <summary>Runt Ratchet och de andra rangers, inte genom dem.</summary>
    Vector3 Around(Vector3 go)
    {
        RatchetController player = RatchetController.RatchetController_;
        if (player != null) go = Around(go, player.transform.position);
        foreach (GalacticRangerGame other in all)
            if (other != null && other != this && other.isActiveAndEnabled) go = Around(go, other.transform.position);
        return go;
    }

    Vector3 Around(Vector3 go, Vector3 who)
    {
        Vector3 off = transform.position - who;
        off.y = 0f;
        if (off.magnitude > 2.8f || Vector3.Dot(off, go) >= 0f) return go;
        Vector3 side = Vector3.Cross(Vector3.up, go);
        return (go + side * (Vector3.Dot(off, side) >= 0f ? 1.2f : -1.2f)).normalized;
    }

    void SetWalk(bool on)
    {
        HeadAnime.SetBool("Walk", on);
        FootAnime.SetBool("Walk", on);
    }

    bool Seen()
    {
        Camera eye = Camera.main;
        if (eye == null) return false;
        Vector3 at = eye.WorldToViewportPoint(transform.position + Vector3.up);
        return at.z > 0f && at.x > -0.1f && at.x < 1.1f && at.y > -0.1f && at.y < 1.1f;
    }

    /// <summary>Tar sats och hoppar ut över kanten vid sin punkt.</summary>
    IEnumerator JumpOut()
    {
        leaving = true;
        SetRun(true);
        Vector3 edge = Waypoints[0].position, start = transform.position, go = edge - start;
        go.y = 0f;
        float far = go.magnitude;
        go.Normalize();
        Quaternion turn = Quaternion.LookRotation(go);
        float fall = 0f;

        for (float run = 0f; run < Mathf.Min(2.2f, far * 0.3f);)
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, turn, 14f * Time.deltaTime);
            fall = controller.isGrounded ? -2f : fall + Gravity * Time.deltaTime;
            controller.Move((go * (MoveSpeed * 1.3f) + Vector3.up * fall) * Time.deltaTime);
            run += MoveSpeed * 1.3f * Time.deltaTime;
            yield return null;
        }

        HeadAnime.SetTrigger("Jump");
        FootAnime.SetTrigger("Jump");
        controller.enabled = false; // i luften ska han inte haka i korallerna
        float up = 11f, bottom = transform.position.y - 30f;
        while (transform.position.y > bottom)
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, turn, 14f * Time.deltaTime);
            up += Gravity * Time.deltaTime;
            transform.position += (go * 11f + Vector3.up * up) * Time.deltaTime;
            yield return null;
        }

        gameObject.SetActive(false);
    }

    /// <summary>Ett hopp i en båge, utan att fastna i något på vägen.</summary>
    IEnumerator Leap(Vector3 to, float high)
    {
        bool was = isThrowing;
        isThrowing = true; // Update rör honom inte så länge
        controller.enabled = false;
        HeadAnime.SetTrigger("Jump");
        FootAnime.SetTrigger("Jump");
        Vector3 from = transform.position;
        to += Vector3.up * (from.y - Feet());
        // Bara så långt som ett hopp räcker
        Vector3 flat = to - from;
        flat.y = 0f;
        if (flat.magnitude > 6f) to = Ground(from + flat.normalized * 6f + Vector3.up) + Vector3.up * (from.y - Feet());
        high += Mathf.Max(0f, to.y - from.y);
        float seconds = 0.65f + 0.04f * flat.magnitude;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            float k = t / seconds;
            Vector3 at = Vector3.Lerp(from, to, k);
            at.y += 4f * high * k * (1f - k);
            transform.position = at;
            if (flat.sqrMagnitude > 0.01f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 12f * Time.deltaTime);
            yield return null;
        }

        transform.position = to;
        controller.enabled = true;
        verticalVelocity.y = -2f;
        isThrowing = was;
    }

    float Feet() => transform.position.y + (controller.center.y - Mathf.Max(controller.height * 0.5f, controller.radius)) * transform.lossyScale.y - controller.skinWidth;

    /// <summary>Marken närmast punkten i höjdled.</summary>
    Vector3 Ground(Vector3 at)
    {
        int layers = JumpableLayer.value | WallLayer.value | 1;
        RaycastHit[] hits = Physics.RaycastAll(at + Vector3.up * 4f, Vector3.down, 12f, layers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Vector3 found = at;
        foreach (RaycastHit hit in hits)
        {
            if (hit.normal.y < 0.5f || hit.collider is CharacterController || hit.rigidbody != null) continue;
            float far = Mathf.Abs(hit.point.y - at.y);
            if (far >= best) continue;
            best = far;
            found = hit.point;
        }

        return found;
    }

    void SetRun(bool on)
    {
        HeadAnime.SetBool("Run", on);
        FootAnime.SetBool("Run", on);
    }

    /// <summary>Stridsskriptet stängs av, det tas inte bort: animationerna frågar fortfarande efter det.</summary>
    void StopFighting()
    {
        if (instance != null) instance.enabled = false;
        // Annars stannar han och gör honnör mitt i språnget
        if (rangerHealth != null) rangerHealth.enabled = false;
    }

    void ResetRanger()
    {
        StopFighting();
        HeadAnime.SetBool("Crouch", false);
        FootAnime.SetBool("Crouch", false);
        HeadAnime.SetBool("ShootPos", false);
        FootAnime.SetBool("ShootPos", false);
        sequenceStarted = false;
        isThrowing = false;
        isJumping = false;
        verticalVelocity = Vector3.zero;
        HeadAnime.SetBool("Run", false);
        FootAnime.SetBool("Run", false);
        HeadAnime.SetBool("Walk", false);
        FootAnime.SetBool("Walk", false);
    }
}