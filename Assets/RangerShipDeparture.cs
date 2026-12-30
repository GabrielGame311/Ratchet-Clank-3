using System;
using System.Collections;
using System.Collections.Generic;
using RatchetImport;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;
using Random = UnityEngine.Random;

/// <summary>
/// Galactic Rangers-skeppets avfärd som i Ratchet & Clank 3: CONTINUE POINT, luckan stängs,
/// skeppet lyfter, vänder och flyger iväg, och sedan syns det ovanför molnen.
/// Triggerscene startar den när spelaren går ombord. Lägg skriptet på skeppet själv om du vill
/// ändra inställningarna, annars läggs det till av sig självt när spelet startar.
/// </summary>
public class RangerShipDeparture : MonoBehaviour
{
    [Header("Skeppet (hittas av sig självt)")]
    public Transform door;
    public Transform ramp;

    [Header("Continue point")]
    public bool showContinuePoint = true;
    public bool saveCheckpoint = true;

    [Header("Avfärden (valfritt)")]
    [Tooltip("Splinen som skeppet flyger iväg längs. Tom = vänd om och flyg rakt ut")]
    public SplineContainer takeOffSpline;
    [Tooltip("Kamerans plats under avfärden. Tom = snett framför luckan")]
    public Transform cameraPlace;

    [Header("Flygningen över molnen")]
    public bool flyOverClouds = true;
    [Tooltip("Svart = använd banans dimfärg")]
    public Color cloudColor = Color.black;

    [Header("Ljud (valfritt)")]
    public AudioClip engineSound;
    [Range(0f, 1f)] public float engineVolume = 0.8f;

    const float TakeoffLength = 7.5f;
    const float FlightLength = 5.4f;
    const float FadeLength = 0.4f;
    const float FieldOfView = 50f;
    const float GameScale = 0.7083f; // skeppets skala när det är lika stort som i spelet

    // Luckan och rampen i stängt läge, samma som i CloseDoor.anim
    static readonly Vector3 DoorClosed = new Vector3(0f, 1.1212423f, 14.295841f);
    static readonly Vector3 RampClosed = new Vector3(-0.05f, 1.6f, 14.22f);
    static readonly Quaternion ShutTurn = Quaternion.Euler(-90f, 0f, 0f);

    /// <summary>Där skeppet stod när spelaren gick ombord, så att det väntar där efter en omstart.</summary>
    static string waitingScene;
    static Vector3 waitingCheckpoint;
    static Pose waitingPose;

    static readonly Vector3 WalkFrom = new Vector3(-0.1f, -0.25f, 20.8f);
    static readonly Vector3 WalkTo = new Vector3(-0.1f, -4.67f, 27f);

    BoxCollider walkway;
    Material glow;
    Material clouds;
    Texture2D cloudTexture;
    readonly List<Transform> flames = new List<Transform>();
    readonly List<Mesh> meshes = new List<Mesh>();

    public bool Running { get; private set; }

    /// <summary>Skeppet har landat och luckan är öppen.</summary>
    public bool Ready => !Running && (OnSpline(out RangerShipSpline flight) ? flight.Boardable
        : !TryGetComponent(out Animator animator) || animator.runtimeAnimatorController == null
        || animator.GetCurrentAnimatorStateInfo(0).IsName("IdleShip"));

    bool OnSpline(out RangerShipSpline flight) => TryGetComponent(out flight) && flight.InUse;

    void Awake()
    {
        if (door == null) door = transform.Find("Object.003");
        if (ramp == null) ramp = transform.Find("Bridgefbx");

        // En jämn yta över kanten mellan luckan och rampen, annars fastnar spelaren där
        var path = new GameObject("Ramp walkway").transform;
        path.SetParent(transform, false);
        walkway = path.gameObject.AddComponent<BoxCollider>();
        walkway.center = Vector3.down * 0.05f;
        walkway.enabled = false;
        PlaceWalkway(WalkTo);
    }

