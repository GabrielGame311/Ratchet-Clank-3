using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Cinemachine;
using UnityEngine.SceneManagement;


public class PlayerShip : MonoBehaviour
{

    public float MoveSpeed;
    public float ShootForce;
    public GameObject ParticlePrefab;


    public int CurrentHealth = 100;
    public int MaxHealth;
    public string LoadScene;
    public Transform point;
    public CinemachineVirtualCamera cn;
    public float mouseSensitivity = 0;
    float yRotation = 0;
    float xRotation = 0;
    float MovmentV = 0;
    public float ShootTime;
    float startshoot;
    public Transform Ship;

    public static PlayerShip playership_;

    //IOS
    public bool IsTrigger = false;

    public bool IsController = false;

    private bool isHolding = false;
    private float holdTimer = 0.0f;
    public int soundplaying;
    public AudioClip[] soundFX;
    public AudioSource sound;
    public float holdTimeThreshold = 1.0f;
    GameObject player;
    GameObject playerHolder;

    float startshoots;
    bool isshooting = false;
    float shooter = 2;
    public bool DisablePlayerDirectly;

    [Header("Flight feel")]
    public float Acceleration = 45f;
    public float LeanAngle = 18f;
    Vector3 velocity;
    Vector2 lean;
    Quaternion shipRotation;
    // Start is called before the first frame update
    void Start()
    {
        //startshoots = shooter;
        startshoot = ShootTime;
        Cursor.lockState = CursorLockMode.Locked;
        sound.GetComponent<AudioSource>();
        playerHolder = GameObject.FindGameObjectWithTag("Playerholder");
        player = GameObject.FindObjectOfType<RatchetController>().gameObject;
        if(DisablePlayerDirectly)
        {
            playerHolder.SetActive(false);
        }
        
       // player.SetActive(false);
        playership_ = GetComponent<PlayerShip>();
        MaxHealth = CurrentHealth;
        if (Ship != null) shipRotation = Ship.localRotation;
        
        cn = GetComponentInChildren<CinemachineVirtualCamera>();

       
    }

    // Update is called once per frame
    void Update()
    {

        
      
        

        if (IsController)
        {
            HealthBar.HealthBar_.SetHealth(CurrentHealth);
            HealthBar.HealthBar_.HealthText_.text = CurrentHealth.ToString() + " / " + MaxHealth.ToString();



            if (IOSController.IosController_ != null)
            {
                float h = IOSController.IosController_.JoyStick_.Horizontal * MoveSpeed * Time.deltaTime;
                float v = IOSController.IosController_.JoyStick_.Vertical * MoveSpeed * Time.deltaTime;

                transform.Translate(h, 0, v);
                float mouseX = IOSController.IosController_.JoyStick_Right.Horizontal * mouseSensitivity * Time.deltaTime;
                float mouseY = IOSController.IosController_.JoyStick_Right.Vertical * mouseSensitivity * Time.deltaTime;


                xRotation -= mouseY;
                xRotation = Mathf.Clamp(xRotation, -30, 30);
                yRotation += mouseX;
                transform.localRotation = Quaternion.Euler(xRotation, yRotation, 0);
                Fly(0, 0);
            }
            else
            {
                Vector2 stick = GameInput.Pad.Movment.ReadValue<Vector2>();
                float h = Mathf.Clamp(Input.GetAxisRaw("Horizontal") + stick.x, -1f, 1f);
                float v = Mathf.Clamp(Input.GetAxisRaw("Vertical") + stick.y, -1f, 1f);
                Fly(h, v);

                float mouseX = (Input.GetAxis("Mouse X") + GameInput.Look.x) * mouseSensitivity * Time.deltaTime;
                float mouseY = (Input.GetAxis("Mouse Y") + GameInput.Look.y) * mouseSensitivity * Time.deltaTime;


                xRotation -= mouseY;
                xRotation = Mathf.Clamp(xRotation, -30, 30);
                yRotation += mouseX;

                transform.localRotation = Quaternion.Euler(xRotation, yRotation, 0);

                if(isshooting == true)
                {
                    ShootTime -= Time.deltaTime;


                    if(ShootTime < 0)
                    {

                        isshooting = false;
                        startshoots = ShootTime;
                    }

                }


                if(isshooting == false)
                {
                    if (GameInput.ShootDown)
                    {
                        Shoot();

                        isshooting = true;

                    }

                }







                if (GameInput.ShootHeld)
                {
                    OnPointerDown();
                }
                else
                {
                    OnPointerUp();
                }

            }



















            /// transform.Rotate(0, mouseX, 0);









            if (isHolding)
            {
                holdTimer += Time.deltaTime;

                // Check if the hold time has reached the threshold
                if (holdTimer >= holdTimeThreshold)
                {

                    ShootTime -= Time.deltaTime;

                    if (ShootTime < 0)
                    {
                        ShootTime = startshoot;
                        Shoot();
                    }
                }
            }


           


           

        }

        if (IsTrigger)
        {
            if (GameInput.InteractDown())
            {
                playerHolder.SetActive(false);
                cn.enabled = true;
                GetComponentInChildren<Camera>().enabled = true;
                IsController = true;

            }
        }

    }


