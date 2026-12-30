using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

namespace RatchetImport
{
    /// <summary>A place where the Galactic Rangers' dropship stops in a level, in Unity's space.</summary>
    internal sealed class RCShipStop
    {
        public int number;
        public Vector3 position;
        public Vector3 forward;

        /// <summary>The paths to and from the place. Null where the game has none.</summary>
        public RCSpline arrival, departure;

        /// <summary>Where the game's camera stands when the ship takes off.</summary>
        public Vector3? camera;

        /// <summary>The box that makes the ship come.</summary>
        public Matrix4x4? trigger;

        /// <summary>The way the ship flies here, with the game's own points or the ones made up for it.</summary>
        public readonly List<Vector3> route = new List<Vector3>();

        public string Name
        {
            get { return "Dropship " + number; }
        }

        /// <summary>High above the map, where the level starts with everyone jumping out.</summary>
        public bool InTheAir
        {
            get { return arrival == null && departure == null; }
        }

        public string Detail
        {
            get
            {
                if (InTheAir)
                    return "in the air   ·   no path in the game, a straight one is made   ·   "
                        + (number == 1 ? "flies when the game starts" : "starts with Fly() or Fly On Start");

                return (arrival != null ? "arrives on spline " + arrival.id : "arrives on spline " + departure.id + " backwards")
                    + (departure != null ? "   ·   leaves on " + departure.id : "")
                    + (camera.HasValue ? "   ·   camera" : "")
                    + (trigger.HasValue ? "   ·   trigger" : "");
            }
        }
    }

    /// <summary>
    /// The dropships of a level, ready to use: the project's own RangerShip on the game's path,
    /// with the game's camera and trigger. RC3 keeps them in the variables of the moby that
    /// steers the ship, four stops at the most in each.
    /// </summary>
    internal static class RCShips
    {
        private const string ShipGuid = "6c686b203fcc30948b1d7de2ff988b5b";
        private const string ShipName = "RangerShip (1)";

        /// <summary>The project's ship is this much smaller when it is as big as the game's.</summary>
        public const float ShipScale = 0.679f;

        private const int VariableSize = 1952;
        private const int DropAt = 0x6D0, TriggerAt = 0x710, ComeAt = 0x720, CameraAt = 0x760, StopAt = 0x770, ComeAgainAt = 0x780, LeaveAt = 0x790;

        // ------------------------------------------------------------- finding

        public static List<RCShipStop> Find(RCEngineFile engine, RCLevelFile level)
        {
            var result = new List<RCShipStop>();
            byte[] file = engine.game == RCGame.RaC3 ? level.GameplayFile() : null;
            if (file == null || !RCBinary.InRange(file, 0, 0x80))
                return result;

            List<RCSpline> splines = level.ReadSplines().FindAll(s => !s.rail);
            int mobies = RCBinary.I32(file, 0x4C), sizes = RCBinary.I32(file, 0x5C), variables = RCBinary.I32(file, 0x60);
            if (mobies <= 0 || sizes <= 0 || variables <= 0 || !RCBinary.InRange(file, mobies, 0x10))
                return result;

            int count = RCBinary.I32(file, mobies);
            for (int i = 0; i < count && RCBinary.InRange(file, mobies + 0x10 + i * 0x88, 0x88); i++)
            {
                int moby = mobies + 0x10 + i * 0x88;
                int entry = RCBinary.I32(file, moby + 0x68);
                if (RCBinary.I32(file, moby + 0x28) != RCDropship.Controller || entry < 0 || !RCBinary.InRange(file, sizes + entry * 8, 8))
                    continue;

                int at = variables + RCBinary.I32(file, sizes + entry * 8);
                if (RCBinary.I32(file, sizes + entry * 8 + 4) < VariableSize || !RCBinary.InRange(file, at, VariableSize))
                    continue;

                for (int stop = 0; stop < 4; stop++)
                    AddStops(file, at + stop * 4, splines, result);
            }

            return result;
        }

