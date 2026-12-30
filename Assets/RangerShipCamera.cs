using RatchetImport;
using UnityEngine;

/// <summary>
/// Kameran medan Galactic Rangers-skeppet flyger sin spline: den följer skeppet, står på en fast plats
/// och tittar på det, eller följer först och byter till den fasta platsen när skeppet ska landa.
/// Spelaren står still och HUD:en är dold så länge kameran är på.
/// </summary>
[RequireComponent(typeof(RangerShipSpline))]
public class RangerShipCamera : MonoBehaviour
{
    public enum View
    {
        [InspectorName("Följ skeppet, sedan fast plats")] FollowThenPlace,
        [InspectorName("Följ skeppet hela vägen")] Follow,
        [InspectorName("Fast plats hela vägen")] Place
    }

    public View view = View.FollowThenPlace;

    [Header("Följ skeppet")]
    [Tooltip("Åt vilket håll kameran sitter. 0 = rakt bakom, 90 = på högra sidan, 180 = framför")]
    [Range(-180f, 180f)] public float angle = 28f;
    [Min(5f)] public float distance = 42f;
    [Tooltip("Meter ovanför skeppet")]
    public float height = 9f;
    [Range(20f, 90f)] public float fieldOfView = 55f;

    [Header("Fast plats")]
    [Tooltip("Kameran som visar platsen och zoomen. Flytta den dit du vill titta ifrån. Tom = snett framför luckan")]
    public Camera place;
    [Tooltip("Vrid kameran efter skeppet. Av = titta åt det håll som platsens kamera är riktad")]
    public bool lookAtShip = true;
    [Tooltip("Hur snabbt kameran vrids efter skeppet. Lågt = den släpar efter, som i spelet")]
    [Range(1f, 12f)] public float turnSpeed = 6f;
    [Tooltip("Meter framför skeppets mitt som kameran siktar på")]
    [Range(-15f, 15f)] public float aimAhead;
    [Tooltip("Vänta med den fasta platsen tills skeppet syns därifrån, i stället för att visa en vägg")]
    public bool waitUntilSeen = true;
    [Tooltip("Sekunder före landningen som bilden byter till den fasta platsen")]
    [Min(0f)] public float switchBefore = 7f;

    [Header("Spelaren")]
    [Tooltip("Spelaren döljs och står still, och HUD:en är dold, medan kameran är på")]
    public bool holdPlayer = true;
    [Tooltip("Sekunder efter landningen innan spelets egen kamera kommer tillbaka")]
    [Min(0f)] public float stayAfter = 1.5f;

    // Skeppets mitt, räknat från dess eget läge
    static readonly Vector3 Middle = new Vector3(0f, 4.5f, -4f);

    static RangerShipCamera current; // ett skepp i taget visas

    RangerShipSpline flight;
    RCCutscenePlayer hold;
    Camera eye;
    Pose spot;
    Vector3 look;
    float yaw, free, freeing, raised, raising, landedAt;
    bool atPlace;

    /// <summary>Kameran visas just nu.</summary>
    public bool Showing => eye != null;

    void Awake()
    {
        flight = GetComponent<RangerShipSpline>();
        if (place != null) place.enabled = false; // visar bara platsen
    }

    void OnDisable()
    {
        End();
    }

    void LateUpdate()
    {
        if (eye == null)
        {
            if (!flight.Flying || current != null) return;
            if (view == View.Place && waitUntilSeen && flight.TimeLeft > 3f && !Seen()) return;
            Begin();
        }

        if (flight.Flying) landedAt = Time.time;
        else if (Time.time - landedAt >= stayAfter)
        {
            End();
            return;
        }

        bool wasAtPlace = atPlace;
        atPlace = view == View.Place || view == View.FollowThenPlace && (atPlace || flight.TimeLeft <= switchBefore);

        Vector3 target = transform.TransformPoint(Middle);
        if (atPlace) Watch(target + transform.forward * aimAhead, !wasAtPlace);
        else Follow(target);
    }

    void Begin()
    {
        current = this;
        var runner = new GameObject("Ranger ship flight camera");
        if (holdPlayer)
        {
            hold = runner.AddComponent<RCCutscenePlayer>();
            hold.scripted = true;
        }

        eye = RangerShipDeparture.MakeCamera(runner.transform, "Camera", fieldOfView);
        look = transform.TransformPoint(Middle);
        yaw = transform.eulerAngles.y;
        free = distance;
        freeing = raised = raising = 0f;
        atPlace = false;
        spot = Spot();
    }

    /// <summary>Släpper bilden och spelaren direkt, utan att stanna kvar.</summary>
    public void Leave()
    {
        End();
    }

    void End()
    {
        if (current == this) current = null;
        if (hold != null)
        {
            hold.scripted = false;
            hold.Tick(); // släpper spelaren direkt
        }

        if (eye != null) Destroy(eye.transform.parent.gameObject);
        hold = null;
        eye = null;
    }

    /// <summary>Om skeppet syns från den fasta platsen, utan något i vägen.</summary>
    bool Seen()
    {
        Vector3 from = Spot().position, way = transform.TransformPoint(Middle) - from;
        foreach (RaycastHit hit in Physics.RaycastAll(from, way.normalized, way.magnitude, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!hit.transform.IsChildOf(transform) && !hit.collider.CompareTag("Player")) return false;
        }

        return true;
    }

    Pose Spot()
    {
        if (place != null) return new Pose(place.transform.position, place.transform.rotation);
        if (!flight.FindLanding(out Pose landing)) return new Pose(transform.position, transform.rotation);

        float size = transform.lossyScale.x;
        Vector3 middle = landing.position + landing.rotation * (Middle * size);
        Vector3 from = RangerShipDeparture.Unblocked(transform, middle, landing.position + landing.rotation * (new Vector3(9f, 2f, 36f) * size));
        return new Pose(from, Quaternion.LookRotation(middle - from));
    }

    void Watch(Vector3 target, bool first)
    {
        look = first ? target : Vector3.Lerp(look, target, 1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
        eye.fieldOfView = place != null ? place.fieldOfView : fieldOfView;
        eye.transform.SetPositionAndRotation(spot.position,
            lookAtShip || place == null ? Quaternion.LookRotation(look - spot.position) : spot.rotation);
    }

    void Follow(Vector3 target)
    {
        yaw = Mathf.LerpAngle(yaw, transform.eulerAngles.y, 1f - Mathf.Exp(-1.8f * Time.deltaTime));
        Vector3 wanted = target + Quaternion.Euler(0f, yaw - angle, 0f) * Vector3.back * distance + Vector3.up * height;

        // Närmare om något står i vägen. Mjukt in och ännu mjukare ut, så att bilden inte rycker
        Vector3 open = RangerShipDeparture.Unblocked(transform, target, wanted);
        float share = Mathf.Clamp01((open - target).magnitude / (wanted - target).magnitude) * distance;
        free = Mathf.SmoothDamp(free, share, ref freeing, share < free ? 0.3f : 1.1f);

        Vector3 from = Vector3.Lerp(target, wanted, free / distance);
        raised = Mathf.SmoothDamp(raised, Mathf.Max(0f, Mathf.Min(open.y, wanted.y) - from.y), ref raising, 0.5f);
        from.y += raised;
        eye.fieldOfView = fieldOfView;
        eye.transform.SetPositionAndRotation(from, Quaternion.LookRotation(target - from));
    }
}
