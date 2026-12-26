using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Box : MonoBehaviour
{

    int box = 1;
    int maxbox;

    public Transform Cracked;
    private GameObject obj;
    public Transform Bolt;

    public GameObject spawn;
    public AudioClip breakSound;
    // Start is called before the first frame update
    void Start()
    {
        box = maxbox;
        obj = GetComponent<GameObject>();
    }

    // Update is called once per frame
    void Update()
    {
       
    }


    private void OnDestroy()
    {
        // Körs även när scenen stängs, då ska inget nytt skapas
        if (!gameObject.scene.isLoaded) return;
        if (breakSound != null) AudioSource.PlayClipAtPoint(breakSound, transform.position);
        Instantiate(Bolt, spawn.transform.position, transform.rotation);
       Transform gb = Instantiate(Cracked, transform.position, transform.rotation);


        
       
        Destroy(gb.gameObject, 2);
        
    }

    public void Break(int damage)
    {
        box -= damage;
        
        
        if (box <= 0)
        {
            Destroy(gameObject);
            
            
            
        }

        
    }
}
