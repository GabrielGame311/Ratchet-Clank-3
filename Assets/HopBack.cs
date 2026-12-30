using System.Collections;
using UnityEngine;

/// <summary>
/// De små Thyrraguise (MiniThyrra och ThyrraNoid2): hoppar bakåt av varje träff. Den sista träffen kastar dem på rygg,
/// de ligger still en stund, flammar upp i orange i sin egen form och tonar ut.
/// EnemiesHealth lägger dit den själv. Lägg den på prefaben om värdena ska ändras.
/// </summary>
[DisallowMultipleComponent]
public class HopBack : MonoBehaviour
{
    [Header("Träffad")]
    [Tooltip("Så långt bakåt den hoppar")] public float Back = 2.4f;
    [Tooltip("Så högt den hoppar")] public float Height = 0.7f;
    [Tooltip("Träffar som gör mindre skada än så här ger inget hopp")] public int HopDamage = 1;

    [Header("Död")]
    [Tooltip("Så långt den kastas av den sista träffen")] public float DeathBack = 2.6f;
    public float DeathHeight = 1.5f;
    [Tooltip("Så länge ligger den på rygg innan den börjar brinna")] public float LieStill = 0.5f;

    [Header("Animationer")]
    public string HitState = "JumpBack2";
    public string DieState = "Die";
    [Tooltip("Sekunder in i animationen då den landar")] public float HitLands = 0.5f;
    public float DieLands = 0.65f;

    EnemiesHealth health;
    MonoBehaviour brain;
    Animator anime;
    Rigidbody rb;
    Coroutine hop;
    float tall = 1.5f, floor;
    int hitFrame = -1;
    /// <summary>Kastas bakåt just nu.</summary>
    public bool Busy => hop != null || dead;
    bool flying, wasKinematic, dead;

    /// <summary>Får fienden en HopBack? Ger den som finns, eller lägger dit en till de två sorterna.</summary>
    public static void Fit(EnemiesHealth enemy)
    {
        if (enemy.TryGetComponent(out HopBack _)) return;
        if (enemy.TryGetComponent(out MiniThyrra _)) enemy.gameObject.AddComponent<HopBack>();
        else if (enemy.TryGetComponent(out ThyrraNoid2 _))
        {
            HopBack big = enemy.gameObject.AddComponent<HopBack>();
            big.HitState = "Damage";
            big.HopDamage = 3;
            big.DieLands = 0.6f;
            big.DeathBack = 1.6f; // animationen kastar den själv två meter till
        }
    }

    void Start()
    {
        health = GetComponent<EnemiesHealth>();
        rb = GetComponent<Rigidbody>();
        brain = TryGetComponent(out MiniThyrra mini) ? mini : GetComponent<ThyrraNoid2>();
        anime = brain is ThyrraNoid2 big && big.anime != null ? big.anime : GetComponentInChildren<Animator>();
        var skin = GetComponentInChildren<SkinnedMeshRenderer>();
        if (skin != null) tall = Mathf.Clamp(skin.bounds.size.y, 0.8f, 4f);
        if (health != null) health.Damaged += Hurt;
    }

    void OnDestroy()
    {
        if (health != null) health.Damaged -= Hurt;
    }

    void Hurt(int damage)
    {
        if (dead || !isActiveAndEnabled || damage < HopDamage || health.health <= 0 || hitFrame == Time.frameCount) return;
        if (!flying && !Ground(transform.position, 1.2f, out _)) return; // faller från ett skepp: landa först
        hitFrame = Time.frameCount;
        if (hop != null) StopCoroutine(hop);
        hop = StartCoroutine(Hop());
    }

    /// <summary>Den sista träffen. Den här tar över fienden och tar bort den när elden tänds, så att bultarna kommer då.</summary>
    public void Perish()
    {
        if (dead) return;
        dead = true;
        if (hop != null) StopCoroutine(hop);
        foreach (Collider part in GetComponentsInChildren<Collider>()) part.enabled = false;
        StartCoroutine(Dying());
    }

    IEnumerator Hop()
    {
        if (brain != null) brain.enabled = false;
        yield return Fly(Back, Height, 0.45f, HitState, HitLands);

        // Landar och reser sig innan den går eller skjuter igen
        for (float t = 0f; t < 0.35f; t += Time.deltaTime)
        {
            Face();
            yield return null;
        }

        if (rb != null) rb.isKinematic = wasKinematic;
        flying = false;
        if (brain != null) brain.enabled = true;
        hop = null;
    }

