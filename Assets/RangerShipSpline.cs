using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Splines;
using UnityEngine.Timeline;

/// <summary>Sätts på skript som tar över bilden när skeppet är framme, till exempel hoppet i ShipFreefall.</summary>
public interface IAfterRangerShip { }

/// <summary>
/// Låter Galactic Rangers-skeppet flyga längs en spline och öppna luckan, stänga den eller låta den
/// vara när det är framme. SHipTrigger startar flygningen när spelaren går igenom den. Andra skript
/// och UnityEvents kan anropa Fly().
/// </summary>
public class RangerShipSpline : MonoBehaviour
{
    public enum DoorChoice
    {
        [InspectorName("Öppna luckan")] Open,
        [InspectorName("Stäng luckan")] Close,
        [InspectorName("Gör ingenting")] Nothing
    }

    [Header("Banan")]
    [Tooltip("Splinen som skeppet flyger längs, från första punkten till den sista")]
    public SplineContainer spline;
    [Tooltip("Flyg direkt när spelet startar, utan trigger")]
    public bool flyOnStart;

    [Header("Luckan")]
    [Tooltip("Vad som händer när skeppet är framme")]
    public DoorChoice whenArrived = DoorChoice.Open;
    [Tooltip("Stäng luckan innan skeppet flyger iväg")]
    public bool closeBeforeFlight = true;
    [Tooltip("Hur många sekunder innan skeppet har landat som luckan börjar öppnas. 0 = först när det står still")]
    [Min(0f)] public float openBeforeLanding = 1.2f;
    public float doorTime = 1.5f;

    [Header("Flygningen")]
    [Tooltip("Meter per sekund")]
    public float speed = 14f;
    [Tooltip("Sekunder för att komma upp i fart")]
    public float speedUpTime = 2.5f;
    [Tooltip("Sekunder för att bromsa in och vända rätt")]
    public float brakeTime = 5f;
    public float turnSpeed = 2.5f;
    [Tooltip("Hur mycket skeppet lutar i kurvorna")]
    public float banking = 15f;

    [Header("Landningen")]
    [Tooltip("Hur många grader skeppet vänder sig när det landar, räknat från banans riktning. Den gula pilen visar åt vilket håll luckan hamnar")]
    [Range(-180f, 180f)] public float landingTurn;
    [Tooltip("Justera höjden och rampens lutning vid landningen så att rampen når marken")]
    public bool rampToGround = true;
    [Tooltip("Stå precis där banan slutar. Då används inte höjdjusteringen ovanför och nedanför, men rampen lutar ändå ner till marken")]
    public bool stopAtSplineEnd;
    [Tooltip("Hur många meter lägre skeppet ska stå när det har landat. Minus = högre")]
    [Range(-0.5f, 2f)] public float lowerShip = 0.5f;
    [Tooltip("Skeppet stannar så här många meter ovanför landningsplatsen och sänker sig sedan rakt ner. 0 = ingen nedsänkning")]
    [Min(0f)] public float sinkHeight = 2.5f;
    [Tooltip("Sekunder som nedsänkningen tar")]
    [Min(0.1f)] public float sinkTime = 2.5f;

    [Header("När skeppet är framme")]
    [Tooltip("Startar On Arrived ett annat skepp eller hoppet ur skeppet tonas bilden till svart och nästa del tar vid direkt. "
        + "Skeppet sänker sig då inte och luckan förblir stängd. Av = landa som vanligt först")]
    public bool goOnDirectly = true;
    public UnityEvent onArrived;

    // Luckan och rampen i öppet läge, samma som i OpenDoor.anim
    public static readonly Pose DoorOpen = new Pose(new Vector3(0f, 0.48140955f, 15.104894f), Quaternion.Euler(15f, 0f, 0f));
    public static readonly Pose RampOpen = new Pose(new Vector3(-0.1287696f, -0.35f, 20.5f), Quaternion.Euler(35f, -0.883f, 0f));
    static readonly Vector3 RampTip = new Vector3(-0.1f, -4.67f, 27f);

    // Rampen som den ska ligga vid just den här landningen
    Pose rampOpen = RampOpen;

    Transform door;
    Transform ramp;
    Spline route;
    float length;

