using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Diset som Ratchet faller genom, raketerna som skjuts mot dem, explosionerna och elden under robotarnas
/// fötter när de bromsar.
/// ShipFreefall skapar allt när hoppet börjar, så skriptet behöver inte läggas på något.
/// </summary>
public class RangerFallEffects : MonoBehaviour
{
    const int PuffCount = 26;

    Material fire, mist, cloudy;
    Texture2D puffTexture;
    Transform veil;
    MeshRenderer veilPart;
    readonly List<Transform> puffs = new List<Transform>();
    readonly List<Vector3> places = new List<Vector3>(); // räknat från kameran
    readonly List<Mesh> meshes = new List<Mesh>();
    MaterialPropertyBlock shade;

    sealed class Rocket
    {
        public Transform body, target;
        public Vector3 from, to;
        public float age, life;
        public TrailRenderer smoke;
    }

    readonly List<Rocket> rockets = new List<Rocket>();
    Material blast, steel, flame;
    Mesh rocketMesh, ringMesh;

    void Awake()
    {
        fire = new Material(Resources.Load<Shader>("RangerShipGlow"));
        mist = new Material(fire);
        mist.SetFloat("_Soft", 0f);
        mist.SetFloat("_DstBlend", (float) UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        puffTexture = RangerShipDeparture.CloudTexture();
        blast = new Material(fire) { mainTexture = puffTexture };
        blast.SetFloat("_Soft", 0f);
        cloudy = new Material(mist) { mainTexture = puffTexture };

        // Täcker det som är bakom i stället för att bara lysa upp det, annars syns den inte mot ljus sand
        flame = new Material(fire);
        flame.SetFloat("_DstBlend", (float) UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        shade = new MaterialPropertyBlock();
    }

    void OnDestroy()
    {
        Destroy(fire);
        Destroy(mist);
        Destroy(cloudy);
        Destroy(blast);
        Destroy(steel);
        Destroy(flame);
        Destroy(puffTexture);
        foreach (Mesh mesh in meshes) Destroy(mesh);
    }

    // ---------------------------------------------------------------- diset

    /// <summary>Dis framför kameran: ett jämnt täcke bakom Ratchet och molntussar som han far förbi.</summary>
    public void Haze(Transform eye, float behind, float thick, float speed)
    {
        if (veil == null) MakeHaze();
        bool on = thick > 0.01f;
        veil.gameObject.SetActive(on);
        veil.SetPositionAndRotation(eye.position + eye.forward * behind, eye.rotation);
        veil.localScale = Vector3.one * (behind * 4f);
        Tint(veilPart, thick);

        for (int i = 0; i < puffs.Count; i++)
        {
            Transform puff = puffs[i];
            puff.gameObject.SetActive(on);
            if (!on) continue;

            // Från långt under kameran och förbi den
            Vector3 at = places[i];
            at.z -= speed * Time.deltaTime;
            if (at.z < 1f) at.z += 90f;
            places[i] = at;
            puff.SetPositionAndRotation(eye.TransformPoint(at), eye.rotation);
            Tint(puff.GetComponent<MeshRenderer>(), thick * Mathf.Clamp01((at.z - 1f) / 8f) * Mathf.Clamp01((90f - at.z) / 25f));
        }
    }

    void Tint(MeshRenderer part, float alpha)
    {
        shade.SetColor("_Color", new Color(1f, 1f, 1f, alpha));
        part.SetPropertyBlock(shade);
    }

    void MakeHaze()
    {
        Color color = RenderSettings.fog ? RenderSettings.fogColor : new Color(0.8f, 0.7f, 0.53f);
        color.a = 0.93f;
        veil = Sheet("Haze", color, mist, 0, out veilPart);

        for (int i = 0; i < PuffCount; i++)
        {
            Color light = color * Random.Range(0.92f, 1.12f);
            light.a = Random.Range(0.25f, 0.55f);
            Transform puff = Sheet("Mist", light, cloudy, 1, out _);
            float side = Random.Range(4f, 26f), turn = Random.Range(0f, Mathf.PI * 2f);
            places.Add(new Vector3(Mathf.Cos(turn) * side, Mathf.Sin(turn) * side, 90f * i / PuffCount));
            puff.localScale = new Vector3(Random.Range(14f, 30f), Random.Range(9f, 18f), 1f);
            puffs.Add(puff);
        }
    }

    Transform Sheet(string called, Color color, Material material, int order, out MeshRenderer part)
    {
        var sheet = new GameObject(called).transform;
        sheet.SetParent(transform, false);
        var mesh = new Mesh { name = called };
        mesh.SetVertices(new List<Vector3> { new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f) });
        mesh.SetUVs(0, new List<Vector2> { new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f) });
        mesh.SetColors(new List<Color> { color, color, color, color });
        mesh.SetTriangles(new[] { 0, 1, 2, 1, 3, 2 }, 0);
        meshes.Add(mesh);
        sheet.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        part = sheet.gameObject.AddComponent<MeshRenderer>();
        part.sharedMaterial = material;
        part.sortingOrder = order;
        part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return sheet;
    }