        private static void AddStops(byte[] file, int at, List<RCSpline> splines, List<RCShipStop> into)
        {
            Matrix4x4 drop, stop;
            bool drops = Place(file, RCBinary.I32(file, at + DropAt), out drop);

            if (Place(file, RCBinary.I32(file, at + StopAt), out stop))
            {
                RCShipStop ship = Add(stop, into);
                foreach (int come in new[] { ComeAt, ComeAgainAt })
                {
                    RCSpline path = Path(file, at + come, splines);
                    if (ship.arrival == null && path != null && Near(path.points[path.points.Count - 1], ship.position))
                        ship.arrival = path;
                }

                RCSpline away = Path(file, at + LeaveAt, splines);
                if (away != null && Near(away.points[0], ship.position))
                    ship.departure = away;

                Matrix4x4 found;
                // Some stops name a place far off, where something else happens after the flight.
                if (Place(file, RCBinary.I32(file, at + CameraAt), out found)
                    && Vector3.Distance(found.GetColumn(3), ship.position) < 60f)
                    ship.camera = (Vector3) found.GetColumn(3) + Vector3.up * 1.5f;
                if (ship.arrival != null && Place(file, RCBinary.I32(file, at + TriggerAt), out found))
                    ship.trigger = found;

                MakeRoute(ship);
                drops &= !Near(drop.GetColumn(3), ship.position);
            }

            if (drops)
                MakeRoute(Add(drop, into));
        }

        private static RCShipStop Add(Matrix4x4 place, List<RCShipStop> into)
        {
            Vector3 forward = place.GetColumn(0);
            forward.y = 0f;
            var ship = new RCShipStop { number = into.Count + 1, position = place.GetColumn(3), forward = forward.normalized };
            into.Add(ship);
            return ship;
        }

        private static bool Near(Vector3 a, Vector3 b)
        {
            return (a - b).magnitude < 12f;
        }

        private static RCSpline Path(byte[] file, int at, List<RCSpline> splines)
        {
            int id = RCBinary.I32(file, at);
            return id < 0 ? null : splines.Find(s => s.id == id && !s.closed && s.points.Count > 1);
        }

        /// <summary>One of the level's boxes. The columns are the game's own x, z and y axes.</summary>
        private static bool Place(byte[] file, int id, out Matrix4x4 place)
        {
            place = Matrix4x4.identity;
            int table = RCBinary.I32(file, 0x68);
            if (id < 0 || table <= 0 || !RCBinary.InRange(file, table, 0x10) || id >= RCBinary.I32(file, table)
                || !RCBinary.InRange(file, table + 0x10 + id * 0x80, 0x80))
                return false;

            int at = table + 0x10 + id * 0x80;
            Vector4 Row(int row)
            {
                return RCMobyFactory.SwapYZ(RCBinary.V3(file, at + row * 0x10));
            }

            Vector4 middle = Row(3);
            middle.w = 1f;
            place = new Matrix4x4(Row(0), Row(2), Row(1), middle);
            return ((Vector3) place.GetColumn(0)).sqrMagnitude > 0.0001f;
        }

        /// <summary>
        /// The game's points thinned out to one every few metres, since it has up to two hundred
        /// that nobody could move by hand, and ending exactly where the ship stops.
        /// </summary>
        private static void MakeRoute(RCShipStop ship)
        {
            if (ship.InTheAir)
            {
                foreach (float back in new[] { 160f, 100f, 50f, 0f })
                    ship.route.Add(ship.position - ship.forward * back + Vector3.up * (back * back * 0.0012f));
                return;
            }

            ship.route.AddRange(Thin((ship.arrival ?? ship.departure).points));
            if (ship.arrival == null)
                ship.route.Reverse();

            // The path itself ends up to two metres beside the place.
            Vector3 off = ship.position - ship.route[ship.route.Count - 1];
            float length = 0f;
            for (int i = 1; i < ship.route.Count; i++)
                length += Vector3.Distance(ship.route[i - 1], ship.route[i]);

            float left = 0f;
            Vector3 before = ship.route[ship.route.Count - 1];
            for (int i = ship.route.Count - 1; i >= 0; i--)
            {
                Vector3 point = ship.route[i];
                left += Vector3.Distance(before, point);
                before = point;
                ship.route[i] = point + off * Mathf.SmoothStep(1f, 0f, left / Mathf.Max(1f, Mathf.Min(length, 30f)));
            }
        }

