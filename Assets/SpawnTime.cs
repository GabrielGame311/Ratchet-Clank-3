using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

public class SpawnTime : MonoBehaviour
{
    [Header("Dropship Settings")]
    public GameObject[] SpawnDropship;
    public List<GameObject> DropshipsSpawned = new List<GameObject>();
    [Tooltip("Sekunder från att skeppet är borta och dess fiender döda tills nästa skepp kommer")]
    public float TimeSpawnShip = 5f;
    [Tooltip("Hur många fiender varje skepp släpper, från början av skeppets egen lista")]
    public int EnemiesPerShip = 2;
    public Transform[] SpawnPoint; // Fallback om Spline saknas

    [Header("Splines for Dropships")]
    [Tooltip("Dra in din SplineContainer från Scene-vyn hit för varje våg!")]
    public SplineContainer[] DropshipSplines;
    [Range(0.05f, 0.95f)]
    [Tooltip("Var längs splinen skeppen stannar och släpper fienderna (0 = början, 1 = slutet)")]
    public float DropPointTime = 0.56f;

    public enum PlaceOrder
    {
        [InspectorName("Närmast mig")] Nearest,
        [InspectorName("Listans ordning")] ListOrder,
        [InspectorName("Slumpad")] Random
    }

    [Header("Platser (en per skruv)")]
    [Tooltip("På: bara en skruv är uppe. När den är skruvad kommer nästa upp, och skeppen flyger till den. Ordningen är listan Routes, den översta först")]
    public bool OneScrewAtATime = true;
    [Tooltip("Sekunder från att en skruv är skruvad tills nästa kommer upp")]
    [Min(0f)] public float NextScrewDelay = 1.5f;
    [Tooltip("Platserna skeppen kan komma till. Dra i raderna för att ändra ordningen, ta bort dem du inte vill ha. Skepp och fiender väljer du på varje bana")]
    public DropshipRoute[] Routes = new DropshipRoute[0];
    [Tooltip("Används bara när One Screw At A Time är av. Vilken plats skeppen kommer till härnäst. En plats vars skruv är skruvad hoppas över")]
    public PlaceOrder Order = PlaceOrder.Nearest;
    [Tooltip("Byt plats efter så här många skepp. 0 = stanna på samma plats tills dess skruv är skruvad")]
    [Min(0)] public int ShipsPerPlace = 0;
    [Tooltip("Sekunder från att en skruv är skruvad tills skeppet kommer till nästa plats")]
    public float NextPlaceDelay = 3f;
    /// <summary>Platsen skeppen kommer till just nu.</summary>
    public DropshipRoute CurrentRoute { get; private set; }
    private DropshipRoute lastRoute;
    private int sentHere;
    /// <summary>Skruven som är uppe och går att skruva nu. Null när alla är klara eller nästa är på väg.</summary>
    public ScrewMission ActiveScrew { get; private set; }
    private readonly List<ScrewMission> screwsLeft = new List<ScrewMission>();
    private float screwTimer;

    [Header("Enemy Settings")]
    public GameObject[] SpawnEnemie;
    public List<GameObject> EnemiesSpawned = new List<GameObject>();
    public float TimeSpawnEnemie = 10f;
    private float StartTimeEnemies;
    public Transform SpawnPointEnemie;

    [Header("Audio & Mission")]
    public AudioClip[] MissionSound;
    public AudioSource sound;

    [Header("Current Wave / Index")]
    public int SpawnInt = 0;

    private float shipTimer;
    private readonly List<GameObject> droppedEnemies = new List<GameObject>();
    // En fiende som ramlat så här långt under uppdraget är utanför banan
    private const float FallDistance = 60f;

    void Awake()
    {
        // Listan fylls på under spelet. Ligger något annat kvar i den spawnas inget skepp
        DropshipsSpawned.Clear();

        // Skepp som står i scenen är bara mallar, de som flyger in är kopior av dem
        if (SpawnDropship == null) return;
        foreach (GameObject ship in SpawnDropship)
        {
            if (ship != null && ship.scene.IsValid()) ship.SetActive(false);
        }
    }

    void OnEnable() { DropshipPassenger.Launched += OnEnemyDropped; }
    void OnDisable() { DropshipPassenger.Launched -= OnEnemyDropped; }
    void OnEnemyDropped(GameObject ship, GameObject enemy)
    {
        if (DropshipsSpawned.Contains(ship)) droppedEnemies.Add(enemy);
    }

