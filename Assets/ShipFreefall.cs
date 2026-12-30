using System.Collections;
using System.Collections.Generic;
using RatchetImport;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// Hoppet ur Galactic Rangers-skeppet som i Ratchet &amp; Clank 3: luckan fälls ner, robotarna och Ratchet
/// springer ut och hoppar, faller genom diset med robotarna omkring sig och landar. Startar när skeppet slås på.
/// Ligger SpawnPoint utanför skeppet faller Ratchet direkt därifrån, och bara robotarna springer ut ur skeppet.
/// Ratchets eget fall och styrning sköts av freefall på spelaren.
/// </summary>
public class ShipFreefall : MonoBehaviour, IAfterRangerShip
{
    public GameObject player;
    public GameObject[] robots;
    [Tooltip("Där de hoppar")]
    public Transform doorPosition;
    [Tooltip("Hur fort de springer")]
    public float speed = 8f;
    [Tooltip("Där Ratchet står i skeppet. Flytta den utanför skeppet för att han ska falla direkt")]
    public Transform SpawnPoint;

    [Header("Fall Settings")]
    public float fallSpeed = 15f;
    [Tooltip("Robotarnas fart när de tar i marken")]
    public float slowSpeed = 2f;
    public float slowDownDistance = 3f;
    public LayerMask groundLayer;
    public float slowDownDuration = 1.5f;
    [Tooltip("Så många meter från landningsplatsen som Ratchet kan styra")]
    public float maxDrift = 18f;
    [Tooltip("Hur mycket av banans dimma som är kvar i fallet, så att marken syns. 1 = all")]
    [Range(0f, 1f)] public float fogWhileFalling = 0.4f;

    [Header("Landing Targets (Dra in dina LandingPoints här)")]
    public Transform[] landingPoints;
    [Tooltip("Fienderna skjuter raketer uppåt medan de faller")]
    public bool rockets = true;
    [Tooltip("Hoppa över skeppet: Ratchet faller redan när det börjar")]
    public bool WithoutPlayer = false;

    public AudioSource Sound;

    const float DoorAfter = 0.45f, DoorTime = 1.5f, RunAfter = 1.3f;
    const float BrakeHeight = 10f; // robotarna tänder motorerna så här högt över marken

    enum View { Inside, Leap, Fall, Land }

    sealed class Robot
    {
        public GalacticRangers ranger;
        public Transform body;
        public readonly List<Collider> solid = new List<Collider>();
        public float feet;          // från fötterna till robotens mittpunkt
        public Vector3 velocity;
        public Vector3 around;      // platsen runt Ratchet i fallet
        public Vector3 land;
        public Transform point;
        public Transform[] jets;
        public float seed;
        public float diesAt = float.MaxValue; // ExplodeTime på roboten
        public Vector3 last;
        public bool jumped, landed, aimed;
    }

    readonly List<Robot> crew = new List<Robot>();
    Animator anime;
    CharacterController controller;
    RatchetController playercontroller;
    freefall fall;
    RCCutscenePlayer hold;
    RangerFallEffects effects;
    Camera eye;
    View view;
    Vector3 focus;
    Pose leapView;
    Vector3 middle;             // mitten av landningsplatserna
    float leapt = -1f, landedAt, playerFeet, fog = -1f, nextRocket;
    bool falling, direct;
    Transform door, ramp;

    void Start()
    {
        if (player == null) player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            RangerShipFade.Clear(0.3f);
            return;
        }

        playercontroller = player.GetComponentInChildren<RatchetController>();
        controller = player.GetComponentInChildren<CharacterController>();
        fall = player.GetComponentInChildren<freefall>();
        GameObject ratchet = GameObject.FindGameObjectWithTag("Ratchet");
        if (ratchet != null) anime = ratchet.GetComponent<Animator>();

        // Fältet kan peka på spelarens hållare. Det är själva spelaren som ska flyttas
        if (controller != null) player = controller.gameObject;

        effects = new GameObject("Ranger fall effects").AddComponent<RangerFallEffects>();
        FindCrew();