    // ---------------------------------------------------------------- raketerna

    /// <summary>En raket nerifrån som når fram efter så många sekunder. Med ett mål träffar den det, annars flyger den förbi.</summary>
    public void Launch(Vector3 from, Vector3 to, Transform target, float seconds)
    {
        if (rocketMesh == null) MakeRocket();
        var body = new GameObject("Rocket").transform;
        body.SetParent(transform, false);
        body.position = from;
        body.gameObject.AddComponent<MeshFilter>().sharedMesh = rocketMesh;
        body.gameObject.AddComponent<MeshRenderer>().sharedMaterial = steel;

        var tail = new GameObject("Rocket smoke").transform;
        tail.SetParent(transform, false);
        tail.position = from;
        var smoke = tail.gameObject.AddComponent<TrailRenderer>();
        smoke.sharedMaterial = cloudy; // mjuk i kanterna
        smoke.time = 1.1f;
        smoke.minVertexDistance = 0.6f;
        smoke.widthCurve = new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.5f));
        smoke.startColor = new Color(1f, 0.97f, 0.92f, 0.55f);
        smoke.endColor = new Color(1f, 0.97f, 0.92f, 0f);
        smoke.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rockets.Add(new Rocket { body = body, target = target, from = from, to = to, life = Mathf.Max(0.3f, seconds), smoke = smoke });
    }

    void Update()
    {
        for (int i = rockets.Count - 1; i >= 0; i--)
        {
            Rocket rocket = rockets[i];
            rocket.age += Time.deltaTime;
            if (rocket.target != null) rocket.to = rocket.target.position;
            Vector3 at = Vector3.LerpUnclamped(rocket.from, rocket.to, rocket.age / rocket.life);
            Vector3 way = at - rocket.body.position;
            if (way.sqrMagnitude > 0.0001f) rocket.body.rotation = Quaternion.LookRotation(way) * Quaternion.Euler(0f, 0f, rocket.age * 200f);
            rocket.body.position = at;
            rocket.smoke.transform.position = at - rocket.body.forward * 0.8f;

            if (rocket.age < rocket.life * (rocket.target != null ? 1f : 1.6f)) continue;
            Destroy(rocket.body.gameObject);
            rocket.smoke.autodestruct = true;
            rockets.RemoveAt(i);
        }
    }

    /// <summary>Mörkgrön kropp med fyra fenor och ljus nos.</summary>
    void MakeRocket()
    {
        steel = new Material(mist);
        steel.SetFloat("_SrcBlend", (float) UnityEngine.Rendering.BlendMode.One);
        steel.SetFloat("_DstBlend", (float) UnityEngine.Rendering.BlendMode.Zero);

        var points = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        Vector2[] outline = { new Vector2(0.1f, -0.75f), new Vector2(0.2f, -0.6f), new Vector2(0.2f, 0.35f), new Vector2(0.16f, 0.55f), new Vector2(0f, 0.85f) };
        Color green = new Color(0.13f, 0.2f, 0.15f), pale = new Color(0.78f, 0.74f, 0.68f);
        const int Sides = 10;
        for (int ring = 0; ring < outline.Length - 1; ring++)
        {
            for (int side = 0; side < Sides; side++)
            {
                Color color = (ring >= 2 ? pale : green) * (0.75f + 0.35f * Mathf.Sin(side * Mathf.PI * 2f / Sides));
                color.a = 1f;
                Vector3 a = Round(outline[ring], side, Sides), b = Round(outline[ring], side + 1, Sides);
                Vector3 c = Round(outline[ring + 1], side, Sides), d = Round(outline[ring + 1], side + 1, Sides);
                AddFace(points, colors, indices, color, a, b, c, d);
            }
        }

        for (int fin = 0; fin < 4; fin++)
        {
            Quaternion turn = Quaternion.Euler(0f, 0f, fin * 90f);
            AddFace(points, colors, indices, green * 1.25f + Color.black, turn * new Vector3(0.15f, 0f, -0.75f), turn * new Vector3(0.62f, 0f, -0.85f), turn * new Vector3(0.18f, 0f, 0.05f), turn * new Vector3(0.6f, 0f, -0.5f));
        }

        rocketMesh = new Mesh { name = "Rocket" };
        rocketMesh.SetVertices(points);
        rocketMesh.SetColors(colors);
        rocketMesh.SetNormals(points);
        rocketMesh.SetUVs(0, new List<Vector2>(new Vector2[points.Count]));
        rocketMesh.SetTriangles(indices, 0);
        meshes.Add(rocketMesh);
    }

    static Vector3 Round(Vector2 outline, int side, int sides)
    {
        float angle = side * Mathf.PI * 2f / sides;
        return new Vector3(Mathf.Cos(angle) * outline.x, Mathf.Sin(angle) * outline.x, outline.y);
    }

    static void AddFace(List<Vector3> points, List<Color> colors, List<int> indices, Color color, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int start = points.Count;
        points.AddRange(new[] { a, b, c, d });
        for (int i = 0; i < 4; i++) colors.Add(color);
        // Båda sidorna, så att fenorna syns från alla håll
        indices.AddRange(new[] { start, start + 1, start + 2, start + 1, start + 3, start + 2, start, start + 2, start + 1, start + 1, start + 2, start + 3 });
    }

    // ---------------------------------------------------------------- explosionen

    /// <summary>Eldklot, gnistor och en ring som växer. Faller med i samma fart som de andra.</summary>
    public void Explode(Vector3 at, float speed)
    {
        StartCoroutine(Blast(at, speed));
    }

    System.Collections.IEnumerator Blast(Vector3 at, float speed)
    {
        var root = new GameObject("Explosion").transform;
        root.SetParent(transform, false);
        root.position = at;
        Particles(root, 46, 0.45f, 0.95f, 1.8f, 4.4f, 2f, 7f, new Color(1f, 0.85f, 0.5f), new Color(1f, 0.36f, 0.06f));
        Particles(root, 60, 0.5f, 1.1f, 0.1f, 0.28f, 8f, 20f, new Color(1f, 0.95f, 0.7f), new Color(1f, 0.5f, 0.1f));

        if (ringMesh == null) MakeRing();
        var ring = new GameObject("Ring").transform;
        ring.SetParent(root, false);
        ring.localRotation = Quaternion.Euler(80f, 0f, 0f);
        ring.gameObject.AddComponent<MeshFilter>().sharedMesh = ringMesh;
        var part = ring.gameObject.AddComponent<MeshRenderer>();
        part.sharedMaterial = blast;
        part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        for (float t = 0f; t < 1.3f; t += Time.deltaTime)
        {
            root.position += Vector3.down * (speed * Time.deltaTime);
            ring.localScale = Vector3.one * (1f + 16f * Mathf.Sqrt(t));
            Tint(part, Mathf.Clamp01(1f - t / 0.65f));
            yield return null;
        }

        Destroy(root.gameObject);
    }

    void Particles(Transform root, int count, float shortest, float longest, float small, float big, float slow, float fast, Color hot, Color cool)
    {
        var made = new GameObject("Fire");
        made.transform.SetParent(root, false);
        var system = made.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(shortest, longest);
        main.startSize = new ParticleSystem.MinMaxCurve(small, big);
        main.startSpeed = new ParticleSystem.MinMaxCurve(slow, fast);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short) count) });
        var shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.5f;
        var color = system.colorOverLifetime;
        color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(hot, 0f), new GradientColorKey(cool, 0.55f), new GradientColorKey(cool * 0.5f, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
        color.color = fade;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.45f, 1f, 1.25f));
        var look = made.GetComponent<ParticleSystemRenderer>();
        look.sharedMaterial = blast;
        look.sortingOrder = 2;
        look.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        system.Play();
    }

    void MakeRing()
    {
        const int Sides = 48;
        var points = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        float[] rings = { 0.4f, 0.47f, 0.5f };
        for (int side = 0; side <= Sides; side++)
        {
            float angle = side * Mathf.PI * 2f / Sides;
            for (int i = 0; i < 3; i++)
            {
                points.Add(new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * rings[i]);
                colors.Add(new Color(1f, 0.72f, 0.3f, i == 1 ? 1f : 0f));
                uvs.Add(new Vector2(0.5f, 0.5f)); // mitt i molnet, där det är helt fyllt
            }
            if (side == Sides) break;
            for (int i = 0; i < 2; i++)
            {
                int a = side * 3 + i;
                indices.AddRange(new[] { a, a + 1, a + 3, a + 1, a + 4, a + 3 });
            }
        }

        ringMesh = new Mesh { name = "Ring" };
        ringMesh.SetVertices(points);
        ringMesh.SetColors(colors);
        ringMesh.SetNormals(new List<Vector3>(points.ConvertAll(_ => Vector3.forward)));
        ringMesh.SetUVs(0, uvs);
        ringMesh.SetTriangles(indices, 0);
        meshes.Add(ringMesh);
    }

    // ---------------------------------------------------------------- elden

    /// <summary>En låga under varje fot. Måtten är i meter, vilken storlek roboten än har.</summary>
    public Transform[] MakeJets(Transform robot, float feet, float apart)
    {
        Mesh shape = FlameMesh();
        var feetPlace = new GameObject("Landing jets").transform;
        feetPlace.SetParent(robot, false);
        feetPlace.localScale = Vector3.one / Mathf.Max(0.01f, robot.lossyScale.y);
        var jets = new Transform[2];
        for (int i = 0; i < 2; i++)
        {
            jets[i] = new GameObject("Landing jet").transform;
            jets[i].SetParent(feetPlace, false);
            jets[i].localPosition = new Vector3((i * 2 - 1) * apart, feet, 0f);
            jets[i].localRotation = Quaternion.Euler(90f, 0f, 0f);
            jets[i].gameObject.AddComponent<MeshFilter>().sharedMesh = shape;
            var part = jets[i].gameObject.AddComponent<MeshRenderer>();
            part.sharedMaterial = flame;
            part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        Burn(jets, 0f);
        return jets;
    }

    public static void Burn(Transform[] jets, float power)
    {
        foreach (Transform jet in jets)
        {
            jet.gameObject.SetActive(power > 0.02f);
            float wide = Mathf.Lerp(1f, 1.9f, power) * Random.Range(0.9f, 1.1f);
            jet.localScale = new Vector3(wide, wide, Mathf.Max(0.02f, power * Random.Range(1.3f, 1.8f)));
        }
    }

    /// <summary>Koner i varandra som breddas nedåt: gulvit kärna, orange utanför.</summary>
    Mesh FlameMesh()
    {
        const int Sides = 18, Rings = 8;
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        Color[] layers = { new Color(1f, 0.3f, 0.03f), new Color(1f, 0.58f, 0.08f), new Color(1f, 0.92f, 0.55f) };

        for (int layer = 0; layer < layers.Length; layer++)
        {
            float wide = 0.36f - 0.09f * layer, length = 1.5f - 0.3f * layer;
            int start = points.Count;
            for (int ring = 0; ring <= Rings; ring++)
            {
                float k = ring / (float) Rings;
                float r = wide * (0.6f + 0.9f * k - 0.7f * k * k);
                Color color = layers[layer];
                color.a = Mathf.Pow(1f - k, 1.2f);
                for (int side = 0; side < Sides; side++)
                {
                    float angle = side * Mathf.PI * 2f / Sides;
                    var away = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                    points.Add(away * r + Vector3.forward * (length * k));
                    normals.Add(away);
                    colors.Add(color);
                    if (ring == Rings) continue;
                    int a = start + ring * Sides + side, b = start + ring * Sides + (side + 1) % Sides;
                    indices.AddRange(new[] { a, b, a + Sides, b, b + Sides, a + Sides });
                }
            }
        }

        var mesh = new Mesh { name = "Landing jet" };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetColors(colors);
        mesh.SetUVs(0, new List<Vector2>(new Vector2[points.Count]));
        mesh.SetTriangles(indices, 0);
        meshes.Add(mesh);
        return mesh;
    }
}