        /// <summary>Keeps a point only where the way between its neighbours would leave the path.</summary>
        internal static List<Vector3> Thin(List<Vector3> points)
        {
            const float Every = 12f;
            var result = new List<Vector3> { points[0] };
            float since = 0f, total = 0f;
            for (int i = 1; i < points.Count; i++)
                total += Vector3.Distance(points[i - 1], points[i]);

            float step = total / Mathf.Max(2f, Mathf.Round(total / Every)), next = step;
            for (int i = 1; i < points.Count; i++)
            {
                float piece = Vector3.Distance(points[i - 1], points[i]);
                while (piece > 0f && since + piece >= next && next < total - step * 0.5f)
                {
                    result.Add(Vector3.Lerp(points[i - 1], points[i], (next - since) / piece));
                    next += step;
                }

                since += piece;
            }

            result.Add(points[points.Count - 1]);
            return result;
        }

        // ------------------------------------------------------------- making

        /// <summary>The project's own ship, or null. It has the door and the ramp as objects of their own.</summary>
        public static GameObject ShipPrefab()
        {
            var known = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(ShipGuid));
            if (IsShip(known))
                return known;

            foreach (string guid in AssetDatabase.FindAssets("RangerShip t:Prefab"))
            {
                var other = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (other != null && other.name == ShipName && IsShip(other))
                    return other;
            }

            return null;
        }

        private static bool IsShip(GameObject prefab)
        {
            return prefab != null && prefab.transform.Find("Object.003") != null && prefab.transform.Find("Bridgefbx") != null;
        }

        /// <summary>
        /// Saves each ship as a prefab in the level's Ships folder and, if <paramref name="place"/>
        /// is set, puts it in the open scene where it belongs in the level. Ones that were made or
        /// placed before are left as they are. Returns how many were placed.
        /// </summary>
        public static int Export(RCEngineFile engine, List<RCShipStop> ships, RCImportSettings settings, RCSceneOptions options,
            bool place, List<GameObject> objects)
        {
            GameObject model = ShipPrefab();
            if (model == null)
                throw new InvalidOperationException("The project has no prefab named " + ShipName + " with the parts Object.003 (door) and Bridgefbx (ramp).");

            string folder = RCMobyBuilder.CreateFolders(RCMobyBuilder.LevelFolder(engine, settings.outputFolder), "Ships");
            Transform group = place ? RCSceneBuilder.ChildGroup(RCSceneBuilder.LevelRoot(engine, options), "Ships") : null;
            int placed = 0;

            foreach (RCShipStop ship in ships)
            {
                string path = folder + "/" + ship.Name + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null || settings.rebuildPrefabs)
                    prefab = Save(ship, model, settings.importScale, path);

                if (!place)
                {
                    objects.Add(prefab);
                    continue;
                }

                Transform there = group.Find(ship.Name);
                if (there == null)
                {
                    there = ((GameObject) PrefabUtility.InstantiatePrefab(prefab, group)).transform;
                    there.localPosition = ship.position * settings.importScale;
                    there.localRotation = Quaternion.identity;
                    Undo.RegisterCreatedObjectUndo(there.gameObject, "Export " + ship.Name);
                    placed++;
                }

                objects.Add(there.gameObject);
            }

