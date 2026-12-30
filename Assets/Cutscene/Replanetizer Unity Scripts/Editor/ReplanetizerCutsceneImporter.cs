// Replanetizer cutscene importer for Unity (Editor only).
//
// Requirements: Timeline (com.unity.timeline) and a glTF importer, e.g. glTFast (com.unity.cloud.gltfast)
// or UnityGLTF. The .gltf files must import with animation clips (glTFast: Animation Method = Legacy or Mecanim).
//
// Usage: copy the exported cutscene folder into Assets, select its scene.json and run
//        Tools > Replanetizer > Build Cutscene Timeline.
//
// Result: a GameObject "<level> <scene>" with a PlayableDirector and a Timeline:
//   - "Camera + positions" track: camera path, field of view and the world position of every actor anchor
//   - one Animation track per actor (bound to the actor's Animator). To use your own character, put it under
//     the actor's anchor and drag it onto the track binding. The clip animates bones by name (Skel0, Skel1, ...),
//     so your character needs the same bone hierarchy (e.g. a Ratchet exported from Replanetizer).
//   - "Speech" audio track
//   - Ratchet armors from skins/ are added (disabled) under Ratchet's anchor as "Skins"; enable one and bind it
//     to the Ratchet track to change armor, or use ReplanetizerSkinSwitcher from your own scripts.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Replanetizer.Cutscenes
{
    public static class ReplanetizerCutsceneImporter
    {
#pragma warning disable 0649 // fields are filled by JsonUtility
        [Serializable] class ActorData { public int index; public string oClass; public string name; public string node; public string file; public string clip; public int frames; public int bones; public bool isPlayer; }
        [Serializable] class FileData { public string name; public string language; public string file; public string oClass; }
        [Serializable] class PropData { public string node; public string oClass; public string name; public string file; }
        [Serializable]
        class SceneData
        {
            public string level; public string scene; public string sceneGltf; public string rootNode; public string cameraNode;
            public float cameraFps; public float actorFps; public float duration;
            public float[] cameraFovDegrees;
            public ActorData[] actors; public FileData[] skins; public FileData[] audio;
            public PropData[] props;
        }
#pragma warning restore 0649

        const string MENU = "Tools/Replanetizer/Build Cutscene Timeline";

        [MenuItem(MENU)]
        static void BuildFromMenu()
        {
            string path = Selection.activeObject != null ? AssetDatabase.GetAssetPath(Selection.activeObject) : null;
            if (string.IsNullOrEmpty(path) || !path.EndsWith("scene.json", StringComparison.OrdinalIgnoreCase))
            {
                string abs = EditorUtility.OpenFilePanel("Select a Replanetizer scene.json", Application.dataPath, "json");
                if (string.IsNullOrEmpty(abs)) return;
                path = ToAssetPath(abs);
                if (path == null)
                {
                    EditorUtility.DisplayDialog("Replanetizer", "The cutscene folder must be inside this project's Assets folder.", "OK");
                    return;
                }
            }
            Build(path);
        }

        const string REBUILD_MENU = "Tools/Replanetizer/Rebuild All Cutscenes In Open Scene";

        /// <summary>Rebuilds every cutscene built earlier in the open scene, e.g. after replacing the exported files.</summary>
        [MenuItem(REBUILD_MENU)]
        static void RebuildAllInScene()
        {
            var jsons = new List<string>();
            foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                var director = go.GetComponent<PlayableDirector>();
                if (director == null || director.playableAsset == null) continue;
                string timelinePath = AssetDatabase.GetAssetPath(director.playableAsset);
                if (string.IsNullOrEmpty(timelinePath)) continue;
                string json = Path.GetDirectoryName(timelinePath).Replace('\\', '/') + "/scene.json";
                if (File.Exists(json) && !jsons.Contains(json)) jsons.Add(json);
            }

            if (jsons.Count == 0)
            {
                EditorUtility.DisplayDialog("Replanetizer", "No Replanetizer cutscenes in the open scene. Select a scene.json and use Build Cutscene Timeline.", "OK");
                return;
            }

            for (int i = 0; i < jsons.Count; i++)
            {
                EditorUtility.DisplayProgressBar("Replanetizer", $"Rebuilding {jsons[i]}", (float) i / jsons.Count);
                try { Build(jsons[i]); }
                finally { EditorUtility.ClearProgressBar(); }
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            Debug.Log($"[Replanetizer] Rebuilt {jsons.Count} cutscene(s).");
        }

        static string ToAssetPath(string absolute)
        {
            absolute = absolute.Replace('\\', '/');
            string data = Application.dataPath.Replace('\\', '/');
            if (!absolute.StartsWith(data)) return null;
            return "Assets" + absolute.Substring(data.Length);
        }

        public static GameObject Build(string sceneJsonAssetPath)
        {
            string dir = Path.GetDirectoryName(sceneJsonAssetPath).Replace('\\', '/');
            var data = JsonUtility.FromJson<SceneData>(File.ReadAllText(sceneJsonAssetPath));
            AssetDatabase.Refresh();

            var scenePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{data.sceneGltf}");
            if (scenePrefab == null)
            {
                EditorUtility.DisplayDialog("Replanetizer",
                    "scene.gltf was not imported as a model.\n\nInstall a glTF importer first:\nPackage Manager > + > Add package by name > com.unity.cloud.gltfast", "OK");
                return null;
            }

            string clipsDir = $"{dir}/Clips";
            if (!AssetDatabase.IsValidFolder(clipsDir)) AssetDatabase.CreateFolder(dir, "Clips");

            // Scene root (replaces an earlier build of the same cutscene)
            string rootName = $"{data.level} {data.scene}";
            foreach (var old in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (old.name == rootName && old.GetComponent<PlayableDirector>() != null)
                    Undo.DestroyObjectImmediate(old);
            }

            var root = (GameObject) PrefabUtility.InstantiatePrefab(scenePrefab);
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = rootName;
            Undo.RegisterCreatedObjectUndo(root, "Build Replanetizer cutscene");
            RemoveLegacyAnimation(root);

            Transform cameraTransform = FindDeep(root.transform, data.cameraNode);
            Camera cam = cameraTransform != null ? cameraTransform.GetComponentInChildren<Camera>(true) : null;
            if (cameraTransform != null && cam == null) cam = cameraTransform.gameObject.AddComponent<Camera>();

            // Timeline
            string timelinePath = $"{dir}/{data.scene}.playable";
            AssetDatabase.DeleteAsset(timelinePath);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, timelinePath);
            timeline.editorSettings.frameRate = data.cameraFps > 0 ? data.cameraFps : 60;

            var director = root.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = true; // plays when you press Play; untick on the PlayableDirector to trigger it yourself
            director.extrapolationMode = DirectorWrapMode.None;

            // Camera + anchors
            AnimationClip sceneSource = LoadClip($"{dir}/{data.sceneGltf}", data.scene);
            if (sceneSource != null && cam != null)
                FixCameraDirection(root, sceneSource, ref cam, data);

            if (sceneSource != null)
            {
                AnimationClip sceneClip = CopyAsGenericClip(sceneSource, $"{clipsDir}/{data.scene}_camera_and_positions.anim");
                if (cam != null && data.cameraFovDegrees != null && data.cameraFovDegrees.Length > 0)
                {
                    var curve = new AnimationCurve();
                    for (int i = 0; i < data.cameraFovDegrees.Length; i++)
                        curve.AddKey(new Keyframe(i / data.cameraFps, data.cameraFovDegrees[i]));
                    string camPath = AnimationUtility.CalculateTransformPath(cam.transform, root.transform);
                    AnimationUtility.SetEditorCurve(sceneClip, EditorCurveBinding.FloatCurve(camPath, typeof(Camera), "field of view"), curve);
                    cam.fieldOfView = data.cameraFovDegrees[0];
                }
                EditorUtility.SetDirty(sceneClip);

                var rootAnimator = GetOrAdd<Animator>(root);
                var track = timeline.CreateTrack<AnimationTrack>(null, "Camera + positions");
                var tc = track.CreateClip(sceneClip);
                tc.displayName = data.scene;
                director.SetGenericBinding(track, rootAnimator);
            }

            // glTF importers add cameras disabled. Enable ours and let a Timeline activation track switch
            // it on only while the cutscene plays, so the game's own camera is used before and after.
            if (cam != null)
            {
                cam.enabled = true;
                cam.depth = 100; // above the scene's other cameras (also URP camera priority)
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = Mathf.Max(cam.farClipPlane, 2000f);

                var activation = timeline.CreateTrack<ActivationTrack>(null, "Cutscene camera on");
                activation.postPlaybackState = ActivationTrack.PostPlaybackState.Inactive;
                var ac = activation.CreateDefaultClip();
                ac.start = 0;
                ac.duration = data.duration > 0 ? data.duration : timeline.duration;
                ac.displayName = "Camera";
                director.SetGenericBinding(activation, cam.gameObject);
                cam.gameObject.SetActive(false);
            }
            else
            {
                Debug.LogWarning("[Replanetizer] scene.gltf has no animation clip. Set the importer's Animation Method to Legacy or Mecanim and reimport.");
            }

            // Actors
            foreach (var actor in data.actors)
            {
                Transform anchor = FindDeep(root.transform, actor.node);
                if (anchor == null) { Debug.LogWarning($"[Replanetizer] Anchor {actor.node} not found."); continue; }

                if (string.IsNullOrEmpty(actor.file)) continue;

                var actorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{actor.file}");
                if (actorPrefab == null) { Debug.LogWarning($"[Replanetizer] {actor.file} was not imported."); continue; }

                var instance = (GameObject) PrefabUtility.InstantiatePrefab(actorPrefab, anchor);
                instance.name = actor.name;
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                RemoveLegacyAnimation(instance);

                var actorAnimator = GetOrAdd<Animator>(instance);
                var track = timeline.CreateTrack<AnimationTrack>(null, $"{actor.name} ({actor.oClass})");
                director.SetGenericBinding(track, actorAnimator);

                AnimationClip source = LoadClip($"{dir}/{actor.file}", actor.clip);
                if (source != null)
                {
                    var clip = CopyAsGenericClip(source, $"{clipsDir}/{actor.node}.anim");
                    var tc = track.CreateClip(clip);
                    tc.displayName = actor.name;
                }
                else
                {
                    Debug.LogWarning($"[Replanetizer] No animation clip in {actor.file}.");
                }

                // Armors for the player
                if (actor.isPlayer && data.skins != null && data.skins.Length > 0)
                {
                    var switcher = instance.AddComponent<ReplanetizerSkinSwitcher>();
                    var skinsRoot = new GameObject("Skins");
                    skinsRoot.transform.SetParent(anchor, false);
                    foreach (var skin in data.skins)
                    {
                        var skinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{skin.file}");
                        if (skinPrefab == null) continue;
                        var s = (GameObject) PrefabUtility.InstantiatePrefab(skinPrefab, skinsRoot.transform);
                        s.name = skin.name;
                        RemoveLegacyAnimation(s);
                        s.SetActive(false);
                        switcher.skins.Add(s);
                    }
                    switcher.current = instance;
                }
            }

            // Props: static objects (e.g. the asteroids of a loading transition), placed by nodes in scene.gltf
            if (data.props != null && data.props.Length > 0)
            {
                var prefabs = new Dictionary<string, GameObject>();
                int placed = 0;
                foreach (var prop in data.props)
                {
                    if (string.IsNullOrEmpty(prop.file)) continue;
                    Transform node = FindDeep(root.transform, prop.node);
                    if (node == null) { Debug.LogWarning($"[Replanetizer] Prop node {prop.node} not found."); continue; }
                    if (!prefabs.TryGetValue(prop.file, out var prefab))
                    {
                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{prop.file}");
                        prefabs[prop.file] = prefab;
                        if (prefab == null) Debug.LogWarning($"[Replanetizer] {prop.file} was not imported.");
                    }
                    if (prefab == null) continue;
                    var instance = (GameObject) PrefabUtility.InstantiatePrefab(prefab, node);
                    instance.name = prop.name;
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = Quaternion.identity;
                    instance.transform.localScale = Vector3.one;
                    RemoveLegacyAnimation(instance);
                    placed++;
                }
                Debug.Log($"[Replanetizer] Placed {placed} props.");
            }

            // Speech / transition sound
            if (data.audio != null && data.audio.Length > 0)
            {
                var preferred = data.audio.FirstOrDefault(a => a.name == "speech_e") ?? data.audio[0];
                var audioClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{dir}/{preferred.file}");
                if (audioClip != null)
                {
                    var source = GetOrAdd<AudioSource>(root);
                    source.playOnAwake = false;
                    var track = timeline.CreateTrack<AudioTrack>(null, preferred.name.StartsWith("speech") ? "Speech" : "Sound");
                    var tc = track.CreateClip(audioClip);
                    tc.displayName = preferred.name;
                    director.SetGenericBinding(track, source);
                }
            }

            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = root;
            Debug.Log($"[Replanetizer] Built cutscene {root.name}: {data.actors.Length} actors, {data.duration:0.00} s. Open Window > Sequencing > Timeline.");
            return root;
        }

        /// <summary>
        /// glTF cameras look down -Z. Importers differ in how they convert that, so check that the camera
        /// looks at the actors on the first frame and add a 180 degree turned view child if it does not.
        /// </summary>
        static void FixCameraDirection(GameObject root, AnimationClip sceneClip, ref Camera cam, SceneData data)
        {
            sceneClip.SampleAnimation(root, 0f);

            var anchors = data.actors.Select(a => FindDeep(root.transform, a.node)).Where(t => t != null).ToList();
            // Scenes without actors (e.g. a dropship takeoff): look at the props instead
            if (anchors.Count == 0 && data.props != null)
                anchors = data.props.Select(p => FindDeep(root.transform, p.node)).Where(t => t != null).ToList();
            if (anchors.Count == 0) return;
            Vector3 centroid = Vector3.zero;
            foreach (var a in anchors) centroid += a.position;
            centroid /= anchors.Count;

            Vector3 toActors = (centroid - cam.transform.position).normalized;
            if (Vector3.Dot(cam.transform.forward, toActors) >= 0f) return;

            var view = new GameObject("CameraView");
            view.transform.SetParent(cam.transform, false);
            view.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var newCam = view.AddComponent<Camera>();
            newCam.CopyFrom(cam);
            UnityEngine.Object.DestroyImmediate(cam);
            cam = newCam;
            Debug.Log("[Replanetizer] Camera turned 180 degrees to match the game's view direction.");
        }

        static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }

        static void RemoveLegacyAnimation(GameObject go)
        {
            foreach (var a in go.GetComponentsInChildren<Animation>(true))
                UnityEngine.Object.DestroyImmediate(a);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform child in t)
            {
                var r = FindDeep(child, name);
                if (r != null) return r;
            }
            return null;
        }

        static AnimationClip LoadClip(string assetPath, string preferredName)
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(assetPath).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).ToList();
            if (clips.Count == 0) return null;
            return clips.FirstOrDefault(c => c.name == preferredName)
                ?? clips.FirstOrDefault(c => c.name.EndsWith(preferredName))
                ?? clips[0];
        }

        /// <summary>Timeline cannot play legacy clips, so the curves are copied into a generic clip asset.</summary>
        static AnimationClip CopyAsGenericClip(AnimationClip source, string path)
        {
            AssetDatabase.DeleteAsset(path);
            var clip = new AnimationClip { frameRate = Mathf.Max(30f, source.frameRate), legacy = false, name = Path.GetFileNameWithoutExtension(path) };
            foreach (var binding in AnimationUtility.GetCurveBindings(source))
                AnimationUtility.SetEditorCurve(clip, binding, AnimationUtility.GetEditorCurve(source, binding));
            clip.EnsureQuaternionContinuity();
            AssetDatabase.CreateAsset(clip, path);
            return clip;
        }
    }
}
#endif
