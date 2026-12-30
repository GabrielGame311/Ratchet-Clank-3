using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RatchetImport
{
    public sealed class RCImportSettings
    {
        public string outputFolder = "Assets/RatchetImports";
        public float importScale = 1f;
        public bool importAnimations = true;
        public bool importTextures = true;
        public bool createAnimatorController = true;

        /// <summary>Enable alpha clipping on materials whose texture has transparency.</summary>
        public bool cutoutTransparency = true;

        /// <summary>
        /// Include the chrome pass. These surfaces have no UVs and are shaded from an
        /// environment map in game, so they come in as a plain reflective material.
        /// Turn off if they turn out to overlay the textured geometry on some models.
        /// </summary>
        public bool importChrome = true;

        /// <summary>
        /// Replace prefabs that already exist. Off by default, since a rebuilt prefab
        /// loses the scripts and colliders that were added to it by hand; meshes,
        /// materials and clips are refreshed either way.
        /// </summary>
        public bool rebuildPrefabs;
    }

    public sealed class RCImportResult
    {
        public string prefabPath;

        /// <summary>The prefab was already in the project and was left as it is.</summary>
        public bool keptPrefab;
        public int vertexCount;
        public int triangleCount;
        public int boneCount;
        public int animationCount;
        public readonly List<string> warnings = new List<string>();
    }

    /// <summary>
    /// Writes a parsed moby into the project as assets: a mesh, materials and
    /// textures, one AnimationClip per animation, an AnimatorController and a prefab
    /// wiring it all together. The conversion itself lives in <see cref="RCMobyFactory"/>.
    /// </summary>
    public static class RCMobyBuilder
    {
        /// <summary>Creates and returns the project folder that holds one file's imports.</summary>
        public static string LevelFolder(RCEngineFile engine, string outputFolder)
        {
            return CreateFolders(outputFolder, string.IsNullOrEmpty(engine.assetFolder) ? "Level" : engine.assetFolder);
        }

        /// <summary>
        /// Asset name of a model: id plus readable name. Models imported before the names
        /// existed keep their old name, so importing them again updates the same assets.
        /// </summary>
        public static string AssetName(RCMobyEntry entry, string levelFolder)
        {
            string known = entry.KnownName;
            if (string.IsNullOrEmpty(known) || AssetDatabase.IsValidFolder(levelFolder + "/" + entry.BaseName))
                return entry.BaseName;

            return entry.BaseName + "_" + SafeName(known).Replace(' ', '_');
        }

        /// <summary>The prefab a model was imported to earlier, or null.</summary>
        /// <remarks>
        /// One that was made with "Import textures" off counts as missing once it is on. Importing
        /// it again keeps the prefab and gives its materials the textures.
        /// </remarks>
        public static GameObject FindPrefab(RCMobyEntry entry, RCImportSettings settings)
        {
            string folder = NormalizeRoot(settings.outputFolder) + "/" + entry.source.assetFolder;
            string name = AssetName(entry, folder);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + name + "/" + name + ".prefab");
            return prefab != null && settings.importTextures && LacksTextures(prefab) ? null : prefab;
        }

        private static bool LacksTextures(GameObject prefab)
        {
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (Array.Exists(renderer.sharedMaterials, LacksTexture))
                    return true;
            }

            return false;
        }

        /// <summary>Whether this is a material of the importer's that should have a texture and has none.</summary>
        internal static bool LacksTexture(Material material)
        {
            if (material == null || !(material.name == "chrome" || material.name.StartsWith("tex_", StringComparison.Ordinal)))
                return false;

            return (!material.HasProperty("_BaseMap") || material.GetTexture("_BaseMap") == null)
                && (!material.HasProperty("_MainTex") || material.GetTexture("_MainTex") == null);
        }

        public static RCImportResult Import(RCEngineFile engine, RCMobyEntry entry, RCMobyModel model,
            RCImportSettings settings, Stream vram, Dictionary<string, Material> materialCache)
        {
            engine = entry.source ?? engine;

            var result = new RCImportResult();
            result.warnings.AddRange(model.warnings);

            if (model.indices.Length == 0 && model.metalIndices.Length == 0)
                throw new InvalidOperationException(entry.BaseName + " has no geometry.");

            string levelFolder = LevelFolder(engine, settings.outputFolder);
            string name = AssetName(entry, levelFolder);
            string mobyFolder = CreateFolders(levelFolder, name);

            float scale = model.size * settings.importScale;

            // Looked at before the materials are, since those get their textures below.
            string prefabPath = mobyFolder + "/" + name + ".prefab";
            List<bool[]> bare = settings.importTextures ? BareSlots(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath)) : null;

            // The mesh decides how many submeshes survive, so materials are built from
            // its output rather than from the raw texture config list.
            var slots = new List<RCMaterialSlot>();
            Mesh mesh = RCMobyFactory.BuildMesh(model, scale, settings.importChrome, slots, result.warnings);
            mesh = SaveAsset(mesh, mobyFolder + "/" + name + "_Mesh.asset");

            if (settings.importTextures)
                ImportTextures(engine, slots, vram, levelFolder, result.warnings);

            var materials = new Material[slots.Count];
            for (int i = 0; i < slots.Count; i++)
                materials[i] = GetOrCreateMaterial(engine, slots[i], settings, vram, levelFolder, materialCache, result);

            var root = new GameObject(name);
            Transform[] boneTransforms = null;
            string[] bonePaths = null;

            try
            {
                if (model.HasSkeleton)
                {
                    RCMobyFactory.BuildSkeleton(model, root.transform, scale, out boneTransforms, out bonePaths);

                    var skinned = root.AddComponent<SkinnedMeshRenderer>();
                    skinned.sharedMesh = mesh;
                    skinned.sharedMaterials = materials;
                    skinned.bones = boneTransforms;
                    skinned.rootBone = boneTransforms[0];
                    skinned.updateWhenOffscreen = true;
                }
                else
                {
                    root.AddComponent<MeshFilter>().sharedMesh = mesh;
                    root.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }

                if (settings.importAnimations && model.HasSkeleton && model.animations.Count > 0)
                {
                    // All of Ratchet's armors share one set of clips and one controller.
                    string clipOwner = name;
                    string clipHome = mobyFolder;
                    bool shared = engine.AnimationOwner != null;

                    if (shared)
                    {
                        clipOwner = "Ratchet";
                        clipHome = CreateFolders(LevelFolder(engine.AnimationOwner, settings.outputFolder), clipOwner);
                    }

                    string controllerPath = clipHome + "/" + clipOwner + ".controller";
                    var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);

                    if (!shared || controller == null)
                    {
                        string animFolder = CreateFolders(clipHome, "Animations");
                        AnimationClip[] clips = BuildClips(model, bonePaths, scale, animFolder, clipOwner);
                        result.animationCount = clips.Length;

                        // An existing controller may have been edited; its clips were just
                        // refreshed in place, so it can stay as it is.
                        if (controller == null && settings.createAnimatorController && clips.Length > 0)
                            controller = BuildController(controllerPath, clips);
                    }

                    if (controller != null && settings.createAnimatorController)
                        root.AddComponent<Animator>().runtimeAnimatorController = controller;
                }

                result.keptPrefab = !settings.rebuildPrefabs && AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null;

                if (result.keptPrefab)
                {
                    ReplaceBareMaterials(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath), mesh, materials, bare);
                    AddMissingMaterials(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath), mesh, materials);
                    AddMissingAnimator(prefabPath, root.GetComponent<Animator>());
                }
                else
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                result.prefabPath = prefabPath;
                result.vertexCount = model.VertexCount;
                result.triangleCount = model.TriangleCount;
                result.boneCount = model.HasSkeleton ? model.boneCount : 0;
                return result;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static List<bool[]> BareSlots(GameObject prefab)
        {
            var result = new List<bool[]>();
            if (prefab != null)
            {
                foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                    result.Add(Array.ConvertAll(renderer.sharedMaterials, LacksTexture));
            }

            return result;
        }

        /// <summary>
        /// Without textures there is no telling which materials need an opaque version, so parts
        /// that had a bare material may have to change to another one. The rest stay.
        /// </summary>
        private static void ReplaceBareMaterials(GameObject prefab, Mesh mesh, Material[] materials, List<bool[]> bare)
        {
            if (bare == null)
                return;

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            bool changed = false;

            for (int r = 0; r < renderers.Length && r < bare.Count; r++)
            {
                var skinned = renderers[r] as SkinnedMeshRenderer;
                var filter = renderers[r].GetComponent<MeshFilter>();
                if ((skinned != null ? skinned.sharedMesh : filter != null ? filter.sharedMesh : null) != mesh)
                    continue;

                Material[] current = renderers[r].sharedMaterials;
                bool here = false;

                for (int i = 0; i < current.Length && i < materials.Length; i++)
                {
                    if (!bare[r][i] || current[i] == materials[i])
                        continue;
                    current[i] = materials[i];
                    here = true;
                }

                if (here)
                    renderers[r].sharedMaterials = current;
                changed |= here;
            }

            if (changed)
                PrefabUtility.SavePrefabAsset(prefab);
        }

        /// <summary>
        /// A refreshed mesh can have more parts than when its prefab was made (chrome parts
        /// used to be left out). Parts without a material are invisible, so those are added;
        /// the materials already on the prefab stay.
        /// </summary>
        private static void AddMissingMaterials(GameObject prefab, Mesh mesh, Material[] materials)
        {
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                var skinned = renderer as SkinnedMeshRenderer;
                var filter = renderer.GetComponent<MeshFilter>();
                Mesh used = skinned != null ? skinned.sharedMesh : filter != null ? filter.sharedMesh : null;

                Material[] current = renderer.sharedMaterials;
                if (used != mesh || current.Length >= materials.Length)
                    continue;

                var all = (Material[]) materials.Clone();
                Array.Copy(current, all, current.Length);
                renderer.sharedMaterials = all;
                PrefabUtility.SavePrefabAsset(prefab);
            }
        }

        /// <summary>
        /// Prefabs made for a cutscene come without the model's own moves. They get them when
        /// the model is exported on its own later.
        /// </summary>
        private static void AddMissingAnimator(string prefabPath, Animator animator)
        {
            if (animator == null || AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).GetComponentInChildren<Animator>(true) != null)
                return;

            GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                contents.AddComponent<Animator>().runtimeAnimatorController = animator.runtimeAnimatorController;
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        /// Saves an asset, updating the one already at that path in place. Creating it anew
        /// would break every reference to it from scenes, prefabs and controllers.
        /// </summary>
        public static T SaveAsset<T>(T asset, string path) where T : UnityEngine.Object
        {
            asset.name = Path.GetFileNameWithoutExtension(path);

            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(asset, path);
                return asset;
            }

            EditorUtility.CopySerialized(asset, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(asset);
            return existing;
        }

        // ----------------------------------------------------------- animation

        private static AnimationClip[] BuildClips(RCMobyModel model, string[] bonePaths, float scale, string folder, string mobyName)
        {
            var clips = new List<AnimationClip>();

            for (int a = 0; a < model.animations.Count; a++)
            {
                RCAnimation animation = model.animations[a];
                if (animation.frames.Count == 0)
                    continue;

                AnimationClip clip = RCMobyFactory.BuildClip(model, animation, bonePaths, scale);
                clip.name = mobyName + "_Anim_" + a.ToString("D2");

                AnimationClipSettings clipSettings = AnimationUtility.GetAnimationClipSettings(clip);
                clipSettings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(clip, clipSettings);

                string path = Path.Combine(folder, clip.name + ".anim").Replace('\\', '/');
                clips.Add(SaveAsset(clip, path));
            }

            return clips.ToArray();
        }

        private static AnimatorController BuildController(string path, AnimationClip[] clips)
        {
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;

            for (int i = 0; i < clips.Length; i++)
            {
                AnimatorState state = stateMachine.AddState(clips[i].name);
                state.motion = clips[i];

                if (i == 0)
                    stateMachine.defaultState = state;
            }

            return controller;
        }

        // ------------------------------------------------------ materials

        internal static Material GetOrCreateMaterial(RCEngineFile engine, RCMaterialSlot slot, RCImportSettings settings,
            Stream vram, string levelFolder, Dictionary<string, Material> materialCache, RCImportResult result)
        {
            int textureId = slot.textureId;
            string key = levelFolder + "|" + textureId + "|" + slot.opaque;

            Material cached;
            if (materialCache.TryGetValue(key, out cached) && cached != null)
                return cached;

            bool hasAlpha = false;
            Texture2D texture = null;

            if (settings.importTextures && textureId >= 0)
                texture = ImportTexture(engine, textureId, vram, levelFolder, result.warnings, out hasAlpha);

            string materialFolder = CreateFolders(levelFolder, "Materials");
            string materialName;

            if (textureId == RCMobyFactory.ChromeTextureId)
                materialName = "chrome";
            else if (textureId >= 0)
                materialName = "tex_" + textureId.ToString("D4");
            else
                materialName = "untextured";

            // Same texture, but the game ignores its alpha here.
            if (slot.opaque && hasAlpha)
            {
                materialName += "_opaque";
                hasAlpha = false;
            }

            string materialPath = Path.Combine(materialFolder, materialName + ".mat").Replace('\\', '/');

            var existing = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (existing != null && !(settings.importTextures && LacksTexture(existing)))
            {
                materialCache[key] = existing;
                return existing;
            }

            if (textureId == RCMobyFactory.ChromeTextureId && settings.importTextures)
            {
                bool ignored;
                texture = ImportTexture(engine.Level, RCMobyFactory.ReflectionTextureId, vram,
                    LevelFolder(engine.Level, settings.outputFolder), result.warnings, out ignored);
            }

            if (existing != null)
            {
                // Made while "Import textures" was off.
                RCMobyFactory.SetTexture(existing, texture, hasAlpha && settings.cutoutTransparency);
                EditorUtility.SetDirty(existing);
                materialCache[key] = existing;
                return existing;
            }

            Material material;

            if (textureId == RCMobyFactory.ChromeTextureId)
            {
                material = RCMobyFactory.CreateChromeMaterial(materialName, texture);
            }
            else
            {
                material = RCMobyFactory.CreateMaterial(materialName, texture, hasAlpha, settings.cutoutTransparency);
            }

            AssetDatabase.CreateAsset(material, materialPath);
            materialCache[key] = material;
            return material;
        }

        /// <summary>
        /// Writes one texture into the project as a PNG and returns the imported asset,
        /// reusing an existing file when there is one.
        /// </summary>
        public static Texture2D ImportTexture(RCEngineFile engine, int textureId, Stream vram,
            string levelFolder, List<string> warnings, out bool hasAlpha)
        {
            hasAlpha = false;

            if (textureId < 0 || textureId >= engine.textures.Count)
            {
                warnings.Add("Texture id " + textureId + " is outside the texture table.");
                return null;
            }

            string path = TexturePath(levelFolder, textureId);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);

            if (texture == null)
            {
                ImportTextures(engine, new[] { new RCMaterialSlot(textureId, false) }, vram, levelFolder, warnings);
                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }

            if (texture != null)
                hasAlpha = HasTransparency(texture);

            return texture;
        }

        /// <summary>
        /// Imports every texture in the list that is not in the project yet, as one batch.
        /// Importing hundreds of them one by one is what makes a whole level slow.
        /// </summary>
        public static void ImportTextures(RCEngineFile engine, IEnumerable<RCMaterialSlot> slots, Stream vram,
            string levelFolder, List<string> warnings)
        {
            // Asset paths are project-relative; go through the data path so the write
            // does not depend on the editor's working directory.
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var written = new Dictionary<string, bool>();

            foreach (RCMaterialSlot slot in slots)
            {
                int id = slot.textureId;
                if (id < 0 || id >= engine.textures.Count)
                    continue;

                string path = TexturePath(levelFolder, id);
                if (written.ContainsKey(path) || File.Exists(Path.Combine(projectRoot, path)))
                    continue;

                if (vram == null && engine.textures[id].payloadPath == null)
                {
                    warnings.Add("vram.ps3 was not found next to engine.ps3; textures were skipped.");
                    return;
                }

                bool hasAlpha;
                Texture2D texture = RCMobyFactory.DecodeTexture(engine, id, vram, out hasAlpha, warnings);
                if (texture == null)
                    continue;

                CreateFolders(levelFolder, "Textures");
                File.WriteAllBytes(Path.Combine(projectRoot, path), texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                written[path] = hasAlpha;
            }

            if (written.Count == 0)
                return;

            Batch(written.Keys, path => AssetDatabase.ImportAsset(path));
            Batch(written.Keys, path =>
            {
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null || !written[path])
                    return;

                importer.alphaIsTransparency = true;
                importer.SaveAndReimport();
            });
        }

        private static void Batch(IEnumerable<string> paths, Action<string> action)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths)
                    action(path);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        private static string TexturePath(string levelFolder, int textureId)
        {
            return levelFolder + "/Textures/tex_" + textureId.ToString("D4") + ".png";
        }

        private static bool HasTransparency(Texture2D texture)
        {
            string path = AssetDatabase.GetAssetPath(texture);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            return importer != null && importer.alphaIsTransparency;
        }

        // ---------------------------------------------------------- utilities

        /// <summary>Creates <paramref name="child"/> under <paramref name="parent"/>, making missing ancestors as needed.</summary>
        public static string CreateFolders(string parent, string child)
        {
            string full = NormalizeRoot(parent);
            if (!string.IsNullOrEmpty(child))
                full += "/" + child;

            if (AssetDatabase.IsValidFolder(full))
                return full;

            string[] parts = full.Split('/');
            string current = parts[0]; // "Assets"

            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    // A folder made outside Unity, such as in the folder picker, is on disk before
                    // Unity knows of it. CreateFolder would then make a numbered one beside it.
                    if (Directory.Exists(next))
                        AssetDatabase.ImportAsset(next, ImportAssetOptions.ForceSynchronousImport);
                    else
                        AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }

            return current;
        }

        private static string NormalizeRoot(string folder)
        {
            string path = (folder ?? "").Replace('\\', '/').TrimEnd('/');
            return (path == "Assets" || path.StartsWith("Assets/")) ? path : "Assets/RatchetImports";
        }

        public static string SafeName(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value;

            var invalid = Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                    chars[i] = '_';
            }

            return new string(chars);
        }
    }
}
