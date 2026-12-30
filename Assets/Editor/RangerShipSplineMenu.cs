using System.Linq;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>Ställer in splineflygningen på RangerShip (1) i den öppna scenen.</summary>
public static class RangerShipSplineMenu
{
    // Samma väg som MoveShip.anim tog, från berget till plattformen
    static readonly Vector3[] Route =
    {
        new Vector3(-324.61f, 110.37f, -357.93f), new Vector3(-348.17f, 112.03f, -366.63f), new Vector3(-367.11f, 112.64f, -395.98f),
        new Vector3(-391.45f, 102.62f, -413.07f), new Vector3(-427.19f, 95.73f, -413.27f), new Vector3(-467.33f, 96.27f, -397.18f),
        new Vector3(-486.5f, 91.5f, -386f), new Vector3(-493.43f, 83.70f, -376.64f)
    };

    const float LandingYaw = 86.35f; // luckan mot plattformen

    // Där spelets kamera står när skeppet landar vid plattformen på Veldin
    static readonly Vector3 GameLanding = new Vector3(-494.6f, 83f, -379.8f);
    static readonly Vector3 GameCamera = new Vector3(-470.6f, 84.3f, -373.4f);

    static GameObject FindShip()
    {
        return Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(t => t.name == "RangerShip (1)" && t.Find("Object.003") != null)
            .OrderByDescending(t => t.gameObject.activeInHierarchy).Select(t => t.gameObject).FirstOrDefault();
    }

    [MenuItem("Tools/Ratchet & Clank 3/RangerShip (1) på spline")]
    static void SetUp()
    {
        GameObject ship = FindShip();
        if (ship == null)
        {
            EditorUtility.DisplayDialog("RangerShip på spline", "Hittar inget RangerShip (1) i den öppna scenen.", "OK");
            return;
        }

        // Är en spline markerad används den, annars den som redan är vald, annars görs en ny
        SplineContainer chosen = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<SplineContainer>() : null;
        SetUp(ship, chosen);
    }

    [MenuItem("Tools/Ratchet & Clank 3/Kamera till RangerShip (1)")]
    static void SetUpCamera()
    {
        GameObject ship = FindShip();
        if (ship == null || !ship.TryGetComponent(out RangerShipSpline flight) || flight.spline == null)
        {
            EditorUtility.DisplayDialog("Kamera till RangerShip", ship == null ? "Hittar inget RangerShip (1) i den öppna scenen."
                : "Skeppet har ingen spline än. Välj \"RangerShip (1) på spline\" i samma meny först.", "OK");
            return;
        }

        SetUpCamera(flight);
    }

    public static RangerShipCamera SetUpCamera(RangerShipSpline flight)
    {
        GameObject ship = flight.gameObject;
        Undo.SetCurrentGroupName("Kamera till RangerShip");
        if (!ship.TryGetComponent(out RangerShipCamera view))
        {
            // Som i spelet: kameran står stilla och vrids efter skeppet
            view = Undo.AddComponent<RangerShipCamera>(ship);
            view.view = RangerShipCamera.View.Place;
            view.turnSpeed = 2.3f;
            view.aimAhead = 8f;
        }

        if (view.place == null && flight.FindLanding(out Pose landing))
        {
            var place = new GameObject("RangerShip Camera place").AddComponent<Camera>();
            Undo.RegisterCreatedObjectUndo(place.gameObject, "Kamera till RangerShip");
            place.enabled = false; // visar bara platsen
            place.fieldOfView = 50f;

            Vector3 middle = landing.position + Vector3.up * 3f;
            Vector3 from = Vector3.Distance(landing.position, GameLanding) < 30f ? GameCamera
                : RangerShipDeparture.Unblocked(ship.transform, middle, landing.position + landing.rotation * new Vector3(6.5f, 1.5f, 25f));
            place.transform.SetPositionAndRotation(from, Quaternion.LookRotation(middle - from));

            Undo.RecordObject(view, "Kamera till RangerShip");
            view.place = place;
        }

        PrefabUtility.RecordPrefabInstancePropertyModifications(view);
        EditorSceneManager.MarkSceneDirty(ship.scene);
        Selection.activeGameObject = view.place != null ? view.place.gameObject : ship;
        return view;
    }

    public static RangerShipSpline SetUp(GameObject ship, SplineContainer chosen)
    {
        Undo.SetCurrentGroupName("RangerShip på spline");
        if (!ship.TryGetComponent(out RangerShipSpline flight)) flight = Undo.AddComponent<RangerShipSpline>(ship);
        Undo.RecordObject(flight, "RangerShip på spline");

        if (chosen != null)
        {
            flight.spline = chosen;
        }
        else if (flight.spline == null)
        {
            var holder = new GameObject("RangerShip Spline");
            Undo.RegisterCreatedObjectUndo(holder, "RangerShip på spline");
            holder.transform.position = ship.transform.position;

            var path = new Spline();
            for (int i = 0; i < Route.Length; i++)
            {
                Vector3 point = i == 0 ? ship.transform.position : Route[i];
                path.Add(new BezierKnot((float3) (point - holder.transform.position)), TangentMode.AutoSmooth);
            }

            flight.spline = holder.AddComponent<SplineContainer>();
            flight.spline.Spline = path;
            flight.FaceWhenLanded(LandingYaw);
        }

        PrefabUtility.RecordPrefabInstancePropertyModifications(flight);
        EditorSceneManager.MarkSceneDirty(ship.scene);
        Selection.activeGameObject = ship;
        return flight;
    }
}
