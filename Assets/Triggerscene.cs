using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;

public class Triggerscene : MonoBehaviour
{
    public PlayableDirector playable;

    GameObject player;
    public GameObject Freefall;

    public GameObject RangerShip;
    public Transform SpawnPoint;
    // Start is called before the first frame update
    void Start()
    {
        // Utan egen Timeline: skeppet flyger iväg som i spelet när spelaren går ombord
        if (playable == null && RangerShip != null && RangerShip.GetComponent<RangerShipDeparture>() == null)
            RangerShip.AddComponent<RangerShipDeparture>();
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    private void OnTriggerEnter(Collider other)
    {
        if(other.tag == "Player")
        {
            if (playable == null)
            {
                Depart();
                return;
            }

            Freefall.SetActive(true);
            RangerShip.transform.position = SpawnPoint.transform.position;
            player = other.gameObject;
            playable.stopped += OnDirectorStopped;
            player.GetComponent<CharacterController>().enabled = false;
            player.transform.parent = gameObject.transform.parent;
            playable.Play();
        }
    }
    // Spelaren kan stå här redan när skeppet landar
    private void OnTriggerStay(Collider other)
    {
        if (playable == null && other.CompareTag("Player")) Depart();
    }

    private void Depart()
    {
        if (RangerShip == null || !RangerShip.TryGetComponent(out RangerShipDeparture departure) || !departure.Ready) return;

        departure.Play(() =>
        {
            if (Freefall != null) Freefall.SetActive(true);

            // Leder avfärden ingenstans står spelaren kvar på plattformen när bilden kommer tillbaka
            if (Freefall == null && SpawnPoint == null) BackToCheckpoint();

            // Skeppet som spelaren hoppar ur ligger i uppdraget (Ms1). När det slås på tar ShipFreefall över
            for (Transform t = SpawnPoint; t != null; t = t.parent)
                t.gameObject.SetActive(true);
        });
    }

    private static void BackToCheckpoint()
    {
        GameObject who = GameObject.FindGameObjectWithTag("Player");
        if (who == null || !TempCheckpoint.HasCheckpoint) return;

        bool walks = who.TryGetComponent(out CharacterController body) && body.enabled;
        if (walks) body.enabled = false;
        who.transform.position = TempCheckpoint.CheckpointPos;
        if (walks) body.enabled = true;
    }

    private void OnDirectorStopped(PlayableDirector director)
    {
        // Check if the stopped PlayableDirector is the one we're interested in.
        if (director == playable)
        {
            player.GetComponent<CharacterController>().enabled = true;
            player.transform.parent = null;
            Freefall.SetActive(true);
            player.GetComponent<freefall>().ItsFalling = true;
            // Perform your action when the timeline playback is completed.
            Debug.Log("Director playback completed!");

            // You can add your custom logic here.
        }
    }



}
