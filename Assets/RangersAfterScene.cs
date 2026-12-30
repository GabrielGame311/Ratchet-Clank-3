using System.Collections;
using System.Collections.Generic;
using RatchetImport;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Efter cutscenen springer rangers till sina punkter och skjuter. När fordonet är sprängt gör de honnör och löses upp i blått.
/// Under cutscenen göms de, då syns filmens rangers.
/// Läggs automatiskt på level1_scene1 på Veldin. Lägg det på en annan cutscene för att få samma sak där.
/// </summary>
public class RangersAfterScene : MonoBehaviour
{
    [Tooltip("Så långt från filmens rangers får de stå för att räknas")]
    public float Near = 12f;
    public float RunSpeed = 5.5f;
    [Tooltip("När det här är sprängt försvinner rangers. Tomt: närmaste ThyrraMiniShip")]
    public EnemiesHealth Vehicle;
    [Tooltip("Finns inget fordon väntar de tills inga fiender är så här nära")]
    public float EnemyDistance = 20f;

    static readonly string[] Scenes = { "level1_scene1" };

    RCCutscenePlayer scene;
    bool playing;

    sealed class Pair
    {
        public Transform cast;
        public GalacticRangers ranger;
        public Vector3 spot;
        public readonly List<Renderer> hidden = new List<Renderer>();
    }

    readonly List<Pair> pairs = new List<Pair>();

    // Unity skickar inget sceneLoaded när Play startar utan att ladda om scenen, så den första scenen tas här
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Listen()
    {
        SceneManager.sceneLoaded -= Loaded;
        SceneManager.sceneLoaded += Loaded;
        Loaded(default, default);
    }

    static void Loaded(Scene _, LoadSceneMode __)
    {
        foreach (RCCutscenePlayer one in FindObjectsByType<RCCutscenePlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (Handles(one)) Of(one);
    }

    /// <summary>Sköter det här skriptet rangers vid cutscenen?</summary>
    public static bool Handles(RCCutscenePlayer one) => one != null && (System.Array.IndexOf(Scenes, one.name) >= 0 || one.GetComponent<RangersAfterScene>() != null);

    static void Of(RCCutscenePlayer one)
    {
        if (one.GetComponent<RangersAfterScene>() == null) one.gameObject.AddComponent<RangersAfterScene>();
    }

    void Awake() => scene = GetComponent<RCCutscenePlayer>();

    void LateUpdate()
    {
        bool now = scene != null && scene.IsPlaying;
        if (now && !playing) Begin();
        if (now)
        {
            foreach (Pair pair in pairs) pair.spot = Middle(pair.cast);
        }
        else if (playing) End();
        playing = now;
    }

    void OnDisable()
    {
        if (playing) End();
        playing = false;
    }

    void Begin()
    {
        pairs.Clear();
        if (Vehicle == null) Vehicle = NearestVehicle();
        var free = new List<GalacticRangers>(FindObjectsByType<GalacticRangers>(FindObjectsSortMode.None));
        free.RemoveAll(one => one.TryGetComponent(out GalacticRangerGame run) && run.enabled);
        foreach (Transform cast in scene.transform)
        {
            if (!cast.name.Contains("Ranger")) continue;
            Vector3 at = Middle(cast);
            GalacticRangers best = null;
            float nearest = Near;
            foreach (GalacticRangers one in free)
            {
                float far = Vector3.Distance(one.transform.position, at);
                if (far >= nearest) continue;
                nearest = far;
                best = one;
            }

            if (best == null) continue;
            free.Remove(best);
            var pair = new Pair { cast = cast, ranger = best, spot = at };
            pairs.Add(pair);
            best.enabled = false;
            if (best.TryGetComponent(out RangerHealth health)) health.enabled = false;
            foreach (Renderer part in best.GetComponentsInChildren<Renderer>())
            {
                if (part.forceRenderingOff) continue;
                part.forceRenderingOff = true;
                pair.hidden.Add(part);
            }
        }
    }

    EnemiesHealth NearestVehicle()
    {
        EnemiesHealth best = null;
        float nearest = 60f;
        Vector3 here = RatchetController.RatchetController_ != null ? RatchetController.RatchetController_.transform.position : transform.position;
        foreach (EnemiesHealth one in FindObjectsByType<EnemiesHealth>(FindObjectsSortMode.None))
        {
            float far = Vector3.Distance(one.transform.position, here);
            if (!one.name.Contains("MiniShip") || far >= nearest) continue;
            nearest = far;
            best = one;
        }

        return best;
    }

    void End()
    {
        // Cutscenen kan stängas av direkt efteråt, så rangers går på egen hand
        foreach (Pair pair in pairs)
        {
            foreach (Renderer part in pair.hidden)
                if (part != null) part.forceRenderingOff = false;
            if (pair.ranger != null) pair.ranger.gameObject.AddComponent<RangerLeaving>().Go(pair.spot, Vehicle, RunSpeed, EnemyDistance);
        }

        pairs.Clear();
    }

    static Vector3 Middle(Transform cast)
    {
        Renderer body = cast.GetComponentInChildren<Renderer>();
        return body != null ? body.bounds.center : cast.position;
    }
}
