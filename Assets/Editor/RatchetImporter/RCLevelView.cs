using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RatchetImport
{
    /// <summary>What to draw of the map.</summary>
    internal sealed class RCViewOptions
    {
        public bool terrain = true;
        public bool ties = true;
        public bool shrubs = true;
        public bool mobies = true;
        public bool sky = true;
        public bool fog;
        public bool splines;
    }

    /// <summary>Something on the map that can be clicked and exported on its own.</summary>
    internal sealed class RCMapItem
    {
        public RCModelKind kind;
        public RCPlacement placement;

        /// <summary>The drawn object. Null for a path.</summary>
        public Renderer renderer;
        public Mesh mesh;

        /// <summary>Null for an object.</summary>
        public RCSpline spline;

        /// <summary>Only for a dropship. Its spline is then the way it comes.</summary>
        public RCShipStop ship;

        public string title;
        public string detail;

        /// <summary>Counts up for each one that is ticked, so that they can be taken in that order.</summary>
        public int tickedAs;
        private static int ticks;
        private bool isTicked;

        public bool ticked
        {
            get { return isTicked; }
            set
            {
                if (value && !isTicked)
                    tickedAs = ++ticks;
                isTicked = value;
            }
        }
    }

    /// <summary>
    /// A whole map drawn in the window, without writing anything to the project, and a
    /// cutscene playing in it. Built from the same meshes, placements and poses that the
    /// importer writes.
    /// </summary>
    internal sealed class RCLevelView : IDisposable
    {
        private readonly PreviewRenderUtility utility = new PreviewRenderUtility();
        private readonly RCPreviewCache cache;
        private readonly RCImportSettings settings;
        private readonly Stream vram;
        private readonly RCEngineFile engine;
        private readonly RCLevelFile level;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private readonly List<string> warnings = new List<string>();

        private readonly GameObject root;
        private readonly Transform terrain, ties, shrubs, mobies;
        private readonly GameObject sky;

        /// <summary>Tie and moby objects by their id, so a scene can hide the ones it moves.</summary>
        private readonly Dictionary<(RCModelKind, int), GameObject> placed = new Dictionary<(RCModelKind, int), GameObject>();

        /// <summary>Everything that can be clicked: mobies, ties and shrubs, then paths and rails.</summary>
        public readonly List<RCMapItem> objects = new List<RCMapItem>();
        public readonly List<RCMapItem> splines = new List<RCMapItem>();
        private readonly List<RCSpline> paths = new List<RCSpline>();

        /// <summary>The Rangers' dropships, each with a path, camera and trigger of its own.</summary>
        public readonly List<RCMapItem> ships = new List<RCMapItem>();
        private GameObject shipModel;

        private readonly Dictionary<Mesh, (Vector3[] vertices, int[] triangles)> shapes = new Dictionary<Mesh, (Vector3[], int[])>();
        private GameObject splineLines;
        private GameObject outline;
        private Mesh outlineMesh;
        private RCMapItem chosen;

        public Vector3 position;
        public float yaw;
        public float pitch;
        public readonly RCViewOptions options = new RCViewOptions();
        public bool Cancelled { get; private set; }

        // The scene that is playing
        private GameObject stage;
        private GameObject stageSky;
        private readonly List<UnityEngine.Object> stageOwned = new List<UnityEngine.Object>();
        private readonly List<GameObject> hidden = new List<GameObject>();
        private readonly List<(RCCutsceneActor actor, RCPosedModel model, RCAnimation poses)> cast =
            new List<(RCCutsceneActor, RCPosedModel, RCAnimation)>();
        private readonly List<Transform> movers = new List<Transform>();
        private RCCutscene scene;
        private float sceneTime;

        /// <summary>Look through the scene's own camera instead of flying around.</summary>
        public bool followScene = true;

        public RCLevelView(RCEngineFile engine, Stream vram, RCImportSettings settings, RCPreviewCache cache)
        {
            this.engine = engine;
            this.vram = settings.importTextures ? vram : null;
            this.settings = settings;
            this.cache = cache;
            level = new RCLevelFile(engine);

            root = Make("Map", null);
            terrain = Make("Terrain", root.transform).transform;
            ties = Make("Ties", root.transform).transform;
            shrubs = Make("Shrubs", root.transform).transform;
            mobies = Make("Mobies", root.transform).transform;

            try
            {
                List<RCPlacement> mobyPlacements = level.ReadMobies();
                Bounds bounds = BuildTerrain();
                Place(ties, RCModelKind.Tie, level.ReadTies(), 0.2f, 0.45f);
                Place(shrubs, RCModelKind.Shrub, level.ReadShrubs(), 0.45f, 0.55f);
                Place(mobies, RCModelKind.Moby, mobyPlacements, 0.55f, 1f);
                sky = BuildSky(engine, level, root.transform, owned);
                BuildSplines();
                BuildShips();
                objects.Sort(CompareItems);

                StartWhereRatchetDoes(mobyPlacements, bounds);
                SetUpLight();
                utility.AddSingleGO(root);
            }
            catch (Exception)
            {
                Dispose();
                throw;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ------------------------------------------------------------ building

        private static GameObject Make(string name, Transform parent)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            if (parent != null)
                go.transform.SetParent(parent, false);
            return go;
        }

        private static T Keep<T>(T asset, List<UnityEngine.Object> list) where T : UnityEngine.Object
        {
            asset.hideFlags = HideFlags.HideAndDontSave;
            list.Add(asset);
            return asset;
        }

        private static GameObject Draw(string name, Transform parent, Mesh mesh, Material[] materials)
        {
            GameObject go = Make(name, parent);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        private Material[] Materials(RCEngineFile file, List<RCMaterialSlot> slots)
        {
            var result = new Material[slots.Count];
            for (int i = 0; i < slots.Count; i++)
                result[i] = RCMobyPreview.GetSharedMaterial(file, slots[i], vram, settings.importTextures,
                    settings.cutoutTransparency, cache, warnings);
            return result;
        }

        /// <summary>Shows how far the building has got. False once the user has had enough.</summary>
        private bool Progress(string what, float amount)
        {
            if (!Cancelled && EditorUtility.DisplayCancelableProgressBar("Opening " + engine.assetFolder, what, amount))
                Cancelled = true;
            return !Cancelled;
        }

        private Bounds BuildTerrain()
        {
            var bounds = new Bounds();
            bool any = false;

            foreach (var chunk in level.Chunks())
            {
                if (!Progress("Terrain", 0.05f))
                    break;

                foreach (var tile in level.ReadTerrain(chunk.data, chunk.terrain, 1f, 64f))
                {
                    if (tile.Value.triangles.Count == 0)
                        continue;

                    var slots = new List<RCMaterialSlot>();
                    foreach (int texture in tile.Value.triangles.Keys)
                        slots.Add(new RCMaterialSlot(texture, true));

                    Mesh mesh = Keep(tile.Value.ToMesh(tile.Key), owned);
                    Draw(tile.Key, terrain, mesh, Materials(engine, slots));

                    if (any)
                        bounds.Encapsulate(mesh.bounds);
                    else
                        bounds = mesh.bounds;
                    any = true;
                }
            }

            return bounds;
        }

        private void Place(Transform group, RCModelKind kind, List<RCPlacement> placements, float from, float to)
        {
            var entries = new Dictionary<short, RCMobyEntry>();
            foreach (RCMobyEntry entry in engine.GetEntries(kind))
            {
                if (entry.HasModel && !entries.ContainsKey(entry.modelId))
                    entries[entry.modelId] = entry;
            }

            var built = new Dictionary<short, (Mesh mesh, Material[] materials)>();

            for (int i = 0; i < placements.Count; i++)
            {
                RCPlacement placement = placements[i];
                RCMobyEntry entry;
                if (!entries.TryGetValue(placement.modelId, out entry))
                    continue;

                (Mesh mesh, Material[] materials) look;
                if (!built.TryGetValue(placement.modelId, out look))
                {
                    if (!Progress(entry.KnownName ?? entry.BaseName, Mathf.Lerp(from, to, (float) i / placements.Count)))
                        return;

                    look = Build(entry);
                    built[placement.modelId] = look;
                }

                if (look.mesh == null)
                    continue;

                GameObject go = Draw(entry.BaseName, group, look.mesh, look.materials);
                placed[(kind, placement.id)] = go;
                AddItem(entry, kind, placement, go);
                RCTransforms.Place(go.transform, placement.matrix, 1f, name => Make(name, null).transform);
            }
        }

        private void AddItem(RCMobyEntry entry, RCModelKind kind, RCPlacement placement, GameObject go)
        {
            Vector3 at = placement.matrix.GetColumn(3);
            objects.Add(new RCMapItem
            {
                kind = kind,
                placement = placement,
                renderer = go.GetComponent<Renderer>(),
                mesh = go.GetComponent<MeshFilter>().sharedMesh,
                title = entry.KnownName ?? entry.BaseName,
                detail = string.Format("{0} 0x{1:X4}   ·   no. {2}   ·   {3:0}, {4:0}, {5:0}", kind, (ushort) placement.modelId,
                    placement.id, at.x, at.y, at.z)
            });
        }

        private static int CompareItems(RCMapItem a, RCMapItem b)
        {
            int order = (a.kind == RCModelKind.Moby ? 0 : a.kind == RCModelKind.Tie ? 1 : 2)
                - (b.kind == RCModelKind.Moby ? 0 : b.kind == RCModelKind.Tie ? 1 : 2);
            if (order == 0)
                order = string.Compare(a.title, b.title, StringComparison.OrdinalIgnoreCase);
            return order != 0 ? order : a.placement.id.CompareTo(b.placement.id);
        }

        // ------------------------------------------------------------- paths

        private static readonly Color SplineColor = new Color(1f, 0.85f, 0.15f);
        private static readonly Color RailColor = new Color(0.2f, 0.95f, 1f);
        private static readonly Color ChosenColor = new Color(1f, 0.45f, 0.05f);

        private Material LineMaterial(CompareFunction depth, float alpha)
        {
            Material material = Keep(new Material(Shader.Find("Hidden/Internal-Colored")), owned);
            material.SetColor("_Color", new Color(1f, 1f, 1f, alpha));
            material.SetInt("_SrcBlend", (int) BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int) BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", (int) depth);
            material.SetInt("_Cull", (int) CullMode.Off);
            material.renderQueue = 3500;
            return material;
        }

        private void BuildSplines()
        {
            var points = new List<Vector3>();
            var colors = new List<Color>();

            foreach (RCSpline spline in level.ReadSplines())
            {
                paths.Add(spline);
                AddLines(spline, points, 0.15f);
                while (colors.Count < points.Count)
                    colors.Add(spline.rail ? RailColor : SplineColor);
            }

            // Clear where they can be seen, and faint behind walls and under the ground.
            splineLines = Draw("Splines", root.transform, Lines(points, colors, Keep(new Mesh(), owned)),
                new[] { LineMaterial(CompareFunction.LessEqual, 1f), LineMaterial(CompareFunction.Greater, 0.22f) });

            outlineMesh = Keep(new Mesh(), owned);
            outline = Draw("Outline", root.transform, outlineMesh, new[] { LineMaterial(CompareFunction.Always, 1f) });
        }

        /// <summary>Lists the paths, with those that follow on each other as one or each on its own.</summary>
        public void ListSplines(bool joined)
        {
            splines.Clear();
            var inChain = new Dictionary<RCSpline, List<RCSpline>>();
            if (joined)
            {
                foreach (List<RCSpline> chain in RCSpline.FindChains(paths))
                    chain.ForEach(part => inChain[part] = chain);
            }

            foreach (RCSpline path in paths)
            {
                List<RCSpline> chain;
                if (!inChain.TryGetValue(path, out chain))
                    splines.Add(Item(path));
                else if (chain[0] == path)
                    splines.Add(Item(RCSpline.Join(chain)));
            }

            if (chosen != null && chosen.spline != null && chosen.ship == null)
                Chosen = null;
        }

        public static RCMapItem Item(RCSpline spline)
        {
            string title = (spline.rail ? "Grind rail " : "Spline ") + spline.id;
            if (spline.parts != null)
                title = "Spline " + string.Join(" + ", spline.parts.ConvertAll(p => (p.rail ? "rail " : "") + p.id));

            return new RCMapItem
            {
                spline = spline,
                title = title,
                detail = string.Format("{0} points   ·   {1:0} m{2}", spline.points.Count, spline.Length,
                    spline.parts != null ? "   ·   joined" : spline.closed ? "   ·   closed" : "")
            };
        }

        private void BuildShips()
        {
            foreach (RCShipStop ship in RCShips.Find(engine, level))
            {
                var route = new RCSpline { id = ship.number };
                route.points.AddRange(ship.route);
                ships.Add(new RCMapItem { ship = ship, spline = route, title = ship.Name, detail = ship.Detail });
            }

            GameObject prefab = ships.Count == 0 ? null : RCShips.ShipPrefab();
            if (prefab == null)
                return;

            shipModel = UnityEngine.Object.Instantiate(prefab, root.transform);
            foreach (Transform part in shipModel.GetComponentsInChildren<Transform>(true))
                part.gameObject.hideFlags = HideFlags.HideAndDontSave;
            shipModel.transform.localScale = Vector3.one * RCShips.ShipScale;
            shipModel.SetActive(false);
        }

        /// <summary>The path from point to point, with a small cross at each.</summary>
        private static void AddLines(RCSpline spline, List<Vector3> into, float cross)
        {
            for (int i = 0; i < spline.points.Count; i++)
            {
                Vector3 point = spline.points[i];
                foreach (Vector3 arm in new[] { Vector3.right, Vector3.up, Vector3.forward })
                {
                    into.Add(point - arm * cross);
                    into.Add(point + arm * cross);
                }

                if (i + 1 < spline.points.Count || spline.closed)
                {
                    into.Add(point);
                    into.Add(spline.points[(i + 1) % spline.points.Count]);
                }
            }
        }

        private static Mesh Lines(List<Vector3> points, List<Color> colors, Mesh mesh)
        {
            var indices = new int[points.Count];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = i;

            mesh.Clear();
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.subMeshCount = 2;
            mesh.SetIndices(indices, MeshTopology.Lines, 0);
            mesh.SetIndices(indices, MeshTopology.Lines, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---------------------------------------------------------- choosing

        /// <summary>The object or path with an outline around it, or null.</summary>
        public RCMapItem Chosen
        {
            get { return chosen; }
            set
            {
                chosen = value;
                var points = new List<Vector3>();

                if (chosen != null && chosen.spline != null)
                {
                    AddLines(chosen.spline, points, 0.3f);
                }
                else if (chosen != null)
                {
                    // The edges of the box around it, turned the way it is.
                    Bounds box = chosen.mesh.bounds;
                    Matrix4x4 matrix = chosen.renderer.transform.localToWorldMatrix;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        for (int axis = 0; axis < 3; axis++)
                        {
                            if ((corner & (1 << axis)) != 0)
                                continue;
                            points.Add(matrix.MultiplyPoint3x4(Corner(box, corner)));
                            points.Add(matrix.MultiplyPoint3x4(Corner(box, corner | (1 << axis))));
                        }
                    }
                }

                var colors = new List<Color>();
                foreach (Vector3 point in points)
                    colors.Add(ChosenColor);
                Lines(points, colors, outlineMesh);
            }
        }

        private static Vector3 Corner(Bounds box, int corner)
        {
            return box.center + Vector3.Scale(box.extents,
                new Vector3((corner & 1) != 0 ? 1f : -1f, (corner & 2) != 0 ? 1f : -1f, (corner & 4) != 0 ? 1f : -1f));
        }

        /// <summary>Flies to where the whole of it can be seen, looking the same way as before.</summary>
        public void Focus(RCMapItem item)
        {
            if (item.ship != null)
            {
                // From where the game's camera stands, or from the side where there is none.
                RCShipStop ship = item.ship;
                Vector3 middle = ship.position + Vector3.up * 3f;
                TakeOverCamera();
                position = ship.camera ?? ship.position + ship.forward * 34f + Vector3.Cross(Vector3.up, ship.forward) * 20f + Vector3.up * 8f;
                Vector3 angles = Quaternion.LookRotation(middle - position).eulerAngles;
                yaw = angles.y;
                pitch = Mathf.DeltaAngle(0f, angles.x);
                return;
            }

            Bounds bounds;
            if (item.spline != null)
            {
                bounds = new Bounds(item.spline.points[0], Vector3.zero);
                foreach (Vector3 point in item.spline.points)
                    bounds.Encapsulate(point);
            }
            else
            {
                bounds = item.renderer.bounds;
            }

            TakeOverCamera();
            SetVisible();
            float distance = Mathf.Max(3f, bounds.extents.magnitude * 2.2f);
            float startYaw = yaw, startPitch = Mathf.Clamp(pitch, 15f, 40f);

            // From the first side where nothing stands in between, turning as little as possible.
            foreach (float tilt in new[] { startPitch, 50f, 75f, 0f })
            {
                foreach (float turn in new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f })
                {
                    yaw = startYaw + turn;
                    pitch = tilt;
                    position = bounds.center - Rotation * Vector3.forward * distance;
                    if (InPlainSight(item, bounds.center))
                        return;
                }
            }

            yaw = startYaw;
            pitch = startPitch;
            position = bounds.center - Rotation * Vector3.forward * distance;
        }

        /// <summary>Whether nothing else is between the camera and this point, seen from either end.</summary>
        private bool InPlainSight(RCMapItem item, Vector3 point)
        {
            var ray = new Ray(position, point - position);
            float nearest = Vector3.Distance(position, point);

            foreach (MeshFilter tile in terrain.GetComponentsInChildren<MeshFilter>())
            {
                if (Hit(ray, tile.transform, tile.sharedMesh, tile.GetComponent<Renderer>(), ref nearest, true))
                    return false;
            }

            // Up to its own surface, which may well have something standing inside it.
            if (item.renderer != null)
                Hit(ray, item.renderer.transform, item.mesh, item.renderer, ref nearest, true);

            foreach (RCMapItem other in objects)
            {
                if (other != item && Hit(ray, other.renderer.transform, other.mesh, other.renderer, ref nearest, true))
                    return false;
            }

            return true;
        }

        private void CameraPose(out Vector3 at, out Quaternion rotation, out float height)
        {
            RCCameraFrame frame = FollowingScene ? SceneCamera() : default(RCCameraFrame);
            at = FollowingScene ? frame.position : position;
            rotation = FollowingScene ? frame.rotation : Rotation;
            height = Mathf.Tan((FollowingScene ? frame.fieldOfView : 60f) * 0.5f * Mathf.Deg2Rad);
        }

        /// <summary>What is at this place in the picture, or null. <paramref name="area"/> is what was given to Draw.</summary>
        public RCMapItem Pick(Rect area, Vector2 mouse)
        {
            Rect frame = Frame(area);
            if (!frame.Contains(mouse) || (scene != null && scene.source.IsGlobal))
                return null;

            SetVisible();

            Vector3 from;
            Quaternion rotation;
            float height;
            CameraPose(out from, out rotation, out height);

            var ray = new Ray(from, rotation * new Vector3(
                ((mouse.x - frame.x) / frame.width * 2f - 1f) * height * frame.width / frame.height,
                (1f - (mouse.y - frame.y) / frame.height * 2f) * height, 1f));

            // The ground hides what is behind it, but is not something to choose.
            float nearest = float.MaxValue;
            foreach (MeshFilter tile in terrain.GetComponentsInChildren<MeshFilter>())
                Hit(ray, tile.transform, tile.sharedMesh, tile.GetComponent<Renderer>(), ref nearest);

            RCMapItem hit = null;
            foreach (RCMapItem item in objects)
            {
                if (item.renderer.gameObject.activeInHierarchy && Hit(ray, item.renderer.transform, item.mesh, item.renderer, ref nearest))
                    hit = item;
            }

            if (!options.splines)
                return hit;

            // Lines are thin, so near is enough. One in plain sight goes before what is behind it.
            RCMapItem seen = null, behind = null;
            float seenAt = 8f, behindAt = 8f;
            float reach = nearest == float.MaxValue ? nearest : nearest + 0.5f;
            Quaternion back = Quaternion.Inverse(rotation);

            foreach (RCMapItem item in splines)
            {
                List<Vector3> points = item.spline.points;
                for (int i = 0; i < points.Count; i++)
                {
                    if (i + 1 == points.Count && !item.spline.closed && points.Count > 1)
                        break;

                    Vector3 a = back * (points[i] - from);
                    Vector3 b = back * (points[(i + 1) % points.Count] - from);
                    float depth;
                    float distance = Distance(frame, height, mouse, a, b, out depth);

                    if (depth <= reach && distance < seenAt)
                    {
                        seenAt = distance;
                        seen = item;
                    }
                    else if (distance < behindAt)
                    {
                        behindAt = distance;
                        behind = item;
                    }
                }
            }

            return seen ?? hit ?? behind;
        }

        /// <summary>How far from the mouse a line passes, in pixels, and how far away it is there.</summary>
        private static float Distance(Rect frame, float height, Vector2 mouse, Vector3 a, Vector3 b, out float depth)
        {
            const float Near = 0.1f;
            depth = float.MaxValue;
            if (a.z < Near && b.z < Near)
                return float.MaxValue;
            if (a.z < Near)
                a = Vector3.Lerp(b, a, (b.z - Near) / (b.z - a.z));
            else if (b.z < Near)
                b = Vector3.Lerp(a, b, (a.z - Near) / (a.z - b.z));

            Vector2 pa = OnScreen(frame, height, a), pb = OnScreen(frame, height, b);
            Vector2 along = pb - pa;
            float t = along.sqrMagnitude < 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(mouse - pa, along) / along.sqrMagnitude);

            // Halfway on the screen is not halfway along the line.
            depth = 1f / Mathf.Lerp(1f / a.z, 1f / b.z, t);
            Vector3 point = Vector3.Lerp(a, b, Mathf.Approximately(a.z, b.z) ? t : (depth - a.z) / (b.z - a.z));
            depth = point.magnitude;
            return Vector2.Distance(mouse, pa + along * t);
        }

        private static Vector2 OnScreen(Rect frame, float height, Vector3 point)
        {
            float half = frame.height * 0.5f / height;
            return new Vector2(frame.center.x + point.x / point.z * half, frame.center.y - point.y / point.z * half);
        }

        /// <summary>
        /// Whether a ray meets a mesh before <paramref name="nearest"/>, which then becomes that
        /// distance. The backs of surfaces are not drawn, so they only count with <paramref name="backs"/>.
        /// </summary>
        private bool Hit(Ray ray, Transform transform, Mesh mesh, Renderer renderer, ref float nearest, bool backs = false)
        {
            float distance;
            Bounds bounds = renderer.bounds;
            if (!renderer.gameObject.activeInHierarchy || !bounds.IntersectRay(ray, out distance) || distance > nearest)
                return false;

            (Vector3[] vertices, int[] triangles) shape;
            if (!shapes.TryGetValue(mesh, out shape))
                shapes[mesh] = shape = (mesh.vertices, mesh.triangles);

            // Not made a unit long again, so that distances mean the same as outside.
            Matrix4x4 inside = transform.worldToLocalMatrix;
            Vector3 origin = inside.MultiplyPoint3x4(ray.origin);
            Vector3 direction = inside.MultiplyVector(ray.direction);
            bool any = false;

            // A mirrored object has its fronts the other way round.
            float front = inside.determinant < 0f ? -1f : 1f;

            for (int i = 0; i < shape.triangles.Length; i += 3)
            {
                Vector3 a = shape.vertices[shape.triangles[i]];
                Vector3 ab = shape.vertices[shape.triangles[i + 1]] - a;
                Vector3 ac = shape.vertices[shape.triangles[i + 2]] - a;

                Vector3 p = Vector3.Cross(direction, ac);
                float size = Vector3.Dot(ab, p);
                if ((size > -1e-12f && size < 1e-12f) || (!backs && size * front < 0f))
                    continue;

                Vector3 s = origin - a;
                float u = Vector3.Dot(s, p) / size;
                if (u < 0f || u > 1f)
                    continue;

                Vector3 q = Vector3.Cross(s, ab);
                float v = Vector3.Dot(direction, q) / size;
                if (v < 0f || u + v > 1f)
                    continue;

                float t = Vector3.Dot(ac, q) / size;
                if (t <= 0.05f || t >= nearest)
                    continue;

                nearest = t;
                any = true;
            }

            return any;
        }

        private (Mesh, Material[]) Build(RCMobyEntry entry)
        {
            try
            {
                RCMobyModel model = engine.ReadMoby(entry);
                if (model.indices.Length == 0 && model.metalIndices.Length == 0)
                    return (null, null);

                var slots = new List<RCMaterialSlot>();
                Mesh mesh = Keep(RCMobyFactory.BuildMesh(model, model.size, settings.importChrome, slots, warnings), owned);
                Material[] materials = Materials(entry.source, slots);

                // Standing in its first move rather than with its arms out.
                RCAnimation idle = model.HasSkeleton ? model.animations.Find(a => a.frames.Count > 0) : null;
                if (idle != null)
                {
                    using (var posed = new RCPosedModel(model, mesh, materials, null))
                    {
                        posed.Pose(idle.frames[0], idle.frames[0], 0f);
                        mesh = Keep(posed.TakeMesh(), owned);
                    }
                }

                return (mesh, materials);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Moby Importer] " + entry.BaseName + " is not shown: " + e.Message);
                return (null, null);
            }
        }

        private GameObject BuildSky(RCEngineFile file, RCLevelFile source, Transform parent, List<UnityEngine.Object> list)
        {
            var textureIds = new List<int>();
            RCMeshData data = source.ReadSky(textureIds);
            Shader shader = Shader.Find(RCSceneBuilder.SkyShaderName);
            if (data == null || shader == null)
                return null;

            var materials = new Material[textureIds.Count];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = Keep(new Material(shader), list);
                materials[i].renderQueue = 1000 + i;

                bool alpha;
                Texture2D texture = textureIds[i] > 0 && settings.importTextures
                    ? RCMobyFactory.DecodeTexture(file, textureIds[i], vram, out alpha, warnings) : null;
                if (texture == null)
                    continue;

                materials[i].SetTexture("_MainTex", Keep(texture, list));
                materials[i].SetFloat("_Textured", 1f);
            }

            Mesh mesh = Keep(data.ToMesh("Sky"), list);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            return Draw("Sky", parent, mesh, materials);
        }

        private void StartWhereRatchetDoes(List<RCPlacement> placements, Bounds bounds)
        {
            RCPlacement ratchet = placements.Find(p => p.modelId == 0);

            if (ratchet == null)
            {
                position = bounds.center + new Vector3(0f, bounds.extents.y + 40f, -bounds.extents.z * 0.5f);
                pitch = 35f;
                return;
            }

            // Looking over his shoulder. Models face along X.
            Vector3 forward = ratchet.matrix.MultiplyVector(Vector3.right).normalized;
            yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            pitch = 12f;
            position = (Vector3) ratchet.matrix.GetColumn(3) + Vector3.up * 3.5f - forward * 7f;
        }

        private void SetUpLight()
        {
            Color ambient = level.meanTerrainColor * 1.5f;
            ambient.a = 1f;
            utility.ambientColor = ambient;

            List<RCLight> lights = level.ReadLights();
            for (int i = 0; i < utility.lights.Length; i++)
            {
                Light light = utility.lights[i];
                light.enabled = i < lights.Count;
                if (!light.enabled)
                    continue;

                light.type = LightType.Directional;
                light.color = lights[i].color;
                light.intensity = 1.5f;
                light.transform.rotation = Quaternion.LookRotation(lights[i].direction);
            }
        }

        // ----------------------------------------------------------- the scene

        public RCCutscene Scene
        {
            get { return scene; }
        }

        /// <summary>
        /// Puts a scene on stage, or clears it with null. <paramref name="armor"/> is what
        /// Ratchet wears. Returns the names of actors no model was found for.
        /// </summary>
        public List<string> SetScene(RCCutscene next, RCActorModels models, RCMobyEntry armor)
        {
            ClearScene();
            scene = next;
            var missing = new List<string>();
            if (scene == null)
                return missing;

            stage = Make("Cutscene", null);

            foreach (RCCutsceneActor actor in scene.actors)
            {
                RCMobyEntry entry = actor.modelId == 0 && armor != null ? armor : models.Find(scene, actor.modelId, actor.boneCount);
                RCMobyModel model = entry == null ? null : models.Read(entry);
                if (model == null || model.VertexCount == 0 || actor.frames.Count == 0)
                {
                    missing.Add(RCCutscene.ActorName(actor.modelId, engine.game));
                    continue;
                }

                var slots = new List<RCMaterialSlot>();
                Mesh mesh = Keep(RCMobyFactory.BuildMesh(model, model.size, settings.importChrome, slots, warnings), stageOwned);
                var posed = new RCPosedModel(model, mesh, Materials(entry.source, slots), stage.transform);
                cast.Add((actor, posed, actor.AnimationFor(model)));
            }

            foreach (RCCutsceneMover mover in scene.movers)
                movers.Add(Make(mover.name, stage.transform).transform);

            var built = new Dictionary<(RCMobyEntry, short), (Mesh mesh, Material[] materials)>();
            foreach (RCCutsceneProp prop in scene.props)
            {
                RCMobyEntry entry = prop.entry ?? models.Find(scene, prop.modelId, 0);
                if (entry == null)
                {
                    if (!missing.Contains(prop.name))
                        missing.Add(prop.name);
                    continue;
                }

                (Mesh mesh, Material[] materials) look;
                if (!built.TryGetValue((entry, prop.modelId), out look))
                {
                    RCMobyModel model = models.Read(entry);
                    var slots = new List<RCMaterialSlot>();
                    look.mesh = Keep(RCMobyFactory.BuildMesh(model, model.size, settings.importChrome, slots, warnings), stageOwned);
                    look.materials = Materials(entry.source, slots);
                    built[(entry, prop.modelId)] = look;
                }

                Transform parent = prop.mover >= 0 ? movers[prop.mover] : stage.transform;
                RCTransforms.Place(Draw(prop.name, parent, look.mesh, look.materials).transform, prop.matrix, 1f,
                    name => Make(name, null).transform);

                GameObject original;
                if (prop.replaces >= 0 && placed.TryGetValue((entry.kind, prop.replaces), out original))
                {
                    original.SetActive(false);
                    hidden.Add(original);
                }
            }

            if (scene.ownFile != null)
                stageSky = BuildSky(scene.ownFile, new RCLevelFile(scene.ownFile), stage.transform, stageOwned);

            utility.AddSingleGO(stage);
            SetTime(0f);
            return missing;
        }

        private void ClearScene()
        {
            foreach (var member in cast)
                member.model.Dispose();
            cast.Clear();
            movers.Clear();

            foreach (GameObject original in hidden)
                original.SetActive(true);
            hidden.Clear();

            if (stage != null)
                UnityEngine.Object.DestroyImmediate(stage);
            stage = null;
            stageSky = null;

            foreach (UnityEngine.Object asset in stageOwned)
                UnityEngine.Object.DestroyImmediate(asset);
            stageOwned.Clear();
            scene = null;
        }

        /// <summary>Moves everyone to where they are at this moment, in seconds.</summary>
        public void SetTime(float time)
        {
            sceneTime = time;
            if (scene == null)
                return;

            int a, b;

            foreach (var member in cast)
            {
                float blend = RCCutscene.FrameAt(time, member.actor.frames.Count, out a, out b);
                member.model.Root.localPosition = Vector3.Lerp(member.actor.positions[a], member.actor.positions[b], blend);
                member.model.Pose(member.poses.frames[a], member.poses.frames[b], blend);
            }

            for (int i = 0; i < movers.Count; i++)
            {
                RCCutsceneMover mover = scene.movers[i];
                float blend = RCCutscene.FrameAt(time, mover.positions.Count, out a, out b);
                movers[i].localPosition = Vector3.Lerp(mover.positions[a], mover.positions[b], blend);
                movers[i].localRotation = Quaternion.Slerp(mover.rotations[a], mover.rotations[b], blend);
            }
        }

        /// <summary>Leaves the scene's camera and goes on flying from where it was.</summary>
        public void TakeOverCamera()
        {
            if (!FollowingScene)
                return;

            RCCameraFrame frame = SceneCamera();
            position = frame.position;
            Vector3 angles = frame.rotation.eulerAngles;
            yaw = angles.y;
            pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x), -89f, 89f);
            followScene = false;
        }

        public bool FollowingScene
        {
            get { return followScene && scene != null && scene.camera.Count > 0; }
        }

        private RCCameraFrame SceneCamera()
        {
            return scene.camera[Mathf.Clamp(Mathf.FloorToInt(sceneTime * RCCutscene.CameraRate + 0.001f), 0, scene.camera.Count - 1)];
        }

        // ------------------------------------------------------------- drawing

        /// <summary>Where the picture goes: the whole area, or 16:9 like the game when following the scene.</summary>
        public Rect Frame(Rect area)
        {
            if (!FollowingScene)
                return area;

            float width = Mathf.Min(area.width, area.height * 16f / 9f);
            float height = width * 9f / 16f;
            return new Rect(area.x + (area.width - width) * 0.5f, area.y + (area.height - height) * 0.5f, width, height);
        }

        public Quaternion Rotation
        {
            get { return Quaternion.Euler(pitch, yaw, 0f); }
        }

        /// <summary>Shows what is ticked at the top. Returns false between planets, where there is no map.</summary>
        private bool SetVisible()
        {
            // Scenes between planets have nothing to do with the map that happens to be open.
            bool map = scene == null || !scene.source.IsGlobal;
            root.SetActive(map);
            terrain.gameObject.SetActive(options.terrain);
            ties.gameObject.SetActive(options.ties);
            shrubs.gameObject.SetActive(options.shrubs);
            mobies.gameObject.SetActive(options.mobies);
            splineLines.SetActive(options.splines);

            bool ship = chosen != null && chosen.ship != null;
            if (shipModel != null)
            {
                shipModel.SetActive(ship);
                if (ship)
                    shipModel.transform.SetPositionAndRotation(chosen.ship.position, Quaternion.LookRotation(chosen.ship.forward));
            }

            outline.SetActive(ship || chosen != null && (chosen.spline != null ? options.splines : chosen.renderer.gameObject.activeInHierarchy));
            if (sky != null)
                sky.SetActive(options.sky);
            if (stageSky != null)
                stageSky.SetActive(options.sky);
            return map;
        }

        private void SetUp()
        {
            Camera camera = utility.camera;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 6000f;

            bool map = SetVisible();
            bool fog = map && options.fog && level.hasFog;
            camera.backgroundColor = map ? fog ? level.fogColor : new Color(0.16f, 0.17f, 0.19f) : Color.black;

            if (FollowingScene)
            {
                RCCameraFrame frame = SceneCamera();
                camera.transform.position = frame.position;
                camera.transform.rotation = frame.rotation;
                camera.fieldOfView = frame.fieldOfView;
            }
            else
            {
                camera.transform.position = position;
                camera.transform.rotation = Rotation;
                camera.fieldOfView = 60f;
            }

            // Between Begin and End these belong to the preview, not to the open scene.
            RenderSettings.fog = fog;
            if (fog)
            {
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = level.fogColor;
                RenderSettings.fogStartDistance = level.fogStart;
                RenderSettings.fogEndDistance = level.fogEnd;
            }
        }

        public void Draw(Rect area)
        {
            if (Event.current.type != EventType.Repaint || area.width < 4f || area.height < 4f)
                return;

            Rect frame = Frame(area);
            if (frame != area)
                EditorGUI.DrawRect(area, Color.black);

            utility.BeginPreview(frame, GUIStyle.none);
            SetUp();
            utility.Render(true, false);
            GUI.DrawTexture(frame, utility.EndPreview(), ScaleMode.StretchToFill, false);
        }

        /// <summary>A still picture that the caller then owns.</summary>
        public Texture2D Capture(int width, int height)
        {
            utility.BeginStaticPreview(new Rect(0f, 0f, width, height));
            SetUp();
            utility.Render(true, false);
            return utility.EndStaticPreview();
        }

        public void Dispose()
        {
            ClearScene();
            utility.Cleanup();

            if (root != null)
                UnityEngine.Object.DestroyImmediate(root);

            foreach (UnityEngine.Object asset in owned)
                UnityEngine.Object.DestroyImmediate(asset);
            owned.Clear();
        }
    }

    /// <summary>
    /// A model that can be put in any pose. Unity does not update skinning in preview scenes,
    /// so the rig is only used to bake each pose into the mesh that is drawn.
    /// </summary>
    internal sealed class RCPosedModel : IDisposable
    {
        private readonly RCMobyModel model;
        private readonly GameObject root;
        private readonly Transform[] bones;
        private readonly SkinnedMeshRenderer rig;
        private Mesh baked;

        public Transform Root
        {
            get { return root.transform; }
        }

        public RCPosedModel(RCMobyModel model, Mesh mesh, Material[] materials, Transform parent)
        {
            this.model = model;
            root = new GameObject("Actor") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(parent, false);
            var filter = root.AddComponent<MeshFilter>();
            root.AddComponent<MeshRenderer>().sharedMaterials = materials;

            if (!model.HasSkeleton)
            {
                filter.sharedMesh = mesh;
                return;
            }

            // Next to the drawn mesh, not above it: the baked mesh already has the pose in it.
            var rigObject = new GameObject("Rig") { hideFlags = HideFlags.HideAndDontSave };
            rigObject.transform.SetParent(root.transform, false);

            string[] paths;
            RCMobyFactory.BuildSkeleton(model, rigObject.transform, model.size, out bones, out paths);
            foreach (Transform bone in bones)
                bone.gameObject.hideFlags = HideFlags.HideAndDontSave;

            rig = rigObject.AddComponent<SkinnedMeshRenderer>();
            rig.sharedMesh = mesh;
            rig.bones = bones;
            rig.rootBone = bones[0];
            rig.enabled = false;

            baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            baked.MarkDynamic();
            filter.sharedMesh = baked;
        }

        public void Pose(RCFrame a, RCFrame b, float blend)
        {
            if (rig == null)
                return;

            for (int i = 0; i < bones.Length; i++)
            {
                Vector3 positionA, scaleA, positionB, scaleB;
                Quaternion rotationA, rotationB;
                RCMobyFactory.SampleBone(model, a, i, model.size, out positionA, out rotationA, out scaleA);
                RCMobyFactory.SampleBone(model, b, i, model.size, out positionB, out rotationB, out scaleB);

                bones[i].localPosition = Vector3.Lerp(positionA, positionB, blend);
                bones[i].localRotation = Quaternion.Slerp(rotationA, rotationB, blend);
                bones[i].localScale = Vector3.Lerp(scaleA, scaleB, blend);
            }

            rig.BakeMesh(baked);
            baked.RecalculateBounds();
        }

        /// <summary>Hands over the mesh in its present pose; the caller then owns it.</summary>
        public Mesh TakeMesh()
        {
            Mesh mesh = baked;
            baked = null;
            return mesh;
        }

        public void Dispose()
        {
            if (baked != null)
                UnityEngine.Object.DestroyImmediate(baked);
            if (root != null)
                UnityEngine.Object.DestroyImmediate(root);
        }
    }

    internal static class RCTransforms
    {
        /// <summary>
        /// Gives an object a placement matrix. A skewed one needs a scaled parent with a
        /// turned child, which <paramref name="makeParent"/> provides.
        /// </summary>
        public static void Place(Transform t, Matrix4x4 matrix, float scale, Func<string, Transform> makeParent)
        {
            Vector3 position, size;
            Quaternion rotation, inner;

            if (RCMatrix.Decompose(matrix, out position, out rotation, out size, out inner))
            {
                Transform holder = makeParent(t.name);
                holder.SetParent(t.parent, false);
                t.SetParent(holder, false);
                t.localRotation = inner;
                t = holder;
            }

            t.localPosition = position * scale;
            t.localRotation = rotation;
            t.localScale = size;
        }
    }
}
