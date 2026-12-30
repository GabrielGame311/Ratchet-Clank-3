using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>Bygger om den ihopsatta banan så fort du byter ordning, vänder eller lägger till en del.</summary>
[CustomEditor(typeof(JoinedSpline))]
class JoinedSplineEditor : Editor
{
    const string Menu = "GameObject/Ratchet & Clank 3/Sätt ihop valda splines till en";

    void OnEnable()
    {
        serializedObject.FindProperty("Parts").isExpanded = true; // listan är det man vill åt
    }

    public override void OnInspectorGUI()
    {
        var joined = (JoinedSpline)target;
        serializedObject.Update();
        EditorGUI.BeginChangeCheck();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("Parts"), new GUIContent("Delar, i ordning"), true);
        EditorGUILayout.PropertyField(serializedObject.FindProperty("MergeDistance"));
        if (EditorGUI.EndChangeCheck())
        {
            serializedObject.ApplyModifiedProperties();
            Build(joined);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Vänd hela banan"))
            {
                Undo.RecordObject(joined, "Vänd banan");
                joined.ReverseAll();
                Build(joined);
            }
            if (GUILayout.Button(new GUIContent("Bygg om", "Efter att du har ändrat en av delarna. Punkter du har flyttat på den ihopsatta banan görs om")))
                Build(joined);
        }

        EditorGUILayout.HelpBox("Dra i handtaget till vänster för att byta ordning. Den översta delen är där banan börjar.", MessageType.None);
    }

    internal static void Build(JoinedSpline joined)
    {
        var container = joined.GetComponent<SplineContainer>();
        Undo.RecordObject(container, "Sätt ihop splines");
        joined.Rebuild();
        EditorUtility.SetDirty(joined);
        EditorUtility.SetDirty(container);
        PrefabUtility.RecordPrefabInstancePropertyModifications(joined);
        PrefabUtility.RecordPrefabInstancePropertyModifications(container);
        if (joined.gameObject.scene.IsValid() && !Application.isPlaying) EditorSceneManager.MarkSceneDirty(joined.gameObject.scene);
        SceneView.RepaintAll();
    }

    static List<SplineContainer> Chosen() => Selection.objects.OfType<GameObject>()
        .Select(one => one.scene.IsValid() ? one.GetComponent<SplineContainer>() : null).Where(one => one != null).ToList();

    [MenuItem(Menu, true)]
    static bool CanJoin() => Chosen().Count > 1;

    /// <summary>Delarna ligger kvar där de är, den ihopsatta blir ett eget objekt.</summary>
    [MenuItem(Menu, false, 20)]
    static void Join(MenuCommand command)
    {
        // Från högerklick kommer kommandot en gång per valt objekt
        if (command != null && command.context != null && command.context != Selection.objects[0]) return;
        List<SplineContainer> parts = Chosen();
        if (parts.Count < 2) return;

        var go = new GameObject(string.Join(" + ", parts.Take(3).Select(one => one.name)) + (parts.Count > 3 ? " m.fl." : ""));
        Undo.RegisterCreatedObjectUndo(go, "Sätt ihop splines");
        if (go.scene != parts[0].gameObject.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, parts[0].gameObject.scene);
        go.transform.SetParent(parts[0].transform.parent, false);
        go.transform.position = parts[0].Spline.Count > 0 ? parts[0].transform.TransformPoint(parts[0].Spline[0].Position) : parts[0].transform.position;
        var joined = go.AddComponent<JoinedSpline>();
        joined.Parts = parts.ConvertAll(one => new JoinedSpline.Part { Spline = one });
        Build(joined);
        Selection.activeGameObject = go;
    }
}

[CustomPropertyDrawer(typeof(JoinedSpline.Part))]
class JoinedSplinePartDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

    public override void OnGUI(Rect rect, SerializedProperty property, GUIContent label)
    {
        bool first = property.propertyPath.EndsWith("[0]");
        var name = new Rect(rect.x, rect.y, 52f, rect.height);
        var turn = new Rect(rect.xMax - 58f, rect.y, 58f, rect.height);
        GUI.Label(name, first ? "Börjar" : "Sedan", first ? EditorStyles.boldLabel : EditorStyles.label);
        EditorGUI.PropertyField(new Rect(name.xMax, rect.y, turn.x - name.xMax - 8f, rect.height), property.FindPropertyRelative("Spline"), GUIContent.none);
        SerializedProperty reverse = property.FindPropertyRelative("Reverse");
        EditorGUI.BeginChangeCheck();
        bool value = EditorGUI.ToggleLeft(turn, new GUIContent("Vänd", "Åk den här delen åt andra hållet"), reverse.boolValue);
        if (EditorGUI.EndChangeCheck()) reverse.boolValue = value;
    }
}