            AssetDatabase.SaveAssets();
            if (placed > 0)
                EditorSceneManager.MarkSceneDirty(group.gameObject.scene);
            return placed;
        }

        /// <summary>Everything is a child of one object that stands where the ship lands.</summary>
        private static GameObject Save(RCShipStop source, GameObject model, float scale, string path)
        {
            var root = new GameObject(source.Name);

            try
            {
                SplineContainer arrival = MakeSpline(root.transform, source, source.route, scale,
                    source.InTheAir ? "Arrival (made up)" : source.arrival != null ? "Arrival (spline " + source.arrival.id + ")"
                        : "Arrival (spline " + source.departure.id + " backwards)");
                SplineContainer departure = source.departure == null ? null
                    : MakeSpline(root.transform, source, Thin(source.departure.points), scale, "Departure (spline " + source.departure.id + ")");

                var ship = (GameObject) PrefabUtility.InstantiatePrefab(model, root.transform);
                Vector3 way = source.route[1] - source.route[0];
                way.y = 0f;
                ship.name = "RangerShip";
                ship.transform.localPosition = (source.route[0] - source.position) * scale;
                ship.transform.localRotation = Quaternion.LookRotation(way.sqrMagnitude > 0.01f ? way : source.forward);
                ship.transform.localScale = Vector3.one * (ShipScale * scale);

                var flight = ship.AddComponent<RangerShipSpline>();
                flight.spline = arrival;

                // Measured in a recording of the game, where it comes flying at full speed.
                flight.speed = 21f;
                flight.speedUpTime = 0f;
                flight.brakeTime = 4.8f;
                flight.sinkHeight = 1.2f;
                flight.sinkTime = 1.6f;
                flight.stopAtSplineEnd = true;
                flight.flyOnStart = source.InTheAir && source.number == 1;
                if (source.InTheAir)
                    flight.sinkHeight = 0f;
                flight.FaceWhenLanded(Quaternion.LookRotation(source.forward).eulerAngles.y);

                var leaving = ship.AddComponent<RangerShipDeparture>();
                leaving.takeOffSpline = departure;

                // The game's camera stays in one place and turns after the ship.
                var view = ship.AddComponent<RangerShipCamera>();
                view.view = RangerShipCamera.View.Place;
                view.turnSpeed = 2.3f;
                view.aimAhead = 8f;
                if (source.camera.HasValue)
                {
                    view.place = MakeCamera(root.transform, (source.camera.Value - source.position) * scale, source.forward);
                    leaving.cameraPlace = view.place.transform;
                }
                else if (source.arrival == null && !source.InTheAir)
                {
                    // It comes from the front here, past where the camera would be.
                    view.view = RangerShipCamera.View.FollowThenPlace;
                    view.switchBefore = 4.5f;
                }

                MakeDoorway(ship);
                if (!source.InTheAir)
                    MakeTrigger(root.transform, source, scale, flight);

                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static SplineContainer MakeSpline(Transform root, RCShipStop ship, List<Vector3> points, float scale, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = (points[0] - ship.position) * scale;

            var spline = new Spline();
            foreach (Vector3 point in points)
                spline.Add(new BezierKnot((point - points[0]) * scale), TangentMode.AutoSmooth);

            var container = go.AddComponent<SplineContainer>();
            container.Spline = spline;
            return container;
        }

        /// <summary>Only marks the place and the zoom. The ship's own camera is what shows it.</summary>
        private static Camera MakeCamera(Transform root, Vector3 at, Vector3 forward)
        {
            var camera = new GameObject("Camera place").AddComponent<Camera>();
            camera.transform.SetParent(root, false);
            camera.transform.localPosition = at;
            Vector3 look = Vector3.up * 3f + forward * 2f - at;
            camera.transform.localRotation = Quaternion.LookRotation(look);
            camera.fieldOfView = 50f;
            camera.enabled = false;
            return camera;
        }

        /// <summary>Inside the ship: going aboard makes it leave.</summary>
        private static void MakeDoorway(GameObject ship)
        {
            var inside = new GameObject("trigger");
            inside.transform.SetParent(ship.transform, false);
            inside.transform.localPosition = new Vector3(0f, 3.18f, -20.77f);
            var box = inside.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(10.6f, 9.35f, 66.18f);
            inside.AddComponent<Triggerscene>().RangerShip = ship;
        }

        /// <summary>What makes the ship come. Where the game has no box, a big one is put in front of the door.</summary>
        private static void MakeTrigger(Transform root, RCShipStop source, float scale, RangerShipSpline flight)
        {
            var go = new GameObject(source.trigger.HasValue ? "SHipTrigger" : "SHipTrigger (made up)");
            go.transform.SetParent(root, false);

            if (source.trigger.HasValue)
            {
                Matrix4x4 box = source.trigger.Value;
                go.transform.localPosition = ((Vector3) box.GetColumn(3) - source.position) * scale;
                go.transform.localRotation = Quaternion.LookRotation(box.GetColumn(2), box.GetColumn(1));
                go.transform.localScale = new Vector3(box.GetColumn(0).magnitude, box.GetColumn(1).magnitude, box.GetColumn(2).magnitude) * (2f * scale);
            }
            else
            {
                Vector3 front = source.camera ?? source.position + source.forward * 28f;
                go.transform.localPosition = (front - source.position) * scale;
                go.transform.localRotation = Quaternion.LookRotation(source.forward);
                go.transform.localScale = new Vector3(40f, 16f, 30f) * scale;
            }

            var collider = go.AddComponent<BoxCollider>();
            collider.isTrigger = true;
            go.AddComponent<ShipTrigger>().ship = flight;
        }
    }
}
