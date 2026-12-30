using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

namespace RatchetImport
{
    /// <summary>
    /// Turns the level's paths into SplineContainers of Unity's own Splines package, so that
    /// SplineAnimate and scripts that take a SplineContainer can follow them.
    /// </summary>
    internal static class RCSplineBuilder
    {
        /// <summary>
        /// Exports paths as prefabs in the level's Splines folder and, if <paramref name="place"/>
        /// is set, puts them in the open scene where they run in the level. Ones that were
        /// exported or placed before are left as they are. Returns how many were placed.
        /// </summary>
        public static int Export(RCEngineFile engine, List<RCSpline> splines, RCImportSettings settings, RCSceneOptions options,
            bool place, bool forShips, List<GameObject> objects)
        {
            string folder = RCMobyBuilder.CreateFolders(RCMobyBuilder.LevelFolder(engine, settings.outputFolder), "Splines");
            Transform group = place ? RCSceneBuilder.ChildGroup(RCSceneBuilder.LevelRoot(engine, options), "Splines") : null;
            int placed = 0;

            try
            {
                for (int i = 0; i < splines.Count; i++)
                {
                    RCSpline spline = splines[i];
                    if (EditorUtility.DisplayCancelableProgressBar("Exporting splines", spline.Name, (float) i / splines.Count))
                        break;

                    bool ship = forShips && IsInAndOut(spline);
                    string name = ship ? spline.Name.Replace("Spline", "Dropship") : spline.Name;
                    string path = folder + "/" + name + ".prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null || settings.rebuildPrefabs)
                        prefab = ship ? SaveShipRoute(spline, name, settings.importScale, path) : Save(spline, settings.importScale, path);

                    if (!place)
                    {
                        objects.Add(prefab);
                        continue;
                    }

                    Transform there = group.Find(name);
                    if (there == null)
                    {
                        there = ((GameObject) PrefabUtility.InstantiatePrefab(prefab, group)).transform;
                        there.localPosition = spline.points[0] * settings.importScale;
                        there.localRotation = Quaternion.identity;
                        Undo.RegisterCreatedObjectUndo(there.gameObject, "Export " + name);
                        placed++;
                    }

                    objects.Add(there.gameObject);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            if (placed > 0)
                EditorSceneManager.MarkSceneDirty(group.gameObject.scene);
            return placed;
        }

        /// <summary>The object stands at the first point and the knots are counted from there.</summary>
        private static GameObject Save(RCSpline source, float scale, string path)
        {
            if (source.parts != null)
                return SaveJoined(source, scale, path);

            var go = new GameObject(source.Name);

            try
            {
                go.AddComponent<SplineContainer>().Spline = Make(source, scale);
                go.transform.localPosition = source.points[0] * scale;
                return PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>Two paths where a ship can stop in between.</summary>
        private static bool IsInAndOut(RCSpline spline)
        {
            return spline.parts != null && spline.parts.Count == 2 && spline.parts.TrueForAll(p => !p.closed && !p.rail && p.points.Count > 1);
        }

        private const string EnemyShip = "11ffb3f0e0524ac4da63c2a9a43f04ea";

        /// <summary>
        /// The way in and the way out as two splines of their own below a DropshipRoute, which
        /// flies a ship in, lets it stop and drop its enemies, and sends it off again.
        /// </summary>
        private static GameObject SaveShipRoute(RCSpline source, string name, float scale, string path)
        {
            var go = new GameObject(name);

            try
            {
                go.transform.localPosition = source.points[0] * scale;
                var route = go.AddComponent<DropshipRoute>();
                var ways = new SplineContainer[2];

                for (int i = 0; i < 2; i++)
                {
                    RCSpline part = source.parts[i];
                    var points = new List<Vector3>(part.points);
                    if (source.reversed[i])
                        points.Reverse();
                    var way = new RCSpline { id = part.id };
                    way.points.AddRange(points);

                    var child = new GameObject((i == 0 ? "In-bana " : "Ut-bana ") + part.Name);
                    child.transform.SetParent(go.transform, false);
                    child.transform.localPosition = (points[0] - source.points[0]) * scale;
                    ways[i] = child.AddComponent<SplineContainer>();
                    ways[i].Spline = Make(way, scale);
                }

                route.Arrival = ways[0];
                route.Departure = ways[1];
                route.SendWhenNear = 80f;
                var enemyShip = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(EnemyShip));
                route.Visits = new[] { new DropshipRoute.Visit { Ship = enemyShip } };
                return PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private static Spline Make(RCSpline source, float scale)
        {
            var spline = new Spline { Closed = source.closed };
            foreach (Vector3 point in source.points)
            {
                // The game goes straight from point to point.
                spline.Add(new BezierKnot((point - source.points[0]) * scale), TangentMode.Linear);
            }

            return spline;
        }

        /// <summary>
        /// The whole way in one SplineContainer. The paths it is made of lie switched off below
        /// it, so that their order and direction can be changed in the Inspector afterwards.
        /// </summary>
        private static GameObject SaveJoined(RCSpline source, float scale, string path)
        {
            var go = new GameObject(source.Name);

            try
            {
                go.transform.localPosition = source.points[0] * scale;
                var joined = go.AddComponent<JoinedSpline>();

                for (int i = 0; i < source.parts.Count; i++)
                {
                    RCSpline part = source.parts[i];
                    var child = new GameObject(part.Name);
                    child.transform.SetParent(go.transform, false);
                    child.transform.localPosition = (part.points[0] - source.points[0]) * scale;
                    var container = child.AddComponent<SplineContainer>();
                    container.Spline = Make(part, scale);
                    child.SetActive(false);
                    joined.Parts.Add(new JoinedSpline.Part { Spline = container, Reverse = source.reversed[i] });
                }

                joined.Rebuild();
                return PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
