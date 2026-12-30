using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using Cinemachine;



public class freefall : MonoBehaviour
{
    [Header("Components")]
    public CharacterController controller;
    private RatchetController ratchet; // Cacha denna för prestanda
    private Animator anim;

    [Header("Camera Settings")]
    public GameObject CamFreefall;
    private CinemachineFreeLook vCam; // Den faktiska kamerakomponenten

    [Header("Fall Settings")]
    public float falldawnSpeed = 20f;
    public float MoveSpeed = 8f;
    public bool ItsFalling = false;
    
    public static freefall Freefall;
    public bool IsMoving = false;
    public bool IsScene = false;
    public AudioSource sound;
    public AudioSource MusicPlayed;
    public Vector3 pos;
    public bool PlayMusic;
    public float hInput;
    public float vInput;
    float GravityStart;
    public LayerMask groundLayer;

    public Camera Mycam;
    public CinemachineFreeLook Cinecam;

   
    
    // Lägg till dessa i toppen av ditt freefall-skript
    [Header("Landing Settings")]
    public float helicopterDistance = 5f; // Avståndet till marken när helikoptern startar
    public float helicopterFallSpeed = 5f; // Hur mycket han bromsar (lägre värde = långsammare)
    public bool isHelicoptering = false;
    public Transform Armor;
    [HideInInspector] public Transform notGround; // Skeppet han hoppade ur, det landar man inte på
    [HideInInspector] public Transform steerFrom; // Kameran som styrningen utgår från. Tom = spelets egen
    public Transform modelTransform; // Lägg till denna

    private void Start()
    {
       
        
        Freefall = GetComponent<freefall>();
        controller = GetComponent<CharacterController>();
        
        ratchet = GetComponent<RatchetController>();
        anim = GameObject.FindGameObjectWithTag("Ratchet").GetComponent<Animator>();
        
        // Hämta Cinemachine-komponenten från ditt CamFreefall objekt
        if (CamFreefall != null)
            vCam = CamFreefall.GetComponent<CinemachineFreeLook>();
        vCam.enabled = false;
        CamFreefall.SetActive(true);
        GravityStart = ratchet.Gravity;

    }

    private void Update()
    {
        if (ItsFalling)
        {
            HandleFalling();
        }
        else
        {
            HandleNormalState();
        }

        HandleRootMotion();

        


        // Skjut en Raycast spikrakt nedåt från Ratchets position
       


    }

    void HandleFalling()
    {
        // Aktivera freefall-kameran (den som tittar ner)
        CamFreefall.SetActive(true);
        vCam.enabled = true;
        vCam.m_Lens.Dutch = 0;
        // Hämta input
        Vector2 input = GameInput.Move; // Tangenterna, vänster spak eller styrkorset
        hInput = input.x;
        vInput = input.y;
        if (IOSController.IosController_ != null)
        {
            hInput = IOSController.IosController_.JoyStick_.Horizontal;
            vInput = IOSController.IosController_.JoyStick_.Vertical;
        }
        if (modelTransform != null)
        {
           

            // 2. Utgå ifrån gubbens bas-rotation (framåt)
            Quaternion baseRotation = transform.rotation;

            // 3. Räkna ut hur mycket EXTRA han ska rotera/luta baserat på WASD
            float maxTiltAngle = 20f;
            float targetYRotation = hInput * maxTiltAngle; // Vrider ansiktet i sidled
            float targetXRotation = vInput * 20f;         // Dyker framåt/bakåt
            float targetZRotation = -hInput * 15f;        // Lutar kroppen i svängen

            // Skapa en extra rotations-offset från knapparna
            Quaternion tiltOffset = Quaternion.Euler(targetXRotation, targetYRotation, targetZRotation);

            // Kombinera gubbens framåtriktning med knapp-lutningen
            Quaternion targetWorldRotation = baseRotation * tiltOffset;

            // Slerpa nu i World Space (.rotation) så att han garanterat följer med gubben rakt fram när du släpper knapparna
            modelTransform.rotation = Quaternion.Slerp(modelTransform.rotation, targetWorldRotation, 8f * Time.deltaTime);
        }

        // Raycast för att se om vi ska fälla ut helikoptern
        RaycastHit hit;
        bool nearGround = FindGround(out hit);

        if (nearGround)
        {
            if (!isHelicoptering)
            {
                isHelicoptering = true;
                if (HelikopterController.Instance != null)
                    HelikopterController.Instance.StartHelikopter(isHelicoptering);

                anim.SetBool("FreeFall", false);
                
                anim.SetBool("IsHelicopter", true);
            }
           
            Glide();
        }
        else
        {
            // VANLIGT SNABBT FALL
            isHelicoptering = false;
            anim.SetBool("FreeFall", true);

            Vector3 moveDir = SteerDirection();

            // Kombinera fallhastighet (neråt) + styrt fall (åt sidan)
            Vector3 fallVelocity = (Vector3.down * falldawnSpeed) + (moveDir * MoveSpeed);

            if (controller != null && controller.enabled)
            {
                controller.Move(fallVelocity * Time.deltaTime);
            }


           
        }
    }