    public bool Flying { get; private set; }
    public bool Arrived { get; private set; }

    /// <summary>Sekunder kvar tills skeppet står still.</summary>
    public float TimeLeft { get; private set; }

    /// <summary>Splinen styr skeppet, inte animationerna i Animator.</summary>
    public bool InUse => enabled && spline != null;

    /// <summary>Framme med luckan öppen, så att det går att gå ombord.</summary>
    public bool Boardable => Arrived && door != null && !moving && Quaternion.Angle(door.localRotation, DoorOpen.rotation) < 5f;

    bool moving;

    void Awake()
    {
        door = transform.Find("Object.003");
        ramp = transform.Find("Bridgefbx");
    }

    void Start()
    {
        if (flyOnStart) Fly();
    }

    /// <summary>Startar flygningen. Gör ingenting om skeppet redan flyger eller är framme.</summary>
    public void Fly()
    {
        if (!InUse || Flying || Arrived || !isActiveAndEnabled) return;
        if (!FindRoute())
        {
            Debug.LogWarning("Splinen " + spline.name + " har ingen bana att flyga.", spline);
            return;
        }

        StopAnimator();
        StartCoroutine(Flight());
    }

    /// <summary>Ställer skeppet där det landade, med luckan öppen. Används när spelaren har dött och banan startar om.</summary>
    public void StandAt(Pose landed)
    {
        StopAllCoroutines();
        StopAnimator();
        transform.SetPositionAndRotation(landed.position, landed.rotation);
        rampOpen = RampFor(landed);
        SetDoor(door, ramp, DoorOpen, rampOpen, 0f);
        Flying = moving = false;
        Arrived = true;
    }

    // Animatorn skriver annars över luckan och platsen varje bildruta
    void StopAnimator()
    {
        if (TryGetComponent(out Animator animator)) animator.enabled = false;
        if (TryGetComponent(out Rigidbody body)) body.isKinematic = true;
    }

