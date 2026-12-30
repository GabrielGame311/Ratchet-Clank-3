using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>Knappar på en plats dit skeppen flyger: prova den, och dela en ihopsatt spline i in-bana och ut-bana.</summary>
[CustomEditor(typeof(DropshipRoute))]
class DropshipRouteEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var route = (DropshipRoute)target;
        if (CanSeparate(route))
        {
            EditorGUILayout.HelpBox("In-banan och ut-banan är ihopsatta till en spline. Dela dem så går de att ändra var för sig.", MessageType.Info);
            if (GUILayout.Button("Dela i in-bana och ut-bana"))
            {
                Separate(route);
                GUIUtility.ExitGUI();
            }
        }
        else if (!route.Ready) EditorGUILayout.HelpBox("Dra in en spline i Arrival.", MessageType.Warning);

        DrawDefaultInspector();

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
            if (GUILayout.Button(Application.isPlaying ? "Skicka ett skepp hit nu" : "Skicka ett skepp hit nu (i Play)", GUILayout.Height(26f)))
                route.SendNow();
    }

    /// <summary>En ihopsatt spline med två delar som båda går framåt: in och ut.</summary>
    internal static bool CanSeparate(DropshipRoute route)
    {
        if (route.Arrival != null || !route.TryGetComponent(out JoinedSpline joined) || joined.Parts.Count != 2) return false;
        return joined.Parts.TrueForAll(part => part != null && part.Spline != null && !part.Reverse && part.Spline.gameObject != route.gameObject);
    }

    internal static void Separate(DropshipRoute route)
    {
        var joined = route.GetComponent<JoinedSpline>();
        SplineContainer arrival = joined.Parts[0].Spline, departure = joined.Parts[1].Spline;

        Undo.RecordObject(route, "Dela banan");
        route.Arrival = arrival;
        route.Departure = departure;
        EditorUtility.SetDirty(route);
        PrefabUtility.RecordPrefabInstancePropertyModifications(route);

        Show(arrival, "In-bana ");
        Show(departure, "Ut-bana ");
        Undo.DestroyObjectImmediate(joined);
        if (route.TryGetComponent(out SplineContainer both)) Undo.DestroyObjectImmediate(both);
        if (route.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
    }

    static void Show(SplineContainer part, string label)
    {
        Undo.RecordObject(part.gameObject, "Dela banan");
        part.gameObject.SetActive(true);
        if (!part.name.StartsWith(label)) part.gameObject.name = label + part.name;
        PrefabUtility.RecordPrefabInstancePropertyModifications(part.gameObject);
    }
}
