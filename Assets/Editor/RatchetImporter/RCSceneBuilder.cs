using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RatchetImport
{
    public sealed class RCSceneOptions
    {
        public bool terrain = true;
        public bool ties = true;
        public bool shrubs = true;
        public bool mobies = true;
        public bool sky = true;
        public bool collision = true;
        public bool lighting = true;

        /// <summary>Mobies without a model: spawners, triggers and other logic. Placed as empty objects.</summary>
        public bool emptyMobies;

        /// <summary>
        /// Turn the level half a turn so it lines up with the cutscenes that Replanetizer
        /// exports through glTF, which end up facing the other way.
        /// </summary>
        public bool matchCutscenes = true;

        /// <summary>Add to the scene that is open instead of making a new one.</summary>
        public bool intoOpenScene;

        /// <summary>Put the project's own player where the game starts Ratchet.</summary>
        public bool player = true;

        /// <summary>Export the level's cutscenes too and put them in the scene.</summary>
        public bool cutscenes = true;

        /// <summary>Path of the scene to take the player, canvas and so on from.</summary>
        public string playerScene;
    }

    public sealed class RCSceneResult
    {
        public GameObject root;
        public GameObject player;
        public string scenePath;
        public int placed;
        public int models;
        public int failed;
        public bool cancelled;
        public readonly List<string> warnings = new List<string>();
    }

    /// <summary>
    /// Rebuilds a whole level in a Unity scene: terrain, scenery, objects, sky, light and
    /// collision. Every model becomes a prefab first and the scene is made of instances of
    /// those, so changing one prefab changes it everywhere in the level.
    /// </summary>
    public static class RCSceneBuilder
    {
        public const string SkyShaderName = "RatchetImport/Sky";
        private const float TileSize = 64f;

        public static RCSceneResult Build(RCEngineFile engine, Stream vram, RCImportSettings settings, RCSceneOptions options)
        {
            var result = new RCSceneResult();
            var level = new RCLevelFile(engine);
            string folder = RCMobyBuilder.LevelFolder(engine, settings.outputFolder);
            string levelName = Path.GetFileName(folder);
            var materials = new Dictionary<string, Material>();

            try
            {
                // Read everything first, so a broken file stops the build before the
                // scene that is open has been replaced.
                List<RCPlacement> ties = options.ties ? level.ReadTies() : new List<RCPlacement>();
                List<RCPlacement> shrubs = options.shrubs ? level.ReadShrubs() : new List<RCPlacement>();
                List<RCPlacement> mobies = level.ReadMobies();
                if (!options.mobies)
                    mobies.Clear();

                var prefabs = new Dictionary<(RCModelKind, short), GameObject>();
                if (!ImportModels(engine, vram, settings, folder, materials, prefabs, result,
                        (RCModelKind.Tie, ties), (RCModelKind.Shrub, shrubs), (RCModelKind.Moby, mobies)))
                {
                    result.cancelled = true;
                    return result;
                }

                if (!options.intoOpenScene)
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var root = new GameObject(levelName);
                result.root = root;
                Undo.RegisterCreatedObjectUndo(root, "Build " + levelName);

                if (options.terrain || options.collision)
                    BuildTerrain(engine, vram, settings, options, level, folder, materials, root.transform, result);

                Place(root.transform, "Ties", RCModelKind.Tie, ties, prefabs, settings, false, result);
                Place(root.transform, "Shrubs", RCModelKind.Shrub, shrubs, prefabs, settings, false, result);
                Place(root.transform, "Mobies", RCModelKind.Moby, mobies, prefabs, settings, options.emptyMobies, result, engine);

                if (options.sky)
                    BuildSky(engine, vram, settings, level, folder, root.transform, result.warnings);

                if (options.lighting)
                    BuildLighting(level, root.transform, options.intoOpenScene);

                if (options.matchCutscenes)
                    root.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

                if (options.player)
                {
                    EditorUtility.DisplayProgressBar("Building level", "Player", 0.97f);
                    result.player = PlacePlayer(level, settings, options, root.transform, result.warnings);
                }

                result.warnings.AddRange(level.warnings);

                Scene scene = SceneManager.GetActiveScene();
                EditorSceneManager.MarkSceneDirty(scene);

                if (!options.intoOpenScene)
                {
                    result.scenePath = ScenePath(engine, settings);
                    EditorSceneManager.SaveScene(scene, result.scenePath);
                }

                return result;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// Puts the player at the start of a level that is already in the open scene, such as
        /// one that was built earlier.
        /// </summary>
        public static GameObject PlacePlayer(RCEngineFile engine, RCImportSettings settings, RCSceneOptions options, List<string> warnings)
        {
            Transform level = FindLevel(engine);
            if (level == null)
                warnings.Add(engine.assetFolder + " was not found in the open scene; the start is where it would have been.");

            return PlacePlayer(new RCLevelFile(engine), settings, options, level, warnings);
        }

        /// <summary>The level's object in the open scene, or null.</summary>
        public static Transform FindLevel(RCEngineFile engine)
        {
            Transform level = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name == engine.assetFolder)
                    level = root.transform;
            }

            return level;
        }

        private static GameObject PlacePlayer(RCLevelFile level, RCImportSettings settings, RCSceneOptions options,
            Transform root, List<string> warnings)
        {
            Vector3 position, forward;
            if (!RCPlayerStart.FindStart(level, settings, options, root, out position, out forward))
            {
                warnings.Add("This level has no Ratchet in it, so there is no start to put the player at.");
                return null;
            }

            return RCPlayerStart.Place(options.playerScene, position, forward, warnings);
        }

        public static string ScenePath(RCEngineFile engine, RCImportSettings settings)
        {
            string folder = RCMobyBuilder.LevelFolder(engine, settings.outputFolder);
            return folder + "/" + Path.GetFileName(folder) + ".unity";
        }

        // -------------------------------------------------------------- models

        private static bool ImportModels(RCEngineFile engine, Stream vram, RCImportSettings settings, string folder,
            Dictionary<string, Material> materials, Dictionary<(RCModelKind, short), GameObject> prefabs,
            RCSceneResult result, params (RCModelKind kind, List<RCPlacement> placements)[] groups)
        {
            var wanted = new List<RCMobyEntry>();

            foreach (var group in groups)
            {
                var ids = new HashSet<short>();
                foreach (RCPlacement placement in group.placements)
                    ids.Add(placement.modelId);

                foreach (RCMobyEntry entry in engine.GetEntries(group.kind))
                {
                    if (entry.HasModel && ids.Remove(entry.modelId))
                        wanted.Add(entry);
                }
            }

            for (int i = 0; i < wanted.Count; i++)
            {
                RCMobyEntry entry = wanted[i];
                if (EditorUtility.DisplayCancelableProgressBar("Building " + engine.assetFolder,
                        "Model " + (i + 1) + " of " + wanted.Count + ": " + entry.BaseName, 0.75f * i / wanted.Count))
                    return false;

                GameObject prefab = settings.rebuildPrefabs ? null : RCMobyBuilder.FindPrefab(entry, settings);

                if (prefab == null)
                {
                    try
                    {
                        RCMobyModel model = engine.ReadMoby(entry);
                        if (model.indices.Length == 0 && model.metalIndices.Length == 0)
                            continue; // logic objects carry no mesh

                        RCImportResult imported = RCMobyBuilder.Import(engine, entry, model, settings,
                            settings.importTextures ? vram : null, materials);

                        foreach (string warning in imported.warnings)
                            result.warnings.Add(entry.BaseName + ": " + warning);

                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(imported.prefabPath);
                    }
                    catch (Exception e)
                    {
                        result.failed++;
                        result.warnings.Add(entry.BaseName + " failed: " + e.Message);
                        continue;
                    }
                }

                prefabs[(entry.kind, entry.modelId)] = prefab;
                result.models++;
            }

            return true;
        }

        private static void Place(Transform root, string groupName, RCModelKind kind, List<RCPlacement> placements,
            Dictionary<(RCModelKind, short), GameObject> prefabs, RCImportSettings settings, bool empties,
            RCSceneResult result, RCEngineFile engine = null)
        {
            if (placements.Count == 0)
                return;

            EditorUtility.DisplayProgressBar("Building level", "Placing " + groupName.ToLowerInvariant(), 0.9f);

            Transform group = Group(root, groupName);

            foreach (RCPlacement placement in placements)
            {
                if (PlaceOne(group, kind, placement, prefabs, settings, empties, engine) != null)
                    result.placed++;
            }
        }

        /// <summary>Puts one object where the game has it. Null when there is no model and empties are not wanted.</summary>
        private static GameObject PlaceOne(Transform group, RCModelKind kind, RCPlacement placement,
            Dictionary<(RCModelKind, short), GameObject> prefabs, RCImportSettings settings, bool empties, RCEngineFile engine)
        {
            GameObject prefab;
            prefabs.TryGetValue((kind, placement.modelId), out prefab);
            if (prefab == null && !empties)
                return null;

            Vector3 position, scale;
            Quaternion rotation, inner;
            bool sheared = RCMatrix.Decompose(placement.matrix, out position, out rotation, out scale, out inner);

            string name;
            if (prefab != null)
            {
                name = prefab.name + "_" + placement.id;
            }
            else
            {
                string known = RCNames.Model(engine.game, kind, placement.modelId);
                name = (known ?? "Moby_0x" + ((ushort) placement.modelId).ToString("X4")) + "_" + placement.id;
            }

            GameObject instance = prefab != null
                ? (GameObject) PrefabUtility.InstantiatePrefab(prefab, group)
                : new GameObject();

            Transform t = instance.transform;

            if (sheared)
            {
                // One transform cannot hold a skewed shape, but a scaled parent with
                // a rotated child can.
                var holder = new GameObject(name).transform;
                holder.SetParent(group, false);
                t.SetParent(holder, false);
                t.localRotation = inner;
                t = holder;
            }
            else if (prefab == null)
            {
                t.SetParent(group, false);
            }

            instance.name = name;
            t.localPosition = position * settings.importScale;
            t.localRotation = rotation;
            t.localScale = scale;

            if (kind != RCModelKind.Moby)
                SetStatic(instance);

            return t.gameObject;
        }

        /// <summary>
        /// Exports only these objects, each model once, and puts them in the open scene where they
        /// stand in the level if <paramref name="place"/> is set. Objects that are there already are
        /// left as they are. <paramref name="objects"/> gets the ones in the scene, new and old, or
        /// the prefabs when nothing is placed.
        /// </summary>
        public static RCSceneResult AddObjects(RCEngineFile engine, Stream vram, RCImportSettings settings, RCSceneOptions options,
            List<(RCModelKind kind, RCPlacement placement)> wanted, bool place, List<GameObject> objects)
        {
            var result = new RCSceneResult();
            var groups = new[]
            {
                (RCModelKind.Tie, new List<RCPlacement>()),
                (RCModelKind.Shrub, new List<RCPlacement>()),
                (RCModelKind.Moby, new List<RCPlacement>())
            };

            foreach (var one in wanted)
            {
                foreach (var group in groups)
                {
                    if (group.Item1 == one.kind)
                        group.Item2.Add(one.placement);
                }
            }

            try
            {
                string folder = RCMobyBuilder.LevelFolder(engine, settings.outputFolder);
                var prefabs = new Dictionary<(RCModelKind, short), GameObject>();
                if (!ImportModels(engine, vram, settings, folder, new Dictionary<string, Material>(), prefabs, result, groups))
                {
                    result.cancelled = true;
                    return result;
                }

                if (!place)
                {
                    objects.AddRange(prefabs.Values);
                    return result;
                }

                result.root = LevelRoot(engine, options).gameObject;

                foreach (var group in groups)
                {
                    if (group.Item2.Count == 0)
                        continue;

                    Transform parent = ChildGroup(result.root.transform, group.Item1 == RCModelKind.Moby ? "Mobies" : group.Item1 + "s");

                    var present = new Dictionary<string, GameObject>();
                    foreach (Transform child in parent)
                        present[child.name] = child.gameObject;

                    foreach (RCPlacement placement in group.Item2)
                    {
                        GameObject prefab, there;
                        if (!prefabs.TryGetValue((group.Item1, placement.modelId), out prefab) || prefab == null)
                            continue;

                        if (!present.TryGetValue(prefab.name + "_" + placement.id, out there))
                        {
                            there = PlaceOne(parent, group.Item1, placement, prefabs, settings, false, engine);
                            Undo.RegisterCreatedObjectUndo(there, "Export " + there.name);
                            result.placed++;
                        }

                        objects.Add(there);
                    }
                }

                EditorSceneManager.MarkSceneDirty(result.root.scene);
                return result;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// The level's object in the open scene. A new one is turned like a whole level would be, so
        /// that things exported one at a time end up where they would have been in it.
        /// </summary>
        internal static Transform LevelRoot(RCEngineFile engine, RCSceneOptions options)
        {
            Transform root = FindLevel(engine);
            if (root != null)
                return root;

            root = new GameObject(engine.assetFolder).transform;
            if (options.matchCutscenes)
                root.localRotation = Quaternion.Euler(0f, 180f, 0f);
            Undo.RegisterCreatedObjectUndo(root.gameObject, "Export to " + root.name);
            return root;
        }

        /// <summary>The child with this name, made if it is missing.</summary>
        internal static Transform ChildGroup(Transform root, string name)
        {
            Transform group = root.Find(name);
            if (group != null)
                return group;

            group = Group(root, name);
            Undo.RegisterCreatedObjectUndo(group.gameObject, "Export to " + name);
            return group;
        }

        private static Transform Group(Transform root, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(root, false);
            return group;
        }

        private static void SetStatic(GameObject go)
        {
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic
                | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.ReflectionProbeStatic);
        }

        // ------------------------------------------------------------- terrain

        private static void BuildTerrain(RCEngineFile engine, Stream vram, RCImportSettings settings, RCSceneOptions options,
            RCLevelFile level, string folder, Dictionary<string, Material> materials, Transform root, RCSceneResult result)
        {
            EditorUtility.DisplayProgressBar("Building level", "Terrain and collision", 0.8f);

            string meshFolder = RCMobyBuilder.CreateFolders(folder, "Terrain");
            Transform terrainGroup = options.terrain ? Group(root, "Terrain") : null;
            Transform collisionGroup = options.collision ? Group(root, "Collision") : null;
            var import = new RCImportResult();

            foreach (var chunk in level.Chunks())
            {
                if (options.terrain)
                {
                    foreach (var tile in level.ReadTerrain(chunk.data, chunk.terrain, settings.importScale, TileSize))
                    {
                        if (tile.Value.triangles.Count == 0)
                            continue;

                        // The game never cuts holes in terrain, whatever the alpha says.
                        var slots = new List<RCMaterialSlot>();
                        foreach (int texture in tile.Value.triangles.Keys)
                            slots.Add(new RCMaterialSlot(texture, true));

                        if (settings.importTextures)
                            RCMobyBuilder.ImportTextures(engine, slots, vram, folder, result.warnings);

                        var shared = new Material[slots.Count];
                        for (int i = 0; i < slots.Count; i++)
                            shared[i] = RCMobyBuilder.GetOrCreateMaterial(engine, slots[i], settings, vram, folder, materials, import);

                        string name = "Terrain_" + chunk.name + "_" + tile.Key;
                        Mesh mesh = RCMobyBuilder.SaveAsset(tile.Value.ToMesh(name), meshFolder + "/" + name + ".asset");

                        var go = new GameObject(name);
                        go.transform.SetParent(terrainGroup, false);
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        go.AddComponent<MeshRenderer>().sharedMaterials = shared;
                        SetStatic(go);
                    }
                }

                if (options.collision)
                {
                    foreach (var surface in level.ReadCollision(chunk.data, chunk.collision, settings.importScale))
                    {
                        if (surface.Value.triangles.Count == 0)
                            continue;

                        string name = "Collision_" + chunk.name + "_" + RCLevelFile.SurfaceName(surface.Key);
                        Mesh mesh = RCMobyBuilder.SaveAsset(surface.Value.ToMesh(name), meshFolder + "/" + name + ".asset");

                        var go = new GameObject(name);
                        go.transform.SetParent(collisionGroup, false);
                        go.AddComponent<MeshCollider>().sharedMesh = mesh;
                        SetStatic(go);
                    }
                }
            }

            result.warnings.AddRange(import.warnings);
        }

        // ------------------------------------------------------- sky and light

        internal static void BuildSky(RCEngineFile engine, Stream vram, RCImportSettings settings, RCLevelFile level,
            string folder, Transform root, List<string> warnings)
        {
            var textureIds = new List<int>();
            RCMeshData sky = level.ReadSky(textureIds);
            if (sky == null)
                return;

            Shader shader = Shader.Find(SkyShaderName);
            if (shader == null)
            {
                warnings.Add("The shader " + SkyShaderName + " is missing, so the sky was left out.");
                return;
            }

            string skyFolder = RCMobyBuilder.CreateFolders(folder, "Sky");
            var materials = new Material[textureIds.Count];

            for (int i = 0; i < textureIds.Count; i++)
            {
                var material = new Material(shader);
                bool hasAlpha;

                if (textureIds[i] > 0 && settings.importTextures)
                {
                    material.SetTexture("_MainTex", RCMobyBuilder.ImportTexture(engine, textureIds[i], vram, folder, warnings, out hasAlpha));
                    material.SetFloat("_Textured", 1f);
                }

                // The layers have to be drawn in the order the game lists them.
                material.renderQueue = 1000 + i;
                materials[i] = RCMobyBuilder.SaveAsset(material, skyFolder + "/Sky_" + i.ToString("D2") + ".mat");
            }

            Mesh mesh = sky.ToMesh("Sky");
            // Drawn around the camera wherever it is, so it must never be culled.
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            mesh = RCMobyBuilder.SaveAsset(mesh, skyFolder + "/Sky.asset");

            var go = new GameObject("Sky");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        /// <summary>
        /// The game adds a surface's own colour and its directional lights and multiplies by
        /// one and a half. The own colour becomes the ambient light here. Scene-wide settings
        /// are only touched in a new scene.
        /// </summary>
        private static void BuildLighting(RCLevelFile level, Transform root, bool intoOpenScene)
        {
            List<RCLight> lights = level.ReadLights();
            if (lights.Count > 0)
            {
                Transform group = Group(root, "Lights");
                for (int i = 0; i < lights.Count; i++)
                {
                    var light = new GameObject("Light_" + i).AddComponent<Light>();
                    light.transform.SetParent(group, false);
                    light.transform.localRotation = Quaternion.LookRotation(lights[i].direction);
                    light.type = LightType.Directional;
                    light.color = lights[i].color;
                    light.intensity = 1.5f;
                    light.shadows = i == 0 ? LightShadows.Soft : LightShadows.None;
                }
            }

            if (intoOpenScene)
                return;

            RenderSettings.skybox = null; // the level brings its own
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = level.meanTerrainColor * 1.5f;

            if (level.hasFog)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = level.fogColor;
                RenderSettings.fogStartDistance = level.fogStart;
                RenderSettings.fogEndDistance = level.fogEnd;
            }
        }
    }

    /// <summary>Splits a placement matrix into what Unity transforms can hold.</summary>
    internal static class RCMatrix
    {
        /// <summary>
        /// Returns false when the matrix is a plain position, rotation and scale (mirrored
        /// ones get a negative X scale). Skewed matrices return true: they are then
        /// rotation * scale * inner, to be spread over a parent and a child.
        /// </summary>
        public static bool Decompose(Matrix4x4 m, out Vector3 position, out Quaternion rotation, out Vector3 scale, out Quaternion inner)
        {
            position = m.GetColumn(3);
            inner = Quaternion.identity;

            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);

            if (scale.x < 1e-6f || scale.y < 1e-6f || scale.z < 1e-6f)
            {
                rotation = Quaternion.identity;
                return false;
            }

            x /= scale.x;
            y /= scale.y;
            z /= scale.z;

            float skew = Mathf.Max(Mathf.Abs(Vector3.Dot(x, y)), Mathf.Abs(Vector3.Dot(x, z)), Mathf.Abs(Vector3.Dot(y, z)));

            if (skew < 0.002f)
            {
                if (Vector3.Dot(Vector3.Cross(x, y), z) < 0f)
                    scale.x = -scale.x;

                rotation = Quaternion.LookRotation(z, y);
                return false;
            }

            // Singular value decomposition: rotate the columns against each other until
            // they are at right angles (one-sided Jacobi), keeping track of the rotation.
            var a = new[] { (Vector3) m.GetColumn(0), (Vector3) m.GetColumn(1), (Vector3) m.GetColumn(2) };
            var v = new[] { Vector3.right, Vector3.up, Vector3.forward };

            for (int sweep = 0; sweep < 12; sweep++)
            {
                for (int p = 0; p < 2; p++)
                {
                    for (int q = p + 1; q < 3; q++)
                    {
                        float dot = Vector3.Dot(a[p], a[q]);
                        if (Mathf.Abs(dot) < 1e-9f)
                            continue;

                        float zeta = (a[q].sqrMagnitude - a[p].sqrMagnitude) / (2f * dot);
                        float t = (zeta >= 0f ? 1f : -1f) / (Mathf.Abs(zeta) + Mathf.Sqrt(1f + zeta * zeta));
                        float c = 1f / Mathf.Sqrt(1f + t * t);
                        float s = c * t;

                        Vector3 ap = a[p], vp = v[p];
                        a[p] = c * ap - s * a[q];
                        a[q] = s * ap + c * a[q];
                        v[p] = c * vp - s * v[q];
                        v[q] = s * vp + c * v[q];
                    }
                }
            }

            scale = new Vector3(a[0].magnitude, a[1].magnitude, a[2].magnitude);

            Vector3 u1 = a[1] / Mathf.Max(scale.y, 1e-6f);
            Vector3 u2 = a[2] / Mathf.Max(scale.z, 1e-6f);
            if (Vector3.Dot(Vector3.Cross(a[0], u1), u2) < 0f)
                scale.x = -scale.x;

            rotation = Quaternion.LookRotation(u2, u1);
            inner = Quaternion.Inverse(Quaternion.LookRotation(v[2], v[1]));
            return true;
        }
    }
}
