using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// En plats dit fiendeskeppen kommer om och om igen, tills platsens skruv är skruvad.
/// Skeppet flyger in-banan, stannar, släpper fienderna och flyger ut-banan därifrån.
/// Ligger platsen i listan Routes på SpawnTime är det den som skickar skeppen. Annars skickar platsen dem själv när Ratchet kommer nära.
/// </summary>
public class DropshipRoute : MonoBehaviour
{
    [Header("Banorna")]
    [Tooltip("Vägen dit. Skeppet stannar där den slutar")]
    public SplineContainer Arrival;
    [Tooltip("Vägen därifrån. Tom = skeppet flyger rakt fram och uppåt")]
    public SplineContainer Departure;

    [Header("Fart")]
    [Tooltip("Hur fort skeppet kommer, i meter per sekund")]
    [Min(1f)] public float ArrivalSpeed = 22f;
    [Tooltip("Hur långt före stoppet det börjar bromsa, i meter. Mer = mjukare")]
    [Min(1f)] public float BrakeDistance = 25f;
    [Tooltip("Hur fort det flyger därifrån som mest, i meter per sekund")]
    [Min(1f)] public float LeaveSpeed = 35f;
    [Tooltip("Hur snabbt farten ökar när det ger sig av")]
    [Min(1f)] public float LeaveAcceleration = 12f;

    [Header("Stoppet")]
    [Tooltip("Sekunder skeppet står still innan första fienden hoppar ut")]
    [Min(0f)] public float WaitBeforeDrop = 1f;
    [Tooltip("Sekunder mellan fienderna")]
    [Min(0f)] public float TimeBetweenEnemies = 0.6f;
    [Tooltip("Sekunder från sista fienden tills skeppet flyger iväg")]
    [Min(0f)] public float WaitAfterDrop = 1.5f;

    [Header("Uppdrag")]
    [Tooltip("Skruven som hör till platsen. Tom = den närmaste skruven som ingen annan plats har")]
    public ScrewMission Screw;

    [System.Serializable]
    public class Visit
    {
        [Tooltip("Skeppets prefab. Tom = skeppet från listan i SpawnTime")]
        public GameObject Ship;
        [Tooltip("Fienderna det släpper, en rad per fiende. Tom = skeppets egna fiender")]
        public GameObject[] Enemies = new GameObject[0];
    }

    [Header("Skepp och fiender")]
    [Tooltip("Ett element per skepp. De kommer i tur och ordning och sedan om igen")]
    public Visit[] Visits = new Visit[0];
    /// <summary>Den gamla listan, före Visits. Finns kvar så att det som valdes där kan flyttas över.</summary>
    [HideInInspector] public GameObject[] Ships = new GameObject[0];

    [Header("När platsen skickar skeppen själv (inte med i SpawnTime)")]
    [Tooltip("Skeppet kommer när Ratchet är så här nära stoppet, i meter. 0 = aldrig av sig själv")]
    [Min(0f)] public float SendWhenNear = 0f;
    [Tooltip("Hur många skepp som kommer. 0 = hur många som helst")]
    [Min(0)] public int ShipCount = 1;
    [Tooltip("Sekunder från att ett skepp är borta tills nästa kommer")]
    [Min(0f)] public float TimeBetweenShips = 8f;

    [Header("Var skeppet stannar och släpper")]
    [Tooltip("Bara när in-bana och ut-bana är samma spline: vilken punkt skeppet stannar vid. 0 = hittas av sig själv: skarven på en ihopsatt spline, annars punkten närmast en skruv")]
    public int StopKnot;
    [Tooltip("Åt vilket håll nosen pekar när skeppet släpper fienderna, i grader. 0 = åt det håll skeppet kom")]
    public float StopYaw;

    [Tooltip("Hur långt framför stoppet fienderna landar, i meter")]
    public float LandingDistance = 7f;
    [Tooltip("Vill du välja exakt: dra hit tomma objekt där fienderna ska landa. Första fienden tar det första, och så vidare")]
    public Transform[] LandingPoints = new Transform[0];

    int sent;
    readonly System.Collections.Generic.List<Vector4> taken = new System.Collections.Generic.List<Vector4>(); // plats och tid