    void Start()
    {
        shipTimer = TimeSpawnShip;
        StartTimeEnemies = TimeSpawnEnemie;

        if (sound == null)
            sound = GetComponent<AudioSource>();

        if (Routes == null || Routes.Length == 0) Routes = GetComponentsInChildren<DropshipRoute>();
        PairScrews();
        if (OneScrewAtATime) LineUpScrews();
    }

    ScrewMission[] MissionScrews()
    {
        ScrewMission[] own = GetComponentsInChildren<ScrewMission>();
        return own.Length > 0 ? own : FindObjectsByType<ScrewMission>(FindObjectsSortMode.None);
    }

    // Varje plats får sin egen skruv, de som ligger närmast varandra först. En skruv som är vald på banan behålls
    void PairScrews()
    {
        List<DropshipRoute> routes = new List<DropshipRoute>();
        List<ScrewMission> free = new List<ScrewMission>(MissionScrews());
        foreach (DropshipRoute route in Routes)
        {
            if (route == null || !route.Ready) continue;
            if (route.Screw != null) free.Remove(route.Screw);
            else if (!routes.Contains(route)) routes.Add(route);
        }

        while (routes.Count > 0 && free.Count > 0)
        {
            DropshipRoute bestRoute = null;
            ScrewMission bestScrew = null;
            foreach (DropshipRoute route in routes)
                foreach (ScrewMission screw in free)
                    if (bestRoute == null || route.DistanceTo(screw) < bestRoute.DistanceTo(bestScrew))
                    {
                        bestRoute = route;
                        bestScrew = screw;
                    }
            bestRoute.Screw = bestScrew;
            routes.Remove(bestRoute);
            free.Remove(bestScrew);
        }
        foreach (DropshipRoute route in routes) route.FindScrew(); // fler platser än skruvar
    }

    // Alla skruvar går ner, sedan kommer de upp en i taget
    void LineUpScrews()
    {
        foreach (DropshipRoute route in Routes)
            if (route != null && route.Screw != null && !screwsLeft.Contains(route.Screw)) screwsLeft.Add(route.Screw);
        foreach (ScrewMission screw in MissionScrews())
            if (!screwsLeft.Contains(screw)) screwsLeft.Add(screw);
        screwsLeft.RemoveAll(screw => screw.isScrowed);
        foreach (ScrewMission screw in screwsLeft) screw.Lower();
        screwTimer = 0f;
    }

    void UpdateScrews()
    {
        if (ActiveScrew != null && ActiveScrew.isScrowed)
        {
            // Skruvad: nästa skepp flyger till nästa plats och väntar inte på fienderna som är kvar här
            ActiveScrew = null;
            CurrentRoute = null;
            droppedEnemies.Clear();
            screwTimer = NextScrewDelay;
            shipTimer = Mathf.Min(shipTimer, NextPlaceDelay);
        }
        if (ActiveScrew != null) return;

        screwsLeft.RemoveAll(screw => screw == null || screw.isScrowed);
        screwTimer -= Time.deltaTime;
        if (screwsLeft.Count == 0 || screwTimer > 0f) return;
        ActiveScrew = screwsLeft[0];
        ActiveScrew.Raise();
    }

    void Update()
    {
        // Rensa bort förstörda objekt ur listorna
        DropshipsSpawned.RemoveAll(ship => ship == null);
        EnemiesSpawned.RemoveAll(enemy => enemy == null);
        droppedEnemies.RemoveAll(IsGone);

        if (OneScrewAtATime) UpdateScrews();

        // Platsens skruv är skruvad: nästa skepp flyger till nästa plats och väntar inte på fienderna som är kvar här
        if (CurrentRoute != null && CurrentRoute.Done)
        {
            CurrentRoute = null;
            droppedEnemies.Clear();
            shipTimer = Mathf.Min(shipTimer, NextPlaceDelay);
        }

        // Nästa skepp väntar tills det förra är borta och alla dess fiender är döda
        if (DropshipsSpawned.Count == 0 && droppedEnemies.Count == 0)
        {
            shipTimer -= Time.deltaTime;
            if (shipTimer <= 0f)
            {
                shipTimer = TimeSpawnShip;
                Spawn();
            }
        }

        // Timer för Enemie Spawns
        if (EnemiesSpawned.Count == 0)
        {
            TimeSpawnEnemie -= Time.deltaTime;
            if (TimeSpawnEnemie < 0)
            {
                TimeSpawnEnemie = StartTimeEnemies;
                SpawnEnemies();
            }
        }
    }

