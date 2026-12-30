using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class RotateTorretUI : MonoBehaviour
{


    public float speed;
    // Start is called before the first frame update
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        transform.Rotate(0, 0, speed * 60f * Time.deltaTime); // Lika snabbt oavsett FPS
    }
}
