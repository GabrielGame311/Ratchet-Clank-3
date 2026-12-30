using UnityEngine;
using Cinemachine;

/// <summary>
/// Sitter på "Target", punkten som FreeLook-kameran följer. Den följer spelaren direkt i sidled/framåt,
/// men håller höjden under vanliga hopp så att kameran inte guppar upp och ner.
/// Kameran ändrar höjd när spelaren landar högre upp, faller under avhoppshöjden eller hoppar högre än jumpDeadZone.
/// </summary>
[DefaultExecutionOrder(-50)] // Måste flyttas före CinemachineBrain i LateUpdate
public class CameraFreeLokController : MonoBehaviour
{
    public Transform player;
    public RatchetController playerController;

    [Tooltip("Hur mjukt kameran går till ny höjd (landning, trappor, backar)")]
    public float ySmoothSpeed = 5f;
    [Tooltip("Hur snabbt kameran följer nedåt när spelaren faller")]
    public float fallSmoothSpeed = 15f;
    [Tooltip("Så högt kan spelaren hoppa innan kameran börjar följa med uppåt. Ett vanligt hopp är ca 1.6")]
    public float jumpDeadZone = 2f;
    [Tooltip("Större höjdskillnad än så räknas som teleport och kameran flyttas direkt")]
    public float snapDistance = 10f;

    [Header("På lina (Zipline.cs)")]
    [Tooltip("Hur långt bakom Ratchet kameran ligger")]
    public float ziplineDistance = 6.5f;
    [Tooltip("Kamerans höjd över hans fötter")]
    public float ziplineHeight = 1.2f;
    [Tooltip("Så långt åt höger flyttas kameran, så att linan inte hamnar i vägen")]
    public float ziplineSide = 1.6f;
    [Tooltip("Sekunder för att byta mellan vanlig kamera och linkamera")]
    public float ziplineBlendTime = 0.7f;

    private float heldY;    // Höjden kameran ska till
    private float currentY; // Höjden kameran har nu

    private CinemachineFreeLook freeLook;
    private CinemachineCollider obstacleAvoidance;
    private CinemachineFreeLook.Orbit[] normalOrbits;
    private float ziplineBlend; // 0 = vanlig kamera, 1 = linkamera
    private Vector3 ziplineRight;

    void Start()
    {
        if (player == null)
        {
            Debug.LogError("Player Transform inte satt i CameraTarget!");
            enabled = false;
            return;
        }

        playerController = player.GetComponent<RatchetController>();
        if (playerController == null)
        {
            Debug.LogError("Ingen RatchetController hittades på spelaren!");
            enabled = false;
            return;
        }

        // I flera scener följer kameran spelaren (eller en del av modellen) direkt och skulle då ändå guppa med i hoppen
        CinemachineFreeLook cam = playerController.cine;
        if (cam != null)
        {
            if (cam.Follow != null && cam.Follow.IsChildOf(player)) cam.Follow = transform;
            if (cam.LookAt != null && cam.LookAt.IsChildOf(player)) cam.LookAt = transform;

            freeLook = cam;
            obstacleAvoidance = cam.GetComponent<CinemachineCollider>();
        }

        heldY = currentY = player.position.y;
        transform.position = player.position;
    }

    void LateUpdate()
    {
        float playerY = player.position.y;

        // Hopp och fall: höjden ändras bara när spelaren lämnar zonen heldY till heldY + jumpDeadZone
        bool onZipline = playerController.IsOnZipline;
        bool airborne = !playerController.IsGrounded && !playerController.isClimbing && !onZipline && playerController.gravity;
        heldY = airborne ? Mathf.Clamp(heldY, playerY - jumpDeadZone, playerY) : playerY;

        if (Mathf.Abs(heldY - currentY) > snapDistance)
        {
            currentY = heldY;
        }
        else
        {
            float speed = onZipline || (airborne && heldY < currentY) ? fallSmoothSpeed : ySmoothSpeed;
            currentY = Mathf.Lerp(currentY, heldY, 1f - Mathf.Exp(-speed * Time.deltaTime));
        }

        UpdateZiplineCamera(onZipline);

        transform.position = new Vector3(player.position.x, currentY, player.position.z)
            + ziplineRight * (ziplineSide * Mathf.SmoothStep(0f, 1f, ziplineBlend));
    }

    /// <summary>
    /// Linan löper mellan kameran och Ratchet, så den vanliga kameran trycks in mot ryggen på honom.
    /// Under åkturen ligger kameran därför längre bak och åt sidan, och väjer inte för hinder.
    /// </summary>
    void UpdateZiplineCamera(bool onZipline)
    {
        if (onZipline) ziplineRight = player.right;
        else if (ziplineBlend <= 0f) return;

        if (ziplineBlend <= 0f && freeLook != null)
        {
            normalOrbits = (CinemachineFreeLook.Orbit[])freeLook.m_Orbits.Clone();
            if (obstacleAvoidance != null) obstacleAvoidance.enabled = false;
        }

        ziplineBlend = Mathf.MoveTowards(ziplineBlend, onZipline ? 1f : 0f, Time.deltaTime / Mathf.Max(ziplineBlendTime, 0.01f));
        if (freeLook == null || normalOrbits == null) return;

        float amount = Mathf.SmoothStep(0f, 1f, ziplineBlend);
        for (int i = 0; i < normalOrbits.Length; i++)
        {
            float distance = Mathf.Sign(normalOrbits[i].m_Radius) * ziplineDistance; // Radien är negativ i spelarens prefab
            freeLook.m_Orbits[i].m_Height = Mathf.Lerp(normalOrbits[i].m_Height, ziplineHeight, amount);
            freeLook.m_Orbits[i].m_Radius = Mathf.Lerp(normalOrbits[i].m_Radius, distance, amount);
        }

        if (ziplineBlend <= 0f && obstacleAvoidance != null) obstacleAvoidance.enabled = true;
    }
}
