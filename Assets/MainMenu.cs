using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class MainMenu : MonoBehaviour
{
    public GameObject Menu;
    public GameObject VideoPlayer;
    public GameObject NotactiveVideo_;
    public float FloatTime;
    float StartTime;
    public string Map;
    public GameObject MainMenu_;

    private void Start()
    {
        Time.timeScale = 1f;
        global::Menu.IsMenu = false;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        LoadMapName.NextMapToLoad = "";
        LoadMapName.NextSaveSlot = 0;
        LoadMapName.NextMapId = 0;
        LoadMapName.LoadingExistingSave = false;
        LoadMapName.DirectMapNavigation = false;
        LoadingScene.PendingLoadMap = "";
        LoadingScene.PendingMapId = 0;
        LoadingScene.HasPendingDirectMap = false;
        StartTime = FloatTime;
    }

    private void Update()
    {
        if (NotactiveVideo_ == null) return; // Ute i banorna finns inget intro

        // Med handkontroll bara nar introt visas, i menyn valjer kryss en knapp (MenuPad.cs)
        bool intro = NotactiveVideo_.activeSelf || VideoPlayer.activeInHierarchy;
        bool pressed = Input.GetKeyDown(KeyCode.Space) || (intro && (GameInput.JumpDown || GameInput.OptionsDown));
        if (GameInput.JumpDown || GameInput.Move != Vector2.zero) FloatTime = StartTime;

        if (pressed)
        {
            VideoPlayer.SetActive(false);
            Menu.SetActive(true);
        }

        if (NotactiveVideo_.activeSelf == false)
        {
            FloatTime -= Time.deltaTime;

            if (FloatTime < 0)
            {

                NotactiveVideo_.SetActive(true);
                MainMenu_.SetActive(false);

                FloatTime = StartTime;
            }
        }

        if (pressed)
        {
            FloatTime = StartTime;
            NotactiveVideo_.SetActive(false);
            MainMenu_.SetActive(true);
        }

      


      


    }


    public void preesed()
    {
        VideoPlayer.SetActive(false);
        Menu.SetActive(true);
    }




    public void LoadVeldin()
    {
        SceneManager.LoadScene(Map);
   
    }

    public void LoadAqouatos()
    {
        SceneManager.LoadScene("LoadingMap");
    }


    public void LoadMap(string st)
    {
        SceneManager.LoadScene(st);
    }
}