    bool IsGone(GameObject enemy)
    {
        if (enemy == null) return true;
        if (enemy.transform.position.y > transform.position.y - FallDistance) return false;

        // Ramlat av banan. Annars skulle nästa skepp vänta för evigt
        if (enemy.TryGetComponent(out EnemiesHealth health)) health.Escaped = true;
        Destroy(enemy);
        return true;
    }

    public void RangerTalk()
    {
        if (sound != null && MissionSound != null && SpawnInt < MissionSound.Length)
        {
            sound.clip = MissionSound[SpawnInt];
            sound.Play();
        }

        // Skruven väljer vilket skepp i listan som kommer härnäst
        SpawnInt++;
    }

    // Samma plats tills dess skruv är skruvad eller ShipsPerPlace skepp har kommit, sedan nästa enligt Order
    DropshipRoute PickRoute()
    {
        if (OneScrewAtATime) return RouteToActiveScrew();
        if (IsOpen(CurrentRoute) && (ShipsPerPlace <= 0 || sentHere < ShipsPerPlace)) return CurrentRoute;

        List<DropshipRoute> open = new List<DropshipRoute>();
        int last = System.Array.IndexOf(Routes, lastRoute);
        for (int i = 1; i <= Routes.Length; i++)
        {
            // Listan börjar efter platsen skeppen var på senast
            DropshipRoute route = Routes[(last + i) % Routes.Length];
            if (IsOpen(route) && route != CurrentRoute) open.Add(route);
        }
        if (open.Count == 0) return IsOpen(CurrentRoute) ? CurrentRoute : null;
        if (Order == PlaceOrder.ListOrder) return open[0];
        if (Order == PlaceOrder.Random) return open[Random.Range(0, open.Count)];

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        Vector3 from = player != null ? player.transform.position : transform.position;
        DropshipRoute best = open[0];
        foreach (DropshipRoute route in open)
            if ((route.StopPoint - from).sqrMagnitude < (best.StopPoint - from).sqrMagnitude) best = route;
        return best;
    }

    // Skruvens egen plats. Har den ingen (borttagen eller avstängd) tas den bana som stannar närmast
    DropshipRoute RouteToActiveScrew()
    {
        if (ActiveScrew == null) return null;
        DropshipRoute best = null;
        foreach (DropshipRoute route in Routes)
        {
            if (route == null || !route.isActiveAndEnabled || !route.Ready) continue;
            if (route.Screw == ActiveScrew) return route;
            if (best == null || route.DistanceTo(ActiveScrew) < best.DistanceTo(ActiveScrew)) best = route;
        }
        return best;
    }

    static bool IsOpen(DropshipRoute route) => route != null && route.isActiveAndEnabled && route.Ready && !route.Done;

    void SpawnOnRoute()
    {
        DropshipRoute next = PickRoute();
        if (next != CurrentRoute) sentHere = 0;
        CurrentRoute = next;
        if (next == null) return; // Alla skruvar är skruvade
        lastRoute = next;
        sentHere++;
        SendShip(next);
    }

    /// <summary>Skickar platsens nästa skepp dit direkt.</summary>
    public void SendShip(DropshipRoute route)
    {
        DropshipRoute.Visit visit = route.NextVisit();
        GameObject prefab = visit != null ? visit.Ship : null;
        if (prefab == null && SpawnDropship != null && SpawnDropship.Length > 0)
            prefab = SpawnDropship[Mathf.Min(SpawnInt, SpawnDropship.Length - 1)];
        if (prefab == null) return;

        // Platsens egna fiender kommer precis som de står i listan, annars skeppets egna
        GameObject ship = Fly(route, prefab, visit != null ? visit.Enemies : null, EnemiesPerShip);
        if (ship != null) DropshipsSpawned.Add(ship);
    }

    /// <summary>Skapar ett skepp som flyger till platsen, släpper fienderna och flyger iväg.</summary>
    public static GameObject Fly(DropshipRoute route, GameObject prefab, GameObject[] enemies, int crewSize = 0)
    {
        GameObject ship = Instantiate(prefab, route.StopPoint, Quaternion.identity);
        ship.SetActive(true);

        SmoothDropshipSpline flight = ship.GetComponent<SmoothDropshipSpline>();
        if (flight == null)
        {
            SmoothDropship old = ship.GetComponent<SmoothDropship>();
            if (old == null)
            {
                Debug.LogError($"[SpawnTime] {prefab.name} har varken SmoothDropship eller SmoothDropshipSpline");
                Destroy(ship);
                return null;
            }
            flight = FlyAlongSpline(old);
        }
        if (enemies != null && enemies.Length > 0) flight.enemyPrefabs = enemies;
        else if (crewSize > 0) flight.enemyPrefabs = Crew(flight.enemyPrefabs, ship, crewSize);
        flight.InitRoute(route);
        return ship;
    }