    void PlaceWalkway(Vector3 end)
    {
        walkway.transform.localPosition = (WalkFrom + end) * 0.5f;
        walkway.transform.localRotation = Quaternion.LookRotation(end - WalkFrom);
        walkway.size = new Vector3(6f, 0.1f, (end - WalkFrom).magnitude);
    }

    void Update()
    {
        bool ready = Ready;
        if (ready && !walkway.enabled) PlaceWalkway(OnSpline(out RangerShipSpline flight) ? flight.RampEnd : WalkTo);
        walkway.enabled = ready;
    }

    void Start()
    {
        // Spelaren dog efter avfärden och är tillbaka vid sin continue point: då ska skeppet stå där igen
        if (!TempCheckpoint.HasCheckpoint || waitingScene != gameObject.scene.name) return;
        if ((TempCheckpoint.CheckpointPos - waitingCheckpoint).sqrMagnitude > 0.01f) return;

        if (OnSpline(out RangerShipSpline flight))
        {
            flight.StandAt(waitingPose);
            return;
        }

        transform.SetPositionAndRotation(waitingPose.position, waitingPose.rotation);
        if (TryGetComponent(out Animator animator)) animator.Play("IdleShip");
    }

    /// <summary>Spelar hela avfärden. done anropas i svart bild, precis innan bilden tonas in igen.</summary>
    public void Play(Action done)
    {
        if (Running) return;
        Running = true;

        // Körs på ett eget objekt, eftersom skeppet stängs av när det har flugit iväg
        var runner = new GameObject("Ranger ship departure").AddComponent<Runner>();
        runner.StartCoroutine(Sequence(runner, done));
    }

    sealed class Runner : MonoBehaviour
    {
        public float black;

        void OnGUI()
        {
            if (black <= 0f || Event.current.type != EventType.Repaint) return;
            GUI.depth = -1000;
            GUI.color = new Color(0f, 0f, 0f, black);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        }
    }

    IEnumerator Sequence(Runner runner, Action done)
    {
        // Spelaren döljs, står still och slipper HUD:en, precis som i de andra cutscenerna
        var hold = runner.gameObject.AddComponent<RCCutscenePlayer>();
        hold.keepInHud.Add("ContinuepointInfo");
        hold.scripted = true;

        if (TryGetComponent(out Animator animator)) animator.enabled = false;
        walkway.enabled = false;

        var rest = new Pose(transform.position, transform.rotation);
        float size = transform.lossyScale.x / GameScale;
        GameObject banner = ContinuePoint(rest, size);

        MakeFlames();
        Camera view = MakeCamera(runner.transform, "Departure camera", FieldOfView);
        AudioSource sound = PlayEngine(runner);

        // ---- Avfärden
        Vector3 forward = Flat(rest.rotation * Vector3.forward);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Bounds hull = Hull();
        Vector3 center = Quaternion.Inverse(rest.rotation) * (hull.center - rest.position);
        float front = 16f * transform.lossyScale.x;

        Vector3 eye = rest.position + forward * (front + 13f * size) + right * (2f * size);
        eye.y = rest.position.y + 2.8f * size;
        eye = cameraPlace != null ? cameraPlace.position : Unblocked(transform, rest.position + rest.rotation * center, eye);

        Pose doorOpen = door != null ? new Pose(door.localPosition, door.localRotation) : default;
        Pose rampOpen = ramp != null ? new Pose(ramp.localPosition, ramp.localRotation) : default;

        Vector3 look = Vector3.zero;
        float pathTurn = 0f;
        Vector3 travel = Vector3.zero;
        bool first = true;
        bool byPath = takeOffSpline != null;
        float pathLength = byPath ? takeOffSpline.CalculateLength() : 0f, flown = 0f;
        byPath &= pathLength > 1f;
        Vector3 pathStart = byPath ? (Vector3) takeOffSpline.EvaluatePosition(0f) : Vector3.zero;

        for (float t = 0f; t < TakeoffLength; t += Time.deltaTime)
        {
            float turned = Ease(1.3f, 4.8f, t);
            Quaternion yaw = Quaternion.AngleAxis(180f * turned, Vector3.up);
            float lift = 11f * Ease(0.9f, 2.6f, t);
            float bob = 0.12f * Mathf.Sin(t * 3.1f) * Ease(1f, 2f, t) * (1f - Ease(3.5f, 4.5f, t));
            travel += (yaw * forward + Vector3.up * 0.35f) * (10f * Ease(3.6f, 5f, t) * Time.deltaTime);

            float lean = -20f;
            if (byPath)
            {
                // Banan stiger själv, så skeppet lyfter bara så att det går fritt från plattformen
                flown += 14f * Ease(2.6f, 5f, t) * Time.deltaTime;
                float at = Mathf.Clamp01(flown / pathLength);
                Vector3 now = takeOffSpline.EvaluatePosition(at);
                Vector3 ahead = (Vector3) takeOffSpline.EvaluatePosition(Mathf.Clamp01(at + 8f / pathLength)) - now;
                float turn = ahead.sqrMagnitude > 1f ? Vector3.SignedAngle(forward, Flat(ahead), Vector3.up) : pathTurn;
                pathTurn = first ? turn : pathTurn + Mathf.DeltaAngle(pathTurn, turn) * (1f - Mathf.Exp(-3f * Time.deltaTime));
                yaw = Quaternion.AngleAxis(pathTurn * turned, Vector3.up);
                travel = (now - pathStart) / size;
                lift *= 0.4f;
                lean = -20f * Mathf.Clamp(pathTurn / 90f, -1f, 1f);
            }

            transform.SetPositionAndRotation(
                rest.position + (Vector3.up * (lift + bob) + travel) * size,
                yaw * rest.rotation * Quaternion.Euler(-14f * Ease(1.3f, 2.4f, t), 0f, lean * Mathf.Sin(Mathf.PI * turned)));
            MoveDoor(doorOpen, rampOpen, t);
            Burn(Ease(1.8f, 3.4f, t));

            Vector3 target = transform.position + transform.rotation * center;
            look = first ? target : Vector3.Lerp(look, target, 1f - Mathf.Exp(-5f * Time.deltaTime));
            first = false;
            view.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));

