using System.Collections;
using UnityEngine;

/// <summary>
/// Rangern efter cutscenen: springer till sin punkt (targetPoint), skjuter tills fordonet är sprängt,
/// gör honnör för Ratchet och löses upp i blått. Läggs på av RangersAfterScene.
/// </summary>
public class RangerLeaving : MonoBehaviour
{
    GalacticRangers ranger;
    CharacterController body;
    float fall = -2f;

    public void Go(Vector3 from, EnemiesHealth vehicle, float runSpeed, float nearEnemies) => StartCoroutine(Leave(from, vehicle, runSpeed, nearEnemies));

    IEnumerator Leave(Vector3 from, EnemiesHealth vehicle, float runSpeed, float nearEnemies)
    {
        ranger = GetComponent<GalacticRangers>();
        body = GetComponent<CharacterController>();
        PutDown(from);

        // 1. Till sin plats
        Transform place = ranger.targetPoint != null && ranger.targetPoint.Length > 0 ? ranger.targetPoint[0] : null;
        if (TryGetComponent(out GalacticRangerGame run) && run.Waypoints != null && run.Waypoints.Count > 0) place = run.Waypoints[run.Waypoints.Count - 1];
        if (place != null)
        {
            Pose("Run", true);
            float stuck = 0f;
            for (float t = 0f; t < 7f && stuck < 0.6f; t += Time.deltaTime)
            {
                Vector3 to = place.position - transform.position;
                to.y = 0f;
                if (to.magnitude < 0.8f) break;
                Vector3 before = transform.position;
                Move(AroundPlayer(to.normalized), runSpeed);
                stuck = (transform.position - before).magnitude > runSpeed * 0.3f * Time.deltaTime ? 0f : stuck + Time.deltaTime;
                yield return null;
            }

            Pose("Run", false);
        }

        // 2. Skjuter på det som är nära tills fordonet är sprängt
        bool had = vehicle != null;
        ranger.isMoving = false;
        ranger.enabled = true;
        float calm = 0f;
        while (calm < 1.2f)
        {
            bool fighting = had ? vehicle != null && vehicle.health > 0 : EnemyNear(nearEnemies);
            calm = fighting ? 0f : calm + 0.25f;

            // Ratchet har gått vidare, då finns det ingen att göra honnör för
            if (Far(55f))
            {
                gameObject.SetActive(false);
                yield break;
            }

            if (fighting && ranger.enemie == null) ranger.enemie = Target();
            yield return new WaitForSeconds(0.25f);
        }

        ranger.enemie = null;

        // 3. Vänder sig om och gör honnör
        ranger.enabled = false;
        foreach (string pose in new[] { "Crouch", "ShootPos", "Run", "Walk" }) Pose(pose, false);
        for (float t = 0f; t < 0.5f; t += Time.deltaTime)
        {
            Face(10f);
            yield return null;
        }

        foreach (Animator part in new[] { ranger.HeadAnime, ranger.FootAnime })
            if (part != null) part.SetTrigger("Sir");
        for (float t = 0f; t < 1.9f; t += Time.deltaTime)
        {
            Face(6f);
            yield return null;
        }

        // 4. Borta
        RC3Fx.Vanish(gameObject);
    }

    void PutDown(Vector3 from)
    {
        if (!Physics.Raycast(from + Vector3.up, Vector3.down, out RaycastHit ground, 8f, ranger.groundLayer.value | 1, QueryTriggerInteraction.Ignore)) return;
        float feet = body != null ? (body.center.y - body.height * 0.5f) * transform.lossyScale.y - body.skinWidth : 0f;
        if (body != null) body.enabled = false;
        transform.position = ground.point - Vector3.up * feet;
        if (body != null) body.enabled = true;
    }

    void Move(Vector3 way, float speed)
    {
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(way), 9f * Time.deltaTime);
        if (body == null || !body.enabled) return;
        fall = body.isGrounded ? -2f : fall - 20f * Time.deltaTime;
        body.Move((way * speed + Vector3.up * fall) * Time.deltaTime);
    }

    Vector3 AroundPlayer(Vector3 way)
    {
        RatchetController player = RatchetController.RatchetController_;
        if (player == null) return way;
        Vector3 off = transform.position - player.transform.position;
        off.y = 0f;
        if (off.magnitude > 2.5f || Vector3.Dot(off, way) >= 0f) return way;
        Vector3 side = Vector3.Cross(Vector3.up, way);
        return (way + side * (Vector3.Dot(off, side) >= 0f ? 1.2f : -1.2f)).normalized;
    }

    void Face(float speed)
    {
        RatchetController player = RatchetController.RatchetController_;
        if (player == null) return;
        Vector3 to = player.transform.position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), speed * Time.deltaTime);
    }

    void Pose(string pose, bool on)
    {
        if (ranger.HeadAnime != null) ranger.HeadAnime.SetBool(pose, on);
        if (ranger.FootAnime != null) ranger.FootAnime.SetBool(pose, on);
    }

    bool Far(float limit)
    {
        RatchetController player = RatchetController.RatchetController_;
        return player != null && Vector3.Distance(player.transform.position, transform.position) > limit;
    }

    GameObject Target()
    {
        GameObject best = null;
        float nearest = ranger.ShootDis;
        foreach (EnemiesHealth enemy in FindObjectsByType<EnemiesHealth>(FindObjectsSortMode.None))
        {
            float far = Vector3.Distance(enemy.transform.position, transform.position);
            if (enemy.health <= 0 || far >= nearest) continue;
            nearest = far;
            best = enemy.gameObject;
        }

        return best;
    }

    bool EnemyNear(float limit)
    {
        foreach (EnemiesHealth enemy in FindObjectsByType<EnemiesHealth>(FindObjectsSortMode.None))
            if (enemy.health > 0 && Vector3.Distance(enemy.transform.position, transform.position) < limit) return true;
        return false;
    }
}