    IEnumerator Flight()
    {
        Flying = true;
        TryGetComponent(out RangerShipDeparture engines);
        if (closeBeforeFlight) StartCoroutine(MoveDoor(false));

        Pose from = new Pose(transform.position, transform.rotation);
        Pose landing = Landing();
        rampOpen = RampFor(landing);
        Next next = goOnDirectly ? WhatsNext() : Next.Nothing;
        float sink = sinkHeight > 0.01f && next == Next.Nothing ? sinkTime : 0f;
        bool opening = false;
        Vector3 toStart = from.position - Point(0f);
        Vector3 toLanding = landing.position - Point(length);

        // Står skeppet en bit från banans början glider det in på banan i stället för att hoppa dit
        float joinLength = Mathf.Min(length * 0.5f, Mathf.Max(10f, toStart.magnitude * 1.5f));

        // Korta banor flygs långsammare, så att både start och inbromsning får plats
        // Ska ett annat skepp ta vid behöver det här inte bromsa in
        float up = Mathf.Max(0.1f, speedUpTime), down = next == Next.Ship ? 0.1f : Mathf.Max(0.1f, brakeTime);
        float top = Mathf.Min(Mathf.Max(0.1f, speed), length / ((up + down) * 0.5f));
        float cruise = (length - top * (up + down) * 0.5f) / top;
        float total = up + cruise + down;

        float yaw = from.rotation.eulerAngles.y, climb = 0f, bank = 0f;

        for (float t = 0f; t < total; t += Time.deltaTime)
        {
            float at = t < up ? top * up * Ramp(t / up)
                : t < up + cruise ? top * (up * 0.5f + t - up)
                : length - top * down * Ramp((total - t) / down);

            Vector3 position = Point(at)
                + toStart * (1f - Mathf.SmoothStep(0f, 1f, at / joinLength))
                + toLanding * Mathf.SmoothStep(0f, 1f, 1f - (length - at) / Mathf.Max(1f, top * down * 0.5f));

            Vector3 way = Direction(at);
            float follow = 1f - Mathf.Exp(-turnSpeed * Time.deltaTime);
            float before = yaw;
            yaw = Mathf.LerpAngle(yaw, Yaw(way), follow);
            climb = Mathf.Lerp(climb, Mathf.Clamp(-Mathf.Asin(way.y) * Mathf.Rad2Deg, -20f, 20f), follow);
            float turning = Time.deltaTime > 0f ? Mathf.DeltaAngle(before, yaw) / Time.deltaTime : 0f;
            bank = Mathf.Lerp(bank, Mathf.Clamp(-turning / 30f, -1f, 1f) * banking, follow);

            // Under inbromsningen rätar skeppet upp sig och vänder luckan åt rätt håll
            float land = Mathf.SmoothStep(0f, 1f, (t - up - cruise) / down);
            float end = Yaw(Direction(length));
            if (sink > 0f) position += Vector3.up * (sinkHeight * land);
            Quaternion rotation = Quaternion.Euler(climb * (1f - land), Mathf.LerpAngle(yaw, end, land) + landingTurn * land, bank * (1f - land));

            transform.SetPositionAndRotation(position, Quaternion.Slerp(from.rotation, rotation, Mathf.SmoothStep(0f, 1f, t / up)));
            TimeLeft = total + sink - t;
            if (engines != null) engines.Flames(Mathf.SmoothStep(0f, 1f, t / Mathf.Max(0.3f, up)) * (1f - land));
            if (next == Next.Nothing) OpenInTime(TimeLeft, ref opening);
            else if (TimeLeft < FadeTime + 0.1f) RangerShipFade.Black = (FadeTime + 0.1f - TimeLeft) / FadeTime;
            yield return null;
        }

        if (next != Next.Nothing)
        {
            GoOn(next, engines);
            yield break;
        }

        // Rakt ner den sista biten
        for (float t = 0f; t < sink; t += Time.deltaTime)
        {
            transform.SetPositionAndRotation(landing.position + Vector3.up * (sinkHeight * (1f - Mathf.SmoothStep(0f, 1f, t / sink))), landing.rotation);
            TimeLeft = sink - t;
            OpenInTime(TimeLeft, ref opening);
            yield return null;
        }

        TimeLeft = 0f;
        if (engines != null) engines.Flames(0f);
        transform.SetPositionAndRotation(landing.position, landing.rotation);
        while (moving) yield return null;

        if (whenArrived == DoorChoice.Close || whenArrived == DoorChoice.Open && !opening) yield return MoveDoor(whenArrived == DoorChoice.Open);

        Flying = false;
        Arrived = true;
        onArrived?.Invoke();
    }

    // ---------------------------------------------------------------- nästa del

    const float FadeTime = 0.5f;

    enum Next { Nothing, Ship, Jump }

    /// <summary>Vad On Arrived startar.</summary>
    Next WhatsNext()
    {
        for (int i = 0; onArrived != null && i < onArrived.GetPersistentEventCount(); i++)
        {
            Object target = onArrived.GetPersistentTarget(i);
            if (target is RangerShipSpline other && other != this && onArrived.GetPersistentMethodName(i) == nameof(Fly)) return Next.Ship;
            if (target is GameObject go && !go.activeInHierarchy && go.GetComponentInChildren<IAfterRangerShip>(true) != null) return Next.Jump;
        }

        return Next.Nothing;
    }

    /// <summary>I svart bild: allt som hör till den här flygningen släpps, och nästa del börjar.</summary>
    void GoOn(Next next, RangerShipDeparture engines)
    {
        RangerShipFade.Black = 1f;
        TimeLeft = 0f;
        Flying = false;
        Arrived = true;
        if (engines != null) engines.Flames(0f);
        if (TryGetComponent(out RangerShipCamera view)) view.Leave();

        StopTimelines();
        onArrived.Invoke();
        RangerShipFade.Clear(FadeTime);
        if (next == Next.Jump) gameObject.SetActive(false); // han hoppar ur skeppet som tar vid
    }

    /// <summary>
    /// En Timeline som har slagit på skeppet slår på det igen varje bildruta och håller kvar spelaren
    /// tills den är slut, också långt efter att skeppet är framme.
    /// </summary>
    void StopTimelines()
    {
        foreach (PlayableDirector director in FindObjectsByType<PlayableDirector>(FindObjectsSortMode.None))
        {
            if (!director.playableGraph.IsValid() || !(director.playableAsset is TimelineAsset timeline)) continue;
            foreach (TrackAsset track in timeline.GetOutputTracks())
            {
                if (!(track is ActivationTrack) || !(director.GetGenericBinding(track) is GameObject shown) || shown == null
                    || !transform.IsChildOf(shown.transform))
                    continue;

                director.Stop();
                break;
            }
        }
    }

