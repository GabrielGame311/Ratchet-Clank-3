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
    }

    void Update()
    {
        // Rensa bort förstörda objekt ur listorna
        DropshipsSpawned.RemoveAll(ship => ship == null);
        EnemiesSpawned.RemoveAll(enemy => enemy == null);
        droppedEnemies.RemoveAll(IsGone);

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

    void Spawn()
    {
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
            splineScript.enemyPrefabs = Crew(splineScript.enemyPrefabs, sp);
            if (activeSpline != null)
            {
                splineScript.dropPointTime = DropPointTime;
                splineScript.InitSpline(activeSpline);
            }
        }
        else if (pointScript != null)
        {
            pointScript.enemyPrefabs = Crew(pointScript.enemyPrefabs, sp);
        }

        DropshipsSpawned.Add(sp);
    }

    T Last<T>(T[] list) where T : Component
    {
        return list != null && list.Length > 0 ? list[Mathf.Min(SpawnInt, list.Length - 1)] : null;
    }

    // Skeppet får exakt EnemiesPerShip fiender. Har det färre i sin lista upprepas de
    GameObject[] Crew(GameObject[] enemies, GameObject ship)
    {
        if (enemies == null || enemies.Length == 0)
        {
            Debug.LogWarning($"[SpawnTime] {ship.name} har inga fiender i Enemy Prefabs");
            return new GameObject[0];
        }

        GameObject[] crew = new GameObject[EnemiesPerShip];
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