    IEnumerator Dying()
    {
        yield return Fly(DeathBack, DeathHeight, 0.62f, DieState, DieLands);
        yield return new WaitForSeconds(LieStill);
        RC3Fx.Burn(gameObject); // utseendet ändras i ThyrraFire.asset
        Destroy(gameObject);
    }

    IEnumerator Fly(float back, float height, float air, string state, float lands)
    {
        if (!flying)
        {
            floor = transform.position.y;
            // Dör den medan den faller från ett skepp ska den ner till marken
            if (!Ground(transform.position, 1.2f, out _) && Ground(transform.position + Vector3.down * 14f, 15f, out Vector3 below)) floor = below.y;
            wasKinematic = rb != null && rb.isKinematic;
        }

        flying = true;
        if (rb != null)
        {
            if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        Vector3 away = Away();
        Vector3 from = transform.position, to = Landing(away, back);
        floor = to.y;

        // En ny träff i luften ger ny fart bakåt, men den klättrar aldrig högre och högre
        float gravity = 8f * height / (air * air), ground = Mathf.Max(from.y, to.y);
        float top = Mathf.Max(ground + 0.15f, Mathf.Min(ground + height, to.y + height * 1.4f));
        float up = Mathf.Sqrt(2f * gravity * (top - from.y)), time = up / gravity + Mathf.Sqrt(2f * (top - to.y) / gravity);
        if (anime != null)
        {
            anime.speed = 1f;
            foreach (AnimatorControllerParameter one in anime.parameters)
            {
                if (one.type == AnimatorControllerParameterType.Trigger) anime.ResetTrigger(one.name);
                else if (one.type == AnimatorControllerParameterType.Bool) anime.SetBool(one.name, false);
            }

            int hash = Animator.StringToHash(state);
            if (anime.HasState(0, hash)) anime.CrossFadeInFixedTime(hash, 0.07f, 0, Mathf.Clamp(lands - time, 0.03f, 0.2f));
        }

        for (float t = Time.deltaTime; t < time; t += Time.deltaTime)
        {
            Vector3 at = Vector3.Lerp(from, to, t / time);
            at.y = from.y + up * t - gravity * 0.5f * t * t;
            Place(at);
            Face();
            yield return null;
        }

        Place(to);
    }

    Vector3 Away()
    {
        Transform from = Foe();
        Vector3 away = from != null ? transform.position - from.position : -transform.forward;
        away.y = 0f;
        return away.sqrMagnitude > 0.01f ? away.normalized : -transform.forward;
    }

    Transform Foe()
    {
        if (health != null && health.currentTarget != null) return health.currentTarget;
        return RatchetController.RatchetController_ != null ? RatchetController.RatchetController_.transform : null;
    }

    void Face()
    {
        Vector3 to = -Away();
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 540f * Time.deltaTime);
    }

    void Place(Vector3 at)
    {
        transform.position = at;
        if (rb != null) rb.position = at;
    }

    bool Ground(Vector3 at, float reach, out Vector3 ground)
    {
        ground = at;
        float top = float.MinValue;
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * reach, Vector3.down, reach * 2f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!EnemiesDamage.Stops(hit.collider, transform) || hit.collider.attachedRigidbody != null || hit.collider is CharacterController || hit.point.y <= top) continue;
            top = hit.point.y;
            ground = hit.point;
        }

        return top > float.MinValue;
    }

    /// <summary>Så långt bakåt det finns mark och fritt.</summary>
    Vector3 Landing(Vector3 away, float back)
    {
        Vector3 start = transform.position;
        start.y = floor;
        if (Ground(start, 1.2f, out Vector3 under)) start.y = under.y;
        float free = back;
        foreach (RaycastHit hit in Physics.SphereCastAll(start + Vector3.up * (tall * 0.6f), tall * 0.2f, away, back + 0.3f, ~0, QueryTriggerInteraction.Ignore))
            if (EnemiesDamage.Stops(hit.collider, transform) && hit.distance > 0f && hit.normal.y < 0.6f && hit.collider.GetComponentInParent<Player>() == null) free = Mathf.Min(free, hit.distance - 0.2f);

        Vector3 best = start;
        for (float far = 0.4f; far <= free + 0.01f; far += 0.4f)
        {
            Vector3 next = start + away * far;
            next.y = best.y;
            if (!Ground(next, 0.9f, out Vector3 ground) || !Ground(next + away * 0.5f, 1.1f, out _)) break;
            best = ground;
        }

        return best;
    }
}
