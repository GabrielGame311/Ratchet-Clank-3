using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.SceneTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RatchetImport
{
    /// <summary>
    /// Puts the project's own player where the game starts Ratchet. The player comes from a
    /// scene (or scene template) that holds everything needed to play: the player, its
    /// cameras, the canvas and so on.
    /// </summary>
    internal static class RCPlayerStart
    {
        public const string PlayerTag = "Player";

        /// <summary>The project's own template for playable scenes, when it is easy to tell which one that is.</summary>
        public static UnityEngine.Object GuessTemplate()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:SceneTemplateAsset", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileName(path).IndexOf("ratchet", StringComparison.OrdinalIgnoreCase) >= 0)
                    return AssetDatabase.LoadAssetAtPath<SceneTemplateAsset>(path);
            }

            return null;
        }

        /// <summary>The scene behind a scene template, or the scene itself. Null for anything else.</summary>
        public static string ScenePath(UnityEngine.Object source)
        {
            var template = source as SceneTemplateAsset;
            var scene = template != null ? template.templateScene : source as SceneAsset;
            return scene == null ? null : AssetDatabase.GetAssetPath(scene);
        }

        /// <summary>
        /// Where the game starts Ratchet: his feet, and the way he faces. In world space,
        /// given the level's root object or null if the level is not in the scene.
        /// </summary>
        public static bool FindStart(RCLevelFile level, RCImportSettings settings, RCSceneOptions options, Transform root,
            out Vector3 position, out Vector3 forward)
        {
            position = Vector3.zero;
            forward = Vector3.forward;

            RCPlacement ratchet = level.ReadMobies().Find(m => m.modelId == 0);
            if (ratchet == null)
                return false;

            // Models face along X.
            position = (Vector3) ratchet.matrix.GetColumn(3) * settings.importScale;
            forward = ratchet.matrix.MultiplyVector(Vector3.right);

            if (root != null)
            {
                position = root.TransformPoint(position);
                forward = root.TransformDirection(forward);
            }
            else if (options.matchCutscenes)
            {
                position = new Vector3(-position.x, position.y, -position.z);
                forward = new Vector3(-forward.x, forward.y, -forward.z);
            }

            return true;
        }

        /// <summary>
        /// Moves the player in the active scene to the start. When there is none, everything in
        /// the template scene is brought in first. Returns null, with a warning, if that is not possible.
        /// </summary>
        public static GameObject Place(string templateScene, Vector3 position, Vector3 forward, List<string> warnings)
        {
            Scene scene = SceneManager.GetActiveScene();
            GameObject player = FindPlayer(scene);

            if (player == null)
            {
                if (string.IsNullOrEmpty(templateScene))
                {
                    warnings.Add("No player was placed: pick the scene or template that has your player in it.");
                    return null;
                }

                if (!BringIn(templateScene, scene, warnings))
                    return null;

                player = FindPlayer(scene);
                if (player == null)
                {
                    warnings.Add("Nothing in " + templateScene + " has the tag " + PlayerTag + ", so its objects were added but not moved.");
                    return null;
                }
            }

            // Cameras and helpers sit next to the player below one object, so that is what moves.
            Transform top = player.transform.root;
            Undo.RecordObject(top, "Place player");

            forward.y = 0f;
            Vector3 facing = player.transform.forward;
            facing.y = 0f;
            if (forward.sqrMagnitude > 1e-6f && facing.sqrMagnitude > 1e-6f)
                top.rotation = Quaternion.LookRotation(forward) * Quaternion.Inverse(Quaternion.LookRotation(facing)) * top.rotation;

            top.position += position - Feet(player);
            PrefabUtility.RecordPrefabInstancePropertyModifications(top);
            EditorSceneManager.MarkSceneDirty(scene);
            return player;
        }

        private static Vector3 Feet(GameObject player)
        {
            var body = player.GetComponent<CharacterController>();
            if (body == null)
                return player.transform.position;

            Vector3 bottom = body.center + Vector3.down * Mathf.Max(body.height * 0.5f, body.radius);
            return player.transform.TransformPoint(bottom);
        }

        /// <summary>The object tagged Player. One that can walk wins over others with the tag.</summary>
        private static GameObject FindPlayer(Scene scene)
        {
            GameObject found = null;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.CompareTag(PlayerTag))
                        continue;
                    if (t.GetComponent<CharacterController>() != null)
                        return t.gameObject;
                    if (found == null)
                        found = t.gameObject;
                }
            }

            return found;
        }

        /// <summary>
        /// Takes the objects out of an opened copy of the template scene, which is then
        /// closed without saving. Prefabs stay linked, and links between the objects hold.
        /// </summary>
        private static bool BringIn(string path, Scene target, List<string> warnings)
        {
            if (SceneManager.GetSceneByPath(path).isLoaded)
            {
                warnings.Add(path + " is open. Close it first, so the player can be taken from it.");
                return false;
            }

            bool lit = HasSun(target);
            Scene source = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

            try
            {
                foreach (GameObject root in source.GetRootGameObjects())
                {
                    SceneManager.MoveGameObjectToScene(root, target);
                    Undo.RegisterCreatedObjectUndo(root, "Add player");

                    // The level has the game's own light; two suns make everything too bright.
                    var light = root.GetComponent<Light>();
                    if (lit && light != null && light.type == LightType.Directional)
                    {
                        root.SetActive(false);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(root);
                    }
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(source, true);
                SceneManager.SetActiveScene(target);
            }

            return true;
        }

        private static bool HasSun(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Light light in root.GetComponentsInChildren<Light>())
                {
                    if (light.type == LightType.Directional && light.enabled)
                        return true;
                }
            }

            return false;
        }
    }
}
