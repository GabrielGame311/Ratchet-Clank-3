using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// En lina som Ratchet kan åka på med skiftnyckeln. Själva åkandet sköts av RatchetController.
/// Lägg skriptet på ett tomt GameObject, så skapas två punkter att dra dit linan börjar och slutar.
/// Behöver linan svänga läggs fler punkter till som barn, i ordning.
/// Åkturen går alltid från den högsta änden till den lägsta.
/// </summary>
public class Zipline : MonoBehaviour
{
    [Tooltip("Topphastighet längs linan")]
    public float Speed = 12f;
    public float Acceleration = 10f;
    [Tooltip("Så nära linan måste händerna vara för att han ska ta tag")]
    public float GrabDistance = 1.75f;

    const string EnemyLineTag = "EnemieHang";
    const string EnemyLineEndTag = "HangEnd";
    const float EnemyLineOffset = 0.85f; // Fiendernas punkter ligger under själva linan

    static readonly List<Zipline> active = new List<Zipline>();

    ZiplinePath path;
    bool isEnemyLine;

    public float Length => path.Length;
    public Vector3 PointAt(float distance) => path.PointAt(distance);
    public Vector3 DirectionAt(float distance) => path.DirectionAt(distance);

    /// <summary>Hittar en lina nära händerna. Sista metern räknas inte, annars tar han tag och åker av direkt.</summary>
    public static bool TryFind(Vector3 hands, out Zipline line, out float distance)
    {
        line = null;
        distance = 0f;
        float best = float.MaxValue;

        foreach (Zipline candidate in active)
        {
            if (candidate.path == null) continue;
            float gap = candidate.path.Nearest(hands, out float along);
            if (gap > candidate.GrabDistance || gap >= best || along > candidate.path.Length - 1f) continue;

            best = gap;
            line = candidate;
            distance = along;
        }
        return line != null;
    }

    void Awake()
    {
        List<Vector3> points = new List<Vector3>();
        foreach (Transform child in transform) points.Add(child.position);
        SetPoints(points);
    }

    void Start()
    {
        if (path == null) Debug.LogWarning($"[Zipline] {name} behöver minst två punkter som barn.", this);
    }

    void OnEnable() { active.Add(this); }
    void OnDisable() { active.Remove(this); }

    void SetPoints(List<Vector3> points) { path = points.Count > 1 ? new ZiplinePath(points) : null; }

    // --- FIENDERNAS LINOR ---

    // NableNative glider redan längs objekt med taggen EnemieHang, så Ratchet får åka på samma linor

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Setup()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AfterFirstScene() { AddEnemyLine(); }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) { AddEnemyLine(); }

    static void AddEnemyLine()
    {
        active.RemoveAll(line => line == null);
        foreach (Zipline line in active)
            if (line.isEnemyLine) return;

        GameObject end = GameObject.FindGameObjectWithTag(EnemyLineEndTag);
        if (end == null) return;

        List<Vector3> points = new List<Vector3>();
        foreach (GameObject part in GameObject.FindGameObjectsWithTag(EnemyLineTag)) points.Add(part.transform.position);
        if (points.Count == 0) return;

        Vector3 last = end.transform.position;
        points.Sort((a, b) => (b - last).sqrMagnitude.CompareTo((a - last).sqrMagnitude));
        points.Add(last);
        for (int i = 0; i < points.Count; i++) points[i] += Vector3.up * EnemyLineOffset;

        // Har man själv lagt en Zipline på samma lina gäller den
        Vector3 middle = points[points.Count / 2];
        foreach (Zipline line in active)
            if (line.path != null && line.path.Nearest(middle, out _) < 3f) return;

        Zipline added = new GameObject("Zipline (fiendernas lina)").AddComponent<Zipline>();
        added.isEnemyLine = true;
        added.SetPoints(points);
    }

