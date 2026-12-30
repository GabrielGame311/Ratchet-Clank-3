using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace RatchetImport
{
    /// <summary>
    /// Sits on every cutscene the Moby Importer exports. While the scene plays, the real player
    /// and the HUD are hidden, he stands still, and the scene's Ratchet wears what the player wears right now:
    /// the mesh, the materials and the helmet that <see cref="AllGameData"/> has put on him.
    /// </summary>
    /// <remarks>
    /// The player's meshes are made for a skeleton with the same bones as the game's, but turned
    /// and scaled differently. How one fits the other is worked out from the two bind poses, so a
    /// new armor works without being prepared. Nothing this makes or hides is saved in the scene.
    /// </remarks>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)] // after the player has changed armor
    public sealed class RCCutscenePlayer : MonoBehaviour
    {
        [Tooltip("Ratchet in the cutscene wears the player's current mesh, materials and helmet.")]
        public bool usePlayerSkin = true;

        [Tooltip("The player is not drawn while the cutscene plays.")]
        public bool hidePlayer = true;

        [Tooltip("The player cannot be moved while the cutscene plays.")]
        public bool freezePlayer = true;

        [Tooltip("Health, bolts, weapons and the rest of the HUD are not shown while the cutscene plays in the game.")]
        public bool hideHud = true;

        [Tooltip("Parts of the HUD's canvas that stay, by name: menus, and the fade that other cutscenes use.")]
        public List<string> keepInHud = new List<string> { "fade", "Menu", "PauseMenu" };

        [Tooltip("In the game, the characters of the cutscene are only seen while it plays.")]
        public bool hideCastWhenNotPlaying = true;

        [Tooltip("The camera of the cutscene. It is on exactly while the scene plays.")]
        public GameObject sceneCamera;

        [Tooltip("Ratchet's own renderer in the cutscene, one for each time he is in it.")]
        public List<SkinnedMeshRenderer> ratchets = new List<SkinnedMeshRenderer>();

        /// <summary>Set by scripts that move everything themselves, on an object without a timeline.</summary>
        [System.NonSerialized] public bool scripted;

        private const string SkinName = "Player skin (made while running)";
        private const HideFlags Temporary = HideFlags.HideAndDontSave;

        /// <summary>The scenes that play now. The player comes back when the last one is done.</summary>
        private static readonly List<RCCutscenePlayer> Playing = new List<RCCutscenePlayer>();
        private static readonly List<Renderer> HiddenRenderers = new List<Renderer>();
        private static readonly List<Canvas> HiddenCanvases = new List<Canvas>();
        private static readonly List<HudPart> HiddenHud = new List<HudPart>();
        private static RatchetController frozen;
        private static bool couldMove;

        private PlayableDirector director;
        private AllGameData player;
        private float nextSearch;
        private bool started;
        private bool castHidden;
        private Mesh refused;
        private readonly List<Skin> skins = new List<Skin>();
        private readonly List<Material> worn = new List<Material>();
        public GameObject[] SetActiveObjects = new GameObject[0];
        private struct HudPart
        {
            public CanvasGroup group;
            public bool added;
            public float alpha;
            public bool interactable;
            public bool blocksRaycasts;
        }

        private sealed class Skin
        {
            public SkinnedMeshRenderer original;
            public SkinnedMeshRenderer[] armors;
            public SkinnedMeshRenderer renderer;
            public Transform[] bones;
            public GameObject helmet;
            public GameObject helmetSource;
            public readonly List<Material> materials = new List<Material>();
        }

        // ------------------------------------------------------------- driving

        private void OnEnable()
        {
            director = GetComponent<PlayableDirector>();
            started = false;
            nextSearch = 0f;

            if (director != null)
            {
                director.played += OnPlayed;
                director.stopped += OnStopped;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
                EditorApplication.update += EditorTick;
#endif
        }

        private void OnDisable()
        {
            if (director != null)
            {
                director.played -= OnPlayed;
                director.stopped -= OnStopped;
                
            }

#if UNITY_EDITOR
            EditorApplication.update -= EditorTick;
#endif
            started = false;
            LetGoOfPlayer();
        }

        private void OnPlayed(PlayableDirector _)
        {
            started = true;
        }

        private void OnStopped(PlayableDirector _)
        {
            started = false;
            LetGoOfPlayer();
        }

        private void LateUpdate()
        {
            if (Application.isPlaying)
                Tick();
        }

#if UNITY_EDITOR
        private double nextEditorTick;

        private void EditorTick()
        {
            if (this == null || Application.isPlaying || EditorApplication.timeSinceStartup < nextEditorTick)
                return;

            nextEditorTick = EditorApplication.timeSinceStartup + 0.1;
            if (!EditorSceneManager.IsPreviewSceneObject(this))
                Tick();
        }
#endif

        /// <summary>Whether the scene plays now. Pausing it does not end it.</summary>
        public bool IsPlaying
        {
            get
            {
                if (director == null && scripted)
                    return true;

                // In the editor the Timeline window switches the camera on while it shows the scene.
                if (!Application.isPlaying)
                    return sceneCamera != null && sceneCamera.activeInHierarchy;

                return director != null && (started || director.state == PlayState.Playing);
            }
        }

        /// <summary>Brings everything up to date with the player and the timeline.</summary>
        public void Tick()
        {
            FindPlayer();
            UpdateSkins();

            // One that starts by itself was on its way before anyone listened for it.
            if (director != null && director.state == PlayState.Playing)
                started = true;

            bool playing = IsPlaying;
            if (playing)
                HoldPlayer();
            else
                LetGoOfPlayer();

            HideCast(Application.isPlaying && hideCastWhenNotPlaying && !playing);
        }

        private void FindPlayer()
        {
            if (player != null || Time.realtimeSinceStartup < nextSearch)
                return;

            nextSearch = Time.realtimeSinceStartup + 0.5f;
            foreach (AllGameData found in FindObjectsByType<AllGameData>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (found.Player_Mesh != null && (player == null || found.isActiveAndEnabled))
                    player = found;
            }
        }

        // ---------------------------------------------------------- the player

        private void HoldPlayer()
        {
            if (player == null)
                return;

            if (!Playing.Contains(this))
            {
                Playing.Add(this);

                if (hideHud && Application.isPlaying && HiddenHud.Count == 0)
                    FindHud();

                if (hidePlayer && HiddenRenderers.Count == 0)
                {
                    player.GetComponentsInChildren(true, HiddenRenderers);
                    HiddenRenderers.RemoveAll(r => r.forceRenderingOff);

                    // Aiming marks and such. Their switch is saved with the scene, so only in the game.
                    if (Application.isPlaying)
                    {
                        player.GetComponentsInChildren(true, HiddenCanvases);
                        HiddenCanvases.RemoveAll(c => !c.enabled);
                    }
                }

                if (freezePlayer && Application.isPlaying && frozen == null && player.Player_ != null)
                {
                    frozen = player.Player_.GetComponent<RatchetController>();
                    couldMove = frozen != null && frozen.CanMove;
                }
            }

            foreach (Renderer renderer in HiddenRenderers)
            {
                if (renderer != null)
                    renderer.forceRenderingOff = true;
            }

            foreach (Canvas canvas in HiddenCanvases)
            {
                if (canvas != null)
                    canvas.enabled = false;
            }

            foreach (HudPart part in HiddenHud)
            {
                if (part.group == null)
                    continue;

                part.group.alpha = 0f;
                part.group.interactable = false;
                part.group.blocksRaycasts = false;
            }

            if (frozen != null)
                frozen.CanMove = false;
        }

        /// <summary>
        /// The HUD is the canvas with the player's health on it. Its parts are made see-through
        /// and not switched off, so that their scripts go on as before.
        /// </summary>
        private void FindHud()
        {
            var done = new List<Transform>();

            foreach (HealthBar bar in FindObjectsByType<HealthBar>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Canvas canvas = null;
                for (Transform t = bar.transform; t != null; t = t.parent)
                {
                    var found = t.GetComponent<Canvas>();
                    if (found != null)
                        canvas = found;
                }

                if (canvas == null || canvas.renderMode == RenderMode.WorldSpace || done.Contains(canvas.transform))
                    continue;

                done.Add(canvas.transform);
                HideHud(canvas.transform);
            }
        }

        private void HideHud(Transform parent)
        {
            foreach (Transform child in parent)
            {
                if (keepInHud.Contains(child.name))
                    continue;

                if (HoldsKept(child))
                {
                    HideHud(child);
                    continue;
                }

                var part = new HudPart { group = child.GetComponent<CanvasGroup>() };
                if (part.group == null)
                {
                    part.group = child.gameObject.AddComponent<CanvasGroup>();
                    part.added = true;
                }

                part.alpha = part.group.alpha;
                part.interactable = part.group.interactable;
                part.blocksRaycasts = part.group.blocksRaycasts;
                HiddenHud.Add(part);
            }
        }

        private bool HoldsKept(Transform parent)
        {
            foreach (Transform child in parent)
            {
                if (keepInHud.Contains(child.name) || HoldsKept(child))
                    return true;
            }

            return false;
        }

        private void LetGoOfPlayer()
        {
            if (!Playing.Remove(this) || Playing.Count > 0)
                return;

            foreach (Renderer renderer in HiddenRenderers)
            {
                if (renderer != null)
                    renderer.forceRenderingOff = false;
            }

            foreach (Canvas canvas in HiddenCanvases)
            {
                if (canvas != null)
                    canvas.enabled = true;
            }

            foreach (HudPart part in HiddenHud)
            {
                if (part.group == null)
                    continue;

                part.group.alpha = part.alpha;
                part.group.interactable = part.interactable;
                part.group.blocksRaycasts = part.blocksRaycasts;
                if (part.added)
                    Destroy(part.group);
            }

            if (frozen != null)
                frozen.CanMove = couldMove;

            HiddenRenderers.Clear();
            HiddenCanvases.Clear();
            HiddenHud.Clear();
            foreach(GameObject obj in SetActiveObjects)
                {
                    if(obj != null)
                        obj.SetActive(true);
                }
            frozen = null;
        }

        // ------------------------------------------------------------ the cast

        private void HideCast(bool hide)
        {
            if (hide == castHidden && !hide)
                return;

            castHidden = hide;
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
                renderer.forceRenderingOff = hide || IsReplaced(renderer);
        }

        private bool IsReplaced(Renderer renderer)
        {
            foreach (Skin skin in skins)
            {
                if (skin.renderer != null && System.Array.IndexOf(skin.armors, renderer) >= 0)
                    return true;
            }

            return false;
        }

        // ------------------------------------------------------------ the skin

        private void UpdateSkins()
        {
            SkinnedMeshRenderer source = player == null ? null : player.Player_Mesh;
            Mesh mesh = source == null ? null : source.sharedMesh;

            if (!usePlayerSkin || mesh == null || mesh == refused)
            {
                RemoveSkins();
                return;
            }

            source.GetSharedMaterials(worn);

            foreach (SkinnedMeshRenderer ratchet in ratchets)
            {
                if (ratchet == null)
                    continue;

                Skin skin = skins.Find(s => s.original == ratchet);
                if (skin == null || skin.renderer == null)
                {
                    skins.Remove(skin);
                    skin = MakeSkin(ratchet, source);
                    skins.Add(skin);
                }

                if (skin.renderer.sharedMesh != mesh)
                {
                    if (!Fit(skin, source, mesh))
                    {
                        refused = mesh;
                        Debug.LogWarning("[Moby Importer] " + mesh.name + " has another skeleton than Ratchet in " + name
                            + ", so the cutscene keeps its own armor.", this);
                        RemoveSkins();
                        return;
                    }

                    skin.renderer.sharedMesh = mesh;
                }

                if (!Same(skin.materials, worn))
                {
                    skin.materials.Clear();
                    skin.materials.AddRange(worn);
                    skin.renderer.SetSharedMaterials(skin.materials);
                }

                UpdateHelmet(skin, source);

                foreach (SkinnedMeshRenderer armor in skin.armors)
                {
                    if (armor != null)
                        armor.forceRenderingOff = true;
                }
            }
        }

        private Skin MakeSkin(SkinnedMeshRenderer ratchet, SkinnedMeshRenderer source)
        {
            // Left behind when scripts were compiled anew: the objects survive that, the lists do not.
            foreach (Transform t in ratchet.transform.root.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name == SkinName && t.IsChildOf(ratchet.transform))
                    DestroyImmediate(t.gameObject);
            }

            var skin = new Skin
            {
                original = ratchet,
                armors = ratchet.GetComponentsInChildren<SkinnedMeshRenderer>(true),
                bones = new Transform[source.bones.Length]
            };

            for (int i = 0; i < skin.bones.Length; i++)
            {
                skin.bones[i] = Make(ratchet.bones[Match(source.bones, i, ratchet.bones.Length)]).transform;
            }

            skin.renderer = Make(ratchet.transform).AddComponent<SkinnedMeshRenderer>();
            skin.renderer.gameObject.layer = ratchet.gameObject.layer;
            skin.renderer.bones = skin.bones;
            skin.renderer.rootBone = skin.bones[0];
            skin.renderer.updateWhenOffscreen = true;
            skin.renderer.shadowCastingMode = source.shadowCastingMode;
            skin.renderer.receiveShadows = source.receiveShadows;
            return skin;
        }

        private static GameObject Make(Transform parent)
        {
            var go = new GameObject(SkinName) { hideFlags = Temporary };
            go.transform.SetParent(parent, false);
            return go;
        }

        private void RemoveSkins()
        {
            foreach (Skin skin in skins)
            {
                if (skin.renderer != null)
                    DestroyImmediate(skin.renderer.gameObject);

                foreach (Transform bone in skin.bones)
                {
                    if (bone != null)
                        DestroyImmediate(bone.gameObject);
                }

                foreach (SkinnedMeshRenderer armor in skin.armors)
                {
                    if (armor != null)
                        armor.forceRenderingOff = castHidden;
                }
            }

            skins.Clear();
        }

        /// <summary>The bone with the same number in its name ("Skel12" and "Bone_12"), or the same place in the list.</summary>
        private static int Match(Transform[] bones, int index, int count)
        {
            string name = bones[index] == null ? "" : bones[index].name;
            int start = name.Length;
            while (start > 0 && char.IsDigit(name[start - 1]))
                start--;

            int number;
            if (int.TryParse(name.Substring(start), out number) && number < count)
                return number;

            return Mathf.Min(index, count - 1);
        }

        /// <summary>
        /// Puts the stand-in bones where the mesh expects its own. False if the mesh turns out to
        /// be made for a skeleton of another shape.
        /// </summary>
        private static bool Fit(Skin skin, SkinnedMeshRenderer source, Mesh mesh)
        {
            Matrix4x4[] from = mesh.bindposes;
            Matrix4x4[] to = skin.original.sharedMesh.bindposes;
            Transform[] names = source.bones;
            int count = Mathf.Min(from.Length, names.Length);
            if (count < 4)
                return false;

            var target = new int[count];
            var a = new Vector3[count];
            var b = new Vector3[count];
            float size = 0f;

            for (int i = 0; i < count; i++)
            {
                target[i] = Match(names, i, to.Length);
                a[i] = from[i].inverse.GetColumn(3);
                b[i] = to[target[i]].inverse.GetColumn(3);
                size = Mathf.Max(size, (b[i] - b[0]).magnitude);
            }

            // Bones that no part of the mesh hangs on can be anywhere, so those that disagree
            // with the rest are left out and the fit is made again.
            var used = new bool[count];
            for (int i = 0; i < count; i++)
                used[i] = true;

            Matrix4x4 fit = Matrix4x4.identity;
            float close = size * 0.01f;
            int agree = 0;

            for (int round = 0; round < 8; round++)
            {
                fit = Solve(a, b, used);

                var errors = new float[count];
                for (int i = 0; i < count; i++)
                    errors[i] = (fit.MultiplyPoint3x4(a[i]) - b[i]).magnitude;

                var sorted = (float[]) errors.Clone();
                System.Array.Sort(sorted);
                float limit = Mathf.Max(sorted[count / 2] * 3f, size * 0.0005f);

                agree = 0;
                bool changed = false;
                for (int i = 0; i < count; i++)
                {
                    bool keep = errors[i] <= limit;
                    changed |= keep != used[i];
                    used[i] = keep;
                    if (errors[i] <= close)
                        agree++;
                }

                if (!changed)
                    break;
            }

            // Written this way round so that a fit that is not a number fails too.
            if (!(agree >= count * 0.8f))
                return false;

            for (int i = 0; i < skin.bones.Length && i < count; i++)
                Place(skin.bones[i], to[target[i]] * fit * from[i].inverse);
            return true;
        }

        /// <summary>The matrix that best takes the points a to the points b.</summary>
        private static Matrix4x4 Solve(Vector3[] a, Vector3[] b, bool[] used)
        {
            // Around the middle and at about size 1, or small models lose too many digits.
            Vector3 middle = Vector3.zero;
            int n = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (!used[i])
                    continue;
                middle += a[i];
                n++;
            }

            middle /= Mathf.Max(1, n);
            float reach = 1e-6f;
            for (int i = 0; i < a.Length; i++)
            {
                if (used[i])
                    reach = Mathf.Max(reach, (a[i] - middle).magnitude);
            }

            Matrix4x4 square = Matrix4x4.zero;
            Matrix4x4 cross = Matrix4x4.zero;

            for (int i = 0; i < a.Length; i++)
            {
                if (!used[i])
                    continue;

                Vector4 p = (a[i] - middle) / reach;
                p.w = 1f;

                for (int column = 0; column < 4; column++)
                {
                    for (int row = 0; row < 4; row++)
                        square[row, column] += p[row] * p[column];
                    for (int row = 0; row < 3; row++)
                        cross[row, column] += b[i][row] * p[column];
                }
            }

            Matrix4x4 result = cross * square.inverse;
            result.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
            return result * Matrix4x4.Scale(Vector3.one / reach) * Matrix4x4.Translate(-middle);
        }

        private static void Place(Transform t, Matrix4x4 m)
        {
            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            var scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            if (m.determinant < 0f)
                scale.x = -scale.x;

            t.localPosition = m.GetColumn(3);
            t.localRotation = Quaternion.LookRotation(z / scale.z, y / scale.y);
            t.localScale = scale;
        }

        /// <summary>The helmet is an object of its own on the player's head, which some armors switch off.</summary>
        private void UpdateHelmet(Skin skin, SkinnedMeshRenderer source)
        {
            GameObject helmet = player.Helmet;

            if (skin.helmetSource != helmet)
            {
                if (skin.helmet != null)
                    DestroyImmediate(skin.helmet);
                skin.helmet = null;
                skin.helmetSource = helmet;

                int bone = -1;
                Transform[] bones = source.bones;
                for (Transform t = helmet == null ? null : helmet.transform.parent; t != null && bone < 0; t = t.parent)
                    bone = System.Array.IndexOf(bones, t);

                if (bone >= 0)
                {
                    skin.helmet = Make(skin.bones[bone]);
                    foreach (MeshRenderer part in helmet.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var filter = part.GetComponent<MeshFilter>();
                        if (filter == null || !part.enabled || !IsOnUnder(part.transform, helmet.transform))
                            continue;

                        GameObject copy = Make(skin.helmet.transform);
                        copy.layer = skin.renderer.gameObject.layer;
                        copy.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                        copy.AddComponent<MeshRenderer>().sharedMaterials = part.sharedMaterials;
                        Place(copy.transform, bones[bone].worldToLocalMatrix * part.transform.localToWorldMatrix);
                    }
                }
            }

            if (skin.helmet != null && skin.helmet.activeSelf != helmet.activeSelf)
                skin.helmet.SetActive(helmet.activeSelf);
        }

        private static bool IsOnUnder(Transform t, Transform top)
        {
            for (; t != null && t != top; t = t.parent)
            {
                if (!t.gameObject.activeSelf)
                    return false;
            }

            return true;
        }

        private static bool Same(List<Material> a, List<Material> b)
        {
            if (a.Count != b.Count)
                return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }
    }
}