    /// <summary>Börjar öppna luckan strax innan skeppet har landat.</summary>
    void OpenInTime(float left, ref bool opening)
    {
        if (opening || moving || whenArrived != DoorChoice.Open || left > openBeforeLanding) return;
        opening = true;
        StartCoroutine(MoveDoor(true));
    }

    /// <summary>Sträckan när farten växer mjukt från noll till ett, som andel av full fart hela tiden.</summary>
    static float Ramp(float u)
    {
        u = Mathf.Clamp01(u);
        return u * u * u - 0.5f * u * u * u * u;
    }

    // ---------------------------------------------------------------- banan

    bool FindRoute()
    {
        // En SplineContainer kan ha flera banor. Flyg den längsta
        route = null;
        length = 0f;
        if (spline == null) return false;

        foreach (Spline one in spline.Splines)
        {
            float meters = one.Count < 2 ? 0f : SplineUtility.CalculateLength(one, (Unity.Mathematics.float4x4) spline.transform.localToWorldMatrix);
            if (meters <= length) continue;
            route = one;
            length = meters;
        }

        return length > 0.5f;
    }

    Vector3 Point(float meters)
    {
        return spline.transform.TransformPoint((Vector3) SplineUtility.EvaluatePosition(route, Mathf.Clamp01(meters / length)));
    }

    /// <summary>Riktningen över några meter, så att raka splines med hörn också flygs mjukt.</summary>
    Vector3 Direction(float meters)
    {
        float reach = Mathf.Min(3f, length * 0.25f);
        meters = Mathf.Clamp(meters, reach, length - reach);
        Vector3 way = Point(meters + reach) - Point(meters - reach);
        return way.sqrMagnitude > 0.0001f ? way.normalized : transform.forward;
    }

    static float Yaw(Vector3 way)
    {
        return Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
    }

    /// <summary>Var och hur skeppet står när det är framme.</summary>
    Pose Landing()
    {
        var landing = new Pose(Point(length), Quaternion.Euler(0f, Yaw(Direction(length)) + landingTurn, 0f));
        if (stopAtSplineEnd) return landing;
        if (rampToGround && whenArrived == DoorChoice.Open && Ground(landing, out float ground))
            landing.position.y += ground - TipOf(landing).y;

        landing.position.y -= lowerShip;
        return landing;
    }

    /// <summary>Var skeppet kommer att stå. Falskt om det inte har någon bana.</summary>
    public bool FindLanding(out Pose landing)
    {
        bool found = FindRoute();
        landing = found ? Landing() : default;
        return found;
    }

    Vector3 TipOf(Pose landed)
    {
        return landed.position + landed.rotation * Vector3.Scale(RampTip, transform.lossyScale);
    }

    /// <summary>Marken där rampen slutar.</summary>
    bool Ground(Pose landed, out float height)
    {
        Vector3 tip = TipOf(landed);
        float nearest = float.MaxValue;
        height = 0f;
        foreach (RaycastHit hit in Physics.RaycastAll(tip + Vector3.up * 5f, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearest || hit.normal.y < 0.6f || hit.transform.IsChildOf(transform) || hit.transform.CompareTag("Player")) continue;
            nearest = hit.distance;
            height = hit.point.y;
        }

        return nearest < float.MaxValue;
    }

    /// <summary>Står skeppet lägre eller högre lutar rampen mindre eller mer, så att den ändå slutar vid marken.</summary>
    Pose RampFor(Pose landed)
    {
        if (!rampToGround || !Ground(landed, out float ground)) return RampOpen;

        Vector3 reach = RampTip - RampOpen.position;
        float size = Mathf.Max(0.01f, transform.lossyScale.y);
        float drop = -reach.y + (ground - TipOf(landed).y) / -size;
        float along = new Vector2(reach.y, reach.z).magnitude;
        float change = (Mathf.Asin(Mathf.Clamp(drop / along, -1f, 1f)) - Mathf.Asin(-reach.y / along)) * Mathf.Rad2Deg;
        return new Pose(RampOpen.position, Quaternion.Euler(Mathf.Clamp(35f + change, 0f, 45f), -0.883f, 0f));
    }

