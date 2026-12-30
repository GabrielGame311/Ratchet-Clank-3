using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class DropShipsActive : MonoBehaviour
{

    public List<GameObject> enemies = new List<GameObject>();
    public int currentEnemyIndex = 0;
    [Tooltip("How many ships that attack at the same time")]
    public int ActiveAtOnce = 3;
   


    // Start is called before the first frame update
    void Start()
    {
       

    }

    // Update is called once per frame
    void Update()
    {
       
        int destroyed = 0;
        int active = 0;

        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i] == null)
            {
                destroyed++;
            }
            else if (active < ActiveAtOnce)
            {
                // Keep a few ships in the air, the next one joins when one is shot down
                active++;
                if (!enemies[i].activeSelf) enemies[i].SetActive(true);
            }
        }

        if (destroyed == currentEnemyIndex) return;
        currentEnemyIndex = destroyed;

        // The last ship ends the mission instead (EnemiesMission)
        if (destroyed >= enemies.Count) return;

        MissionSound.MissionSound_.i = currentEnemyIndex;
        MissionSound.MissionSound_.Mission4(currentEnemyIndex);
    }
}
