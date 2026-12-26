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

    private float heldY;    // Höjden kameran ska till
    private float currentY; // Höjden kameran har nu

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
        }

        heldY = currentY = player.position.y;
        transform.position = player.position;
    }

    void LateUpdate()
    {
        float playerY = player.position.y;

        // Hopp och fall: höjden ändras bara när spelaren lämnar zonen heldY till heldY + jumpDeadZone
        bool airborne = !playerController.IsGrounded && !playerController.isClimbing && !playerController.IsOnZipline && playerController.gravity;
        heldY = airborne ? Mathf.Clamp(heldY, playerY - jumpDeadZone, playerY) : playerY;

        if (Mathf.Abs(heldY - currentY) > snapDistance)
        {
            currentY = heldY;
        }
        else
        {
            float speed = airborne && heldY < currentY ? fallSmoothSpeed : ySmoothSpeed;
            currentY = Mathf.Lerp(currentY, heldY, 1f - Mathf.Exp(-speed * Time.deltaTime));
        }

        transform.position = new Vector3(player.position.x, currentY, player.position.z);
    }
}