#if UNITY_EDITOR
    // Körs när skriptet läggs till i editorn
    void Reset()
    {
        if (transform.childCount > 1) return;

        AddPoint("Start", transform.position);
        AddPoint("Slut", transform.position + new Vector3(0f, -3f, 10f));
    }

    void AddPoint(string label, Vector3 position)
    {
        GameObject point = new GameObject(label);
        UnityEditor.Undo.RegisterCreatedObjectUndo(point, "Zipline");
        point.transform.position = position;
        point.transform.SetParent(transform, true);
    }

    void OnDrawGizmos()
    {
        ZiplinePath shown = path;
        if (!Application.isPlaying)
        {
            List<Vector3> points = new List<Vector3>();
            foreach (Transform child in transform) points.Add(child.position);
            shown = points.Count > 1 ? new ZiplinePath(points) : null;
        }
        if (shown == null) return;

        Gizmos.color = Color.green;
        Gizmos.DrawSphere(shown.PointAt(0f), 0.25f);
        for (float at = 0f; at < shown.Length; at += 0.5f)
            Gizmos.DrawLine(shown.PointAt(at), shown.PointAt(at + 0.5f));
        Gizmos.color = Color.red;
        Gizmos.DrawSphere(shown.PointAt(shown.Length), 0.25f);
    }
#endif
}

/// <summary>En mjuk bana genom ett antal punkter, mätt i meter från den högsta änden.</summary>
public class ZiplinePath
{
    const int StepsPerSegment = 12;

    readonly List<Vector3> samples = new List<Vector3>();
    readonly List<float> lengths = new List<float>();

    public float Length => lengths[lengths.Count - 1];

    public ZiplinePath(List<Vector3> points)
    {
        List<Vector3> p = new List<Vector3>(points);
        if (p[p.Count - 1].y > p[0].y) p.Reverse();

        for (int i = 0; i < p.Count - 1; i++)
        {
            Vector3 before = i > 0 ? p[i - 1] : p[i] * 2f - p[i + 1];
            Vector3 after = i < p.Count - 2 ? p[i + 2] : p[i + 1] * 2f - p[i];
            for (int step = 0; step < StepsPerSegment; step++)
                AddSample(CatmullRom(before, p[i], p[i + 1], after, step / (float)StepsPerSegment));
        }
        AddSample(p[p.Count - 1]);
    }

    void AddSample(Vector3 point)
    {
        lengths.Add(samples.Count == 0 ? 0f : Length + Vector3.Distance(samples[samples.Count - 1], point));
        samples.Add(point);
    }

    static Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        return (b * 2f + (c - a) * t + (a * 2f - b * 5f + c * 4f - d) * (t * t) + (b * 3f - a - c * 3f + d) * (t * t * t)) * 0.5f;
    }

    public Vector3 PointAt(float distance)
    {
        int i = Segment(distance);
        float span = lengths[i + 1] - lengths[i];
        float t = span > 0f ? Mathf.Clamp((distance - lengths[i]) / span, 0f, 1f) : 0f;
        return samples[i] + (samples[i + 1] - samples[i]) * t;
    }

    public Vector3 DirectionAt(float distance)
    {
        return (PointAt(Mathf.Min(distance + 0.25f, Length)) - PointAt(Mathf.Max(distance - 0.25f, 0f))).normalized;
    }

    int Segment(float distance)
    {
        int i = 0;
        while (i < samples.Count - 2 && lengths[i + 1] < distance) i++;
        return i;
    }

    /// <summary>Avståndet till linan, och hur långt in på den närmaste punkten ligger.</summary>
    public float Nearest(Vector3 position, out float along)
    {
        float best = float.MaxValue;
        along = 0f;
        for (int i = 0; i < samples.Count - 1; i++)
        {
            Vector3 step = samples[i + 1] - samples[i];
            float t = step.sqrMagnitude > 0f ? Mathf.Clamp(Vector3.Dot(position - samples[i], step) / step.sqrMagnitude, 0f, 1f) : 0f;
            float gap = Vector3.Distance(position, samples[i] + step * t);
            if (gap >= best) continue;
            best = gap;
            along = lengths[i] + (lengths[i + 1] - lengths[i]) * t;
        }
        return best;
    }
}