        if (playercontroller != null) playercontroller.CanMove = false;
        FindDoor();
        direct = WithoutPlayer || (SpawnPoint != null && !Floor(SpawnPoint.position, out _));
        StartCoroutine(direct ? FallDirectly() : RunAndJump());
    }

    void OnDisable()
    {
        LetGo();
        if (effects != null) Destroy(effects.gameObject);
    }

    // ---------------------------------------------------------------- i skeppet

    void FindDoor()
    {
        foreach (Transform part in GetComponentsInChildren<Transform>(true))
        {
            if (part.name == "Object.003") door = part;
            if (part.name == "Bridgefbx") ramp = part;
        }

        if (door == null) return;
        Animator animator = door.GetComponentInParent<Animator>();
        if (animator != null) animator.enabled = false; // skriver annars över luckan
        RangerShipSpline.SetDoor(door, ramp, RangerShipSpline.DoorOpen, RangerShipSpline.RampOpen, 1f);
    }

    /// <summary>Där rampen slutar, längs skeppet.</summary>
    float RampEnd()
    {
        return transform.InverseTransformPoint(doorPosition != null ? doorPosition.position : transform.position + Flat(transform.forward) * 24f).z;
    }

    /// <summary>Ratchet börjar i luften och faller på en gång. Robotarna springer ut ur skeppet och hänger på.</summary>
    IEnumerator FallDirectly()
    {
        RangerShipFade.Black = 1f;
        Vector3 forward = Flat(transform.forward);
        Vector3 start = SpawnPoint != null ? SpawnPoint.position : player.transform.position;
        if (Floor(start, out _)) start = transform.TransformPoint(new Vector3(0f, 0f, RampEnd())) + forward * 8f;

        if (controller != null)
        {
            controller.enabled = false;
            foreach (Collider part in GetComponentsInChildren<Collider>(true)) Physics.IgnoreCollision(controller, part);
        }

        player.transform.SetPositionAndRotation(start, Quaternion.LookRotation(forward));
        Animate(run: false, grounded: false);
        Play("FreeFall", 0f);
        LineUp(float.MinValue);
        Physics.SyncTransforms();
        BeginFall();
        StartCoroutine(CrewOut(Mathf.Max(speed, 7f)));

        yield return null;
        yield return null;
        RangerShipFade.Clear(0.35f);
    }

    /// <summary>Luckan fälls ner och robotarna springer ut och hoppar.</summary>
    IEnumerator CrewOut(float pace)
    {
        float end = RampEnd();
        for (float t = 0f; t < 12f; t += Time.deltaTime)
        {
            if (door != null)
                RangerShipSpline.SetDoor(door, ramp, RangerShipSpline.DoorOpen, RangerShipSpline.RampOpen, 1f - Mathf.Clamp01((t - DoorAfter) / DoorTime));

            for (int i = 0; i < crew.Count; i++)
            {
                Robot robot = crew[i];
                if (robot.body == null || robot.jumped || t < RunAfter + 0.07f * i) continue;
                Animate(robot, run: true, air: false, ground: false);
                if (Run(robot.body, robot.feet, end, pace * (1f + 0.04f * Mathf.Sin(robot.seed)))) Jump(robot, pace);
            }

            yield return null;
        }
    }

    IEnumerator RunAndJump()
    {
        RangerShipFade.Black = 1f;
        if (controller != null)
        {
            controller.enabled = false;
            playerFeet = Feet(controller);
        }

        if (fall != null) fall.enabled = false;
        Transform start = SpawnPoint != null ? SpawnPoint : player.transform;
        Vector3 forward = Flat(transform.forward);
        player.transform.SetPositionAndRotation(OnFloor(start.position, playerFeet), Quaternion.LookRotation(forward));
        Animate(run: false, grounded: true);
        LineUp(transform.InverseTransformPoint(start.position).z + 1f);
        MakeEye();
        view = View.Inside;
        leapView = InsideView(0f, true);
        eye.transform.SetPositionAndRotation(leapView.position, leapView.rotation);
        Physics.SyncTransforms();

        yield return null;
        yield return null;
        RangerShipFade.Clear(0.35f);

        StartCoroutine(CrewOut(speed));
        float end = RampEnd();
        bool running = false;
        for (float t = 0f; t < 12f; t += Time.deltaTime)
        {
            if (t >= RunAfter + 0.15f)
            {
                if (!running)
                {
                    running = true;
                    if (Sound != null) Sound.Play();
                    Animate(run: true, grounded: true);
                }

                if (Run(player.transform, playerFeet, end + 0.8f, speed)) break;
            }

            yield return null;
        }

        yield return Leap(forward);
    }

    /// <summary>Ett steg mot luckan längs golvet och rampen. Sant när det är dags att hoppa.</summary>
    bool Run(Transform who, float feet, float end, float pace)
    {
        Vector3 local = transform.InverseTransformPoint(who.position);
        local.z += pace * Time.deltaTime / Mathf.Max(0.01f, transform.lossyScale.z);
        if (local.z > 9f) local.x = Mathf.MoveTowards(local.x, Mathf.Clamp(local.x, -2.3f, 2.3f), 3f * Time.deltaTime);
        who.position = OnFloor(transform.TransformPoint(local), feet);
        who.rotation = Quaternion.LookRotation(Flat(transform.forward));
        return local.z >= end;
    }

    Vector3 OnFloor(Vector3 at, float feet)
    {
        if (Floor(at, out float height)) at.y = height + feet;
        return at;
    }

    /// <summary>Golvet i skeppet eller rampen under en punkt. Falskt när punkten är utanför skeppet.</summary>
    bool Floor(Vector3 at, out float best)
    {
        best = float.MinValue;
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * 1.5f, Vector3.down, 9f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.point.y <= best || !hit.transform.IsChildOf(transform) || hit.transform.GetComponentInParent<GalacticRangers>() != null) continue;
            best = hit.point.y;
        }

        return best > float.MinValue;
    }

    /// <summary>De som står på varandra eller bakom Ratchet får en egen plats framför honom.</summary>
    void LineUp(float back)
    {
        Vector2[] free = { new Vector2(-2.9f, 6.6f), new Vector2(-0.3f, 11.6f), new Vector2(-3.4f, 12.4f), new Vector2(3.4f, 13f), new Vector2(0.4f, 8.6f) };
        var taken = new List<Vector2>();
        var homeless = new List<Robot>();

        foreach (Robot robot in crew)
        {
            Vector3 local = transform.InverseTransformPoint(robot.body.position);
            var at = new Vector2(local.x, local.z);
            if (at.y < back || taken.Exists(other => (other - at).magnitude < 1.7f)) homeless.Add(robot);
            else taken.Add(at);
        }

        foreach (Robot robot in homeless)
        {
            Vector2 place = free[0];
            float room = -1f;
            foreach (Vector2 one in free)
            {
                float near = 99f;
                foreach (Vector2 other in taken) near = Mathf.Min(near, (other - one).magnitude);
                if (near <= room) continue;
                room = near;
                place = one;
            }

            taken.Add(place);
            robot.body.position = transform.TransformPoint(new Vector3(place.x, 3f, place.y));
        }

        foreach (Robot robot in crew)
        {
            robot.body.SetPositionAndRotation(OnFloor(robot.body.position, robot.feet), Quaternion.LookRotation(Flat(transform.forward)));
            Animate(robot, run: false, air: false, ground: true);
        }
    }

    // ---------------------------------------------------------------- hoppet

    IEnumerator Leap(Vector3 forward)
    {
        leapt = 0f;
        view = View.Leap;
        leapView = new Pose(eye.transform.position, eye.transform.rotation);
        focus = player.transform.position;
        Animate(run: false, grounded: false);
        Play("Jump1", 0.08f);

        Vector3 velocity = forward * 7f + Vector3.up * 8.5f;
        float down = fall != null ? fall.falldawnSpeed : fallSpeed;
        bool spread = false;
        while (velocity.y > -down)
        {
            velocity.y -= 15f * Time.deltaTime;
            Vector3 along = Vector3.MoveTowards(new Vector3(velocity.x, 0f, velocity.z), Vector3.zero, 4f * Time.deltaTime);
            velocity = new Vector3(along.x, velocity.y, along.z);
            player.transform.position += velocity * Time.deltaTime;

            if (!spread && velocity.y < 1f)
            {
                spread = true;
                Play("FreeFall", 0.35f);
            }
            if (spread && anime != null) anime.SetBool("FreeFall", true);
            yield return null;
        }

        BeginFall();
    }

    void BeginFall()
    {
        if (eye == null) MakeEye();
        if (leapt < 0f)
        {
            leapt = 3f; // inget språng att filma, kameran är ovanför honom från början
            focus = player.transform.position;
            leapView = FallView();
        }

        view = View.Fall;
        if (controller != null) controller.enabled = true;
        if (playercontroller != null) playercontroller.CanMove = false;
        falling = true;
        if (fall == null) return;

        fall.enabled = true;
        fall.steerFrom = eye.transform;
        fall.notGround = transform;
        fall.ItsFalling = true;
        fall.RunForward(); // startar ljudet också
    }

    void Update()
    {
        foreach (Robot robot in crew)
        {
            // ExplodeTime har sprängt den
            if (robot.body == null && robot.jumped && !robot.landed) effects.Explode(robot.last, fallSpeed);
        }

        crew.RemoveAll(robot => robot.body == null);
        if (rockets && view == View.Fall) Rockets();
        if (leapt >= 0f) leapt += Time.deltaTime;

        if (falling && view == View.Fall)
        {
            KeepClose();
            if (fall == null || !fall.ItsFalling || leapt > 90f)
            {
                view = View.Land;
                landedAt = Time.time;
                falling = false;
                ShowFromBehind();
            }
        }

        for (int i = 0; i < crew.Count; i++)
        {
            if (crew[i].jumped && !crew[i].landed) Fly(crew[i], i);
        }

        if (effects != null && eye == null && view == View.Land && crew.TrueForAll(robot => robot.landed))
            Destroy(effects.gameObject);
    }

    /// <summary>Raketer nerifrån förbi dem, och en som träffar roboten som ska sprängas.</summary>
    void Rockets()
    {
        Vector3 center = player.transform.position;
        foreach (Robot robot in crew)
        {
            if (robot.aimed || !robot.jumped || robot.landed || Time.time < robot.diesAt - 1.8f) continue;
            robot.aimed = true;
            Vector3 aside = Flat(transform.forward) * 22f + transform.right * (robot.around.x > 0f ? 14f : -14f);
            effects.Launch(robot.body.position + aside + Vector3.down * 95f, robot.body.position, robot.body, robot.diesAt - Time.time);
        }

        if (leapt < 5.5f || leapt < nextRocket || center.y - middle.y < 70f) return;
        nextRocket = leapt + Random.Range(0.35f, 0.9f);
        Vector2 off = Random.insideUnitCircle.normalized * Random.Range(6f, 15f);
        Vector3 past = center + new Vector3(off.x, -fallSpeed * 1.5f, off.y);
        Vector3 from = middle + Flat(transform.forward) * Random.Range(10f, 45f) + transform.right * Random.Range(-22f, 12f);
        Vector3 way = from - past;
        effects.Launch(past + Vector3.ClampMagnitude(way, 100f), past, null, 1.5f);
    }

    /// <summary>Ratchet kan styra, men inte så långt att han missar marken.</summary>
    void KeepClose()
    {
        if (controller == null || !controller.enabled) return;
        Vector3 off = player.transform.position - middle;
        off.y = 0f;
        float over = off.magnitude - maxDrift;
        if (over > 0f) controller.Move(-off.normalized * Mathf.Min(over, 12f * Time.deltaTime));
    }

    // ---------------------------------------------------------------- robotarna

    void FindCrew()
    {
        middle = player.transform.position;
        var points = new List<Transform>();
        foreach (Transform point in landingPoints ?? new Transform[0])
        {
            if (point != null) points.Add(point);
        }

        if (points.Count > 0)
        {
            middle = Vector3.zero;
            foreach (Transform point in points) middle += point.position / points.Count;
        }
        else if (doorPosition != null) middle = doorPosition.position + Flat(transform.forward) * 8f;

        foreach (GameObject one in robots ?? new GameObject[0])
        {
            if (one == null || !one.activeInHierarchy) continue;
            var robot = new Robot { body = one.transform, last = one.transform.position, seed = crew.Count * 1.7f, ranger = one.GetComponent<GalacticRangers>() };
            if (one.TryGetComponent(out ExplodeTime bomb) && bomb.enabled) robot.diesAt = Time.time + bomb.DieTime;
            var body = one.GetComponentInChildren<CharacterController>();
            robot.feet = body != null ? Feet(body) : 0f;

            // Ligger still för sitt eget skript och krockar inte med Ratchet förrän han har landat
            if (robot.ranger != null)
            {
                robot.ranger.IsFreefall = true;
                robot.ranger.RangersModeActive = false;
                robot.ranger.enabled = false;
            }
            if (one.TryGetComponent(out Rigidbody mass)) mass.isKinematic = true;
            foreach (Collider part in one.GetComponents<Collider>())
            {
                if (part.isTrigger || !part.enabled) continue;
                part.enabled = false;
                robot.solid.Add(part);
            }

            int i = crew.Count;
            float turn = (i * 137.5f + 40f) * Mathf.Deg2Rad;
            robot.around = new Vector3(Mathf.Sin(turn) * (4.2f + i % 3 * 1.3f), -2.5f - i % 3 * 1.6f, Mathf.Cos(turn) * (3.6f + i % 2 * 1.6f));
            robot.jets = effects.MakeJets(robot.body, -robot.feet, 0.45f);
            crew.Add(robot);
        }

        // De som klarar sig ner får platserna först. Är robotarna fler ställer sig de övriga bredvid
        var order = new List<Robot>(crew);
        order.Sort((a, b) => a.diesAt == b.diesAt ? crew.IndexOf(a) - crew.IndexOf(b) : b.diesAt.CompareTo(a.diesAt));
        for (int i = 0; i < order.Count; i++)
        {
            Robot robot = order[i];
            robot.land = middle + new Vector3(robot.around.x, 0f, robot.around.z);
            if (points.Count > 0)
            {
                Transform point = points[i % points.Count];
                robot.land = point.position;
                if (i < points.Count) robot.point = point;
                else robot.land += new Vector3(Mathf.Sin(i * 2.4f), 0f, Mathf.Cos(i * 2.4f)) * 3.5f;
            }
            if (Ground(robot.land + Vector3.up * 6f, 40f, out float ground)) robot.land.y = ground;
        }
    }

    void Jump(Robot robot, float pace)
    {
        robot.jumped = true;
        robot.velocity = Flat(transform.forward) * (pace * 0.95f) + Vector3.up * (5f + Mathf.Sin(robot.seed));
        Animate(robot, run: false, air: true, ground: false);
    }

    void Fly(Robot robot, int index)
    {
        float t = Time.time, dt = Time.deltaTime;
        Vector3 at = robot.body.position;
        float high = at.y - robot.feet - robot.land.y;
        float near = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(95f, 14f, high));

        // Runt Ratchet, i egna mjuka svängar, och mot sin egen plats när marken närmar sig
        Vector3 wander = new Vector3(Mathf.PerlinNoise(robot.seed, t * 0.35f) - 0.5f, Mathf.PerlinNoise(robot.seed + 7f, t * 0.3f) - 0.5f, Mathf.PerlinNoise(robot.seed + 13f, t * 0.35f) - 0.5f);
        Vector3 center = player.transform.position;
        // Den som snart sprängs ska vara i bild
        if (robot.diesAt - t < 3f) robot.around = Vector3.MoveTowards(robot.around, new Vector3(robot.around.x > 0f ? 3.6f : -3.6f, -3f, 2f), 4f * dt);
        Vector3 place = center + robot.around + Vector3.Scale(wander, new Vector3(9f, 5f, 9f));
        Vector3 goal = Vector3.Lerp(place, robot.land, near) - at;
        goal.y = 0f;
        Vector3 wanted = Vector3.ClampMagnitude(goal * 0.9f, Mathf.Lerp(6f, 9f, near));

        // Inte in i varandra eller i Ratchet. Det väger tyngre än banan, så det går rakt på platsen
        Vector3 away = Vector3.zero;
        if (high > 6f)
        {
            away += Away(at, center);
            foreach (Robot other in crew)
            {
                if (other != robot && other.jumped && !other.landed) away += Away(at, other.body.position);
            }
        }

        float down = fallSpeed;
        if (falling)
        {
            down = fall != null ? fall.falldawnSpeed : fallSpeed;

            // I höjd med sin plats runt Ratchet, men de landar strax före honom
            float rush = Mathf.InverseLerp(90f, 60f, high);
            down += Mathf.Lerp(Mathf.Clamp((at.y - place.y) * 0.7f, -6f, 6f), 3.5f, rush);
        }

        bool brakes = high < BrakeHeight;
        if (brakes) down = Mathf.Lerp(Mathf.Min(slowSpeed, 3f), down, Mathf.Clamp01(high / BrakeHeight));

        Vector3 side = Vector3.Lerp(new Vector3(robot.velocity.x, 0f, robot.velocity.z), wanted, 1f - Mathf.Exp(-(high < 6f ? 5f : 1.8f) * dt));
        float drop = brakes ? -down : Mathf.MoveTowards(robot.velocity.y, -down, 15f * dt);
        robot.velocity = new Vector3(side.x, drop, side.z);
        at += (robot.velocity + away) * dt;

        FallEffectsFor(robot, brakes ? Mathf.Clamp01((BrakeHeight - high) / 3f) : 0f);
        if (brakes) Animate(robot, run: false, air: false, ground: false);

        // Lutar åt det håll han glider
        float yaw = Mathf.Atan2(transform.forward.x, transform.forward.z) * Mathf.Rad2Deg + wander.x * 50f * (1f - near);
        Vector3 lean = Quaternion.Euler(0f, -yaw, 0f) * side * (brakes ? Mathf.Clamp01(high / BrakeHeight) : 1f);
        robot.body.SetPositionAndRotation(at, Quaternion.Slerp(robot.body.rotation,
            Quaternion.Euler(Mathf.Clamp(lean.z * 2.5f, -18f, 18f), yaw, Mathf.Clamp(-lean.x * 4f, -28f, 28f)), 1f - Mathf.Exp(-4f * dt)));

        robot.last = at;
        if (at.y - robot.feet <= robot.land.y + 0.02f) Land(robot);
    }

    static Vector3 Away(Vector3 from, Vector3 other)
    {
        Vector3 off = from - other;
        if (Mathf.Abs(off.y) > 4f) return Vector3.zero;
        off.y = 0f;
        float close = Mathf.Clamp01(1f - off.magnitude / 3.2f);
        return (off.sqrMagnitude > 0.01f ? off.normalized : Vector3.right) * (close * 9f);
    }

    void FallEffectsFor(Robot robot, float power)
    {
        RangerFallEffects.Burn(robot.jets, power);
    }

    void Land(Robot robot)
    {
        robot.landed = true;
        FallEffectsFor(robot, 0f);
        Vector3 at = robot.body.position;
        at.y = robot.land.y + robot.feet;
        robot.body.SetPositionAndRotation(at, Quaternion.LookRotation(Flat(robot.body.forward)));
        foreach (Collider part in robot.solid) part.enabled = true;
        Animate(robot, run: false, air: false, ground: true);

        var spline = robot.point != null ? robot.point.GetComponent<SplineContainer>() : null;
        if (spline != null && robot.ranger != null) StartCoroutine(FollowSplineAfterLanding(robot.body.gameObject, spline, robot.ranger));
        else StartCoroutine(BackInMission(robot));
    }

    IEnumerator BackInMission(Robot robot)
    {
        yield return new WaitForSeconds(0.4f);
        if (robot.ranger == null) yield break;
        robot.ranger.IsFreefall = false;
        robot.ranger.RangersModeActive = true;
        robot.ranger.enabled = true;
    }

    IEnumerator FollowSplineAfterLanding(GameObject robot, SplineContainer spline, GalacticRangers ranger)
    {
        ranger.IsFreefall = false;
        yield return new WaitForSeconds(0.4f);
        if (ranger.HeadAnime != null) ranger.HeadAnime.SetBool("Run", true);
        if (ranger.FootAnime != null) ranger.FootAnime.SetBool("Run", true);

        CharacterController cc = robot.GetComponentInChildren<CharacterController>();
        Vector3 from = robot.transform.position - (Vector3) spline.EvaluatePosition(0f);
        const float runSpeedOnSpline = 0.1f;

        for (float at = 0f; at < 1f; at += Time.deltaTime * runSpeedOnSpline)
        {
            if (robot == null) yield break;

            // Från platsen där han landade och in på banan
            Vector3 position = (Vector3) spline.EvaluatePosition(at) + from * Mathf.Clamp01(1f - at * 6f);
            Vector3 way = Flat(spline.EvaluateTangent(at));
            robot.transform.rotation = Quaternion.Slerp(robot.transform.rotation, Quaternion.LookRotation(way), 1f - Mathf.Exp(-8f * Time.deltaTime));

            if (cc != null && cc.enabled)
            {
                Vector3 step = position - robot.transform.position;
                step.y = -9.81f * Time.deltaTime;
                cc.Move(step);
            }
            else robot.transform.position = position;
            yield return null;
        }

        if (ranger.HeadAnime != null) ranger.HeadAnime.SetBool("Run", false);
        if (ranger.FootAnime != null) ranger.FootAnime.SetBool("Run", false);
        ranger.RangersModeActive = true;
        ranger.enabled = true;
    }

    // ---------------------------------------------------------------- kameran

    void MakeEye()
    {
        var runner = new GameObject("Ship jump camera");
        hold = runner.AddComponent<RCCutscenePlayer>(); // döljer HUD:en tills han har landat
        hold.hidePlayer = false;
        hold.freezePlayer = false;
        hold.scripted = true;
        eye = RangerShipDeparture.MakeCamera(runner.transform, "Camera", 55f);
    }

    void LateUpdate()
    {
        if (eye == null) return;

        if (view == View.Inside)
        {
            leapView = InsideView(Time.deltaTime, false);
            eye.transform.SetPositionAndRotation(leapView.position, leapView.rotation);
            return;
        }

        // Efter honom i sidled med lite eftersläpning, så att han rör sig i bilden när man styr
        Vector3 at = player.transform.position;
        focus = Vector3.Lerp(focus, at, 1f - Mathf.Exp(-1.6f * Time.deltaTime));
        focus = at + new Vector3(Mathf.Clamp(focus.x - at.x, -3.2f, 3.2f), 0f, Mathf.Clamp(focus.z - at.z, -1.7f, 1.7f)); // alltid i bild
        Pose fallView = FallView();

        // Ut förbi rampen först och sedan ner efter honom
        float ahead = Mathf.SmoothStep(0f, 1f, (leapt - 0.35f) / 1.3f), below = Mathf.SmoothStep(0f, 1f, (leapt - 0.7f) / 1.7f);
        Vector3 from = Vector3.Lerp(leapView.position, fallView.position, ahead);
        from.y = Mathf.Lerp(leapView.position.y, fallView.position.y, below);
        Quaternion turn = Quaternion.Slerp(leapView.rotation, fallView.rotation, Mathf.SmoothStep(0f, 1f, (leapt - 0.3f) / 1.9f));

        if (view == View.Land)
        {
            Camera game = Camera.main;
            float back = Mathf.SmoothStep(0f, 1f, (Time.time - landedAt - 0.15f) / 0.9f);
            if (game == null || back >= 1f)
            {
                LetGo();
                return;
            }

            from = Vector3.Lerp(from, game.transform.position, back);
            turn = Quaternion.Slerp(turn, game.transform.rotation, back);
            eye.fieldOfView = Mathf.Lerp(55f, game.fieldOfView, back);
        }

        // Inte in i en klippa när den sänker sig bakom honom
        if (view == View.Land || at.y - middle.y < 60f) from = InFront(at + Vector3.up * 1.2f, from);
        eye.transform.SetPositionAndRotation(from, turn);
        if (effects != null)
        {
            float haze = Mathf.SmoothStep(0f, 1f, (leapt - 0.9f) / 0.9f) * (1f - Mathf.SmoothStep(0f, 1f, (leapt - 3.2f) / 3.2f));
            effects.Haze(eye.transform, Vector3.Distance(eye.transform.position, at) + 3.5f, direct ? 0f : haze, fallSpeed);
        }

        // Banans dimma är gjord för marken och döljer allt på den här höjden
        if (fog < 0f) fog = RenderSettings.fogDensity;
        float clear = Mathf.SmoothStep(0f, 1f, (leapt - 2f) / 3f) * (view == View.Land ? 1f - Mathf.Clamp01((Time.time - landedAt) / 0.9f) : 1f);
        RenderSettings.fogDensity = fog * Mathf.Lerp(1f, fogWhileFalling, clear);
    }

    /// <summary>Bakom Ratchet i skeppet. Den följer med ut mot luckan men stannar innan rampen slutar.</summary>
    Pose InsideView(float dt, bool first)
    {
        Vector3 ratchet = transform.InverseTransformPoint(player.transform.position);
        Vector3 start = transform.InverseTransformPoint(SpawnPoint != null ? SpawnPoint.position : player.transform.position);
        float z = Mathf.Min(ratchet.z - 5.2f, 17.5f);
        if (!first) z = Mathf.Lerp(transform.InverseTransformPoint(eye.transform.position).z, z, 1f - Mathf.Exp(-3.2f * dt));
        Vector3 floor = transform.InverseTransformPoint(OnFloor(SpawnPoint != null ? SpawnPoint.position : player.transform.position, 0f));
        return new Pose(transform.TransformPoint(new Vector3(start.x * 0.45f, floor.y + 2.7f, z)), Quaternion.LookRotation(Flat(transform.forward)) * Quaternion.Euler(9f, 0f, 0f));
    }

    /// <summary>Rakt uppifrån i fallet. Nära marken sänker den sig bakom honom.</summary>
    Pose FallView()
    {
        float high = Ground(player.transform.position, 200f, out float ground) ? player.transform.position.y - ground : 200f;
        float low = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 2f, high));
        Quaternion turn = Quaternion.Euler(Mathf.Lerp(82f, 16f, low), Mathf.Atan2(transform.forward.x, transform.forward.z) * Mathf.Rad2Deg, 0f);
        return new Pose(focus + Vector3.up * 1.2f - turn * Vector3.forward * Mathf.Lerp(6.3f, 6f, low), turn);
    }

    Vector3 InFront(Vector3 head, Vector3 from)
    {
        Vector3 way = from - head;
        float free = way.magnitude;
        foreach (RaycastHit hit in Physics.SphereCastAll(head, 0.25f, way.normalized, free, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance > 0f && Solid(hit)) free = Mathf.Min(free, hit.distance);
        }

        return head + way.normalized * Mathf.Max(1.5f, free);
    }

    /// <summary>Spelets egen kamera ska vara bakom Ratchet när den tar över.</summary>
    void ShowFromBehind()
    {
        if (playercontroller == null || playercontroller.cine == null || eye == null) return;
        Vector3 back = player.transform.position - Flat(transform.forward) * 5f + Vector3.up * 3f;
        playercontroller.cine.ForceCameraPosition(back, Quaternion.LookRotation(player.transform.position + Vector3.up - back));
    }

    void LetGo()
    {
        if (fall != null)
        {
            fall.steerFrom = null;
            fall.notGround = null;
            fall.enabled = true;
        }

        if (hold != null)
        {
            hold.scripted = false;
            hold.Tick();
        }

        if (fog >= 0f) RenderSettings.fogDensity = fog;
        fog = -1f;
        if (eye != null) Destroy(eye.transform.parent.gameObject);
        eye = null;
        hold = null;
    }

    // ---------------------------------------------------------------- hjälp

    /// <summary>Marken under en punkt, på vilket lager den än ligger.</summary>
    bool Ground(Vector3 from, float reach, out float height)
    {
        float nearest = float.MaxValue;
        height = 0f;
        foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, reach, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearest || !Solid(hit)) continue;
            nearest = hit.distance;
            height = hit.point.y;
        }

        return nearest < float.MaxValue;
    }

    /// <summary>Banan, alltså inte skeppet, Ratchet, robotar eller lösa saker.</summary>
    bool Solid(RaycastHit hit)
    {
        return !hit.transform.IsChildOf(transform) && !hit.transform.IsChildOf(player.transform) && hit.rigidbody == null && !(hit.collider is CharacterController);
    }

    static float Feet(CharacterController body)
    {
        return (body.height * 0.5f - body.center.y) * body.transform.lossyScale.y;
    }

    static Vector3 Flat(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
    }

    void Animate(bool run, bool grounded)
    {
        if (anime == null) return;
        anime.SetBool("Run", run);
        anime.SetBool("IsGrounded", grounded);
        anime.SetBool("ItsFalling", false);
        anime.SetBool("IsJumping", false);
    }

    void Play(string state, float blend)
    {
        if (anime != null && anime.HasState(0, Animator.StringToHash(state))) anime.CrossFadeInFixedTime(state, blend, 0);
    }

    static void Animate(Robot robot, bool run, bool air, bool ground)
    {
        if (robot.ranger == null) return;
        foreach (Animator part in new[] { robot.ranger.HeadAnime, robot.ranger.FootAnime })
        {
            if (part == null) continue;
            part.SetBool("Run", run);
            part.SetBool("FreeFall", air);
            part.SetBool("Ground", ground);
        }
    }
}
