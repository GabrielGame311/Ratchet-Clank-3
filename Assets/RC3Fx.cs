using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Effekterna från Ratchet & Clank 3: Thyrra-strålen, Shock Blastern, granatens blå våg, explosionerna,
/// rangers som försvinner i blått och vapnen som går upp i nivå.
/// Allt byggs i koden. Skriptet behöver inte läggas på något, anropa bara t.ex. RC3Fx.Explosion(plats, 1f).
/// </summary>
public class RC3Fx : MonoBehaviour
{
    static RC3Fx self;
    static Material glow, cloud, smoke, flat;
    static Mesh ringMesh, ballMesh;
    static MaterialPropertyBlock block;

    static RC3Fx Self
    {
        get
        {
            if (self == null)
            {
                self = new GameObject("RC3 effects").AddComponent<RC3Fx>();
                self.Make();
            }

            return self;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Forget() => self = null;

    readonly List<Object> made = new List<Object>();

    void OnDestroy()
    {
        foreach (Object one in made) Destroy(one);
    }

    T Keep<T>(T one) where T : Object
    {
        made.Add(one);
        return one;
    }

    void Make()
    {
        block = new MaterialPropertyBlock();
        Texture2D spot = Keep(Spot()), puff = Keep(RangerShipDeparture.CloudTexture());
        glow = Keep(new Material(Resources.Load<Shader>("RangerShipGlow")) { mainTexture = spot });
        glow.SetFloat("_Soft", 0f);
        cloud = Keep(new Material(glow) { mainTexture = puff });
        smoke = Keep(new Material(cloud));
        smoke.SetFloat("_DstBlend", (float) BlendMode.OneMinusSrcAlpha);
        flat = Keep(new Material(glow) { mainTexture = null });
        ringMesh = Keep(RingMesh());
        ballMesh = Keep(BallMesh());
    }

    static Texture2D Spot()
    {
        const int Size = 64;
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Spot", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color[Size * Size];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float far = new Vector2(x + 0.5f - Size / 2f, y + 0.5f - Size / 2f).magnitude / (Size / 2f);
            float light = Mathf.Clamp01(1f - far);
            pixels[y * Size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(light * light * 1.6f));
        }

        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    /// <summary>Platt ring med radien 1, mjuk åt båda hållen.</summary>
    static Mesh RingMesh()
    {
        const int Sides = 56;
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        float[] far = { 0.62f, 0.93f, 1f };
        for (int side = 0; side <= Sides; side++)
        {
            float angle = side * Mathf.PI * 2f / Sides;
            for (int i = 0; i < 3; i++)
            {
                points.Add(new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * far[i]);
                normals.Add(Vector3.up);
                colors.Add(new Color(1f, 1f, 1f, i == 1 ? 1f : 0f));
            }

            if (side == Sides) break;
            for (int i = 0; i < 2; i++)
            {
                int a = side * 3 + i;
                indices.AddRange(new[] { a, a + 1, a + 3, a + 1, a + 4, a + 3 });
            }
        }

        return Build("Ring", points, normals, colors, indices);
    }

    static Mesh BallMesh()
    {
        const int Sides = 24, Rows = 12;
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        for (int row = 0; row <= Rows; row++)
        for (int side = 0; side <= Sides; side++)
        {
            float up = row * Mathf.PI / Rows, round = side * Mathf.PI * 2f / Sides;
            var at = new Vector3(Mathf.Sin(up) * Mathf.Cos(round), Mathf.Cos(up), Mathf.Sin(up) * Mathf.Sin(round));
            points.Add(at);
            normals.Add(at);
            colors.Add(Color.white);
            if (row == Rows || side == Sides) continue;
            int a = row * (Sides + 1) + side;
            indices.AddRange(new[] { a, a + 1, a + Sides + 1, a + 1, a + Sides + 2, a + Sides + 1 });
        }

        return Build("Ball", points, normals, colors, indices);
    }

    static Mesh Build(string called, List<Vector3> points, List<Vector3> normals, List<Color> colors, List<int> indices)
    {
        var mesh = new Mesh { name = called };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetColors(colors);
        mesh.SetUVs(0, new List<Vector2>(new Vector2[points.Count]));
        mesh.SetTriangles(indices, 0);
        return mesh;
    }

    // ---------------------------------------------------------------- byggstenarna

    struct Sparks
    {
        public int count;
        public float shortest, longest, small, big, slow, fast, gravity, radius, cone, stretch, drag, grow;
        public Color hot, cool;
        public Material look;
        public bool dark;
    }

    static ParticleSystem Emit(Vector3 at, Quaternion turn, Transform parent, Sparks s)
    {
        var place = new GameObject("Sparks");
        place.transform.SetParent(parent != null ? parent : Self.transform, true);
        place.transform.SetPositionAndRotation(at, turn);
        place.transform.localScale = Vector3.one;
        var system = place.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.startLifetime = new ParticleSystem.MinMaxCurve(s.shortest, s.longest);
        main.startSize = new ParticleSystem.MinMaxCurve(s.small, s.big);
        main.startSpeed = new ParticleSystem.MinMaxCurve(s.slow, s.fast);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = s.gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(10, s.count);
        main.stopAction = ParticleSystemStopAction.Destroy;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short) s.count) });
        var shape = system.shape;
        shape.shapeType = s.cone > 0f ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
        shape.angle = s.cone;
        shape.radius = Mathf.Max(0.01f, s.radius);
        if (s.drag > 0f)
        {
            var slowing = system.limitVelocityOverLifetime;
            slowing.enabled = true;
            slowing.limit = 0f;
            slowing.dampen = 0f;
            slowing.drag = s.drag;
        }

        var color = system.colorOverLifetime;
        color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(s.hot, 0f), new GradientColorKey(s.cool, 0.5f), new GradientColorKey(s.dark ? s.cool : s.cool * 0.5f, 1f) },
            new[] { new GradientAlphaKey(s.hot.a, 0f), new GradientAlphaKey(s.cool.a * 0.85f, 0.4f), new GradientAlphaKey(0f, 1f) });
        color.color = fade;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, s.grow <= 0f ? 1f : s.grow));
        var look = place.GetComponent<ParticleSystemRenderer>();
        look.sharedMaterial = s.look;
        look.sortingOrder = s.dark ? 1 : 2;
        look.shadowCastingMode = ShadowCastingMode.Off;
        look.receiveShadows = false;
        if (s.stretch > 0f)
        {
            look.renderMode = ParticleSystemRenderMode.Stretch;
            look.lengthScale = 1f;
            look.velocityScale = s.stretch;
        }

        system.Play();
        return system;
    }

    static MeshRenderer Part(Mesh mesh, Material material, Vector3 at, Quaternion turn, Transform parent = null)
    {
        var place = new GameObject(mesh.name);
        place.transform.SetParent(parent != null ? parent : Self.transform, true);
        place.transform.SetPositionAndRotation(at, turn);
        place.AddComponent<MeshFilter>().sharedMesh = mesh;
        var part = place.AddComponent<MeshRenderer>();
        part.sharedMaterial = material;
        part.shadowCastingMode = ShadowCastingMode.Off;
        part.receiveShadows = false;
        part.sortingOrder = 2;
        return part;
    }

    static void Tint(Renderer part, Color color)
    {
        block.SetColor("_Color", color);
        part.SetPropertyBlock(block);
    }

    /// <summary>Ring eller klot som växer och tonar bort.</summary>
    static IEnumerator Grow(MeshRenderer part, Color color, float from, float to, float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            float k = t / seconds, open = 1f - (1f - k) * (1f - k);
            part.transform.localScale = Vector3.one * Mathf.Lerp(from, to, open);
            Color now = color;
            now.a *= 1f - k * k;
            Tint(part, now);
            yield return null;
        }

        Destroy(part.gameObject);
    }

    static IEnumerator Flash(Vector3 at, Color color, float strength, float range, float seconds)
    {
        var place = new GameObject("Flash");
        place.transform.SetParent(Self.transform, false);
        place.transform.position = at;
        var light = place.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.range = range;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            light.intensity = strength * (1f - t / seconds);
            yield return null;
        }

        Destroy(place);
    }

    static void Ring(Vector3 at, Quaternion turn, Color color, float from, float to, float seconds) =>
        Self.StartCoroutine(Grow(Part(ringMesh, flat, at, turn), color, from, to, seconds));

    static void Ball(Vector3 at, Color color, float from, float to, float seconds) =>
        Self.StartCoroutine(Grow(Part(ballMesh, flat, at, Quaternion.identity), color, from, to, seconds));

    static void Light(Vector3 at, Color color, float strength, float range, float seconds) =>
        Self.StartCoroutine(Flash(at, color, strength, range, seconds));

    /// <summary>Stor ljusfläck som sitter stilla och tonar bort.</summary>
    static void Bloom(Vector3 at, Color color, float size, float seconds, Transform parent = null) => Emit(at, Quaternion.identity, parent, new Sparks
    {
        count = 1, shortest = seconds, longest = seconds, small = size, big = size, hot = Color.Lerp(color, Color.white, 0.5f), cool = color, look = glow, grow = 1.3f
    });

    // ---------------------------------------------------------------- explosionen

    /// <summary>Fiende som sprängs: gulorange eldklot, röd tryckvåg, liggande eldring, gnistor och delar som ryker.</summary>
    public static void Explosion(Vector3 at, float size = 1f)
    {
        _ = Self;
        Bloom(at, new Color(1f, 0.75f, 0.35f, 1f), 7f * size, 0.28f);
        Emit(at, Quaternion.identity, null, new Sparks
        {
            count = 26, shortest = 0.35f, longest = 0.8f, small = 1.1f * size, big = 2.6f * size, slow = 1f * size, fast = 5f * size, drag = 2f, radius = 0.35f * size,
            hot = new Color(1f, 0.88f, 0.5f, 1f), cool = new Color(1f, 0.38f, 0.06f, 1f), look = cloud, grow = 1.5f
        });
        Emit(at, Quaternion.identity, null, new Sparks
        {
            count = 12, shortest = 0.8f, longest = 1.6f, small = 1.2f * size, big = 2.2f * size, slow = 0.6f, fast = 2.4f * size, gravity = -0.12f, drag = 1.5f, radius = 0.5f * size,
            hot = new Color(0.32f, 0.24f, 0.2f, 0.7f), cool = new Color(0.16f, 0.14f, 0.13f, 0.55f), look = smoke, grow = 1.9f, dark = true
        });
        Emit(at, Quaternion.identity, null, new Sparks
        {
            count = 55, shortest = 0.35f, longest = 0.9f, small = 0.06f * size, big = 0.16f * size, slow = 7f * size, fast = 17f * size, gravity = 1.4f, stretch = 0.045f, radius = 0.2f,
            hot = new Color(1f, 0.97f, 0.75f, 1f), cool = new Color(1f, 0.55f, 0.12f, 1f), look = glow
        });
        Ring(at, Quaternion.identity, new Color(1f, 0.55f, 0.15f, 1f), 0.6f * size, 6.5f * size, 0.42f);
        Ball(at, new Color(1f, 0.16f, 0.08f, 0.32f), 0.5f * size, 3.4f * size, 0.26f);
        Light(at, new Color(1f, 0.6f, 0.25f), 7f, 14f * size, 0.45f);
        for (int i = 0; i < 6; i++) Self.StartCoroutine(Scrap(at, size));
    }

    /// <summary>Brinnande bit som flyger iväg med ett spår av eld och rök efter sig.</summary>
    static IEnumerator Scrap(Vector3 at, float size)
    {
        var piece = new GameObject("Scrap").transform;
        piece.SetParent(Self.transform, false);
        piece.position = at;
        var trail = piece.gameObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = cloud;
        trail.time = 0.45f;
        trail.minVertexDistance = 0.15f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.38f * size), new Keyframe(1f, 0.08f * size));
        trail.startColor = new Color(1f, 0.75f, 0.3f, 1f);
        trail.endColor = new Color(0.9f, 0.2f, 0.05f, 0f);
        trail.shadowCastingMode = ShadowCastingMode.Off;
        Vector3 way = Random.onUnitSphere;
        way.y = Mathf.Abs(way.y) + 0.45f;
        way = way.normalized * Random.Range(7f, 12f) * Mathf.Sqrt(size);
        float life = Random.Range(0.6f, 1.05f);
        for (float t = 0f; t < life; t += Time.deltaTime)
        {
            way += Physics.gravity * (1.3f * Time.deltaTime);
            piece.position += way * Time.deltaTime;
            yield return null;
        }

        trail.autodestruct = true;
        trail.emitting = false;
        Destroy(piece.gameObject, 0.6f);
    }

    // ---------------------------------------------------------------- granaten

    /// <summary>Rangers granat: blåvit blixt och en platt mörkblå och lila våg längs marken.</summary>
    public static void GrenadeWave(Vector3 at, float radius)
    {
        _ = Self;
        Vector3 up = at + Vector3.up * 0.25f;
        Bloom(up, new Color(0.6f, 0.8f, 1f, 1f), radius * 1.1f, 0.3f);
        Ring(up, Quaternion.identity, new Color(0.55f, 0.75f, 1f, 1f), 0.4f, radius, 0.38f);
        Ring(up + Vector3.up * 0.08f, Quaternion.identity, new Color(0.35f, 0.2f, 1f, 0.95f), 0.2f, radius * 0.82f, 0.55f);
        Ball(up, new Color(0.3f, 0.4f, 1f, 0.3f), 0.3f, radius * 0.45f, 0.3f);
        Emit(up, Quaternion.identity, null, new Sparks
        {
            count = 45, shortest = 0.3f, longest = 0.7f, small = 0.07f, big = 0.18f, slow = 6f, fast = 14f, gravity = 1f, stretch = 0.045f, radius = 0.2f,
            hot = Color.white, cool = new Color(0.4f, 0.6f, 1f, 1f), look = glow
        });
        Light(up, new Color(0.55f, 0.7f, 1f), 7f, radius * 2f, 0.4f);
    }

    // ---------------------------------------------------------------- Thyrra-strålen

    /// <summary>Glöden som samlas i mynningen innan strålen skjuts.</summary>
    /// <param name="shot">Tas skottet bort innan det är klart slutar mynningen ladda.</param>
    public static void Charge(Transform muzzle, Color color, float seconds, Component shot = null)
    {
        if (muzzle != null) Self.StartCoroutine(Charging(muzzle, color, seconds, shot, shot != null));
    }

    static IEnumerator Charging(Transform muzzle, Color color, float seconds, Component shot, bool owned)
    {
        for (float t = 0f; t < seconds && muzzle != null && (!owned || shot != null); t += 0.05f)
        {
            float k = 0.35f + 0.65f * t / seconds;
            Bloom(muzzle.position, color, 1.3f * k, 0.12f);
            Emit(muzzle.position, Quaternion.identity, null, new Sparks
            {
                count = 3, shortest = 0.12f, longest = 0.25f, small = 0.05f, big = 0.12f, slow = 0.5f, fast = 2.5f, radius = 0.25f * k, hot = Color.white, cool = color, look = glow
            });
            yield return new WaitForSeconds(0.05f);
        }
    }

    /// <summary>Tjock stråle som smalnar av till ett streck och försvinner. Är framme direkt, precis som i spelet.</summary>
    public static void Beam(Vector3 from, Vector3 to, Color color, bool hit, float thick = 0.5f)
    {
        Self.StartCoroutine(Shining(from, to, color, thick));
        Bloom(from, color, 2.4f * thick * 2f, 0.3f);
        Bloom(to, color, 3f * thick * 2f, 0.4f);
        Light(from, color, 4f, 8f, 0.3f);
        Vector3 back = (from - to).normalized;
        if (back == Vector3.zero) back = Vector3.up;
        Emit(from, Quaternion.LookRotation(-back), null, new Sparks
        {
            count = 14, shortest = 0.15f, longest = 0.35f, small = 0.06f, big = 0.16f, slow = 3f, fast = 8f, cone = 28f, stretch = 0.04f, radius = 0.08f, hot = Color.white, cool = color, look = glow
        });
        if (!hit) return;
        Light(to, color, 4f, 8f, 0.35f);
        Emit(to, Quaternion.LookRotation(back + Vector3.up * 0.4f), null, new Sparks
        {
            count = 34, shortest = 0.25f, longest = 0.65f, small = 0.06f, big = 0.17f, slow = 3f, fast = 11f, cone = 60f, gravity = 1.4f, stretch = 0.045f, radius = 0.1f,
            hot = Color.white, cool = color, look = glow
        });
    }

    static IEnumerator Shining(Vector3 from, Vector3 to, Color color, float thick)
    {
        LineRenderer outer = Line(from, to, 1), inner = Line(from, to, 3);
        const float Seconds = 0.75f;
        for (float t = 0f; t < Seconds; t += Time.deltaTime)
        {
            float k = t / Seconds;
            // Full tjocklek först, sedan ett allt tunnare streck
            float wide = k < 0.2f ? 1f : Mathf.Pow(1f - (k - 0.2f) / 0.8f, 2.2f);
            float flicker = Random.Range(0.88f, 1.08f);
            outer.widthMultiplier = thick * 2.1f * Mathf.Max(0.07f, wide) * flicker;
            inner.widthMultiplier = thick * 0.75f * Mathf.Max(0.07f, wide) * flicker;
            Color shine = color;
            shine.a = 0.95f * Mathf.Clamp01((1f - k) * 2.5f);
            outer.startColor = outer.endColor = shine;
            Color core = Color.Lerp(color, Color.white, 0.75f);
            core.a = shine.a;
            inner.startColor = inner.endColor = core;
            yield return null;
        }

        Destroy(outer.gameObject);
        Destroy(inner.gameObject);
    }

    static LineRenderer Line(Vector3 from, Vector3 to, int order)
    {
        var place = new GameObject("Beam");
        place.transform.SetParent(Self.transform, false);
        var line = place.AddComponent<LineRenderer>();
        line.sharedMaterial = Self.Streak();
        line.positionCount = 2;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.numCapVertices = 6;
        line.sortingOrder = order;
        line.shadowCastingMode = ShadowCastingMode.Off;
        return line;
    }

    Material streak;

    /// <summary>Mjuk tvärs över linjen, jämn längs med den.</summary>
    Material Streak()
    {
        if (streak != null) return streak;
        const int Size = 32;
        var texture = Keep(new Texture2D(1, Size, TextureFormat.RGBA32, false) { name = "Streak", wrapMode = TextureWrapMode.Clamp });
        for (int y = 0; y < Size; y++)
        {
            float far = Mathf.Abs((y + 0.5f) / Size * 2f - 1f);
            texture.SetPixel(0, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, (1f - far) * 1.5f)));
        }

        texture.Apply();
        streak = Keep(new Material(glow) { mainTexture = texture });
        return streak;
    }

    // ---------------------------------------------------------------- Shock Blastern

    /// <summary>Skottet: rosavit blixt i mynningen, strålar och en kon med vita och orangerosa gnistor.</summary>
    public static void ShockBlast(Vector3 at, Vector3 way, int level = 1)
    {
        _ = Self;
        Quaternion turn = Quaternion.LookRotation(way);
        float power = 1f + 0.12f * (level - 1);
        Color pink = new Color(1f, 0.62f, 0.55f, 1f);
        Bloom(at + way * 0.25f, pink, 2.1f * power, 0.16f);
        Bloom(at + way * 0.9f, new Color(1f, 0.5f, 0.35f, 0.7f), 1.7f * power, 0.2f);
        // Svansen ritas bakom gnistan, så de börjar en bit fram för att inte synas bakom mynningen
        Emit(at + way * 1.2f, turn, null, new Sparks
        {
            count = 60, shortest = 0.16f, longest = 0.42f, small = 0.07f, big = 0.17f * power, slow = 12f, fast = 30f * power, cone = 24f, stretch = 0.045f, drag = 1.2f, radius = 0.1f,
            hot = Color.white, cool = new Color(1f, 0.6f, 0.4f, 1f), look = glow
        });
        // Strålarna
        Emit(at + way * 2f, turn, null, new Sparks
        {
            count = 14, shortest = 0.08f, longest = 0.17f, small = 0.16f, big = 0.3f * power, slow = 24f, fast = 40f * power, cone = 20f, stretch = 0.05f, radius = 0.05f,
            hot = Color.white, cool = new Color(1f, 0.72f, 0.75f, 0.9f), look = glow
        });
        Emit(at + way * 0.4f, turn, null, new Sparks
        {
            count = 9, shortest = 0.18f, longest = 0.34f, small = 0.5f, big = 1.1f * power, slow = 3f, fast = 9f, cone = 22f, drag = 3f, radius = 0.1f,
            hot = new Color(1f, 0.9f, 0.85f, 0.8f), cool = new Color(1f, 0.45f, 0.35f, 0.5f), look = cloud, grow = 1.8f
        });
        Light(at + way * 0.5f, new Color(1f, 0.75f, 0.65f), 6f, 10f * power, 0.22f);
    }

    /// <summary>Där hagelsvärmen träffar.</summary>
    public static void ShockHit(Vector3 at, Vector3 way)
    {
        _ = Self;
        Bloom(at, new Color(1f, 0.75f, 0.6f, 1f), 1.9f, 0.2f);
        Emit(at, Quaternion.LookRotation(Vector3.up - way * 0.6f), null, new Sparks
        {
            count = 26, shortest = 0.2f, longest = 0.55f, small = 0.05f, big = 0.14f, slow = 3f, fast = 11f, cone = 55f, gravity = 1.6f, stretch = 0.045f, radius = 0.15f,
            hot = Color.white, cool = new Color(1f, 0.6f, 0.3f, 1f), look = glow
        });
    }

    // ---------------------------------------------------------------- försvinna

    /// <summary>Hela kroppen lyser blålila, sprakar och är sedan borta. Objektet stängs av, det förstörs inte.</summary>
    public static void Vanish(GameObject who)
    {
        if (who == null) return;
        RC3Sounds.Play("Teleport", who.transform.position + Vector3.up);
        Self.StartCoroutine(Vanishing(who));
    }

    static IEnumerator Vanishing(GameObject who)
    {
        var parts = new List<Renderer>();
        foreach (Renderer part in who.GetComponentsInChildren<Renderer>())
            if (part.enabled && (part is SkinnedMeshRenderer || part is MeshRenderer)) parts.Add(part);
        if (parts.Count == 0)
        {
            who.SetActive(false);
            yield break;
        }

        // Ljuset sitter längs skelettet, så att det följer armar och ben
        var bones = new List<(Transform a, Transform b)>();
        foreach (Renderer part in parts)
        {
            if (!(part is SkinnedMeshRenderer skin)) continue;
            foreach (Transform bone in skin.bones)
                if (bone != null && bone.parent != null && bone.parent != who.transform && Vector3.Distance(bone.position, bone.parent.position) < 2f) bones.Add((bone, bone.parent));
        }

        Bounds size = parts[0].bounds;
        foreach (Renderer part in parts) size.Encapsulate(part.bounds);
        float tall = Mathf.Clamp(size.size.y, 1f, 5f);
        Color blue = new Color(0.2f, 0.24f, 1f, 1f), violet = new Color(0.5f, 0.3f, 1f, 1f);

        ParticleSystem halo = Emit(size.center, Quaternion.identity, null, new Sparks
        {
            count = 1, shortest = 0.2f, longest = 0.34f, small = 0.01f, big = 0.02f, hot = new Color(0.32f, 0.38f, 1f, 1f), cool = blue, look = cloud, grow = 0.7f
        });
        var setup = halo.main;
        setup.maxParticles = 1200;
        setup.stopAction = ParticleSystemStopAction.None;

        const float Seconds = 1.25f, Gone = 0.85f;
        Camera eye = Camera.main;
        bool shown = true;
        float due = 0f;
        for (float t = 0f; t < Seconds && who != null; t += Time.deltaTime)
        {
            float k = t / Seconds;
            // Blir starkare och starkare, och dör ut när kroppen är borta
            due += Time.deltaTime * (shown ? Mathf.Lerp(180f, 900f, k / Gone) : 160f);
            for (; due > 1f; due -= 1f)
            {
                Vector3 at;
                if (bones.Count > 0)
                {
                    var bone = bones[Random.Range(0, bones.Count)];
                    if (bone.a == null || bone.b == null) continue;
                    at = Vector3.Lerp(bone.a.position, bone.b.position, Random.value);
                }
                else at = size.center + Vector3.Scale(Random.insideUnitSphere, size.extents * 0.7f);

                // Framför kroppen sett från kameran, annars döljs ljuset av den
                if (eye != null) at += (eye.transform.position - at).normalized * (0.2f * tall);
                bool spark = Random.value < 0.22f;
                halo.Emit(new ParticleSystem.EmitParams
                {
                    position = at + Random.insideUnitSphere * (0.1f * tall),
                    velocity = Random.insideUnitSphere * (spark ? 1.6f : 0.25f) + Vector3.up * 0.2f,
                    startSize = tall * (spark ? Random.Range(0.02f, 0.05f) : Random.Range(0.09f, 0.2f)),
                    startColor = Color.Lerp(Color.white, violet, Random.value * 0.6f)
                }, 1);
            }

            if (shown && k >= Gone)
            {
                shown = false;
                Light(size.center, blue, 4f, 7f, 0.35f);
                foreach (Renderer part in parts)
                    if (part != null) part.enabled = false;
            }

            yield return null;
        }

        if (who != null)
        {
            who.SetActive(false);
            foreach (Renderer part in parts)
                if (part != null) part.enabled = true;
        }

        Emit(size.center, Quaternion.identity, null, new Sparks
        {
            count = 7, shortest = 0.5f, longest = 1f, small = 0.25f, big = 0.6f, slow = 0.2f, fast = 0.8f, gravity = -0.1f, radius = tall * 0.25f,
            hot = new Color(0.12f, 0.13f, 0.2f, 0.5f), cool = new Color(0.1f, 0.1f, 0.12f, 0.35f), look = smoke, grow = 1.7f, dark = true
        });
        yield return new WaitForSeconds(0.5f);
        Destroy(halo.gameObject);
    }

    // ---------------------------------------------------------------- bitar och eld i kroppens form

    static readonly int Heat = Shader.PropertyToID("_Heat"), Fade = Shader.PropertyToID("_Fade");

    class Piece
    {
        public Transform at;
        public MeshRenderer look;
        public Vector3 speed, axis, thin;
        public float spin, low, life;
        public bool lies;
        public TrailRenderer trail;
    }

    /// <summary>Delar kroppen längs skelettet, precis som den står just nu. Bitarna flyger ut, studsar, blir liggande och tonar ut.</summary>
    public static bool Shatter(GameObject who, Vector3 middle)
    {
        var pieces = new List<Piece>();
        var used = new List<Object>();
        foreach (SkinnedMeshRenderer skin in who.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!skin.enabled || skin.sharedMesh == null) continue;
            Cut(skin, middle, pieces, used);
            skin.enabled = false;
        }

        if (pieces.Count == 0) return false;
        Self.StartCoroutine(Falling(pieces, used));
        return true;
    }

    static void Cut(SkinnedMeshRenderer skin, Vector3 middle, List<Piece> pieces, List<Object> used)
    {
        var body = new Mesh();
        skin.BakeMesh(body, true);
        Vector3[] points = body.vertices, normals = body.normals;
        Vector2[] uv = body.uv;
        for (int i = 0; i < points.Length; i++) points[i] = skin.transform.TransformPoint(points[i]);
        for (int i = 0; i < normals.Length; i++) normals[i] = skin.transform.TransformDirection(normals[i]);
        Transform[] bones = skin.bones;

        // Vilket ben varje punkt hör till. Går modellen inte att läsa i ett bygge får närmaste ben duga
        var owner = new int[points.Length];
        BoneWeight[] weights = skin.sharedMesh.isReadable || Application.isEditor ? skin.sharedMesh.boneWeights : null;
        for (int i = 0; i < owner.Length; i++)
        {
            if (weights != null && weights.Length == owner.Length)
            {
                owner[i] = weights[i].boneIndex0;
                continue;
            }

            float near = float.MaxValue;
            for (int b = 0; b < bones.Length; b++)
            {
                if (bones[b] == null) continue;
                float far = (bones[b].position - points[i]).sqrMagnitude;
                if (far >= near) continue;
                near = far;
                owner[i] = b;
            }
        }

        var count = new int[bones.Length];
        int all = 0;
        var parts = new int[body.subMeshCount][];
        for (int m = 0; m < parts.Length; m++)
        {
            parts[m] = body.GetTriangles(m);
            for (int i = 0; i < parts[m].Length; i += 3) count[owner[parts[m][i]]]++;
            all += parts[m].Length / 3;
        }

        // Små delar följer med den de sitter på: en hand med armen, tänder med huvudet
        var index = new Dictionary<Transform, int>();
        var deep = new int[bones.Length];
        for (int b = 0; b < bones.Length; b++)
        {
            if (bones[b] == null) continue;
            index[bones[b]] = b;
            for (Transform up = bones[b]; up != null && up != skin.transform.root; up = up.parent) deep[b]++;
        }

        var order = new List<int>();
        var into = new int[bones.Length];
        int largest = 0;
        for (int b = 0; b < bones.Length; b++)
        {
            into[b] = b;
            order.Add(b);
            if (count[b] > count[largest]) largest = b;
        }

        order.Sort((a, b) => deep[b].CompareTo(deep[a]));
        foreach (int b in order)
        {
            if (count[b] == 0 || count[b] > all * 0.035f || b == largest) continue;
            int to = largest;
            for (Transform up = bones[b] != null ? bones[b].parent : null; up != null; up = up.parent)
                if (index.TryGetValue(up, out int found))
                {
                    to = found;
                    break;
                }

            into[b] = to;
            count[to] += count[b];
        }

        int Final(int b)
        {
            for (int i = 0; i < 200 && into[b] != b; i++) b = into[b];
            return b;
        }

        Material[] looks = skin.sharedMaterials;
        for (int m = 0; m < looks.Length; m++)
        {
            if (looks[m] == null) continue;
            looks[m] = new Material(looks[m]);
            if (looks[m].HasProperty("_Cull")) looks[m].SetFloat("_Cull", 0f); // bitarna är ihåliga
            used.Add(looks[m]);
        }

        var groups = new HashSet<int>();
        for (int b = 0; b < bones.Length; b++)
            if (count[b] > 0 && into[b] == b) groups.Add(b);
        foreach (int group in groups)
        {
            var map = new Dictionary<int, int>();
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<Vector2>();
            var faces = new List<int>[parts.Length];
            for (int m = 0; m < parts.Length; m++)
            {
                faces[m] = new List<int>();
                for (int i = 0; i < parts[m].Length; i += 3)
                {
                    if (Final(owner[parts[m][i]]) != group) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int old = parts[m][i + k];
                        if (!map.TryGetValue(old, out int fresh))
                        {
                            fresh = map[old] = v.Count;
                            v.Add(points[old]);
                            n.Add(normals.Length > old ? normals[old] : Vector3.up);
                            t.Add(uv.Length > old ? uv[old] : Vector2.zero);
                        }

                        faces[m].Add(fresh);
                    }
                }
            }

            if (v.Count < 3) continue;
            var box = new Bounds(v[0], Vector3.zero);
            foreach (Vector3 one in v) box.Encapsulate(one);
            for (int i = 0; i < v.Count; i++) v[i] -= box.center;
            var mesh = new Mesh { subMeshCount = parts.Length };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetUVs(0, t);
            for (int m = 0; m < parts.Length; m++) mesh.SetTriangles(faces[m], m);
            used.Add(mesh);

            var place = new GameObject("Robot piece");
            place.transform.SetParent(Self.transform, false);
            place.transform.position = box.center;
            place.AddComponent<MeshFilter>().sharedMesh = mesh;
            var look = place.AddComponent<MeshRenderer>();
            look.sharedMaterials = looks;

            Vector3 e = box.extents, thin = e.y <= e.x && e.y <= e.z ? Vector3.up : e.x <= e.z ? Vector3.right : Vector3.forward;
            Vector3 way = (box.center - middle).normalized + Random.insideUnitSphere * 0.45f;
            way.y = Mathf.Abs(way.y) * 0.6f + 0.55f;
            var piece = new Piece
            {
                at = place.transform, look = look, thin = thin, low = Mathf.Max(0.06f, Mathf.Min(e.x, Mathf.Min(e.y, e.z)) * 0.85f),
                speed = way.normalized * Random.Range(4.5f, 8.5f), axis = Random.onUnitSphere, spin = Random.Range(180f, 620f), life = Random.Range(2.8f, 3.6f)
            };
            pieces.Add(piece);
            if (pieces.Count % 3 != 1) continue;

            // Var tredje bit brinner när den flyger
            TrailRenderer trail = piece.trail = place.AddComponent<TrailRenderer>();
            trail.sharedMaterial = cloud;
            trail.time = 0.4f;
            trail.minVertexDistance = 0.12f;
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(1f, 0.08f));
            trail.startColor = new Color(1f, 0.72f, 0.28f, 1f);
            trail.endColor = new Color(0.9f, 0.2f, 0.05f, 0f);
            trail.shadowCastingMode = ShadowCastingMode.Off;
        }

        Destroy(body);
    }

    static IEnumerator Falling(List<Piece> pieces, List<Object> used)
    {
        const float FadeTime = 0.8f;
        for (float t = 0f; pieces.Count > 0; t += Time.deltaTime)
        {
            float step = Mathf.Min(Time.deltaTime, 0.05f);
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                Piece one = pieces[i];
                if (one.trail != null && t > 0.9f) one.trail.emitting = false;
                if (t > one.life)
                {
                    float left = 1f - (t - one.life) / FadeTime;
                    if (left <= 0f)
                    {
                        Destroy(one.at.gameObject);
                        pieces.RemoveAt(i);
                        continue;
                    }

                    if (!one.look.sharedMaterial.HasProperty(Heat)) Ignite(one.look, used, 1f);
                    foreach (Material look in one.look.sharedMaterials) look.SetFloat(Fade, left);
                }

                if (one.lies)
                {
                    // Lägger sig platt
                    Vector3 side = one.at.TransformDirection(one.thin);
                    if (side.y < 0f) side = -side;
                    one.at.rotation = Quaternion.RotateTowards(one.at.rotation, Quaternion.FromToRotation(side, Vector3.up) * one.at.rotation, 260f * step);
                    continue;
                }

                one.speed += Physics.gravity * (1.5f * step);
                Vector3 move = one.speed * step;
                one.at.Rotate(one.axis, one.spin * step, Space.World);
                if (Solid(one.at.position, move, one.low, out RaycastHit hit))
                {
                    bool floor = hit.normal.y > 0.5f;
                    one.at.position = hit.point + hit.normal * (one.low + 0.01f);
                    float hard = -Vector3.Dot(one.speed, hit.normal);
                    one.speed = Vector3.Reflect(one.speed, hit.normal) * 0.42f;
                    one.spin *= 0.5f;
                    if (floor && hard < 3.2f) one.lies = true;
                }
                else one.at.position += move;

                if (one.speed.y < -60f) one.lies = true;
            }

            yield return null;
        }

        foreach (Object one in used) Destroy(one);
    }

    static bool Solid(Vector3 from, Vector3 move, float low, out RaycastHit best)
    {
        best = default;
        float near = float.MaxValue;
        foreach (RaycastHit hit in Physics.RaycastAll(from, move.normalized, move.magnitude + low, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!EnemiesDamage.Stops(hit.collider, null) || hit.collider.attachedRigidbody != null || hit.collider is CharacterController || hit.distance >= near) continue;
            near = hit.distance;
            best = hit;
        }

        return near < float.MaxValue;
    }

    /// <summary>Byter till materialet som kan brinna och tona ut, med samma bild på.</summary>
    static void Ignite(Renderer part, List<Object> used, float size)
    {
        Material[] old = part.sharedMaterials, looks = new Material[old.Length];
        for (int i = 0; i < old.Length; i++)
        {
            looks[i] = new Material(Resources.Load<Shader>("RC3Burn"));
            looks[i].SetFloat("_Size", size);
            used.Add(looks[i]);
            if (old[i] == null) continue;
            Texture skin = null;
            foreach (string slot in new[] { "_BaseMap", "_MainTex" })
                if (skin == null && old[i].HasProperty(slot)) skin = old[i].GetTexture(slot);
            if (skin == null)
                foreach (string slot in old[i].GetTexturePropertyNames())
                    if (skin == null && !slot.StartsWith("unity_")) skin = old[i].GetTexture(slot);
            if (skin != null) looks[i].mainTexture = skin;
            if (old[i].HasProperty("_BaseColor")) looks[i].color = old[i].GetColor("_BaseColor");
        }

        part.sharedMaterials = looks;
    }

    /// <summary>Kroppen flammar upp i orange i sin egen form och tonar ut. Elden står kvar även om kroppen tas bort.</summary>
    public static void Burn(GameObject who)
    {
        var parts = new List<MeshRenderer>();
        var used = new List<Object>();
        var points = new List<Vector3>();
        foreach (Renderer part in who.GetComponentsInChildren<Renderer>())
        {
            if (!part.enabled) continue;
            Mesh mesh;
            if (part is SkinnedMeshRenderer skin)
            {
                used.Add(mesh = new Mesh());
                skin.BakeMesh(mesh, true);
                Vector3[] all = mesh.vertices;
                for (int i = 0; i < all.Length; i += 4) points.Add(skin.transform.TransformPoint(all[i]));
            }
            else if (part is MeshRenderer && part.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null) mesh = filter.sharedMesh;
            else continue;

            var place = new GameObject("Burning");
            place.transform.SetParent(Self.transform, false);
            place.transform.SetPositionAndRotation(part.transform.position, part.transform.rotation);
            place.transform.localScale = part.transform.lossyScale;
            place.AddComponent<MeshFilter>().sharedMesh = mesh;
            var look = place.AddComponent<MeshRenderer>();
            look.shadowCastingMode = ShadowCastingMode.Off;
            look.sharedMaterials = part.sharedMaterials;
            parts.Add(look);
        }

        if (parts.Count == 0) return;
        Bounds size = parts[0].bounds;
        foreach (MeshRenderer part in parts) size.Encapsulate(part.bounds);
        if (points.Count == 0) points.Add(size.center);
        float wide = Mathf.Clamp(size.size.magnitude / 3f, 0.5f, 1.8f);
        foreach (MeshRenderer part in parts) Ignite(part, used, wide);
        Self.StartCoroutine(Burning(parts, used, points, size, wide));
    }

    static Vector4 Bright(Color color, float strength) => (QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color) * strength;

    static IEnumerator Burning(List<MeshRenderer> parts, List<Object> used, List<Vector3> points, Bounds size, float wide)
    {
        ThyrraFire fire = ThyrraFire.Asset;
        float seconds = fire.Seconds;
        ParticleSystem flames = Emit(size.center, Quaternion.identity, null, new Sparks
        {
            count = 1, shortest = 0.28f, longest = 0.55f, small = 0.01f, big = 0.02f, hot = fire.FlameYellow, cool = new Color(0.95f, 0.22f, 0.03f, 1f), look = cloud, grow = 0.8f
        });
        var setup = flames.main;
        setup.maxParticles = 1500;
        setup.stopAction = ParticleSystemStopAction.None;
        Bloom(size.center, new Color(1f, 0.5f, 0.12f, 1f), 3.2f * wide, 0.35f);
        if (fire.GroundLight > 0f) Light(size.center + Vector3.up * 0.5f, fire.GroundColor, fire.GroundLight, 7f * wide, seconds);
        float due = 0f;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            float k = t / seconds, heat = Mathf.Clamp01(0.45f + t / 0.2f), fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fire.FadeFrom, 0.95f, k));
            foreach (MeshRenderer part in parts)
                foreach (Material look in part.sharedMaterials)
                {
                    look.SetFloat(Heat, heat);
                    look.SetFloat(Fade, fade);
                    look.SetVector("_Dark", Bright(fire.Dark, fire.Brightness));
                    look.SetVector("_Middle", Bright(fire.Middle, fire.Brightness));
                    look.SetVector("_Hot", Bright(fire.Hot, fire.Brightness));
                    look.SetFloat("_Solid", fire.Solid);
                    look.SetFloat("_Shows", fire.BodyShows);
                    look.SetFloat("_Lick", fire.Lick);
                }

            // Lågor från hela kroppen, färre och färre
            due += Time.deltaTime * Mathf.Lerp(fire.FlameAmount, 0f, Mathf.InverseLerp(fire.FadeFrom + 0.05f, Mathf.Max(0.85f, fire.FadeFrom + 0.06f), k));
            for (; due > 1f; due -= 1f)
            {
                bool spark = Random.value < 0.2f;
                flames.Emit(new ParticleSystem.EmitParams
                {
                    position = points[Random.Range(0, points.Count)] + Random.insideUnitSphere * (0.08f * wide),
                    velocity = Vector3.up * (Random.Range(0.7f, 2.2f) * wide * fire.FlameHeight) + Random.insideUnitSphere * (spark ? 1.6f : 0.35f),
                    startSize = wide * fire.FlameSize * (spark ? Random.Range(0.04f, 0.09f) : Random.Range(0.16f, 0.38f)),
                    startColor = Color.Lerp(fire.FlameYellow, fire.FlameOrange, Random.value)
                }, 1);
            }

            yield return null;
        }

        foreach (MeshRenderer part in parts) Destroy(part.gameObject);
        foreach (Object one in used) Destroy(one);
        yield return new WaitForSeconds(0.6f);
        Destroy(flames.gameObject);
    }
}