            if (banner != null && t > 3f) banner.SetActive(false);
            runner.black = Mathf.Clamp01((t - (TakeoffLength - FadeLength)) / FadeLength);
            yield return null;
        }

        runner.black = 1f;
        if (banner != null) banner.SetActive(false);

        // ---- Över molnen
        if (flyOverClouds)
        {
            yield return null;
            Transform sea = MakeClouds(runner.transform);

            // Långt ovanför banan, så att ingenting av den syns
            Vector3 place = rest.position + Vector3.up * 1500f;
            float heading = Quaternion.LookRotation(forward).eulerAngles.y;
            view.farClipPlane = 900f;
            hull = Hull();
            Vector3 middle = transform.InverseTransformPoint(hull.center);

            for (float t = 0f; t < FlightLength; t += Time.deltaTime)
            {
                Fly(view, place, heading, middle, size, t);
                sea.SetPositionAndRotation(place, Quaternion.Euler(0f, heading, 0f));
                DriftClouds(sea, t);
                Burn(1f - 0.45f * Ease(1.5f, 4.5f, t));

                runner.black = Mathf.Max(1f - t / FadeLength, (t - (FlightLength - FadeLength)) / FadeLength);
                runner.black = Mathf.Clamp01(runner.black);
                yield return null;
            }

            runner.black = 1f;
            Destroy(sea.gameObject);
        }

        // ---- Lämna över till spelet
        Destroy(view.gameObject);
        foreach (Transform flame in flames) Destroy(flame.gameObject);
        flames.Clear();
        gameObject.SetActive(false);

        hold.scripted = false;
        hold.Tick(); // släpper spelaren innan nästa skript tar över honom
        Running = false;
        done?.Invoke();

        yield return null;
        for (float t = 0f; t < 0.6f; t += Time.deltaTime)
        {
            runner.black = 1f - t / 0.6f;
            if (sound != null) sound.volume = engineVolume * runner.black;
            yield return null;
        }

        Destroy(runner.gameObject);
    }

    void OnDestroy()
    {
        Destroy(glow);
        Destroy(clouds);
        Destroy(cloudTexture);
        foreach (Mesh mesh in meshes) Destroy(mesh);
    }

    // ---------------------------------------------------------------- continue point

    GameObject ContinuePoint(Pose rest, float size)
    {
        if (saveCheckpoint)
        {
            // På marken framför rampen, utanför skeppets egen trigger
            Vector3 forward = Flat(rest.rotation * Vector3.forward);
            for (float ahead = 21f; ahead <= 33f; ahead += 2f)
            {
                Vector3 above = rest.position + forward * (ahead * size) + Vector3.up * (3f * size);
                if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 12f * size, ~0, QueryTriggerInteraction.Ignore)
                    || hit.normal.y < 0.7f || hit.transform.IsChildOf(transform))
                    continue;

                waitingScene = gameObject.scene.name;
                waitingCheckpoint = hit.point + Vector3.up * 0.1f;
                waitingPose = rest;
                TempCheckpoint.SetCheckpoint(waitingCheckpoint, Quaternion.LookRotation(-forward));
                break;
            }
        }

        if (!showContinuePoint || LoadMapName.Instance == null || LoadMapName.Instance.ContinuePoint_ == null) return null;
        LoadMapName.Instance.ContinuePoint_.SetActive(true);
        return LoadMapName.Instance.ContinuePoint_;
    }

    // ---------------------------------------------------------------- skeppet

    /// <summary>Först dras rampen in, sedan fälls luckan upp med rampen på insidan.</summary>
    void MoveDoor(Pose doorOpen, Pose rampOpen, float t)
    {
        if (door == null) return;

        float shut = Ease(0.75f, 1.5f, t);
        door.localPosition = Vector3.Lerp(doorOpen.position, DoorClosed, shut);
        door.localRotation = Quaternion.Slerp(doorOpen.rotation, ShutTurn, shut);
        if (ramp == null) return;

        Quaternion swing = door.localRotation * Quaternion.Inverse(ShutTurn);
        Vector3 folded = door.localPosition + swing * (RampClosed - DoorClosed);
        ramp.localPosition = Vector3.Lerp(rampOpen.position, folded, Ease(0f, 0.75f, t));
        ramp.localRotation = Quaternion.Slerp(rampOpen.rotation, swing * ShutTurn, Ease(0f, 0.75f, t));
    }

    Bounds Hull()
    {
        var bounds = new Bounds(transform.position, Vector3.zero);
        bool any = false;
        foreach (MeshRenderer part in GetComponentsInChildren<MeshRenderer>())
        {
            if (part.transform.parent != transform || part.transform == ramp || flames.Contains(part.transform)) continue;
            if (any) bounds.Encapsulate(part.bounds);
            else bounds = part.bounds;
            any = true;
        }
        return bounds;
    }

    static readonly Vector4[] Engines = // läge och radie på skeppet
    {
        new Vector4(-2.75f, 4.5f, -25.2f, 1.9f), new Vector4(2.75f, 4.5f, -25.2f, 1.9f),
        new Vector4(-6.2f, 2.35f, -21f, 0.6f), new Vector4(6.2f, 2.35f, -21f, 0.6f)
    };

    /// <summary>Tänder motorerna under flygningen till landningsplatsen. 0 = släckta.</summary>
    public void Flames(float power)
    {
        if (Running) return;
        if (power > 0.01f) MakeFlames();
        Burn(power);
    }

    void MakeFlames()
    {
        if (flames.Count > 0) return;
        if (glow == null)
        {
            glow = new Material(Resources.Load<Shader>("RangerShipGlow"));
            clouds = new Material(glow);
            clouds.SetFloat("_Soft", 0f);
            clouds.SetFloat("_DstBlend", (float) UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        }

        foreach (Vector4 engine in Engines)
        {
            var flame = new GameObject("Engine flame").transform;
            flame.SetParent(transform, false);
            flame.localPosition = engine;
            flame.gameObject.layer = gameObject.layer;
            flame.gameObject.AddComponent<MeshFilter>().sharedMesh = FlameMesh(engine.w);
            var part = flame.gameObject.AddComponent<MeshRenderer>();
            part.sharedMaterial = glow;
            part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            flames.Add(flame);
        }

        Burn(0f);
    }

    /// <summary>Koner i varandra: vit kärna, blå utanför, genomskinliga mot spetsen.</summary>
    Mesh FlameMesh(float radius)
    {
        const int Sides = 24, Rings = 10;
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();

        for (int layer = 0; layer < 3; layer++)
        {
            float wide = radius * (1f - 0.27f * layer);
            float length = radius * (9f - 1.5f * layer);
            Color color = layer == 0 ? new Color(0.1f, 0.35f, 1f, 0.35f) : layer == 1 ? new Color(0.35f, 0.75f, 1f, 0.5f) : new Color(0.9f, 0.97f, 1f, 0.75f);
            int start = points.Count;

            for (int ring = 0; ring <= Rings; ring++)
            {
                float k = ring / (float) Rings;
                float r = wide * (1f - 0.55f * k * k);
                color.a = (layer == 0 ? 0.6f : layer == 1 ? 0.75f : 0.9f) * Mathf.Pow(1f - k, 1.5f);
                for (int side = 0; side < Sides; side++)
                {
                    float angle = side * Mathf.PI * 2f / Sides;
                    points.Add(new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, -length * k));
                    normals.Add(new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
                    colors.Add(color);
                    if (ring == Rings) continue;

                    int a = start + ring * Sides + side, b = start + ring * Sides + (side + 1) % Sides;
                    indices.AddRange(new[] { a, b, a + Sides, b, b + Sides, a + Sides });
                }
            }

            // Glöden i själva munstycket
            int middle = points.Count;
            points.Add(Vector3.zero);
            normals.Add(Vector3.back);
            colors.Add(new Color(0.8f, 0.95f, 1f, 0.8f));
            for (int side = 0; side < Sides; side++)
                indices.AddRange(new[] { middle, start + side, start + (side + 1) % Sides });
        }

        Mesh mesh = Keep(points, colors, null, indices);
        mesh.SetNormals(normals);
        return mesh;
    }

    void Burn(float power)
    {
        foreach (Transform flame in flames)
        {
            flame.gameObject.SetActive(power > 0.01f);
            float flicker = Random.Range(0.88f, 1.08f);
            flame.localScale = new Vector3(0.9f + 0.1f * power, 0.9f + 0.1f * power, Mathf.Max(0.02f, power * flicker));
        }
    }

    // ---------------------------------------------------------------- kameran

    public static Camera MakeCamera(Transform parent, string called, float fieldOfView)
    {
        var view = new GameObject(called).AddComponent<Camera>();
        view.transform.SetParent(parent, false);

        Camera game = Camera.main;
        if (game != null)
        {
            view.CopyFrom(game);
            view.GetUniversalAdditionalCameraData().renderPostProcessing = game.GetUniversalAdditionalCameraData().renderPostProcessing;
        }

        view.targetTexture = null;
        view.rect = new Rect(0f, 0f, 1f, 1f);
        view.orthographic = false;
        view.depth = 100f; // över spelets egna kameror
        view.nearClipPlane = 0.1f;
        view.farClipPlane = 6000f;
        view.fieldOfView = fieldOfView;
        return view;
    }

    /// <summary>Flyttar kameran närmare skeppet om en klippa står i vägen.</summary>
    public static Vector3 Unblocked(Transform ship, Vector3 from, Vector3 to)
    {
        Vector3 line = to - from;
        float free = line.magnitude;
        foreach (RaycastHit hit in Physics.RaycastAll(from, line.normalized, free, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!hit.transform.IsChildOf(ship) && !hit.collider.CompareTag("Player"))
                free = Mathf.Min(free, Mathf.Max(hit.distance - 0.6f, 0f));
        }

        Vector3 point = from + line.normalized * free;
        if (Physics.Raycast(point + Vector3.up * 3f, Vector3.down, out RaycastHit ground, 4f, ~0, QueryTriggerInteraction.Ignore)
            && !ground.transform.IsChildOf(ship))
            point.y = Mathf.Max(point.y, ground.point.y + 1f);
        return point;
    }

    // Avläst ur inspelningen av spelet, en gång i sekunden
    static readonly float[] ScreenX = { 0.42f, 0.44f, 0.47f, 0.50f, 0.52f, 0.54f };
    static readonly float[] ScreenY = { 0.47f, 0.44f, 0.43f, 0.44f, 0.45f, 0.45f };
    static readonly float[] Horizon = { 0.42f, 0.44f, 0.54f, 0.69f, 0.77f, 0.81f };
    static readonly float[] Distance = { 68f, 58f, 50f, 45f, 42f, 39f };
    static readonly float[] NoseIn = { 13f, 19f, 27f, 35f, 42f, 46f };
    static readonly float[] NoseUp = { 1f, 11f, 17f, 20f, 21f, 21f };
    static readonly float[] Pan = { 0f, -9f, -21f, -32f, -40f, -44f };

    void Fly(Camera view, Vector3 place, float heading, Vector3 middle, float size, float t)
    {
        float half = Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad);
        float pan = heading + 90f + At(Pan, t);
        float tilt = Mathf.Atan((At(Horizon, t) - 0.5f) * 2f * half) * Mathf.Rad2Deg;
        view.transform.SetPositionAndRotation(place, Quaternion.Euler(-tilt, pan, 0f));

        // Lika brett utsnitt som i 16:9 oavsett skärm
        Vector3 ray = new Vector3((At(ScreenX, t) - 0.5f) * 2f * half * (16f / 9f), (0.5f - At(ScreenY, t)) * 2f * half, 1f);
        Vector3 at = place + view.transform.rotation * ray.normalized * (At(Distance, t) * size);

        // Nosen åt vänster i bild, mer och mer mot kameran
        Quaternion turn = Quaternion.Euler(-At(NoseUp, t), pan - 90f - At(NoseIn, t), -4f * Ease(0.5f, 3f, t));
        transform.rotation = turn;
        transform.position = at - turn * Vector3.Scale(middle, transform.lossyScale);
    }

    static float At(float[] keys, float t)
    {
        // Mjuk kurva genom punkterna
        int i = Mathf.Clamp((int) t, 0, keys.Length - 2);
        float k = Mathf.Clamp01(t - i);
        float a = keys[Mathf.Max(i - 1, 0)], b = keys[i], c = keys[i + 1], d = keys[Mathf.Min(i + 2, keys.Length - 1)];
        return b + 0.5f * k * (c - a + k * (2f * a - 5f * b + 4f * c - d + k * (3f * (b - c) + d - a)));
    }

    // ---------------------------------------------------------------- molnen

    const int CloudCount = 150;
    const float CloudSpan = 700f;

    Transform MakeClouds(Transform parent)
    {
        Color color = cloudColor.maxColorComponent > 0f ? cloudColor
            : RenderSettings.fog ? RenderSettings.fogColor : new Color(0.75f, 0.76f, 0.78f);
        if (cloudTexture == null) cloudTexture = CloudTexture();
        clouds.mainTexture = cloudTexture;

        var sea = new GameObject("Clouds").transform;
        sea.SetParent(parent, false);
        Random.State before = Random.state;
        Random.InitState(3);

        for (int i = 0; i < CloudCount; i++)
        {
            // Bakifrån och fram, så att de närmaste ritas sist
            float far = Mathf.Lerp(420f, 38f, Mathf.Sqrt(i / (CloudCount - 1f)));
            var cloud = new GameObject("Cloud").transform;
            cloud.SetParent(sea, false);
            cloud.localPosition = new Vector3(far, 0f, Random.Range(-0.5f, 0.5f) * CloudSpan);

            float wide = Mathf.Lerp(55f, 190f, far / 420f) * Random.Range(0.8f, 1.3f);
            float tall = wide * Random.Range(0.26f, 0.42f);
            float top = -far * Random.Range(0.03f, 0.10f) - 1f;
            Color shade = Color.Lerp(color * new Color(0.93f, 0.88f, 0.80f), color * 1.25f, Random.value);
            shade.a = Random.Range(0.5f, 0.85f);

            cloud.gameObject.AddComponent<MeshFilter>().sharedMesh = CloudMesh(wide, tall, top, shade, Random.value < 0.5f);
            var part = cloud.gameObject.AddComponent<MeshRenderer>();
            part.sharedMaterial = clouds;
            part.sortingOrder = -CloudCount + i; // bakom motorelden
            part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        Random.state = before;
        return sea;
    }

    void DriftClouds(Transform sea, float t)
    {
        for (int i = 0; i < sea.childCount; i++)
        {
            Transform cloud = sea.GetChild(i);
            Vector3 at = cloud.localPosition;
            at.z = Mathf.Repeat(at.z - 9f * Time.deltaTime + CloudSpan * 0.5f, CloudSpan) - CloudSpan * 0.5f;
            cloud.localPosition = at;
        }
    }

    /// <summary>Ett stående moln med ett tätt täcke under, ner under bildens kant.</summary>
    Mesh CloudMesh(float wide, float tall, float top, Color color, bool flip)
    {
        float u0 = flip ? 1f : 0f, u1 = 1f - u0;
        Color low = color * 0.92f;
        low.a = color.a;
        var points = new List<Vector3>
        {
            new Vector3(0f, top, -wide * 0.5f), new Vector3(0f, top, wide * 0.5f),
            new Vector3(0f, top - tall, -wide * 0.5f), new Vector3(0f, top - tall, wide * 0.5f)
        };
        return Keep(points, new List<Color> { color, color, low, low },
            new List<Vector2> { new Vector2(u0, 1f), new Vector2(u1, 1f), new Vector2(u0, 0f), new Vector2(u1, 0f) },
            new List<int> { 0, 1, 2, 1, 3, 2 });
    }

    internal static Texture2D CloudTexture()
    {
        const int Size = 256;
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color[Size * Size];

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float u = x / (Size - 1f), v = y / (Size - 1f);
                float noise = 0f, strength = 0.5f, scale = 3.5f;
                for (int octave = 0; octave < 5; octave++)
                {
                    noise += Mathf.PerlinNoise(u * scale * 2f + octave * 17.3f, v * scale + octave * 9.1f) * strength;
                    strength *= 0.5f;
                    scale *= 2.1f;
                }

                float dx = (u - 0.5f) * 2f, dy = (v - 0.5f) * 2f;
                float edge = 1f - Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((edge + (noise - 0.5f) * 1.3f) * 1.5f)) * Mathf.Clamp01(edge * 6f);
                float light = Mathf.Lerp(0.74f, 1.2f, Mathf.Clamp01((noise - 0.3f) * 2.6f)) * Mathf.Lerp(0.92f, 1.06f, v);
                pixels[y * Size + x] = new Color(light, light, light, alpha);
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    // ---------------------------------------------------------------- hjälp

    AudioSource PlayEngine(Runner runner)
    {
        if (engineSound == null) return null;
        var source = runner.gameObject.AddComponent<AudioSource>();
        source.clip = engineSound;
        source.loop = true;
        source.volume = engineVolume;
        source.Play();
        return source;
    }

    Mesh Keep(List<Vector3> points, List<Color> colors, List<Vector2> uvs, List<int> indices)
    {
        var mesh = new Mesh { name = "Ranger ship effect" };
        mesh.SetVertices(points);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs ?? new List<Vector2>(new Vector2[points.Count]));
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        meshes.Add(mesh);
        return mesh;
    }

    static Vector3 Flat(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
    }

    static float Ease(float from, float to, float t)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));
    }
}