    // Styrningen sett från kameran, med spaken lite lutad svänger han mjukare
    Vector3 SteerDirection()
    {
        Transform view = steerFrom != null ? steerFrom : Camera.main.transform;
        Vector3 camRight = view.right;
        camRight.y = 0;
        camRight.Normalize();
        Vector3 camForward = Vector3.Cross(camRight, Vector3.up); // Stämmer även när kameran tittar rakt ner

        return Vector3.ClampMagnitude(camForward * vInput + camRight * hInput, 1f);
    }

    public void Glide()
    {
        // 1. Rörelse i sidled, åt samma håll som i fallet
        Vector3 moveDir = SteerDirection();
        vCam.enabled = false;
       
        // 2. Hastigheter (R&C 3 värden)
        float glideDescentSpeed = 4f; // Saktar ner fallet ordentligt
        float glideSideSpeed = MoveSpeed * 0.7f; // Lite segare styrning i sidled

        // 3. Slå ihop neråt-fart och styrning
        Vector3 finalVelocity = (Vector3.down * glideDescentSpeed) + (moveDir * glideSideSpeed);

        // 4. Utför förflyttningen
        controller.Move(finalVelocity * Time.deltaTime);
        if (controller.isGrounded && ItsFalling)
        {
            StopFalling();
            RatchetController.RatchetController_.CanMove = true;
        }
        // VIKTIGT: Vi roterar INTE Ratchet här. 
        // Om du vill att han ska luta lite, rotera bara grafiken/modellen, inte hela spelar-objektet.
    }

    public void StopFalling()
    {
        // Lägg till i StopFalling
        if (vCam != null)
        {
            var noise = vCam.GetRig(1).GetCinemachineComponent<CinemachineBasicMultiChannelPerlin>();
            if (noise != null)
            {
                noise.m_AmplitudeGain = 2f; // Starta skak
                                            // Du kan använda en Invoke eller Coroutine för att stänga av skaket efter 0.2 sekunder
            }
        }
     
        isHelicoptering = false;
        vCam.enabled = false;
        CamFreefall.SetActive(false);
        ItsFalling = false;
        IsMoving = false;
        ratchet.Gravity = GravityStart;
        ratchet.enabled = true;
        //RatchetController.RatchetController_.CanMove = true;
       // ratchet.CanMove = true;
        
       
        anim.SetBool("FreeFall", false);

        // Rotorn av och kroppen rak igen, även om man styr när han tar i marken
        if (HelikopterController.Instance != null) HelikopterController.Instance.CancelHelikopter();
        if (modelTransform != null) modelTransform.rotation = transform.rotation;
    }

    // Marken kan ligga på vilket lager som helst: banor från Moby Importer ligger på Default
    bool FindGround(out RaycastHit ground)
    {
        ground = default;
        float nearest = float.MaxValue;
        foreach (RaycastHit hit in Physics.RaycastAll(transform.position + Vector3.up, Vector3.down, helicopterDistance + 1f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearest || hit.transform.IsChildOf(transform) || (notGround != null && hit.transform.IsChildOf(notGround)) || hit.collider is CharacterController || hit.rigidbody != null) continue;
            nearest = hit.distance;
            ground = hit;
        }

        return nearest < float.MaxValue;
    }

    // Hanterar vad som händer när vi INTE faller
    void HandleNormalState()
    {
        // Säkerställ att vi inte råkar ha kvar fall-inställningar
        if (ratchet != null)
        {
           // ratchet.enabled = true;
            //ratchet.CanMove = true;
        }

        if (CamFreefall != null && CamFreefall.activeSelf)
        {
            CamFreefall.SetActive(false);
        }

        if (anim != null)
        {
            anim.SetBool("FreeFall", false);
        }

        // Stäng av vindljudet om det körs
        if (sound != null && sound.gameObject.activeSelf)
        {
            sound.gameObject.SetActive(false);
            MusicPlayed.gameObject.SetActive(true);
        }
    }

    // Hanterar Root Motion baserat på om det är en cutscene eller inte
    void HandleRootMotion()
    {
        if (IsScene)
        {
            // Om vi är i en specifik mission-scen (från ditt originalskript)
            if (EnemiesMission.instance != null && EnemiesMission.instance.Mission == 0)
            {
                anim.applyRootMotion = IsMoving;
            }
        }
        else
        {
            // Standardläge: Root Motion är på för normal rörelse
            anim.applyRootMotion = true;
        }
    }

   
    public void RunForward()
    {
        if (sound != null) sound.Play();
        IsMoving = true;


    }
    public void RunFalse()
    {

        IsMoving = false;


    }

    

}
