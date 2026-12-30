using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Lägger skeppens fem banor under Mission1 när Markedia öppnas utan dem, och fyller platslistan i SpawnTime om den är tom. Scenen sparas aldrig härifrån, det gör du med Ctrl+S.
/// Har scenen sparats med banorna en gång och du sedan tar bort dem läggs de inte dit igen, bara från menyn.
/// </summary>
[InitializeOnLoad]
static class MarkediaDropShips
{
    const string PrefabPath = "Assets/Ratchet and Clank 3/Prefab/MarkediaEnemie/MarkediaDropShipBanor.prefab";
    const string Menu = "Tools/Ratchet & Clank 3/Markedia: lägg in skeppens banor";
    static string Saved => "MarkediaDropShips.Saved." + Application.dataPath;

    static MarkediaDropShips()
    {
        EditorApplication.delayCall += Check;
        EditorSceneManager.sceneOpened += (scene, mode) => EditorApplication.delayCall += Check;
        EditorSceneManager.sceneSaved += scene =>
        {
            SpawnTime mission = Mission(scene);
            if (mission != null && HasRoutes(mission)) EditorPrefs.SetBool(Saved, true);
        };
        EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.EnteredEditMode) Check();
        };
    }

    static void Check()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorPrefs.GetBool(Saved)) Place();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            SpawnTime mission = Mission(SceneManager.GetSceneAt(i));
            FillList(mission);
            MoveChoices(mission);
            SplitJoined(mission);
        }
    }

    [MenuItem(Menu)]
    static void PlaceFromMenu()
    {
        GameObject there = Place();
        if (there != null) Selection.activeGameObject = there;
        else Debug.Log("Öppna Markedia först. Finns banorna redan ligger de under Mission1.");
    }

    [MenuItem(Menu, true)]
    static bool CanPlace() => !EditorApplication.isPlayingOrWillChangePlaymode;

    static GameObject Place()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            SpawnTime mission = Mission(scene);
            if (mission == null || HasRoutes(mission)) continue;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) return null;

            // Banorna ligger på spelets platser i världen, var Mission1 än står
            var routes = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(routes, "Skeppens banor");
            routes.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Undo.SetTransformParent(routes.transform, mission.transform, "Skeppens banor");
            FillList(mission);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Skeppens fem banor ligger nu under Mission1 i Markedia. Spara scenen med Ctrl+S.", routes);
            return routes;
        }
        return null;
    }

    // Listan syns i Inspector, så att platsernas ordning går att dra om
    static void FillList(SpawnTime mission)
    {
        if (mission == null || mission.Routes != null && mission.Routes.Length > 0 || !HasRoutes(mission)) return;
        Undo.RecordObject(mission, "Skeppens platser");
        mission.Routes = mission.GetComponentsInChildren<DropshipRoute>(true);
        EditorUtility.SetDirty(mission);
        EditorSceneManager.MarkSceneDirty(mission.gameObject.scene);
    }

    // Skepp som valdes i den gamla listan Ships flyttas till Visits. Då behåller även de andra platserna det skepp de hade
    static void MoveChoices(SpawnTime mission)
    {
        if (mission == null) return;
        DropshipRoute[] routes = mission.GetComponentsInChildren<DropshipRoute>(true);
        if (!System.Array.Exists(routes, route => new SerializedObject(route).FindProperty("Ships").prefabOverride)) return;

        foreach (DropshipRoute route in routes)
        {
            GameObject[] ships = System.Array.FindAll(route.Ships, ship => ship != null);
            bool untouched = !new SerializedObject(route).FindProperty("Visits").prefabOverride;
            if (untouched && ships.Length > 0)
            {
                Undo.RecordObject(route, "Skeppens val");
                route.Visits = System.Array.ConvertAll(ships, ship => new DropshipRoute.Visit { Ship = ship });
                EditorUtility.SetDirty(route);
                PrefabUtility.RecordPrefabInstancePropertyModifications(route);
            }
            var old = new SerializedObject(route);
            PrefabUtility.RevertPropertyOverride(old.FindProperty("Ships"), InteractionMode.AutomatedAction);
        }
        EditorSceneManager.MarkSceneDirty(mission.gameObject.scene);
        Debug.Log("Skeppen du valde på platserna ligger nu under Visits på varje bana. Spara scenen med Ctrl+S.", mission);
    }

    // Egna exporterade splines i listan delas i in-bana och ut-bana, så att skeppet stannar emellan och båda går att ändra
    static void SplitJoined(SpawnTime mission)
    {
        if (mission == null || mission.Routes == null) return;
        foreach (DropshipRoute route in mission.Routes)
        {
            if (route == null || !DropshipRouteEditor.CanSeparate(route)) continue;
            DropshipRouteEditor.Separate(route);
            Debug.Log($"{route.name} är delad i in-bana och ut-bana. Spara scenen med Ctrl+S.", route);
        }
    }

    static bool HasRoutes(SpawnTime mission) => mission.GetComponentInChildren<DropshipRoute>(true) != null;

    static SpawnTime Mission(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded || scene.name != "Markedia") return null;
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (SpawnTime one in root.GetComponentsInChildren<SpawnTime>(true))
                if (one.name == "Mission1") return one;
        return null;
    }
}
