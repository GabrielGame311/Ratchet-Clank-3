using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace RatchetImport
{
    internal sealed class RCCutsceneOptions
    {
        /// <summary>Half a turn, like <see cref="RCSceneOptions.matchCutscenes"/>.</summary>
        public bool turned = true;

        /// <summary>Add Ratchet's other armors as switched-off objects on the same skeleton.</summary>
        public bool allArmors = true;

        /// <summary>Which armor he wears, as an index into the armor list.</summary>
        public int armor;

        /// <summary>The sound file to put on the timeline, or null.</summary>
        public string sound;
    }

    internal sealed class RCCutsceneResult
    {
        public string prefabPath;
        public bool keptPrefab;
        public readonly List<string> warnings = new List<string>();
    }

    /// <summary>
    /// Writes a cutscene into the project as one prefab that plays by itself: a Timeline with
    /// the camera, every actor and the sound. The actors are the same prefabs that the
    /// importer makes otherwise.
    /// </summary>
    internal static class RCCutsceneBuilder
    {
        // Well below what the game's own 16-bit rotations and what the eye can tell apart.
        private const float Tolerance = 0.0001f;

        public static string Folder(RCCutsceneRef source, RCEngineFile engine, RCImportSettings settings)
        {
            string home = source.IsGlobal ? "global_cutscenes" : engine.assetFolder + "/Cutscenes";
            return RCMobyBuilder.CreateFolders(settings.outputFolder, home + "/" + source.Name);
        }

        public static RCCutsceneResult Export(RCEngineFile engine, Stream vram, RCCutscene scene, RCActorModels models,
            RCImportSettings settings, RCCutsceneOptions options, Dictionary<string, Material> materials)
        {
            var result = new RCCutsceneResult();
            string folder = Folder(scene.source, engine, settings);
            string name = (scene.source.IsGlobal ? "" : engine.assetFolder + "_") + scene.source.Name;
            string prefabPath = folder + "/" + name + ".prefab";
            string timelinePath = folder + "/" + name + ".playable";
            result.prefabPath = prefabPath;

            // The clips and the sound are always renewed, in place. A prefab and timeline that
            // exist may have been worked on, so they are left alone unless told otherwise.
            result.keptPrefab = !settings.rebuildPrefabs && AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null
                && AssetDatabase.LoadAssetAtPath<TimelineAsset>(timelinePath) != null;

            var clips = new ClipStore(folder + "/" + name + "_Clips.asset");
            var root = new GameObject(name);

            try
            {
                float scale = settings.importScale;
                if (options.turned)
                    root.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

                var stage = new Curves();
                var tracks = new List<(string name, Animator animator, AnimationClip clip)>();

                Camera camera = AddCamera(scene, root.transform, stage, scale);
                AddActors(engine, vram, scene, models, settings, options, materials, root.transform, stage, tracks, clips, result);
                AddProps(engine, vram, scene, models, settings, materials, root.transform, stage, result);

                // Loading transitions happen in a place of their own.
                if (scene.ownFile != null)
                    RCSceneBuilder.BuildSky(scene.ownFile, vram, settings, new RCLevelFile(scene.ownFile),
                        RCMobyBuilder.LevelFolder(scene.ownFile, settings.outputFolder), root.transform, result.warnings);

                AnimationClip stageClip = clips.Save(stage.ToClip(), "Camera and positions");
                AudioClip sound = SaveSound(options.sound, folder, result);

                clips.Finish();
                if (result.keptPrefab)
                {
                    BringUpToDate(prefabPath, root.transform);
                    return result;
                }

                AssetDatabase.DeleteAsset(timelinePath);
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, timelinePath);
                timeline.editorSettings.frameRate = RCCutscene.CameraRate;

                var director = root.AddComponent<PlayableDirector>();
                director.playableAsset = timeline;
                director.playOnAwake = true;
                director.extrapolationMode = DirectorWrapMode.None;

                AddTrack(timeline, director, "Camera and positions", root.AddComponent<Animator>(), stageClip);
                foreach (var track in tracks)
                    AddTrack(timeline, director, track.name, track.animator, track.clip);

                if (camera != null)
                {
                    // On only while the scene plays, so the game's own camera is used around it.
                    var on = timeline.CreateTrack<ActivationTrack>(null, "Camera on");
                    on.postPlaybackState = ActivationTrack.PostPlaybackState.Inactive;
                    TimelineClip clip = on.CreateDefaultClip();
                    clip.start = 0;
                    clip.duration = scene.Duration;
                    clip.displayName = "Camera";
                    director.SetGenericBinding(on, camera.gameObject);
                    camera.gameObject.SetActive(false);
                }

                if (sound != null)
                {
                    var speaker = root.AddComponent<AudioSource>();
                    speaker.playOnAwake = false;
                    var track = timeline.CreateTrack<AudioTrack>(null, "Sound");
                    track.CreateClip(sound).displayName = RCSound.Label(options.sound);
                    director.SetGenericBinding(track, speaker);
                }

                LinkPlayer(root);
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                return result;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>Hides the real player while the scene plays and dresses the scene's Ratchet like him.</summary>
        private static void LinkPlayer(GameObject root)
        {
            var link = root.AddComponent<RCCutscenePlayer>();
            Transform camera = root.transform.Find("Camera");
            link.sceneCamera = camera == null ? null : camera.gameObject;

            string ratchet = "_" + RCCutscene.ActorName(0, RCGame.RaC3);
            foreach (Transform actor in root.transform)
            {
                var body = actor.name.EndsWith(ratchet, StringComparison.Ordinal) ? actor.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
                if (body != null)
                    link.ratchets.Add(body);
            }
        }

        /// <summary>
        /// Gives a prefab from an earlier export what it lacks: the link to the player, and textures
        /// on the armors, which are copies and do not follow their prefabs. The rest is left as it is.
        /// </summary>
        private static void BringUpToDate(string prefabPath, Transform made)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            bool linked = prefab.GetComponent<RCCutscenePlayer>() != null;
            bool textured = !Array.Exists(prefab.GetComponentsInChildren<Renderer>(true), IsBare);
            if (linked && textured)
                return;

            GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                if (!linked)
                    LinkPlayer(contents);

                foreach (Renderer renderer in contents.GetComponentsInChildren<Renderer>(true))
                {
                    if (!IsBare(renderer))
                        continue;

                    Transform same = made.Find(AnimationUtility.CalculateTransformPath(renderer.transform, contents.transform));
                    var source = same == null ? null : same.GetComponent<Renderer>();
                    if (source != null && source.sharedMaterials.Length == renderer.sharedMaterials.Length)
                        renderer.sharedMaterials = source.sharedMaterials;
                }

                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static bool IsBare(Renderer renderer)
        {
            return Array.Exists(renderer.sharedMaterials, RCMobyBuilder.LacksTexture);
        }

        private static void AddTrack(TimelineAsset timeline, PlayableDirector director, string name, Animator animator, AnimationClip clip)
        {
            var track = timeline.CreateTrack<AnimationTrack>(null, name);
            track.CreateClip(clip).displayName = name;
            director.SetGenericBinding(track, animator);
        }

        // ---------------------------------------------------------------- cast

        private static Camera AddCamera(RCCutscene scene, Transform root, Curves stage, float scale)
        {
            if (scene.camera.Count == 0)
                return null;

            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.transform.SetParent(root, false);
            camera.depth = 100; // above the scene's other cameras
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 6000f;
            camera.fieldOfView = scene.camera[0].fieldOfView;

            int count = scene.camera.Count;
            var positions = new List<Vector3>(count);
            var rotations = new List<Quaternion>(count);
            var fields = new float[count];

            for (int i = 0; i < count; i++)
            {
                positions.Add(scene.camera[i].position * scale);
                rotations.Add(scene.camera[i].rotation);
                fields[i] = scene.camera[i].fieldOfView;
            }

            camera.transform.localPosition = positions[0];
            camera.transform.localRotation = rotations[0];

            float[] times = Curves.Times(count, RCCutscene.CameraRate);
            stage.Move("Camera", times, positions, rotations, true);
            stage.Add(EditorCurveBinding.FloatCurve("Camera", typeof(Camera), "field of view"), Curves.Cuts(times, fields, scene.camera));
            return camera;
        }

        private static void AddActors(RCEngineFile engine, Stream vram, RCCutscene scene, RCActorModels models,
            RCImportSettings settings, RCCutsceneOptions options, Dictionary<string, Material> materials, Transform root,
            Curves stage, List<(string, Animator, AnimationClip)> tracks, ClipStore clips, RCCutsceneResult result)
        {
            for (int i = 0; i < scene.actors.Count; i++)
            {
                RCCutsceneActor actor = scene.actors[i];
                if (actor.frames.Count == 0)
                    continue;

                string name = i.ToString("D2") + "_" + RCMobyBuilder.SafeName(RCCutscene.ActorName(actor.modelId, engine.game)).Replace('/', '_');
                Transform anchor = new GameObject(name).transform;
                anchor.SetParent(root, false);

                var positions = actor.positions.ConvertAll(p => p * settings.importScale);
                anchor.localPosition = positions[0];
                stage.Move(name, Curves.Times(positions.Count, RCCutscene.ActorRate), positions, null, false);

                RCMobyEntry entry = actor.modelId == 0 && options.armor < models.Armors.Count
                    ? models.Armors[options.armor] : models.Find(scene, actor.modelId, actor.boneCount);
                GameObject prefab = entry == null ? null : ImportModel(engine, vram, entry, models, settings, materials, result);

                if (prefab == null)
                {
                    result.warnings.Add("No model was found for " + name + "; it is an empty object that moves.");
                    continue;
                }

                RCMobyModel model = models.Read(entry);
                var body = (GameObject) PrefabUtility.InstantiatePrefab(prefab, anchor);
                body.name = prefab.name;
                body.transform.localPosition = Vector3.zero;
                body.transform.localRotation = Quaternion.identity;

                if (!model.HasSkeleton)
                    continue;

                AnimationClip clip = RCMobyFactory.BuildClip(model, actor.AnimationFor(model), RCMobyFactory.BonePaths(model),
                    model.size * settings.importScale, Tolerance);
                clip = clips.Save(clip, name);

                Animator animator = body.GetComponent<Animator>();
                if (animator == null)
                    animator = body.AddComponent<Animator>();
                tracks.Add((name, animator, clip));

                if (actor.modelId == 0 && options.allArmors)
                    AddArmors(engine, vram, models, settings, options, materials, body, result);
            }
        }

        /// <summary>
        /// The armors all fit the same skeleton, so changing one is a matter of switching
        /// one renderer off and another on; the animation stays.
        /// </summary>
        private static void AddArmors(RCEngineFile engine, Stream vram, RCActorModels models, RCImportSettings settings,
            RCCutsceneOptions options, Dictionary<string, Material> materials, GameObject body, RCCutsceneResult result)
        {
            var worn = body.GetComponentInChildren<SkinnedMeshRenderer>();
            if (worn == null)
                return;

            for (int i = 0; i < models.Armors.Count; i++)
            {
                if (i == options.armor)
                    continue;

                GameObject prefab = ImportModel(engine, vram, models.Armors[i], models, settings, materials, result);
                var other = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (other == null || other.bones.Length != worn.bones.Length)
                    continue;

                var renderer = new GameObject(prefab.name).AddComponent<SkinnedMeshRenderer>();
                renderer.transform.SetParent(body.transform, false);
                renderer.sharedMesh = other.sharedMesh;
                renderer.sharedMaterials = other.sharedMaterials;
                renderer.bones = worn.bones;
                renderer.rootBone = worn.rootBone;
                renderer.updateWhenOffscreen = true;
                renderer.gameObject.SetActive(false);
            }
        }

        private static void AddProps(RCEngineFile engine, Stream vram, RCCutscene scene, RCActorModels models,
            RCImportSettings settings, Dictionary<string, Material> materials, Transform root, Curves stage, RCCutsceneResult result)
        {
            var movers = new List<Transform>();

            foreach (RCCutsceneMover mover in scene.movers)
            {
                Transform t = new GameObject(mover.name).transform;
                t.SetParent(root, false);
                movers.Add(t);

                List<Vector3> positions = mover.positions.ConvertAll(p => p * settings.importScale);
                t.localPosition = positions[0];
                t.localRotation = mover.rotations[0];
                stage.Move(mover.name, Curves.Times(positions.Count, RCCutscene.ActorRate), positions, mover.rotations, false);
            }

            Transform loose = null;
            var missing = new HashSet<string>();

            foreach (RCCutsceneProp prop in scene.props)
            {
                RCMobyEntry entry = prop.entry ?? models.Find(scene, prop.modelId, 0);
                GameObject prefab = entry == null ? null : ImportModel(engine, vram, entry, models, settings, materials, result);
                if (prefab == null)
                {
                    if (missing.Add(prop.name))
                        result.warnings.Add("No model was found for " + prop.name + ".");
                    continue;
                }

                if (prop.mover < 0 && loose == null)
                {
                    loose = new GameObject("Objects").transform;
                    loose.SetParent(root, false);
                }

                var instance = (GameObject) PrefabUtility.InstantiatePrefab(prefab, prop.mover >= 0 ? movers[prop.mover] : loose);
                instance.name = prop.name;
                RCTransforms.Place(instance.transform, prop.matrix, settings.importScale, n => new GameObject(n).transform);
            }
        }

        /// <summary>The model's prefab, made now if the project does not have it yet.</summary>
        private static GameObject ImportModel(RCEngineFile engine, Stream vram, RCMobyEntry entry, RCActorModels models,
            RCImportSettings settings, Dictionary<string, Material> materials, RCCutsceneResult result)
        {
            GameObject prefab = RCMobyBuilder.FindPrefab(entry, settings);
            if (prefab != null)
                return prefab;

            RCMobyModel model = models.Read(entry);
            if (model.VertexCount == 0)
                return null;

            // The scene brings the only moves needed here, and Ratchet has hundreds of his own.
            var bare = new RCImportSettings
            {
                outputFolder = settings.outputFolder,
                importScale = settings.importScale,
                importTextures = settings.importTextures,
                cutoutTransparency = settings.cutoutTransparency,
                importChrome = settings.importChrome,
                importAnimations = false
            };

            RCImportResult imported = RCMobyBuilder.Import(engine, entry, model, bare, settings.importTextures ? vram : null, materials);
            foreach (string warning in imported.warnings)
                result.warnings.Add(entry.BaseName + ": " + warning);
            return AssetDatabase.LoadAssetAtPath<GameObject>(imported.prefabPath);
        }

        private static AudioClip SaveSound(string source, string folder, RCCutsceneResult result)
        {
            if (source == null)
                return null;

            string name = Path.GetFileNameWithoutExtension(source);
            string project = Directory.GetParent(Application.dataPath).FullName;
            string written = RCSound.Convert(source, Path.Combine(project, folder, name));

            if (written == null)
            {
                result.warnings.Add(source + " holds no sound that Unity can use.");
                return null;
            }

            string asset = folder + "/" + Path.GetFileName(written);
            AssetDatabase.ImportAsset(asset, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<AudioClip>(asset);
        }

        // --------------------------------------------------------------- clips

        /// <summary>
        /// All clips of a scene in one binary file. Clips that were there before are
        /// overwritten in place, so timelines that use them go on working.
        /// </summary>
        private sealed class ClipStore
        {
            private readonly string path;
            private readonly RCClipLibrary library;
            private readonly Dictionary<string, AnimationClip> known = new Dictionary<string, AnimationClip>();

            public ClipStore(string path)
            {
                this.path = path;
                library = AssetDatabase.LoadAssetAtPath<RCClipLibrary>(path);

                if (library == null)
                {
                    library = ScriptableObject.CreateInstance<RCClipLibrary>();
                    AssetDatabase.CreateAsset(library, path);
                }

                foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    var clip = asset as AnimationClip;
                    if (clip != null)
                        known[clip.name] = clip;
                }
            }

            public AnimationClip Save(AnimationClip clip, string name)
            {
                clip.name = name;

                AnimationClip existing;
                if (known.TryGetValue(name, out existing))
                {
                    EditorUtility.CopySerialized(clip, existing);
                    EditorUtility.SetDirty(existing);
                    UnityEngine.Object.DestroyImmediate(clip);
                    return existing;
                }

                AssetDatabase.AddObjectToAsset(clip, library);
                known[name] = clip;
                return clip;
            }

            public void Finish()
            {
                EditorUtility.SetDirty(library);
                AssetDatabase.SaveAssetIfDirty(library);
                AssetDatabase.ImportAsset(path);
            }
        }

        /// <summary>Collects the curves of everything that moves as a whole.</summary>
        private sealed class Curves
        {
            private readonly List<EditorCurveBinding> bindings = new List<EditorCurveBinding>();
            private readonly List<AnimationCurve> curves = new List<AnimationCurve>();

            public static float[] Times(int count, float rate)
            {
                var times = new float[count];
                for (int i = 0; i < count; i++)
                    times[i] = i / rate;
                return times;
            }

            public void Add(EditorCurveBinding binding, AnimationCurve curve)
            {
                bindings.Add(binding);
                curves.Add(curve);
            }

            public void Move(string path, float[] times, List<Vector3> positions, List<Quaternion> rotations, bool camera)
            {
                bool[] cuts = camera ? FindCuts(positions, rotations) : new bool[times.Length];
                var parts = new float[3][];
                for (int axis = 0; axis < 3; axis++)
                    parts[axis] = positions.ConvertAll(p => p[axis]).ToArray();
                RCMobyFactory.AddCurves(bindings, curves, path, "m_LocalPosition", Stepped(times, cuts, parts));

                if (rotations == null)
                    return;

                // The short way round between neighbours.
                var continuous = new List<Quaternion>(rotations);
                for (int i = 1; i < continuous.Count; i++)
                {
                    Quaternion q = continuous[i];
                    if (Quaternion.Dot(continuous[i - 1], q) < 0f)
                        continuous[i] = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                }

                parts = new float[4][];
                for (int axis = 0; axis < 4; axis++)
                    parts[axis] = continuous.ConvertAll(q => q[axis]).ToArray();
                RCMobyFactory.AddCurves(bindings, curves, path, "m_LocalRotation", Stepped(times, cuts, parts));
            }

            public static AnimationCurve Cuts(float[] times, float[] values, List<RCCameraFrame> camera)
            {
                return Stepped(times, FindCuts(camera.ConvertAll(c => c.position), camera.ConvertAll(c => c.rotation)), values)[0];
            }

            /// <summary>The frames where the camera jumps to another place instead of moving there.</summary>
            private static bool[] FindCuts(List<Vector3> positions, List<Quaternion> rotations)
            {
                var cuts = new bool[positions.Count];
                for (int i = 1; i < cuts.Length; i++)
                    cuts[i] = (positions[i] - positions[i - 1]).magnitude > 1f || Quaternion.Angle(rotations[i], rotations[i - 1]) > 12f;
                return cuts;
            }

            /// <summary>
            /// Straight lines, except across cuts: there the value is held until the new shot
            /// begins, or the camera would be seen flying between the two on fast screens.
            /// </summary>
            private static AnimationCurve[] Stepped(float[] times, bool[] cuts, params float[][] values)
            {
                var keys = Array.ConvertAll(values, v => new List<Keyframe>());
                int start = 0;

                for (int i = 1; i <= times.Length; i++)
                {
                    if (i < times.Length && !cuts[i])
                        continue;

                    int from = start;
                    int length = i - start;
                    AnimationCurve[] shot = RCMobyFactory.LinearCurves(Slice(times, from, length), Tolerance,
                        Array.ConvertAll(values, v => Slice(v, from, length)));

                    for (int c = 0; c < shot.Length; c++)
                    {
                        Keyframe[] added = shot[c].keys;
                        if (keys[c].Count > 0)
                        {
                            // An infinite tangent makes Unity hold the value up to the next key.
                            Keyframe held = keys[c][keys[c].Count - 1];
                            held.outTangent = float.PositiveInfinity;
                            keys[c][keys[c].Count - 1] = held;
                            added[0].inTangent = float.PositiveInfinity;
                        }

                        keys[c].AddRange(added);
                    }

                    start = i;
                }

                return Array.ConvertAll(keys, k => new AnimationCurve(k.ToArray()));
            }

            private static float[] Slice(float[] values, int start, int length)
            {
                var result = new float[length];
                Array.Copy(values, start, result, 0, length);
                return result;
            }

            public AnimationClip ToClip()
            {
                var clip = new AnimationClip { frameRate = RCCutscene.CameraRate };
                AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
                return clip;
            }
        }
    }
}
