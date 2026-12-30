using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ShipTrigger : MonoBehaviour
{
    public Animator anime;
    [Tooltip("Skeppet som ska flyga sin spline. Tomt = det som Anime sitter på")]
    public RangerShipSpline ship;

    // Start is called before the first frame update
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    private void OnTriggerEnter(Collider other)
    {
        if(other.tag == "Player")
        {
            // Har skeppet en spline flyger det längs den, annars spelas animationen
            RangerShipSpline flight = ship;
            if (flight == null && anime != null) anime.TryGetComponent(out flight);

            if (flight != null && flight.InUse)
                flight.Fly();
            else if (anime != null)
                anime.SetTrigger("Trigger");
        }
    }
}
