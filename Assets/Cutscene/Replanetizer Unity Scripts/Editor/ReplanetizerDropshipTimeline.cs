// Replanetizer dropship scenes in your own Timeline (Editor only).
//
// Tools > Replanetizer > Dropship Scenes In Timeline
//
// Builds the Galactic Rangers dropship scenes of RC3 on your own ship objects, in your own Timeline:
//   Scene 1, takeoff at a continue point: the ramp closes, the ship lifts, turns round and flies off while a
//            camera on the ground in front of it follows it (timed after the game).
//   Scene 2, drop-off: the ship flies in, hovers, lowers the ramp, Ratchet, Clank and the Rangers jump out and
//            land in their first pose of Veldin's scene0 (where your player starts), then the ship flies off.
// Same motion as Replanetizer's dropship scenes. Your old tracks on the same objects are muted (not deleted),
// so "Remove dropship tracks" brings everything back the way it was.
//
// The ship: its root's +Z must point to the door (the front), like the RangerShip prefab. The door is the
// child "Object.003" (or the child farthest from the root); it closes about its bottom edge.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Replanetizer.Cutscenes
{
    public class ReplanetizerDropshipTimeline : EditorWindow
    {
        const string GROUP = "Replanetizer Dropship";
        const string CLIP_PREFIX = "Dropship ";
        const string JUMPERS = "Dropship jumpers (Replanetizer)";
        const float FPS = 60.0f;          // simulation and camera keys
        const int SHIP_STEP = 2;          // ship and jumper keys every 2nd frame (30 fps)
        const float FOV = 50.0f;          // vertical field of view of the game's cutscene camera

        // Takeoff timing (seconds), measured from a recording of the game
        public const float TAKEOFF_LENGTH = 7.5f;
        const float DOOR_OPEN = 1.65f;    // radians: the ramp lowered
        // Drop-off timing
        public const float DROPOFF_LENGTH = 9.5f;
        const float DROP_DOOR = 1.35f;
        const float FIRST_JUMP = 3.7f, JUMP_GAP = 0.35f, AIR_TIME = 0.9f;

        PlayableDirector director;
        bool doTakeoff = true, doDropoff = true;
        GameObject takeoffShip, dropoffShip;
        Camera takeoffCamera, dropoffCamera;
        float takeoffStart = 0.0f, dropoffStart = 6.78f;
        Transform landing;
        float headingYaw = 0.0f;
        string actorsFolder = "Assets/Cutscene/level1_scene0";
        bool extendShipActivation = true;
        Vector2 scroll;

        [MenuItem("Tools/Replanetizer/Dropship Scenes In Timeline")]
        static void Open()
        {
            var w = GetWindow<ReplanetizerDropshipTimeline>("Dropship");
            w.FillDefaults();
        }

        void OnEnable() => FillDefaults();

        // ------------------------------------------------------------------ UI

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox(
                "Bygger Galactic Rangers-skeppets scener från RC3 i din egen Timeline:\n" +
                "• Scen 1: rampen stängs, skeppet lyfter, vänder och flyger iväg (som i spelet vid en continue point).\n" +
                "• Scen 2: skeppet flyger in, svävar, öppnar rampen och Ratchet, Clank och Rangers hoppar ut och landar där spelaren börjar.\n" +
                "Dina gamla spår för samma skepp och kameror stängs av (mute), inget tas bort.", MessageType.Info);

            director = (PlayableDirector) EditorGUILayout.ObjectField("Timeline (PlayableDirector)", director, typeof(PlayableDirector), true);

            EditorGUILayout.Space();
            doTakeoff = EditorGUILayout.ToggleLeft("Scen 1: avfärd (continue point)", doTakeoff, EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(!doTakeoff))
            {
                takeoffShip = (GameObject) EditorGUILayout.ObjectField("Skepp", takeoffShip, typeof(GameObject), true);
                takeoffCamera = (Camera) EditorGUILayout.ObjectField("Kamera", takeoffCamera, typeof(Camera), true);
                takeoffStart = EditorGUILayout.FloatField("Start (s)", takeoffStart);
            }

            EditorGUILayout.Space();
            doDropoff = EditorGUILayout.ToggleLeft("Scen 2: avsläpp (Ratchet och Rangers hoppar ut)", doDropoff, EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(!doDropoff))
            {
                dropoffShip = (GameObject) EditorGUILayout.ObjectField("Skepp", dropoffShip, typeof(GameObject), true);
                dropoffCamera = (Camera) EditorGUILayout.ObjectField("Kamera", dropoffCamera, typeof(Camera), true);
                dropoffStart = EditorGUILayout.FloatField("Start (s)", dropoffStart);
                landing = (Transform) EditorGUILayout.ObjectField(new GUIContent("Ratchet landar vid", "Ratchet landar här och tittar åt samma håll. Skeppet kommer bakifrån."), landing, typeof(Transform), true);
                headingYaw = EditorGUILayout.Slider(new GUIContent("Vrid inflygningen (grader)", "Vrid hela scenen runt landningsplatsen, t.ex. om skeppet flyger in genom en kulle."), headingYaw, -180.0f, 180.0f);
                actorsFolder = EditorGUILayout.TextField(new GUIContent("Hoppare från", "En importerad Replanetizer-cutscene med actors/ och Clips/ (Veldins scene0)."), actorsFolder);
                extendShipActivation = EditorGUILayout.ToggleLeft("Låt skeppet synas tills det har flugit iväg (förlänger dess Activation-klipp)", extendShipActivation);
            }

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(director == null))
            {
                if (GUILayout.Button("Bygg scenerna i Timeline", GUILayout.Height(30))) Build();
                if (GUILayout.Button("Ta bort Dropship-spåren (slå på de gamla igen)")) Remove();
            }
            if (GUILayout.Button("Fyll i från scenen igen")) { director = null; takeoffShip = dropoffShip = null; takeoffCamera = dropoffCamera = null; landing = null; FillDefaults(); }
            EditorGUILayout.EndScrollView();
        }

        void FillDefaults()
        {
            if (director == null)
            {
                director = FindAll<PlayableDirector>().FirstOrDefault(d => d.name == "Scen4Ship");
                if (director == null && Selection.activeGameObject != null) director = Selection.activeGameObject.GetComponent<PlayableDirector>();
            }
            if (takeoffShip == null) takeoffShip = FindGameObject("RangerShip (1)");
            if (dropoffShip == null) dropoffShip = FindGameObject("RangerShip (2)");
            if (director != null)
            {
                if (takeoffCamera == null) takeoffCamera = director.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.name == "Camera");
                if (dropoffCamera == null) dropoffCamera = director.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.name == "CAm2");
                var timeline = director.playableAsset as TimelineAsset;
                if (timeline != null && dropoffShip != null)
                {
                    TimelineClip active = FindActivationClip(timeline, dropoffShip, -1.0);
                    if (active != null) dropoffStart = (float) active.start;
                }
            }
            if (landing == null)
            {
                GameObject player = FindGameObject("PlayerScen") ?? FindGameObject("PlayerHolder");
                if (player != null) landing = player.transform;
            }
        }

        // ------------------------------------------------------------------ Build / remove

        void Build()
        {
            var timeline = director != null ? director.playableAsset as TimelineAsset : null;
            if (timeline == null) { Message("Välj en PlayableDirector som har en Timeline."); return; }
            if (doTakeoff && (takeoffShip == null || takeoffCamera == null)) { Message("Scen 1 behöver ett skepp och en kamera."); return; }
            if (doDropoff && (dropoffShip == null || dropoffCamera == null || landing == null)) { Message("Scen 2 behöver ett skepp, en kamera och en landningsplats."); return; }

            string path = AssetDatabase.GetAssetPath(timeline);
            string backup = $"{Path.GetDirectoryName(path)}/{Path.GetFileNameWithoutExtension(path)} (backup).playable".Replace('\\', '/');
            if (AssetDatabase.LoadAssetAtPath<TimelineAsset>(backup) == null) AssetDatabase.CopyAsset(path, backup);

            Physics.SyncTransforms();
            Undo.RecordObject(director, "Dropship scenes");

            // Where the takeoff ship stands: what your own track does at the start (read before it is muted)
            Pose takeoffRest = default;
            if (doTakeoff)
            {
                if (!TryTrackPose(timeline, takeoffShip.GetComponent<Animator>(), takeoffStart, out takeoffRest))
                    takeoffRest = new Pose(takeoffShip.transform.localPosition, takeoffShip.transform.localRotation);
                takeoffRest = ToWorld(takeoffShip.transform.parent, takeoffRest);
            }

            RemoveGenerated(timeline);
            var log = new List<string>();
            var targets = new List<UnityEngine.Object>();
            if (doTakeoff) { targets.Add(GetOrAdd<Animator>(takeoffShip)); targets.Add(GetOrAdd<Animator>(takeoffCamera.gameObject)); }
            if (doDropoff) { targets.Add(GetOrAdd<Animator>(dropoffShip)); targets.Add(GetOrAdd<Animator>(dropoffCamera.gameObject)); }
            int muted = SetMuted(timeline, targets, true);

            var group = timeline.CreateTrack<GroupTrack>(null, GROUP);
            try
            {
                if (doTakeoff) BuildTakeoff(timeline, group, takeoffRest, log);
                if (doDropoff) BuildDropoff(timeline, group, log);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                log.Add("FEL: " + e.Message);
            }
            if (muted > 0) log.Add($"{muted} gamla spår för samma skepp/kameror är avstängda (mute).");
            log.Add($"Kopia av din Timeline före ändringen: {backup}");

            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(director.gameObject.scene);
            RefreshTimelineWindow();
            Debug.Log("[Replanetizer] Dropship:\n" + string.Join("\n", log));
            Message(string.Join("\n\n", log));
        }

        void Remove()
        {
            var timeline = director != null ? director.playableAsset as TimelineAsset : null;
            if (timeline == null) return;
            Undo.RecordObject(director, "Remove dropship scenes");
            RemoveGenerated(timeline);
            var targets = new List<UnityEngine.Object>();
            foreach (GameObject go in new[] { takeoffShip, dropoffShip, takeoffCamera != null ? takeoffCamera.gameObject : null, dropoffCamera != null ? dropoffCamera.gameObject : null })
            {
                if (go == null) continue;
                var a = go.GetComponent<Animator>();
                if (a != null) targets.Add(a);
            }
            int n = SetMuted(timeline, targets, false);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(director.gameObject.scene);
            RefreshTimelineWindow();
            Message($"Dropship-spåren är borttagna och {n} av dina gamla spår är på igen.");
        }

        void RemoveGenerated(TimelineAsset timeline)
        {
            foreach (TrackAsset root in timeline.GetRootTracks().Where(t => t is GroupTrack && t.name == GROUP).ToList())
            {
                foreach (TrackAsset child in AllChildren(root).Reverse().ToList())
                {
                    director.ClearGenericBinding(child);
                    timeline.DeleteTrack(child);
                }
                timeline.DeleteTrack(root);
            }
            string path = AssetDatabase.GetAssetPath(timeline);
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (o is AnimationClip clip && clip.name.StartsWith(CLIP_PREFIX))
                {
                    AssetDatabase.RemoveObjectFromAsset(clip);
                    DestroyImmediate(clip, true);
                }
            }
            Transform old = director.transform.Find(JUMPERS);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        }

        int SetMuted(TimelineAsset timeline, List<UnityEngine.Object> targets, bool mute)
        {
            int n = 0;
            foreach (TrackAsset track in timeline.GetOutputTracks())
            {
                if (!(track is AnimationTrack) || IsOurs(track)) continue;
                UnityEngine.Object binding = director.GetGenericBinding(track);
                if (binding == null && track.parent is TrackAsset parent) binding = director.GetGenericBinding(parent); // override tracks
                if (binding == null || !targets.Contains(binding) || track.muted == mute) continue;
                track.muted = mute;
                n++;
            }
            return n;
        }

        static bool IsOurs(TrackAsset track)
        {
            for (PlayableAsset p = track; p is TrackAsset t; p = t.parent)
                if (t is GroupTrack && t.name == GROUP) return true;
            return false;
        }

        static IEnumerable<TrackAsset> AllChildren(TrackAsset t)
        {
            foreach (TrackAsset c in t.GetChildTracks())
            {
                yield return c;
                foreach (TrackAsset cc in AllChildren(c)) yield return cc;
            }
        }

        // ------------------------------------------------------------------ Scene 1: takeoff

        void BuildTakeoff(TimelineAsset timeline, GroupTrack group, Pose rest, List<string> log)
        {
            Rig rig = Rig.Make(takeoffShip.transform);
            Vector3 up = Vector3.up;
            Vector3 fwd0 = Flat(rest.rotation * Vector3.forward, Vector3.forward);
            Vector3 right0 = Vector3.Cross(up, fwd0);

            int frames = Mathf.RoundToInt(TAKEOFF_LENGTH * FPS) + 1;
            float dt = 1.0f / FPS;
            var shipPos = new List<Vector3>(); var shipRot = new List<Quaternion>();
            var doorPos = new List<Vector3>(); var doorRot = new List<Quaternion>();
            Vector3 travel = Vector3.zero;
            for (int f = 0; f < frames; f++)
            {
                float t = f * dt;
                float lift = 11.0f * SS(0.9f, 2.6f, t);
                float bob = 0.12f * Mathf.Sin(t * 3.1f) * SS(1.0f, 2.0f, t) * (1.0f - SS(3.5f, 4.5f, t));
                float yawT = SS(1.3f, 4.8f, t);
                float yaw = 180.0f * yawT;                                   // turns round to the right
                float roll = -20.0f * Mathf.Sin(Mathf.PI * yawT);            // banks into the turn
                float pitch = 14.0f * SS(1.3f, 2.4f, t);                     // nose up
                float speed = 10.0f * SS(3.6f, 5.0f, t);
                Quaternion yawQ = Quaternion.AngleAxis(yaw, up);
                travel += (yawQ * fwd0 + up * 0.35f) * speed * dt;

                shipPos.Add(rest.position + up * (lift + bob) + travel);
                shipRot.Add(yawQ * rest.rotation * Quaternion.Euler(-pitch, 0.0f, roll));

                float door = DOOR_OPEN * (1.0f - SS(0.75f, 1.5f, t));
                rig.DoorPose(door, out Vector3 dp, out Quaternion dq);
                doorPos.Add(dp); doorRot.Add(dq);
            }

            // Camera: on the ground in front of the ship, following it with a little lag
            Vector3 camPos = rest.position + fwd0 * (rig.hullFront + 9.0f) + right0 * 2.0f;
            camPos.y = (rest.position + rest.rotation * rig.HingeW).y + 2.0f;
            camPos = Unblocked(rest.position + rest.rotation * rig.HullCenterW, camPos, takeoffShip.transform);
            var camRot = new List<Quaternion>(frames);
            Vector3 look = Vector3.zero;
            for (int f = 0; f < frames; f++)
            {
                Vector3 target = shipPos[f] + shipRot[f] * rig.HullCenterW;
                look = f == 0 ? target : look + (target - look) * (1.0f - Mathf.Exp(-dt * 5.0f));
                camRot.Add(Quaternion.LookRotation(look - camPos, up));
            }

            AnimationClip shipClip = NewClip(timeline, CLIP_PREFIX + "takeoff ship");
            var w = new CurveWriter(shipClip, FPS);
            w.Transform("", Local(takeoffShip.transform.parent, shipPos, shipRot), SHIP_STEP);
            if (rig.door != null) w.Transform(AnimationUtility.CalculateTransformPath(rig.door, takeoffShip.transform), (doorPos, doorRot), SHIP_STEP);
            AddAnimation(timeline, group, $"Scen 1: skepp ({takeoffShip.name})", GetOrAdd<Animator>(takeoffShip), shipClip, takeoffStart);

            AnimationClip camClip = NewClip(timeline, CLIP_PREFIX + "takeoff camera");
            w = new CurveWriter(camClip, FPS);
            w.Transform("", Local(takeoffCamera.transform.parent, Enumerable.Repeat(camPos, frames).ToList(), camRot), 1);
            CameraExtras(w, takeoffCamera, TAKEOFF_LENGTH);
            AddAnimation(timeline, group, $"Scen 1: kamera ({takeoffCamera.name})", GetOrAdd<Animator>(takeoffCamera.gameObject), camClip, takeoffStart);

            log.Add($"Scen 1 (avfärd) på {takeoffShip.name}: {takeoffStart:0.##}–{takeoffStart + TAKEOFF_LENGTH:0.##} s, " +
                    $"rampen stängs, skeppet lyfter, vänder och flyger iväg; {takeoffCamera.name} följer det.");
        }

        // ------------------------------------------------------------------ Scene 2: drop-off

        class Jumper
        {
            public string name; public GameObject prefab; public AnimationClip pose; public Vector3 anchor;
            public bool ratchet; public int leader = -1; public GameObject instance;
            public Vector3 land; public List<Vector3> path;
        }

        void BuildDropoff(TimelineAsset timeline, GroupTrack group, List<string> log)
        {
            Rig rig = Rig.Make(dropoffShip.transform);
            Vector3 up = Vector3.up;
            Transform[] ignore = { dropoffShip.transform, takeoffShip != null ? takeoffShip.transform : null, landing, director.transform };

            // Who jumps: the actors of the imported scene, Ratchet first; Clank and weapons stay next to their leader
            List<Jumper> jumpers = LoadJumpers(log);
            Jumper ratchet = jumpers.FirstOrDefault(j => j.ratchet) ?? jumpers.FirstOrDefault();

            Vector3 heading = Quaternion.AngleAxis(headingYaw, up) * Flat(landing.forward, Vector3.forward);
            Vector3 right = Vector3.Cross(up, heading);
            Vector3 center = landing.position;
            center.y = Ground(center, center.y, ignore);
            foreach (Jumper j in jumpers)
            {
                Vector3 offset = ratchet != null ? j.anchor - ratchet.anchor : Vector3.zero;
                Vector3 p = center + offset;
                if (j.leader < 0) p.y = Ground(p, center.y + offset.y, ignore);
                j.land = p;
            }
            foreach (Jumper j in jumpers.Where(j => j.leader >= 0)) j.land = jumpers[j.leader].land + (j.anchor - jumpers[j.leader].anchor);
            var leaders = jumpers.Where(j => j.leader < 0).ToList();
            Vector3 groupCenter = leaders.Count > 0 ? leaders.Aggregate(Vector3.zero, (s, j) => s + j.land) / leaders.Count : center;
            float ground = leaders.Count > 0 ? leaders.Min(j => j.land.y) : center.y;

            // Hover: the door's bottom edge 2.5 units behind the group and 4.5 units above the ground
            Quaternion aligned = Quaternion.LookRotation(heading, up);
            Vector3 hinge = aligned * rig.HingeW;
            Vector3 hover = groupCenter - heading * 2.5f - new Vector3(hinge.x, 0.0f, hinge.z);
            hover.y = ground + 4.5f - hinge.y;
            Vector3 start = hover - heading * 90.0f + up * 22.0f;
            const float LEAVE_TURN = -97.0f; // away from the camera, which stands to the right

            int frames = Mathf.RoundToInt(DROPOFF_LENGTH * FPS) + 1;
            float dt = 1.0f / FPS;
            var shipPos = new List<Vector3>(); var shipRot = new List<Quaternion>();
            var doorPos = new List<Vector3>(); var doorRot = new List<Quaternion>();
            Vector3 travel = Vector3.zero;
            for (int f = 0; f < frames; f++)
            {
                float t = f * dt;
                float x = Mathf.Clamp01(t / 2.8f);
                float e = 1.0f - Mathf.Pow(1.0f - x, 3.0f);
                Vector3 pos = Vector3.Lerp(start, hover, e);
                pos += up * (0.15f * Mathf.Sin(t * 2.7f) * SS(2.6f, 3.3f, t) * (1.0f - SS(5.6f, 6.2f, t)));
                float yaw = LEAVE_TURN * SS(6.0f, 8.0f, t);
                float speed = 40.0f * SS(6.3f, 8.4f, t);
                Quaternion yawQ = Quaternion.AngleAxis(yaw, up);
                travel += (yawQ * heading + up * 0.4f) * speed * dt + up * (3.0f * dt * SS(5.9f, 6.7f, t));
                pos += travel;
                float pitch = -4.0f * (1.0f - SS(1.6f, 2.4f, t)) + 10.0f * SS(1.8f, 2.7f, t) * (1.0f - SS(2.9f, 3.7f, t)) + 8.0f * SS(6.2f, 7.4f, t);
                float roll = 14.0f * Mathf.Sin(Mathf.PI * SS(6.0f, 8.0f, t));
                shipPos.Add(pos);
                shipRot.Add(yawQ * aligned * Quaternion.Euler(-pitch, 0.0f, roll));

                float door = DROP_DOOR * SS(2.9f, 3.5f, t) * (1.0f - SS(5.6f, 6.2f, t));
                rig.DoorPose(door, out Vector3 dp, out Quaternion dq);
                doorPos.Add(dp); doorRot.Add(dq);
            }

            // Jumpers: stand in the cabin, run to the ramp and jump down onto their spot
            for (int i = 0; i < leaders.Count; i++)
            {
                Jumper j = leaders[i];
                float lateral = (i % 3 - 1) * 1.1f;
                Vector3 inside = rig.HingeW + new Vector3(lateral, 0.35f, -(2.2f + 1.3f * (i / 3)));
                Vector3 edge = rig.HingeW + new Vector3(lateral * 0.6f, 0.35f, 0.6f);
                float jump = FIRST_JUMP + JUMP_GAP * i;
                j.path = new List<Vector3>(frames);
                Vector3 from = Vector3.zero; bool haveFrom = false;
                for (int f = 0; f < frames; f++)
                {
                    float t = f * dt;
                    Vector3 p;
                    if (t < jump - 0.45f) p = shipPos[f] + shipRot[f] * inside;
                    else if (t < jump) p = shipPos[f] + shipRot[f] * Vector3.Lerp(inside, edge, SS(jump - 0.45f, jump, t));
                    else
                    {
                        if (!haveFrom) { from = shipPos[f] + shipRot[f] * edge; haveFrom = true; }
                        float k = Mathf.Clamp01((t - jump) / AIR_TIME);
                        p = Vector3.Lerp(from, j.land, k) + up * (4.0f * 1.3f * k * (1.0f - k));
                    }
                    j.path.Add(p);
                }
            }
            foreach (Jumper j in jumpers.Where(j => j.leader >= 0))
            {
                Vector3 offset = j.anchor - jumpers[j.leader].anchor;
                j.path = jumpers[j.leader].path.Select(p => p + offset).ToList();
            }

            // Camera: on the ground in front of the group, looking back at the ship and the jump
            Vector3 camPos = groupCenter + heading * 11.0f + right * 5.0f + up * 1.7f;
            camPos.y = Mathf.Max(camPos.y, Ground(camPos, camPos.y, ignore) + 1.2f);
            camPos = Unblocked(groupCenter + up, camPos, dropoffShip.transform);
            var camRot = new List<Quaternion>(frames);
            Vector3 look = Vector3.zero;
            for (int f = 0; f < frames; f++)
            {
                float t = f * dt;
                Vector3 shipCenter = shipPos[f] + shipRot[f] * rig.HullCenterW;
                Vector3 action = (shipPos[f] + shipRot[f] * rig.HingeW + groupCenter + up) * 0.5f;
                float wgt = SS(3.0f, 4.0f, t) * (1.0f - SS(5.8f, 6.8f, t));
                Vector3 target = Vector3.Lerp(shipCenter, action, wgt);
                look = f == 0 ? target : look + (target - look) * (1.0f - Mathf.Exp(-dt * 4.0f));
                camRot.Add(Quaternion.LookRotation(look - camPos, up));
            }

            // Ship
            AnimationClip shipClip = NewClip(timeline, CLIP_PREFIX + "drop-off ship");
            var w = new CurveWriter(shipClip, FPS);
            w.Transform("", Local(dropoffShip.transform.parent, shipPos, shipRot), SHIP_STEP);
            if (rig.door != null) w.Transform(AnimationUtility.CalculateTransformPath(rig.door, dropoffShip.transform), (doorPos, doorRot), SHIP_STEP);
            AddAnimation(timeline, group, $"Scen 2: skepp ({dropoffShip.name})", GetOrAdd<Animator>(dropoffShip), shipClip, dropoffStart);

            // Camera
            AnimationClip camClip = NewClip(timeline, CLIP_PREFIX + "drop-off camera");
            w = new CurveWriter(camClip, FPS);
            w.Transform("", Local(dropoffCamera.transform.parent, Enumerable.Repeat(camPos, frames).ToList(), camRot), 1);
            CameraExtras(w, dropoffCamera, DROPOFF_LENGTH);
            AddAnimation(timeline, group, $"Scen 2: kamera ({dropoffCamera.name})", GetOrAdd<Animator>(dropoffCamera.gameObject), camClip, dropoffStart);

            // When the scene ends: the ship's own activation clip; the player takes over when PlayerHolder turns on
            TimelineClip shipActive = FindActivationClip(timeline, dropoffShip, dropoffStart);
            double sceneEnd = shipActive != null ? shipActive.end : dropoffStart + 7.0;
            double handoff = FindPlayerHandoff(timeline) ?? sceneEnd;
            double lastLanding = dropoffStart + FIRST_JUMP + JUMP_GAP * Math.Max(0, leaders.Count - 1) + AIR_TIME;
            handoff = Math.Min(Math.Max(handoff, lastLanding + 0.2), Math.Max(sceneEnd, lastLanding + 0.2));
            if (extendShipActivation && shipActive != null && shipActive.end < dropoffStart + DROPOFF_LENGTH)
                shipActive.duration = dropoffStart + DROPOFF_LENGTH - shipActive.start;

            // Jumper objects and tracks
            if (jumpers.Count > 0)
            {
                var root = new GameObject(JUMPERS);
                Undo.RegisterCreatedObjectUndo(root, "Dropship jumpers");
                root.transform.SetParent(director.transform, false);
                var ratchetGroup = new GameObject("Ratchet och Clank");
                ratchetGroup.transform.SetParent(root.transform, false);
                var rangerGroup = new GameObject("Rangers");
                rangerGroup.transform.SetParent(root.transform, false);

                int rangerNo = 0;
                foreach (Jumper j in jumpers)
                {
                    bool withRatchet = j == ratchet || (j.leader >= 0 && jumpers[j.leader] == ratchet);
                    Transform parent = withRatchet ? ratchetGroup.transform : rangerGroup.transform;
                    var go = (GameObject) PrefabUtility.InstantiatePrefab(j.prefab, parent);
                    if (PrefabUtility.IsPartOfPrefabInstance(go)) PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    go.name = j.name.Contains("Ranger") ? $"Galactic Ranger {++rangerNo}" : j.name;
                    foreach (var legacy in go.GetComponentsInChildren<Animation>(true)) DestroyImmediate(legacy);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                    j.instance = go;

                    AnimationClip clip = NewClip(timeline, CLIP_PREFIX + "drop-off " + go.name);
                    w = new CurveWriter(clip, FPS);
                    var rot = Enumerable.Repeat(Quaternion.identity, j.path.Count).ToList(); // the pose carries the facing
                    w.Transform("", Local(parent, j.path, rot), SHIP_STEP);
                    if (j.pose != null) w.Pose(j.pose, DROPOFF_LENGTH);
                    AddAnimation(timeline, group, $"Scen 2: {go.name}", GetOrAdd<Animator>(go), clip, dropoffStart);
                }

                AddActivation(timeline, group, "Scen 2: Ratchet och Clank syns", ratchetGroup, dropoffStart, handoff);
                AddActivation(timeline, group, "Scen 2: Rangers syns", rangerGroup, dropoffStart, Math.Max(sceneEnd, lastLanding + 0.2));
            }

            log.Add($"Scen 2 (avsläpp) på {dropoffShip.name}: {dropoffStart:0.##}–{dropoffStart + DROPOFF_LENGTH:0.##} s. " +
                    $"{jumpers.Count} hoppare landar vid {landing.name} (sista landar vid {lastLanding:0.##} s); " +
                    $"Ratchet och Clank försvinner vid {handoff:0.##} s när spelaren tar över.");
            if (extendShipActivation && shipActive != null)
                log.Add($"{dropoffShip.name} syns nu till {shipActive.end:0.##} s så att den hinner flyga iväg.");
        }

        List<Jumper> LoadJumpers(List<string> log)
        {
            var list = new List<Jumper>();
            string folder = actorsFolder.TrimEnd('/');
            string actorsDir = folder + "/actors";
            if (!AssetDatabase.IsValidFolder(actorsDir))
            {
                log.Add($"Hittade inte {actorsDir}: inga hoppare (bara skepp och kamera).");
                return list;
            }

            // First positions of the actors in the scene (their anchors)
            AnimationClip sceneClip = AssetDatabase.FindAssets("t:AnimationClip", new[] { folder + "/Clips" })
                .Select(g => AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(g)))
                .FirstOrDefault(c => c != null && c.name.EndsWith("_camera_and_positions"));

            foreach (string file in Directory.GetFiles(actorsDir).Where(f => f.EndsWith(".gltf") || f.EndsWith(".glb")).OrderBy(f => f))
            {
                string assetPath = file.Replace('\\', '/');
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (prefab == null) continue;
                string baseName = Path.GetFileNameWithoutExtension(assetPath);          // 00_Ratchet
                string node = "Actor_" + baseName;                                       // Actor_00_Ratchet
                string display = baseName.Length > 3 && char.IsDigit(baseName[0]) ? baseName.Substring(3).Replace('_', ' ') : baseName;
                var j = new Jumper
                {
                    name = display, prefab = prefab, ratchet = display.Contains("Ratchet"),
                    pose = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{folder}/Clips/{node}.anim"),
                };
                if (sceneClip == null || !TrySample(sceneClip, node, 0.0f, out j.anchor, out _)) j.anchor = new Vector3(list.Count * 1.2f, 0.0f, 0.0f);
                list.Add(j);
            }
            list = list.OrderBy(j => j.ratchet ? 0 : 1).ToList();

            // Clank, weapons and other small things go with the closest person within 2.5 units
            for (int i = 0; i < list.Count; i++)
            {
                Jumper j = list[i];
                bool person = j.ratchet || j.name.Contains("Ranger");
                if (person) continue;
                int best = -1; float bestD = 2.5f;
                for (int k = 0; k < list.Count; k++)
                {
                    if (k == i || !(list[k].ratchet || list[k].name.Contains("Ranger"))) continue;
                    float d = (list[k].anchor - j.anchor).magnitude;
                    if (d < bestD) { bestD = d; best = k; }
                }
                j.leader = best;
            }
            return list;
        }

        // ------------------------------------------------------------------ Ship rig

        class Rig
        {
            public Transform door;
            public Vector3 scale = Vector3.one;
            public Vector3 hingeL, closedPos;        // ship root local (unscaled)
            public Quaternion closedRot = Quaternion.identity;
            public Vector3 hullMinL, hullMaxL;
            public float doorSign = 1.0f;
            public float hullFront;                  // world units from the root to the front of the hull

            public Vector3 HingeW => Vector3.Scale(scale, hingeL);
            public Vector3 HullCenterW => Vector3.Scale(scale, (hullMinL + hullMaxL) * 0.5f);

            /// <summary>Door pose (local to the ship root) when lowered by an angle in radians.</summary>
            public void DoorPose(float angle, out Vector3 pos, out Quaternion rot)
            {
                Quaternion q = Quaternion.AngleAxis(doorSign * angle * Mathf.Rad2Deg, Vector3.right);
                pos = hingeL + q * (closedPos - hingeL);
                rot = q * closedRot;
            }

            public static Rig Make(Transform root)
            {
                var rig = new Rig { scale = root.lossyScale, door = FindDoor(root) };

                var hull = new List<Vector3>();
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || (rig.door != null && mf.transform.IsChildOf(rig.door))) continue;
                    foreach (Vector3 c in Corners(mf.sharedMesh.bounds)) hull.Add(root.InverseTransformPoint(mf.transform.TransformPoint(c)));
                }
                if (hull.Count == 0) hull.Add(Vector3.zero);
                rig.hullMinL = hull.Aggregate(Vector3.Min);
                rig.hullMaxL = hull.Aggregate(Vector3.Max);
                rig.hullFront = rig.hullMaxL.z * rig.scale.z;

                rig.hingeL = new Vector3(0.0f, rig.hullMinL.y, rig.hullMaxL.z);
                if (rig.door != null)
                {
                    // Closed pose: as in the prefab
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(rig.door);
                    rig.closedPos = source != null ? source.localPosition : rig.door.localPosition;
                    rig.closedRot = source != null ? source.localRotation : rig.door.localRotation;
                    Vector3 doorScale = source != null ? source.localScale : rig.door.localScale;

                    var pts = new List<Vector3>();
                    foreach (MeshFilter mf in rig.door.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh == null) continue;
                        IEnumerable<Vector3> verts = mf.sharedMesh.isReadable ? mf.sharedMesh.vertices : Corners(mf.sharedMesh.bounds);
                        foreach (Vector3 v in verts)
                        {
                            Vector3 inDoor = rig.door.InverseTransformPoint(mf.transform.TransformPoint(v));
                            pts.Add(rig.closedPos + rig.closedRot * Vector3.Scale(doorScale, inDoor));
                        }
                    }
                    if (pts.Count > 0)
                    {
                        float minY = pts.Min(p => p.y), maxY = pts.Max(p => p.y), h = Mathf.Max(maxY - minY, 1e-4f);
                        var bottom = pts.Where(p => p.y <= minY + 0.15f * h).ToList();
                        var top = pts.Where(p => p.y >= maxY - 0.15f * h).ToList();
                        rig.hingeL = bottom.Aggregate(Vector3.zero, (a, b) => a + b) / bottom.Count;
                        Vector3 topL = top.Aggregate(Vector3.zero, (a, b) => a + b) / top.Count;
                        // Lowering tips the top of the door forward (+Z)
                        Vector3 tipped = Quaternion.AngleAxis(60.0f, Vector3.right) * (topL - rig.hingeL);
                        rig.doorSign = tipped.z >= (topL - rig.hingeL).z ? 1.0f : -1.0f;
                    }
                }
                return rig;
            }

            static Transform FindDoor(Transform root)
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name.ToLowerInvariant();
                    if (t != root && (t.name == "Object.003" || n.Contains("door") || n.Contains("dörr") || n.Contains("ramp"))) return t;
                }
                Transform best = null; float bestD = 0.5f;
                foreach (Transform c in root)
                {
                    if (c.localPosition.magnitude > bestD && c.GetComponentInChildren<MeshFilter>(true) != null) { bestD = c.localPosition.magnitude; best = c; }
                }
                return best;
            }
        }

        // ------------------------------------------------------------------ Curves

        class CurveWriter
        {
            readonly AnimationClip clip; readonly float fps;
            public CurveWriter(AnimationClip clip, float fps) { this.clip = clip; this.fps = fps; }

            public void Transform(string path, (List<Vector3> pos, List<Quaternion> rot) pose, int step)
            {
                var p = pose.pos.Where((_, i) => i % step == 0 || i == pose.pos.Count - 1).ToList();
                var r = pose.rot.Where((_, i) => i % step == 0 || i == pose.rot.Count - 1).ToList();
                var times = Enumerable.Range(0, pose.pos.Count).Where(i => i % step == 0 || i == pose.pos.Count - 1).Select(i => i / fps).ToArray();
                for (int i = 1; i < r.Count; i++)
                    if (Quaternion.Dot(r[i - 1], r[i]) < 0.0f) r[i] = new Quaternion(-r[i].x, -r[i].y, -r[i].z, -r[i].w);
                Float(path, typeof(Transform), "m_LocalPosition.x", times, p.Select(v => v.x).ToArray());
                Float(path, typeof(Transform), "m_LocalPosition.y", times, p.Select(v => v.y).ToArray());
                Float(path, typeof(Transform), "m_LocalPosition.z", times, p.Select(v => v.z).ToArray());
                Float(path, typeof(Transform), "m_LocalRotation.x", times, r.Select(q => q.x).ToArray());
                Float(path, typeof(Transform), "m_LocalRotation.y", times, r.Select(q => q.y).ToArray());
                Float(path, typeof(Transform), "m_LocalRotation.z", times, r.Select(q => q.z).ToArray());
                Float(path, typeof(Transform), "m_LocalRotation.w", times, r.Select(q => q.w).ToArray());
            }

            public void Float(string path, Type type, string property, float[] times, float[] values)
            {
                int n = values.Length;
                var keys = new Keyframe[n];
                for (int i = 0; i < n; i++)
                {
                    int a = Math.Max(i - 1, 0), b = Math.Min(i + 1, n - 1);
                    float slope = b > a ? (values[b] - values[a]) / (times[b] - times[a]) : 0.0f;
                    keys[i] = new Keyframe(times[i], values[i], slope, slope);
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, property), new AnimationCurve(keys));
            }

            public void Constant(string path, Type type, string property, float value, float length)
                => Float(path, type, property, new[] { 0.0f, length }, new[] { value, value });

            /// <summary>The first frame of a clip, held: bones only (the root is animated separately).</summary>
            public void Pose(AnimationClip source, float length)
            {
                var bindings = new List<EditorCurveBinding>();
                var curves = new List<AnimationCurve>();
                var all = AnimationUtility.GetCurveBindings(source);
                var hasQuaternion = new HashSet<string>(all.Where(b => b.propertyName.StartsWith("m_LocalRotation")).Select(b => b.path));
                foreach (EditorCurveBinding b in all)
                {
                    if (string.IsNullOrEmpty(b.path)) continue;
                    if (b.propertyName.StartsWith("localEulerAngles") && hasQuaternion.Contains(b.path)) continue;
                    AnimationCurve c = AnimationUtility.GetEditorCurve(source, b);
                    if (c == null || c.length == 0) continue;
                    float v = c.Evaluate(0.0f);
                    bindings.Add(b);
                    curves.Add(new AnimationCurve(new Keyframe(0.0f, v), new Keyframe(length, v)));
                }
                if (bindings.Count > 0) AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            }
        }

        static void CameraExtras(CurveWriter w, Camera cam, float length)
        {
            w.Constant("", typeof(Camera), "field of view", FOV, length);
            // A CinemachineBrain would move the camera to its virtual camera: switch it off while the scene runs
            foreach (Behaviour b in cam.GetComponents<Behaviour>())
                if (b != null && b.GetType().Name == "CinemachineBrain")
                    w.Constant("", b.GetType(), "m_Enabled", 0.0f, length);
        }

        // ------------------------------------------------------------------ Timeline helpers

        static AnimationClip NewClip(TimelineAsset timeline, string name)
        {
            var clip = new AnimationClip { name = name, frameRate = FPS };
            AssetDatabase.AddObjectToAsset(clip, timeline);
            return clip;
        }

        void AddAnimation(TimelineAsset timeline, GroupTrack group, string name, Animator animator, AnimationClip clip, double start)
        {
            clip.EnsureQuaternionContinuity();
            var track = timeline.CreateTrack<AnimationTrack>(group, name);
            track.trackOffset = TrackOffset.ApplyTransformOffsets;
            track.position = Vector3.zero;
            track.rotation = Quaternion.identity;
            TimelineClip tc = track.CreateClip(clip);
            tc.start = start;
            tc.displayName = clip.name.Substring(CLIP_PREFIX.Length);
            if (tc.asset is AnimationPlayableAsset asset)
            {
                asset.removeStartOffset = false;
                asset.position = Vector3.zero;
                asset.rotation = Quaternion.identity;
            }
            SetHold(tc);
            director.SetGenericBinding(track, animator);
        }

        void AddActivation(TimelineAsset timeline, GroupTrack group, string name, GameObject go, double start, double end)
        {
            var track = timeline.CreateTrack<ActivationTrack>(group, name);
            track.postPlaybackState = ActivationTrack.PostPlaybackState.Inactive;
            TimelineClip c = track.CreateDefaultClip();
            c.start = start;
            c.duration = Math.Max(0.1, end - start);
            c.displayName = "Syns";
            director.SetGenericBinding(track, go);
            go.SetActive(false);
        }

        static void SetHold(TimelineClip clip)
        {
            PropertyInfo p = typeof(TimelineClip).GetProperty("postExtrapolationMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo set = p != null ? p.GetSetMethod(true) : null;
            if (set != null) set.Invoke(clip, new object[] { TimelineClip.ClipExtrapolation.Hold });
        }

        TimelineClip FindActivationClip(TimelineAsset timeline, GameObject go, double time)
        {
            foreach (TrackAsset track in timeline.GetOutputTracks())
            {
                if (!(track is ActivationTrack) || IsOurs(track) || track.muted) continue;
                if (director.GetGenericBinding(track) as GameObject != go) continue;
                var clips = track.GetClips().OrderBy(c => c.start).ToList();
                TimelineClip hit = time < 0 ? clips.FirstOrDefault() : clips.FirstOrDefault(c => c.start <= time + 0.05 && c.end > time) ?? clips.FirstOrDefault(c => c.start >= time);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>When your PlayerHolder is switched on by the Timeline (the player takes over).</summary>
        static double? FindPlayerHandoff(TimelineAsset timeline)
        {
            foreach (AnimationTrack track in timeline.GetOutputTracks().OfType<AnimationTrack>())
            {
                if (track.muted || IsOurs(track)) continue;
                var clips = new List<(AnimationClip clip, double offset)>();
                if (track.infiniteClip != null) clips.Add((track.infiniteClip, 0.0));
                foreach (TimelineClip c in track.GetClips())
                    if (c.asset is AnimationPlayableAsset a && a.clip != null) clips.Add((a.clip, c.start - c.clipIn));
                foreach (var (clip, offset) in clips)
                {
                    foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (b.propertyName != "m_IsActive" || !b.path.Split('/').Last().StartsWith("PlayerHolder")) continue;
                        AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                        foreach (Keyframe k in curve.keys)
                            if (k.value > 0.5f) return offset + k.time;
                    }
                }
            }
            return null;
        }

        /// <summary>Pose of an object's root at a time, as its (unmuted) animation track sets it, in parent space.</summary>
        bool TryTrackPose(TimelineAsset timeline, Animator animator, double time, out Pose pose)
        {
            pose = default;
            if (animator == null) return false;
            foreach (AnimationTrack track in timeline.GetOutputTracks().OfType<AnimationTrack>())
            {
                if (IsOurs(track) || director.GetGenericBinding(track) as Animator != animator) continue; // muted ones too: a rebuild mutes them
                var clips = track.GetClips().OrderBy(c => c.start).ToList();
                TimelineClip clip = clips.FirstOrDefault(c => c.start <= time + 1e-4 && c.end > time) ?? clips.FirstOrDefault(c => c.start >= time);
                if (!(clip?.asset is AnimationPlayableAsset asset) || asset.clip == null) continue;
                float local = (float) (Math.Max(0.0, time - clip.start) * clip.timeScale + clip.clipIn);
                if (!TrySample(asset.clip, "", local, out Vector3 p, out Quaternion r)) continue;
                p = asset.position + asset.rotation * p;
                r = asset.rotation * r;
                if (track.trackOffset == TrackOffset.ApplyTransformOffsets)
                {
                    p = track.position + track.rotation * p;
                    r = track.rotation * r;
                }
                pose = new Pose(p, r);
                return true;
            }
            return false;
        }

        /// <summary>Position and rotation of a path (exact, or ending with "/path") in a clip at a time.</summary>
        static bool TrySample(AnimationClip clip, string path, float time, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero; rotation = Quaternion.identity;
            var bindings = AnimationUtility.GetCurveBindings(clip)
                .Where(b => b.type == typeof(Transform) && (b.path == path || (path.Length > 0 && b.path.EndsWith("/" + path)))).ToList();
            float? Get(string property)
            {
                foreach (EditorCurveBinding b in bindings)
                    if (b.propertyName == property) return AnimationUtility.GetEditorCurve(clip, b)?.Evaluate(time);
                return null;
            }
            float? px = Get("m_LocalPosition.x"), py = Get("m_LocalPosition.y"), pz = Get("m_LocalPosition.z");
            if (px == null || py == null || pz == null) return false;
            position = new Vector3(px.Value, py.Value, pz.Value);
            float? qx = Get("m_LocalRotation.x"), qy = Get("m_LocalRotation.y"), qz = Get("m_LocalRotation.z"), qw = Get("m_LocalRotation.w");
            if (qx != null && qy != null && qz != null && qw != null)
            {
                rotation = new Quaternion(qx.Value, qy.Value, qz.Value, qw.Value);
                float m = Mathf.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w);
                rotation = m > 1e-6f ? new Quaternion(rotation.x / m, rotation.y / m, rotation.z / m, rotation.w / m) : Quaternion.identity;
                return true;
            }
            foreach (string euler in new[] { "localEulerAnglesRaw", "localEulerAngles", "localEulerAnglesBaked" })
            {
                float? ex = Get(euler + ".x"), ey = Get(euler + ".y"), ez = Get(euler + ".z");
                if (ex != null && ey != null && ez != null) { rotation = Quaternion.Euler(ex.Value, ey.Value, ez.Value); break; }
            }
            return true;
        }

        static void RefreshTimelineWindow()
        {
            Type editor = Type.GetType("UnityEditor.Timeline.TimelineEditor, Unity.Timeline.Editor");
            Type reason = Type.GetType("UnityEditor.Timeline.RefreshReason, Unity.Timeline.Editor");
            MethodInfo refresh = editor?.GetMethod("Refresh", BindingFlags.Public | BindingFlags.Static);
            if (refresh != null && reason != null) refresh.Invoke(null, new[] { Enum.ToObject(reason, 15) });
        }

        // ------------------------------------------------------------------ Math and scene helpers

        static float SS(float a, float b, float t)
        {
            float x = Mathf.Clamp01((t - a) / (b - a));
            return x * x * (3.0f - 2.0f * x);
        }

        static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0.0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : fallback;
        }

        static IEnumerable<Vector3> Corners(Bounds b)
        {
            for (int i = 0; i < 8; i++)
                yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        }

        static Pose ToWorld(Transform parent, Pose local)
            => parent == null ? local : new Pose(parent.TransformPoint(local.position), parent.rotation * local.rotation);

        static (List<Vector3>, List<Quaternion>) Local(Transform parent, List<Vector3> pos, List<Quaternion> rot)
        {
            if (parent == null) return (pos, rot);
            Quaternion inv = Quaternion.Inverse(parent.rotation);
            return (pos.Select(v => parent.InverseTransformPoint(v)).ToList(), rot.Select(r => inv * r).ToList());
        }

        static bool Ignored(Collider c, Transform[] ignore)
            => ignore.Any(t => t != null && c.transform.IsChildOf(t));

        /// <summary>Height of the ground under a point (colliders), or the fallback.</summary>
        static float Ground(Vector3 p, float fallback, Transform[] ignore)
        {
            var hits = Physics.RaycastAll(p + Vector3.up * 4.0f, Vector3.down, 40.0f, ~0, QueryTriggerInteraction.Ignore)
                .Where(h => !Ignored(h.collider, ignore)).OrderBy(h => h.distance).ToList();
            return hits.Count > 0 ? hits[0].point.y : fallback;
        }

        /// <summary>Moves the camera in front of anything between it and what it films.</summary>
        static Vector3 Unblocked(Vector3 from, Vector3 camera, Transform ship)
        {
            Vector3 d = camera - from;
            var hits = Physics.RaycastAll(from, d.normalized, d.magnitude, ~0, QueryTriggerInteraction.Ignore)
                .Where(h => !h.collider.transform.IsChildOf(ship)).OrderBy(h => h.distance).ToList();
            return hits.Count > 0 ? from + d.normalized * Mathf.Max(3.0f, hits[0].distance - 0.5f) : camera;
        }

        static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            if (c == null) c = Undo.AddComponent<T>(go);
            return c;
        }

        static IEnumerable<T> FindAll<T>() where T : Component
        {
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (T c in root.GetComponentsInChildren<T>(true)) yield return c;
            }
        }

        static GameObject FindGameObject(string name) => FindAll<Transform>().FirstOrDefault(t => t.name == name)?.gameObject;

        static void Message(string text) => EditorUtility.DisplayDialog("Replanetizer Dropship", text, "OK");
    }
}
#endif