    /// <summary>In-banan och ut-banan är två olika splines.</summary>
    public bool Separate => Arrival != null;
    public SplineContainer Path => Arrival != null ? Arrival : GetComponent<SplineContainer>();
    public bool Ready => Path != null && Path.Spline != null && Path.Spline.Count > 0;
    public bool Done => Screw != null && Screw.isScrowed;
    public Vector3 StopPoint => At(Knot);
    Vector3 At(int knot) => Path.transform.TransformPoint((Vector3)Path.Spline[knot].Position);
    int Knot => Separate ? Path.Spline.Count - 1 : Mathf.Clamp(StopKnot > 0 ? StopKnot : FindStop(), 0, Path.Spline.Count - 1);
    int foundStop = -1;

    /// <summary>Nosens håll när skeppet släpper fienderna.</summary>
    public float Yaw => StopYaw != 0f || StopKnot > 0 && !Separate ? StopYaw : ArrivalYaw();

    // En egen spline har ingen inställd stoppunkt. På en ihopsatt är det där in-banan slutar och ut-banan börjar
    int FindStop()
    {
        if (foundStop >= 0 && Application.isPlaying) return foundStop; // i Editorn kan banan ha ändrats
        if (TryGetComponent(out JoinedSpline joined) && joined.Parts.Count > 1 && joined.Parts[0].Spline != null)
        {
            Spline first = joined.Parts[0].Spline.Spline;
            return foundStop = Mathf.Max(first.Closed ? first.Count : first.Count - 1, 0);
        }

        foundStop = 0;
        float best = float.MaxValue;
        ScrewMission[] screws = FindObjectsByType<ScrewMission>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < Path.Spline.Count; i++)
            foreach (ScrewMission screw in screws)
            {
                float away = Flat(At(i) - screw.transform.position).sqrMagnitude;
                if (away >= best) continue;
                best = away;
                foundStop = i;
            }
        return foundStop;
    }

    float ArrivalYaw()
    {
        for (int i = Knot - 1; i >= 0; i--)
        {
            Vector3 way = Flat(StopPoint - At(i));
            if (way.magnitude > 8f) return Quaternion.LookRotation(way).eulerAngles.y;
        }
        return StopYaw;
    }

    static Vector3 Flat(Vector3 way) => new Vector3(way.x, 0f, way.z);

    /// <summary>Hur långt från en skruv skeppet stannar, sett uppifrån.</summary>
    public float DistanceTo(ScrewMission screw) => Flat(screw.transform.position - StopPoint).magnitude;

    /// <summary>Hur långt in på banan stoppet ligger, 0-1.</summary>
    public float StopTime
    {
        get
        {
            if (Separate) return 1f;
            Spline spline = Path.Spline;
            float before = 0f;
            for (int i = 0; i < Knot; i++) before += spline.GetCurveLength(i);
            return Mathf.Clamp01(before / Mathf.Max(spline.GetLength(), 0.01f));
        }
    }

    public void FindScrew()
    {
        if (Screw != null) return;
        float best = float.MaxValue;
        foreach (ScrewMission screw in FindObjectsByType<ScrewMission>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Vector3 away = screw.transform.position - StopPoint;
            away.y = 0f;
            if (away.sqrMagnitude >= best) continue;
            best = away.sqrMagnitude;
            Screw = screw;
        }
    }

    /// <summary>Nästa skepp till platsen, eller null om platsen inte har några egna.</summary>
    public Visit NextVisit()
    {
        return Visits != null && Visits.Length > 0 ? Visits[sent++ % Visits.Length] : null;
    }

    /// <summary>För att prova platsen direkt, utan att vänta på dess tur.</summary>
    [ContextMenu("Skicka ett skepp hit nu (i Play)")]
    public void SendNow()
    {
        if (!Application.isPlaying) Debug.Log("Tryck på Play först.");
        else if (Mission != null && Mission.isActiveAndEnabled) Mission.SendShip(this);
        else SendOwn();
    }

    // --- UTAN UPPDRAG ---
    SpawnTime mission;
    bool looked;
    GameObject ownShip;
    int ownSent;
    float wait;

    /// <summary>Uppdraget som skickar skepp hit, om det finns något.</summary>
    SpawnTime Mission
    {
        get
        {
            if (looked) return mission;
            looked = true;
            foreach (SpawnTime one in FindObjectsByType<SpawnTime>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (one.Routes != null && System.Array.IndexOf(one.Routes, this) >= 0) mission = one;
            return mission != null ? mission : mission = GetComponentInParent<SpawnTime>(true);
        }
    }

    Transform player;

    void Update()
    {
        if (SendWhenNear <= 0f || ownShip != null || ShipCount > 0 && ownSent >= ShipCount || Mission != null || !Ready) return;
        wait -= Time.deltaTime;
        if (wait > 0f) return;
        if (player == null)
        {
            GameObject found = GameObject.FindGameObjectWithTag("Player");
            if (found == null) return;
            player = found.transform;
        }
        if (Flat(player.position - StopPoint).magnitude <= SendWhenNear) SendOwn();
    }

    void SendOwn()
    {
        Visit visit = NextVisit();
        if (visit == null || visit.Ship == null)
        {
            Debug.LogWarning($"[DropshipRoute] {name} har inget skepp. Lägg till ett under Visits.", this);
            ownSent = int.MaxValue;
            return;
        }
        ownShip = SpawnTime.Fly(this, visit.Ship, visit.Enemies);
        ownSent++;
        wait = TimeBetweenShips;
    }

    void OnDrawGizmosSelected()
    {
        if (!Ready) return;
        // Stoppet, nosens håll och var fienderna landar
        Vector3 nose = Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
        Gizmos.color = new Color(1f, 0.45f, 0.05f);
        Gizmos.DrawWireSphere(StopPoint, 1.5f);
        Gizmos.DrawRay(StopPoint, nose * 8f);
        Gizmos.color = Color.green;
        if (LandingPoints != null)
            foreach (Transform point in LandingPoints)
                if (point != null)
                {
                    Gizmos.DrawLine(StopPoint, point.position);
                    Gizmos.DrawWireSphere(point.position, 1f);
                }
    }

    /// <summary>En fri plats på marken framför skeppet, var sin åt varannan sida. Null om ingen finns.</summary>
    public Vector3? Landing(Vector3 from, int number)
    {
        if (LandingPoints != null && LandingPoints.Length > 0)
        {
            Transform point = LandingPoints[number % LandingPoints.Length];
            if (point != null) return point.position;
        }

        float wanted = number % 2 == 0 ? 25f : -25f;
        Vector3? best = null;
        float bestCost = float.MaxValue;
        taken.RemoveAll(one => Time.time - one.w > 5f || one.w > Time.time);
        for (int spot = 0; spot < 72; spot++)
        {
            // Tre ringar runt stoppet, den närmaste först
            int turn = spot % 24 * 15 - 180, ring = spot / 24;
            Vector3 there = StopPoint + Quaternion.Euler(0f, Yaw + turn, 0f) * Vector3.forward * (LandingDistance + ring * 3.5f);
            there.y = from.y;
            if (!Physics.SphereCast(there, 1.2f, Vector3.down, out RaycastHit hit, 40f, ~0, QueryTriggerInteraction.Ignore)) continue;
            // Lägst är marken. Ett torn eller en annan fiende under ligger högre och blir dyrare
            float cost = Mathf.Abs(Mathf.DeltaAngle(turn, wanted)) + hit.point.y * 60f + ring * 40f;
            // Två på samma fläck trycker ner varandra genom marken
            foreach (Vector4 one in taken)
                if (new Vector2(one.x - there.x, one.z - there.z).sqrMagnitude < 3.4f * 3.4f) cost += 300f;
            if (Blocked(from, new Vector3(there.x, hit.point.y, there.z))) cost += 400f;
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = new Vector3(there.x, hit.point.y, there.z);
        }
        if (best.HasValue) taken.Add(new Vector4(best.Value.x, best.Value.y, best.Value.z, Time.time));
        return best;
    }

    // Står något, till exempel tornet, i vägen för hoppet?
    static bool Blocked(Vector3 from, Vector3 to)
    {
        for (float t = 0.3f; t < 0.95f; t += 0.08f)
        {
            Vector3 at = Vector3.Lerp(from, to, t);
            at.y = Mathf.Lerp(from.y, to.y, t * t) + 1.5f;
            foreach (Collider one in Physics.OverlapSphere(at, 1.4f, ~0, QueryTriggerInteraction.Ignore))
                if (one.attachedRigidbody == null && !(one is CharacterController)) return true;
        }
        return false;
    }
}