    // Skeppet behåller sina egna inställningar men följer banan i stället för punkter
    static SmoothDropshipSpline FlyAlongSpline(SmoothDropship old)
    {
        old.enabled = false;
        SmoothDropshipSpline flight = old.gameObject.AddComponent<SmoothDropshipSpline>();
        flight.enemyPrefabs = old.enemyPrefabs;
        flight.spawnPoint = old.spawnPoint;
        flight.entrySpeed = old.entrySpeed;
        flight.turnSpeed = old.turnSpeed;
        flight.bankingAmount = old.bankingAmount;
        flight.accelerationRate = old.accelerationRate;
        flight.maxExitSpeed = old.maxExitSpeed;
        flight.brakeOvershootAmount = old.brakeOvershootAmount;
        flight.brakeSettleSpeed = old.brakeSettleSpeed;
        flight.timeBetweenEnemies = old.timeBetweenEnemies;
        flight.enemyLaunchForce = old.enemyLaunchForce;
        flight.scaleUpDuration = old.scaleUpDuration;
        flight.startScaleFactor = old.startScaleFactor;
        flight.thrusterParticles = old.thrusterParticles;
        return flight;
    }

    void Spawn()
    {
        if (Routes != null && Routes.Length > 0)
        {
            SpawnOnRoute();
            return;
        }

        // Slut på listan: alla skruvar är skruvade och inga fler skepp kommer
        if (SpawnDropship == null || SpawnInt >= SpawnDropship.Length || SpawnDropship[SpawnInt] == null) return;

        // Finns det fler vågor än splines eller punkter används den sista igen
        SplineContainer activeSpline = Last(DropshipSplines);
        Transform point = Last(SpawnPoint);
        if (activeSpline == null && point == null)
        {
            Debug.LogError($"[SpawnTime] Varken Spline eller SpawnPoint finns inställd för index {SpawnInt}!");
            return;
        }

        Vector3 spawnPos = point != null ? point.position : activeSpline.transform.position;
        Quaternion spawnRot = point != null ? point.rotation : activeSpline.transform.rotation;
        GameObject sp = Instantiate(SpawnDropship[SpawnInt], spawnPos, spawnRot);
        sp.SetActive(true);

        SmoothDropshipSpline splineScript = sp.GetComponent<SmoothDropshipSpline>();
        SmoothDropship pointScript = sp.GetComponent<SmoothDropship>();

        if (splineScript == null && activeSpline != null && pointScript != null && pointScript.dropPoint == null)
        {
            // Den äldre sorten kan inte veta sin Drop Point när den skapas här, så den får följa splinen i stället
            pointScript.enabled = false;
            splineScript = sp.AddComponent<SmoothDropshipSpline>();
            splineScript.enemyPrefabs = pointScript.enemyPrefabs;
            splineScript.spawnPoint = pointScript.spawnPoint;
        }

        if (splineScript != null)
        {
            splineScript.enemyPrefabs = Crew(splineScript.enemyPrefabs, sp, EnemiesPerShip);
            if (activeSpline != null)
            {
                splineScript.dropPointTime = DropPointTime;
                splineScript.InitSpline(activeSpline);
            }
        }
        else if (pointScript != null)
        {
            pointScript.enemyPrefabs = Crew(pointScript.enemyPrefabs, sp, EnemiesPerShip);
        }

        DropshipsSpawned.Add(sp);
    }

    T Last<T>(T[] list) where T : Component
    {
        return list != null && list.Length > 0 ? list[Mathf.Min(SpawnInt, list.Length - 1)] : null;
    }

    // Skeppet får exakt EnemiesPerShip fiender. Har det färre i sin lista upprepas de
    static GameObject[] Crew(GameObject[] enemies, GameObject ship, int size)
    {
        if (enemies == null || enemies.Length == 0)
        {
            Debug.LogWarning($"[SpawnTime] {ship.name} har inga fiender i Enemy Prefabs");
            return new GameObject[0];
        }

        GameObject[] crew = new GameObject[size];
        for (int i = 0; i < crew.Length; i++) crew[i] = enemies[i % enemies.Length];
        return crew;
    }

    void SpawnEnemies()
    {
        if (SpawnInt >= SpawnEnemie.Length) return;

        GameObject sp = Instantiate(SpawnEnemie[SpawnInt], SpawnPointEnemie.position, SpawnPointEnemie.rotation);
        EnemiesSpawned.Add(sp);
    }
}