    private void OnTriggerEnter(Collider other)
    {
        if(other.tag == "Player")
        {

            IsTrigger = true;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.tag == "Player")
        {

            IsTrigger = false;
        }
    }

    // The ship glides into and out of its speed, and the model leans with the movement
    void Fly(float h, float v)
    {
        // Upp: mellanslag eller kryss. Ner: vänster shift eller R1
        float up = (Input.GetKey(KeyCode.Space) || GameInput.Pad.Jump.IsPressed() ? 1f : 0f)
            - (Input.GetKey(KeyCode.LeftShift) || GameInput.Pad.Crouch.IsPressed() ? 1f : 0f);
        Vector3 wanted = (transform.right * h + transform.forward * v + Vector3.up * up) * MoveSpeed;
        velocity = Vector3.MoveTowards(velocity, wanted, Acceleration * Time.deltaTime);
        transform.position += velocity * Time.deltaTime;

        if (Ship == null) return;
        Vector3 local = transform.InverseTransformDirection(velocity) / Mathf.Max(MoveSpeed, 0.01f);
        float turn = Mathf.Clamp(Input.GetAxis("Mouse X") + GameInput.Look.x, -1f, 1f);
        Vector2 target = new Vector2(local.z * 0.4f, -Mathf.Clamp(local.x + turn * 0.6f, -1.3f, 1.3f)) * LeanAngle;
        lean = Vector2.Lerp(lean, target, 1f - Mathf.Exp(-6f * Time.deltaTime));
        Ship.localRotation = Quaternion.Euler(lean.x, 0, lean.y) * shipRotation;
    }

    public void ShootingIos()
    {
        ShootTime = startshoot;
        Shoot();

        
    }
    public void OnPointerDown()
    {
        // The button is pressed
        isHolding = true;
    }

    public void OnPointerUp()
    {
        // The button is released
        isHolding = false;
        holdTimer = 0.0f; // Reset the timer
    }


    public void TakeDamage(int damage)
    {

        CurrentHealth -= damage;



        if(CurrentHealth < 0)
        {
            CurrentHealth = 0;

            Die();
        }


    }


    void Die()
    {

       

        StartCoroutine(wait());


    }

    private void OnDestroy()
    {
        


    }

    IEnumerator wait()
    {


        if (LoadScene != null)
        {
            playerHolder.SetActive(true);
            player.GetComponent<CharacterController>().enabled = false;
            player.GetComponent<Rigidbody>().AddForce(Vector3.up * 200, ForceMode.Impulse);
            player.GetComponent<Rigidbody>().AddForce(Vector3.left * 200, ForceMode.Impulse);

            player.transform.position = transform.position;
            player.GetComponent<CharacterController>().enabled = true;

            cn.enabled = false;
            GetComponentInChildren<Camera>().enabled = false;
        }

        yield return new WaitForSeconds(1);
       

        yield return new WaitForSeconds(2);
        
           
        

        yield return new WaitForSeconds(2);
       
        Destroy(Ship);
        yield return new WaitForSeconds(2);

        if(LoadScene != null)
        {
            SceneManager.LoadScene(LoadScene);
        }
        else
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
        
           
           
            Destroy(gameObject);
        

    }


    public void Shoot()
    {

        if (soundplaying < soundFX.Length - 1)
        {
            soundplaying++;
        }
        else
        {
            soundplaying = 0;
        }

      



                        

                      

            sound.PlayOneShot(soundFX[soundplaying]);
         

        GameObject prefab = Instantiate(ParticlePrefab, point.transform.position, point.transform.rotation);
        prefab.GetComponent<Rigidbody>().linearVelocity = point.transform.forward * ShootForce;

        HovershipRocket.Attach(prefab, transform);

        Destroy(prefab, 4);

      

    }
}