    /// <summary>Där rampen slutar just nu, räknat från skeppet.</summary>
    public Vector3 RampEnd => rampOpen.position + rampOpen.rotation * (Quaternion.Inverse(RampOpen.rotation) * (RampTip - RampOpen.position));

    // ---------------------------------------------------------------- luckan

    IEnumerator MoveDoor(bool open)
    {
        if (door == null) yield break;
        moving = true;

        // Stänger från det läge luckan har nu, och öppnar till läget i OpenDoor.anim
        Pose doorFrom = open ? DoorOpen : new Pose(door.localPosition, door.localRotation);
        Pose rampFrom = open || ramp == null ? rampOpen : new Pose(ramp.localPosition, ramp.localRotation);

        for (float t = 0f; t < doorTime; t += Time.deltaTime)
        {
            float shut = t / doorTime;
            SetDoor(door, ramp, doorFrom, rampFrom, open ? 1f - shut : shut);
            yield return null;
        }

        SetDoor(door, ramp, doorFrom, rampFrom, open ? 0f : 1f);
        moving = false;
    }

    // Luckan och rampen i stängt läge, samma som i CloseDoor.anim
    static readonly Vector3 DoorClosed = new Vector3(0f, 1.1212423f, 14.295841f);
    static readonly Vector3 RampClosed = new Vector3(-0.05f, 1.6f, 14.22f);
    static readonly Quaternion ShutTurn = Quaternion.Euler(-90f, 0f, 0f);

    /// <summary>0 = öppen, 1 = stängd. Först dras rampen in, sedan fälls luckan upp med rampen på insidan.</summary>
    public static void SetDoor(Transform door, Transform ramp, Pose doorOpen, Pose rampOpen, float shut)
    {
        if (door == null) return;

        float up = Mathf.SmoothStep(0f, 1f, shut * 2f - 1f);
        door.localPosition = Vector3.Lerp(doorOpen.position, DoorClosed, up);
        door.localRotation = Quaternion.Slerp(doorOpen.rotation, ShutTurn, up);
        if (ramp == null) return;

        float fold = Mathf.SmoothStep(0f, 1f, shut * 2f);
        Quaternion swing = door.localRotation * Quaternion.Inverse(ShutTurn);
        Vector3 folded = door.localPosition + swing * (RampClosed - DoorClosed);
        ramp.localPosition = Vector3.Lerp(rampOpen.position, folded, fold);
        ramp.localRotation = Quaternion.Slerp(rampOpen.rotation, swing * ShutTurn, fold);
    }

#if UNITY_EDITOR
    /// <summary>Vänder landningen så att luckan pekar åt det här hållet i världen.</summary>
    public void FaceWhenLanded(float worldYaw)
    {
        if (FindRoute()) landingTurn = Mathf.DeltaAngle(Yaw(Direction(length)), worldYaw);
    }

    // Skeppets plats när det är framme, och en gul pil åt det håll som luckan öppnas
    void OnDrawGizmosSelected()
    {
        if (Application.isPlaying || !FindRoute()) return;

        Pose landing = Landing();
        Gizmos.color = Color.yellow;
        Vector3 size = transform.lossyScale;
        Vector3 nose = landing.position + landing.rotation * new Vector3(0f, 2f * size.y, 15f * size.z);
        rampOpen = RampFor(landing);
        Vector3 tip = landing.position + landing.rotation * Vector3.Scale(RampEnd, size);
        Gizmos.DrawLine(nose, tip);
        Gizmos.DrawLine(tip, tip + landing.rotation * new Vector3(-1.5f, 1.5f, -2.5f));
        Gizmos.DrawLine(tip, tip + landing.rotation * new Vector3(1.5f, 1.5f, -2.5f));
        Gizmos.matrix = Matrix4x4.TRS(landing.position, landing.rotation, size);
        Gizmos.DrawWireCube(new Vector3(0f, 4f, -5f), new Vector3(17f, 9f, 40f));
    }
#endif
}
