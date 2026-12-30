using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// Browses the models of an extracted level (mobies, ties, shrubs, weapons, armors,
    /// ships and cutscene models), previews them with their animations, imports the
    /// selected ones as prefabs, rebuilds whole levels as Unity scenes, and shows the maps
    /// with their cutscenes, which can be exported too.
    /// </summary>
    public sealed class RCMobyImporterWindow : EditorWindow
    {
        private const string EnginePathKey = "RatchetImport.EnginePath";
        private const string OutputFolderKey = "RatchetImport.OutputFolder";
        private const string ImportScaleKey = "RatchetImport.ImportScale";
        private const string GameFolderKey = "RatchetImport.GameFolder";
        private const string PlayerSceneKey = "RatchetImport.PlayerScene";

        private const float ThumbnailSize = 40f;
        private const float PlainRowHeight = 20f;
        private const float ThumbnailRowHeight = ThumbnailSize + 4f;

        private sealed class MobyRow
        {
            public RCMobyEntry entry;
            public string label;
            public int vertexCount;
            public int triangleCount;
            public int chromeTriangleCount;
            public int boneCount;
            public int animationCount;
            public string error;
            public bool selected;
        }

        private string enginePath = "";
        private RCEngineFile engine;
        private FileStream vram;

        /// <summary>The rows of the category on screen; <see cref="categories"/> keeps the others.</summary>
        private List<MobyRow> rows = new List<MobyRow>();
        private readonly Dictionary<RCModelKind, List<MobyRow>> categories = new Dictionary<RCModelKind, List<MobyRow>>();
        private RCModelKind category = RCModelKind.Moby;
        private readonly List<MobyRow> filtered = new List<MobyRow>();

        private readonly RCImportSettings settings = new RCImportSettings();

        private string filter = "";
        private bool onlySkinned;
        private bool onlyAnimated;
        private bool showThumbnails = true;
        private Vector2 listScroll;
        private float listWidth = 330f;
        private string status = "";
        private MessageType statusType = MessageType.Info;

        // In the order of RCModelKind.
        private static readonly string[] CategoryNames = { "Mobies", "Ties", "Shrubs", "Weapons", "Armor", "Ships", "Cutscene" };

        private static readonly string[] TabNames = { "Models", "Textures", "Level scene", "Map and cutscenes", "UI", "Sounds" };
        private int tab;
        private readonly RCTextureBrowser textureBrowser = new RCTextureBrowser();
        private readonly RCMapPage mapPage = new RCMapPage();
        private readonly RCUiPage uiPage = new RCUiPage();
        private readonly RCSoundPage soundPage = new RCSoundPage();

        // Picking a level
        private string gameFolder = "";
        private readonly List<string> levelEngines = new List<string>();
        private string[] levelNames = new string[0];

        private readonly RCSceneOptions sceneOptions = new RCSceneOptions();

        /// <summary>
        /// The scene or scene template that has the project's player and canvas. Kept as an id,
        /// because Unity lets go of the asset itself when another scene is opened.
        /// </summary>
        private string playerSourceGuid;

        private UnityEngine.Object PlayerSource
        {
            get
            {
                string path = AssetDatabase.GUIDToAssetPath(playerSourceGuid ?? "");
                return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadMainAssetAtPath(path);
            }
        }
        private bool placeInScene;
        private int shipPaint;

        // Previewing
        private MobyRow previewRow;
        private RCMobyPreview preview;
        private double lastUpdate;
        private float playbackSpeed = 1f;
        private bool showBackfaces;
        private Vector2 settingsScroll;

        // Shared across every preview and thumbnail built from the loaded level.
        private readonly RCPreviewCache previewCache = new RCPreviewCache();
        private readonly Dictionary<RCMobyEntry, Texture2D> thumbnails = new Dictionary<RCMobyEntry, Texture2D>();
        private readonly List<MobyRow> thumbnailQueue = new List<MobyRow>();

        [MenuItem("Tools/Ratchet & Clank 3/Moby Importer")]
        public static void Open()
        {
            var window = GetWindow<RCMobyImporterWindow>("Moby Importer");
            window.minSize = new Vector2(860f, 520f);
            window.Show();
        }

        private void OnEnable()
        {
            enginePath = EditorPrefs.GetString(EnginePathKey, "");
            settings.outputFolder = EditorPrefs.GetString(OutputFolderKey, settings.outputFolder);
            settings.importScale = EditorPrefs.GetFloat(ImportScaleKey, settings.importScale);
            lastUpdate = EditorApplication.timeSinceStartup;

            gameFolder = EditorPrefs.GetString(GameFolderKey, "");
            if (string.IsNullOrEmpty(gameFolder) && File.Exists(enginePath))
                gameFolder = Path.GetDirectoryName(Path.GetDirectoryName(enginePath)) ?? "";

            FindLevels();

            mapPage.repaint = Repaint;
            mapPage.drawSettings = DrawSettings;
            mapPage.levelEngines = () => levelEngines;
            mapPage.levelTitle = LevelTitle;
            mapPage.openLevel = path =>
            {
                enginePath = path;
                LoadEngine();
            };
        }

        private string LevelTitle(string path)
        {
            int index = levelEngines.IndexOf(path);
            return index >= 0 ? levelNames[index] : Path.GetFileName(Path.GetDirectoryName(path));
        }

        private void OnDisable()
        {
            ReleaseLevel();
        }

        private void Update()
        {
            double now = EditorApplication.timeSinceStartup;
            float delta = (float) (now - lastUpdate);
            lastUpdate = now;

            mapPage.Update(engine != null && tab == 3);
            soundPage.Update(Repaint);

            if (preview != null && preview.playing && preview.animationSlot >= 0 && preview.CurrentLength > 0f)
            {
                preview.time += delta * playbackSpeed;
                preview.ApplyPose();
                Repaint();
            }
            else if (thumbnailQueue.Count > 0)
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            DrawSource();

            if (engine == null)
            {
                EditorGUILayout.HelpBox(levelNames.Length > 0
                    ? "Pick a level above."
                    : "Pick the folder with the extracted game: the one that holds level0, level1 and so on, next to global. "
                      + "\"Open file\" opens a single engine.ps3 instead; vram.ps3 must sit next to it for textures to load.",
                    MessageType.Info);
                DrawStatus();
                return;
            }

            tab = GUILayout.Toolbar(tab, TabNames);

            if (tab == 1)
            {
                textureBrowser.Draw(engine, vram, settings, Repaint);
                DrawSettings();

                if (!string.IsNullOrEmpty(textureBrowser.status))
                    EditorGUILayout.HelpBox(textureBrowser.status, textureBrowser.statusType);

                return;
            }

            if (tab == 2)
            {
                DrawScenePage();
                return;
            }

            if (tab == 3)
            {
                mapPage.Draw(engine, vram, settings, sceneOptions, previewCache, placeInScene);

                if (!string.IsNullOrEmpty(mapPage.status))
                    EditorGUILayout.HelpBox(mapPage.status, mapPage.statusType);

                return;
            }

            if (tab == 4)
            {
                uiPage.Draw(engine, vram, settings, Repaint);
                DrawSettings();

                if (!string.IsNullOrEmpty(uiPage.Status))
                    EditorGUILayout.HelpBox(uiPage.Status, uiPage.StatusType);

                return;
            }

            if (tab == 5)
            {
                soundPage.Draw(engine, settings);

                if (!string.IsNullOrEmpty(soundPage.status))
                    EditorGUILayout.HelpBox(soundPage.status, soundPage.statusType);

                return;
            }

            DrawCategories();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(listWidth)))
                {
                    DrawFilters();

                    // Above the list, not below it: the list expands to fill whatever
                    // room is left, so anything after it can be pushed off the bottom
                    // of the window where it cannot be reached.
                    DrawActions();
                    DrawList();
                }

                DrawSplitter();

                using (new EditorGUILayout.VerticalScope())
                {
                    DrawPreview();
                    DrawSettings();
                }
            }

            DrawStatus();
            ProcessThumbnailQueue();
        }

        // --------------------------------------------------------------- source

        private void DrawSource()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Game folder", GUILayout.Width(76f));

                string typed = EditorGUILayout.DelayedTextField(gameFolder);
                if (typed != gameFolder)
                    SetGameFolder(typed);

                if (GUILayout.Button("Browse", GUILayout.Width(64f)))
                {
                    string picked = EditorUtility.OpenFolderPanel("Folder with level0, level1, ... and global",
                        Directory.Exists(gameFolder) ? gameFolder : GuessStartFolder(), "");
                    if (!string.IsNullOrEmpty(picked))
                        SetGameFolder(picked);
                }

                int current = levelEngines.IndexOf(enginePath);
                using (new EditorGUI.DisabledScope(levelNames.Length == 0))
                {
                    int chosen = EditorGUILayout.Popup(engine == null ? -1 : current, levelNames, GUILayout.Width(190f));
                    if (chosen >= 0 && (chosen != current || engine == null))
                    {
                        enginePath = levelEngines[chosen];
                        LoadEngine();
                    }
                }

                using (new EditorGUI.DisabledScope(engine == null))
                {
                    if (GUILayout.Button(new GUIContent("Reload", "Read the files again, for instance after saving the level in Replanetizer."),
                            GUILayout.Width(56f)))
                        LoadEngine();
                }

                if (GUILayout.Button("Open file", GUILayout.Width(68f)))
                {
                    string picked = EditorUtility.OpenFilePanel("Select engine.ps3", GuessStartFolder(), "ps3");
                    if (!string.IsNullOrEmpty(picked))
                    {
                        enginePath = Path.GetFullPath(picked);
                        GUI.FocusControl(null);
                        LoadEngine();
                    }
                }
            }

            if (engine != null)
            {
                string vramState = (vram != null) ? "vram.ps3 loaded" : "vram.ps3 MISSING - no textures";
                EditorGUILayout.LabelField(string.Format("{0}   |   {1} {2}   |   {3} textures   |   {4}",
                    engine.game, rows.Count, CategoryNames[(int) category].ToLowerInvariant(), engine.textures.Count, vramState), EditorStyles.miniLabel);
            }
        }

        private void SetGameFolder(string folder)
        {
            gameFolder = folder;
            GUI.FocusControl(null);
            FindLevels();
            EditorPrefs.SetString(GameFolderKey, gameFolder);

            status = levelNames.Length > 0 ? "" : "No level folders with an engine.ps3 in " + folder;
            statusType = MessageType.Warning;
        }

        /// <summary>Lists the levels in the game folder, also when a folder near it was picked.</summary>
        private void FindLevels()
        {
            levelEngines.Clear();
            levelNames = new string[0];

            if (string.IsNullOrEmpty(gameFolder) || !Directory.Exists(gameFolder))
                return;

            foreach (string candidate in new[]
                     {
                         gameFolder, Path.Combine(gameFolder, "ps3data"), Path.Combine(gameFolder, "rc3", "ps3data"),
                         Path.GetDirectoryName(gameFolder.TrimEnd('/', '\\'))
                     })
            {
                if (candidate == null || !Directory.Exists(candidate))
                    continue;

                var found = new SortedDictionary<int, string>();
                foreach (string folder in Directory.GetDirectories(candidate, "level*"))
                {
                    int number;
                    string file = Path.Combine(folder, "engine.ps3");
                    if (int.TryParse(Path.GetFileName(folder).Substring(5), out number) && File.Exists(file))
                        found[number] = Path.GetFullPath(file);
                }

                if (found.Count == 0)
                    continue;

                gameFolder = candidate;
                var names = new List<string>();
                RCGame game = RCEngineFile.PeekGame(new List<string>(found.Values)[0]);

                foreach (var level in found)
                {
                    string name = RCNames.Level(game, level.Key);
                    levelEngines.Add(level.Value);
                    names.Add("level" + level.Key + (name == null ? "" : "  " + name.Replace('/', '-')));
                }

                levelNames = names.ToArray();
                return;
            }
        }

        // ----------------------------------------------------------- categories

        private void DrawCategories()
        {
            int picked = GUILayout.Toolbar((int) category, CategoryNames, EditorStyles.toolbarButton);
            if (picked != (int) category)
                ShowCategory((RCModelKind) picked);

            if (category != RCModelKind.Ship || rows.Count == 0)
                return;

            int paints = rows[0].entry.source.textures.Count;
            int paint = EditorGUILayout.IntSlider(new GUIContent("Paint job", "Which of the ship's paint jobs to preview and export."),
                shipPaint, 0, Mathf.Max(0, paints - 1));

            if (paint != shipPaint)
            {
                shipPaint = paint;
                for (int i = 0; i < rows.Count; i++)
                {
                    rows[i].entry.source.shipPaint = paint;
                    rows[i].label = Label(rows[i].entry);
                }

                InvalidatePreviews();
            }
        }

        private void ShowCategory(RCModelKind kind)
        {
            SetPreviewRow(null);
            thumbnailQueue.Clear();
            category = kind;
            listScroll = Vector2.zero;

            List<MobyRow> known;
            if (!categories.TryGetValue(kind, out known))
            {
                known = ReadRows(kind);
                categories[kind] = known;
            }

            rows = known;

            if (rows.Count > 0)
            {
                status = "";
                return;
            }

            statusType = MessageType.Info;
            status = kind == RCModelKind.Weapon || kind == RCModelKind.Armor || kind == RCModelKind.Ship
                ? "Nothing here. These are read from the global folder, which should sit next to the level folders."
                : "This level has none.";
        }

        private static string Label(RCMobyEntry entry)
        {
            string known = entry.KnownName;
            return string.IsNullOrEmpty(known) ? entry.BaseName : entry.BaseName + "  " + known;
        }

        // ---------------------------------------------------------- level scene

        private void DrawScenePage()
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Build " + engine.assetFolder + " as a Unity scene", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Imports every model the level uses as a prefab and puts them where the game has them. "
                + "Models that are already in the project are used as they are.", MessageType.None);

            sceneOptions.terrain = EditorGUILayout.Toggle("Terrain", sceneOptions.terrain);
            sceneOptions.ties = EditorGUILayout.Toggle(new GUIContent("Ties", "Buildings, bridges and other large scenery."), sceneOptions.ties);
            sceneOptions.shrubs = EditorGUILayout.Toggle(new GUIContent("Shrubs", "Plants and other small scenery."), sceneOptions.shrubs);
            sceneOptions.mobies = EditorGUILayout.Toggle(new GUIContent("Mobies", "Characters, enemies, crates, machines."), sceneOptions.mobies);

            using (new EditorGUI.DisabledScope(!sceneOptions.mobies))
                sceneOptions.emptyMobies = EditorGUILayout.Toggle(
                    new GUIContent("   Also without a model", "Spawners, triggers and other logic, as empty objects."), sceneOptions.emptyMobies);

            sceneOptions.sky = EditorGUILayout.Toggle("Sky", sceneOptions.sky);
            sceneOptions.lighting = EditorGUILayout.Toggle("Light and fog", sceneOptions.lighting);
            sceneOptions.collision = EditorGUILayout.Toggle(
                new GUIContent("Collision", "The game's own collision, one Mesh Collider per kind of surface."), sceneOptions.collision);

            EditorGUILayout.Space(4f);
            DrawPlayerOptions();

            EditorGUILayout.Space(4f);
            sceneOptions.cutscenes = EditorGUILayout.Toggle(
                new GUIContent("Cutscenes", "Exports the level's cutscenes with Timeline, camera and sound, and puts them in the scene under Cutscenes."),
                sceneOptions.cutscenes);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(EditorGUIUtility.labelWidth + 3f);
                if (GUILayout.Button(new GUIContent("Add cutscenes to the open scene",
                        "For a level that is built already: only adds the cutscenes, nothing else is touched."), GUILayout.Width(220f)))
                    EditorApplication.delayCall += AddCutscenes;
                GUILayout.FlexibleSpace();
            }

            EditorGUILayout.Space(4f);
            sceneOptions.matchCutscenes = EditorGUILayout.Toggle(
                new GUIContent("Turn to match cutscenes", "Only turns the level half a turn, so it matches cutscenes exported from Replanetizer. It adds none; that is Cutscenes above."),
                sceneOptions.matchCutscenes);
            sceneOptions.intoOpenScene = EditorGUILayout.Toggle(
                new GUIContent("Add to the open scene", "Off: a new scene is made and saved next to the level's models."), sceneOptions.intoOpenScene);

            EditorGUILayout.Space(6f);

            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);
            bool pressed = GUILayout.Button(sceneOptions.intoOpenScene ? "Build level in the open scene" : "Build level scene", GUILayout.Height(30f));
            GUI.backgroundColor = previousBackground;

            GUILayout.FlexibleSpace();
            DrawSettings();
            DrawStatus();

            // Not from inside the layout: the build shows dialogs and swaps scenes.
            if (pressed)
                EditorApplication.delayCall += BuildScene;
        }

        private void DrawPlayerOptions()
        {
            FindPlayerSource();
            UnityEngine.Object playerSource = PlayerSource;

            sceneOptions.player = EditorGUILayout.Toggle(
                new GUIContent("Player at the start", "Puts your own player where the game starts Ratchet, with everything else in the scene below."),
                sceneOptions.player);

            using (new EditorGUI.DisabledScope(!sceneOptions.player))
            {
                UnityEngine.Object picked = EditorGUILayout.ObjectField(
                    new GUIContent("   Player and canvas from", "A scene or scene template with your player (tagged Player), cameras and canvas."),
                    playerSource, typeof(UnityEngine.Object), false);

                if (picked != playerSource)
                {
                    playerSource = picked;
                    playerSourceGuid = picked == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(picked));
                    EditorPrefs.SetString(PlayerSceneKey, playerSourceGuid);
                }

                if (playerSource != null && RCPlayerStart.ScenePath(playerSource) == null)
                    EditorGUILayout.HelpBox("Pick a scene or a scene template.", MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(EditorGUIUtility.labelWidth + 3f);
                if (GUILayout.Button(new GUIContent("Add player to the open scene",
                        "For a level that is built already: only adds or moves the player, nothing else is touched."), GUILayout.Width(220f)))
                    EditorApplication.delayCall += AddPlayer;
                GUILayout.FlexibleSpace();
            }
        }

        /// <summary>What was picked last, if this project has it (the choice is shared by all projects), or a good guess.</summary>
        private void FindPlayerSource()
        {
            if (playerSourceGuid != null)
                return;

            playerSourceGuid = EditorPrefs.GetString(PlayerSceneKey, "");
            if (PlayerSource != null)
                return;

            UnityEngine.Object guess = RCPlayerStart.GuessTemplate();
            playerSourceGuid = guess == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(guess));
        }

        private void AddPlayer()
        {
            if (engine == null)
                return;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                status = "Leave play mode first.";
                statusType = MessageType.Warning;
                return;
            }

            var warnings = new List<string>();
            try
            {
                sceneOptions.playerScene = RCPlayerStart.ScenePath(PlayerSource);
                GameObject player = RCSceneBuilder.PlacePlayer(engine, settings, sceneOptions, warnings);
                status = (player != null ? player.name + " stands at the start of " + engine.assetFolder + ". Save the scene to keep it. " : "")
                    + string.Join(" ", warnings);
                statusType = warnings.Count > 0 ? MessageType.Warning : MessageType.Info;

                if (player != null)
                    ShowInScene(player);
            }
            catch (Exception e)
            {
                status = "The player could not be placed: " + e.Message;
                statusType = MessageType.Error;
                Debug.LogException(e);
            }

            Repaint();
        }

        private void AddCutscenes()
        {
            if (engine == null)
                return;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                status = "Leave play mode first.";
                statusType = MessageType.Warning;
                return;
            }

            SaveSettings();

            try
            {
                GameObject home = PlaceCutscenes();
                status = mapPage.status + (home != null ? " Save the scene to keep them." : "");
                statusType = mapPage.statusType;

                // With one selected, the Timeline window shows it.
                if (home != null && home.transform.childCount > 0)
                    ShowInScene(home.transform.GetChild(0).gameObject);
            }
            catch (Exception e)
            {
                status = "The cutscenes could not be added: " + e.Message;
                statusType = MessageType.Error;
                Debug.LogException(e);
            }

            Repaint();
        }

        private GameObject PlaceCutscenes()
        {
            return mapPage.AddToLevel(engine, vram, settings, sceneOptions, previewCache);
        }

        private static void ShowInScene(GameObject go)
        {
            Selection.activeGameObject = go;
            if (SceneView.lastActiveSceneView != null)
                SceneView.lastActiveSceneView.FrameSelected();
        }

        private void BuildScene()
        {
            if (engine == null)
                return;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                status = "Leave play mode first.";
                statusType = MessageType.Warning;
                return;
            }

            SaveSettings();

            if (!sceneOptions.intoOpenScene)
            {
                string path = RCSceneBuilder.ScenePath(engine, settings);
                if (File.Exists(path) && !EditorUtility.DisplayDialog("Replace the scene?",
                        path + " already exists. Building again replaces it, including anything you added to it.", "Replace", "Cancel"))
                    return;

                if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    return;
            }

            try
            {
                sceneOptions.playerScene = RCPlayerStart.ScenePath(PlayerSource);
                RCSceneResult result = RCSceneBuilder.Build(engine, settings.importTextures ? vram : null, settings, sceneOptions);

                for (int i = 0; i < result.warnings.Count; i++)
                    Debug.LogWarning("[Moby Importer] " + result.warnings[i]);

                if (result.cancelled)
                {
                    status = "Stopped. The models imported so far are in the project; no scene was built.";
                    statusType = MessageType.Info;
                }
                else
                {
                    status = string.Format("Placed {0} objects from {1} models{2}{3}.{4}", result.placed, result.models,
                        result.player != null ? " and the player" : "",
                        result.scenePath == null ? " in the open scene" : " in " + result.scenePath,
                        result.warnings.Count > 0 ? " " + result.warnings.Count + " warning(s) logged to the console." : "");
                    statusType = result.failed > 0 ? MessageType.Warning : MessageType.Info;

                    if (sceneOptions.cutscenes)
                    {
                        PlaceCutscenes();
                        status += " " + mapPage.status;
                        if (mapPage.statusType == MessageType.Warning)
                            statusType = MessageType.Warning;

                        if (result.scenePath != null)
                            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(result.root.scene);
                    }

                    ShowInScene(result.player != null ? result.player : result.root);
                }
            }
            catch (Exception e)
            {
                status = "The level could not be built: " + e.Message;
                statusType = MessageType.Error;
                Debug.LogException(e);
            }

            Repaint();
        }

        // ----------------------------------------------------------------- list

        private void DrawFilters()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField);
                onlySkinned = GUILayout.Toggle(onlySkinned, "Rigged", EditorStyles.toolbarButton, GUILayout.Width(52f));
                onlyAnimated = GUILayout.Toggle(onlyAnimated, "Anim", EditorStyles.toolbarButton, GUILayout.Width(42f));

                bool wantThumbnails = GUILayout.Toggle(showThumbnails, "Thumbs", EditorStyles.toolbarButton, GUILayout.Width(52f));
                if (wantThumbnails != showThumbnails)
                {
                    showThumbnails = wantThumbnails;
                    thumbnailQueue.Clear();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("All", EditorStyles.miniButtonLeft))
                    SetSelection(true, true);
                if (GUILayout.Button("None", EditorStyles.miniButtonMid))
                    SetSelection(false, true);
                if (GUILayout.Button("Clear all", EditorStyles.miniButtonRight))
                    SetSelection(false, false);
            }
        }

        private void DrawList()
        {
            RebuildFilter();

            float rowHeight = showThumbnails ? ThumbnailRowHeight : PlainRowHeight;
            Rect area = GUILayoutUtility.GetRect(listWidth, 10000f, 60f, 10000f);
            GUI.Box(area, GUIContent.none, EditorStyles.helpBox);

            var content = new Rect(0f, 0f, area.width - 18f, filtered.Count * rowHeight);
            listScroll = GUI.BeginScrollView(area, listScroll, content);

            // Only the rows on screen are drawn; a level can hold hundreds of mobies.
            int first = Mathf.Max(0, Mathf.FloorToInt(listScroll.y / rowHeight) - 1);
            int last = Mathf.Min(filtered.Count - 1, Mathf.CeilToInt((listScroll.y + area.height) / rowHeight));

            for (int i = first; i <= last; i++)
                DrawRow(filtered[i], new Rect(0f, i * rowHeight, content.width, rowHeight), rowHeight);

            GUI.EndScrollView();

            if (filtered.Count == 0)
                EditorGUILayout.LabelField("Nothing matches the current filter.", EditorStyles.miniLabel);
        }

        private void DrawRow(MobyRow row, Rect rect, float rowHeight)
        {
            if (row == previewRow)
                EditorGUI.DrawRect(rect, new Color(0.24f, 0.37f, 0.59f, 0.55f));
            else if (row.selected)
                EditorGUI.DrawRect(rect, new Color(0.30f, 0.45f, 0.30f, 0.28f));

            var toggleRect = new Rect(rect.x + 3f, rect.y + (rowHeight - 16f) * 0.5f, 16f, 16f);
            row.selected = EditorGUI.Toggle(toggleRect, row.selected);

            float x = toggleRect.xMax + 4f;

            if (showThumbnails)
            {
                var thumbRect = new Rect(x, rect.y + 2f, ThumbnailSize, ThumbnailSize);
                Texture2D thumbnail;

                if (thumbnails.TryGetValue(row.entry, out thumbnail) && thumbnail != null)
                {
                    GUI.DrawTexture(thumbRect, thumbnail, ScaleMode.ScaleToFit);
                }
                else
                {
                    EditorGUI.DrawRect(thumbRect, new Color(0f, 0f, 0f, 0.25f));

                    if (row.error == null && !thumbnails.ContainsKey(row.entry) && !thumbnailQueue.Contains(row))
                        thumbnailQueue.Add(row);
                }

                x = thumbRect.xMax + 6f;
            }

            var labelRect = new Rect(x, rect.y + 1f, rect.width - x - 4f, 16f);
            EditorGUI.LabelField(labelRect, row.label, EditorStyles.boldLabel);

            var detailRect = new Rect(x, rect.y + (showThumbnails ? 17f : 1f), rect.width - x - 4f, 16f);
            string detail = (row.error != null)
                ? row.error
                : string.Format("{0} tris{1}  ·  {2} bones  ·  {3} anims", row.triangleCount,
                    row.chromeTriangleCount > 0 ? " +" + row.chromeTriangleCount + " chrome" : "",
                    row.boneCount, row.animationCount);

            if (showThumbnails || row.error != null)
                EditorGUI.LabelField(detailRect, detail, EditorStyles.miniLabel);
            else
                EditorGUI.LabelField(new Rect(x + 200f, rect.y + 1f, rect.width - x - 204f, 16f), detail, EditorStyles.miniLabel);

            if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition)
                && !toggleRect.Contains(Event.current.mousePosition))
            {
                SetPreviewRow(row);
                Event.current.Use();
            }
        }

        private void RebuildFilter()
        {
            filtered.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                if (IsVisible(rows[i]))
                    filtered.Add(rows[i]);
            }
        }

        private bool IsVisible(MobyRow row)
        {
            if (onlySkinned && row.boneCount == 0)
                return false;

            if (onlyAnimated && row.animationCount == 0)
                return false;

            if (string.IsNullOrEmpty(filter))
                return true;

            // The name carries the hex id, so "1F3", "0x01f3" and "Moby_0x01F3" all
            // match, and so does the readable name. Decimal is still accepted for anyone who has an id in that form.
            return row.label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                   || row.entry.modelId.ToString().Contains(filter);
        }

        private void SetSelection(bool value, bool visibleOnly)
        {
            RebuildFilter();

            if (visibleOnly)
            {
                for (int i = 0; i < filtered.Count; i++)
                    filtered[i].selected = value;
            }
            else
            {
                for (int i = 0; i < rows.Count; i++)
                    rows[i].selected = value;
            }
        }

        private void DrawSplitter()
        {
            Rect rect = GUILayoutUtility.GetRect(4f, 4f, 60f, 10000f, GUILayout.Width(4f), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.25f));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);

            if (Event.current.type == EventType.MouseDrag && rect.Contains(Event.current.mousePosition))
            {
                listWidth = Mathf.Clamp(listWidth + Event.current.delta.x, 240f, position.width - 320f);
                Repaint();
                Event.current.Use();
            }
        }

        // -------------------------------------------------------------- preview

        private void DrawPreview()
        {
            if (previewRow == null)
            {
                Rect empty = GUILayoutUtility.GetRect(100f, 10000f, 120f, 10000f);
                GUI.Box(empty, "Select a model to preview it", EditorStyles.helpBox);
                return;
            }

            DrawPreviewToolbar();

            Rect rect = GUILayoutUtility.GetRect(100f, 10000f, 120f, 10000f);

            if (preview == null)
            {
                GUI.Box(rect, "Could not build a preview for this model.", EditorStyles.helpBox);
                return;
            }

            HandlePreviewInput(rect);
            preview.Draw(rect, GUIStyle.none);

            var overlay = new Rect(rect.x + 6f, rect.yMax - 20f, rect.width - 12f, 16f);
            GUI.Label(overlay, string.Format("{0}   ·   {1} tris   ·   {2} bones   ·   drag to orbit, scroll to zoom",
                previewRow.label, previewRow.triangleCount, previewRow.boneCount),
                EditorStyles.miniLabel);

            DrawScrubber();
        }

        private void DrawPreviewToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (preview != null && preview.AnimationCount > 0)
                {
                    // Slot 0 of the popup is the bind pose, so the animation slots are offset by one.
                    int popupIndex = preview.animationSlot + 1;
                    int newIndex = EditorGUILayout.Popup(popupIndex, preview.animationNames, EditorStyles.toolbarPopup, GUILayout.Width(230f));

                    if (newIndex != popupIndex)
                    {
                        preview.animationSlot = newIndex - 1;
                        preview.time = 0f;
                        preview.ApplyPose();
                    }

                    using (new EditorGUI.DisabledScope(preview.animationSlot < 0))
                    {
                        preview.playing = GUILayout.Toggle(preview.playing, preview.playing ? "Pause" : "Play",
                            EditorStyles.toolbarButton, GUILayout.Width(52f));

                        GUILayout.Label("Speed", EditorStyles.miniLabel, GUILayout.Width(40f));
                        playbackSpeed = GUILayout.HorizontalSlider(playbackSpeed, 0.1f, 2f, GUILayout.Width(70f));
                    }
                }
                else
                {
                    GUILayout.Label(preview != null && preview.HasSkeleton ? "No animations" : "Static model",
                        EditorStyles.miniLabel);
                }

                GUILayout.FlexibleSpace();

                // The model on screen is the one the user is thinking about, so give it
                // its own export rather than sending them off to find its checkbox.
                using (new EditorGUI.DisabledScope(previewRow == null || previewRow.error != null))
                {
                    Color previousBackground = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);

                    if (GUILayout.Button("Export this model", EditorStyles.toolbarButton, GUILayout.Width(118f)))
                        ExportRows(new List<MobyRow> { previewRow });

                    GUI.backgroundColor = previousBackground;
                }

                GUILayout.Space(8f);

                bool wantBackfaces = GUILayout.Toggle(showBackfaces, "Backfaces", EditorStyles.toolbarButton, GUILayout.Width(72f));
                if (wantBackfaces != showBackfaces)
                {
                    showBackfaces = wantBackfaces;
                    if (preview != null)
                        preview.showBackfaces = showBackfaces;
                }

                if (GUILayout.Button("Reset view", EditorStyles.toolbarButton, GUILayout.Width(78f)) && preview != null)
                    preview.ResetView();
            }
        }

        private void DrawScrubber()
        {
            if (preview == null || preview.animationSlot < 0)
                return;

            float length = preview.CurrentLength;
            if (length <= 0f)
                return;

            using (new EditorGUILayout.HorizontalScope())
            {
                float t = Mathf.Repeat(preview.time, length);
                float scrubbed = EditorGUILayout.Slider(t, 0f, length);

                if (!Mathf.Approximately(scrubbed, t))
                {
                    preview.time = scrubbed;
                    preview.playing = false;
                    preview.ApplyPose();
                }

                GUILayout.Label(string.Format("{0:0.00}s", length), EditorStyles.miniLabel, GUILayout.Width(48f));
            }
        }

        private void HandlePreviewInput(Rect rect)
        {
            Event e = Event.current;
            if (!rect.Contains(e.mousePosition))
                return;

            if (e.type == EventType.MouseDrag && e.button == 0)
            {
                preview.yaw -= e.delta.x * 0.6f;
                preview.pitch = Mathf.Clamp(preview.pitch + e.delta.y * 0.6f, -89f, 89f);
                Repaint();
                e.Use();
            }
            else if (e.type == EventType.ScrollWheel)
            {
                preview.zoom = Mathf.Clamp(preview.zoom * (1f - e.delta.y * 0.04f), 0.1f, 12f);
                Repaint();
                e.Use();
            }
        }

        private void SetPreviewRow(MobyRow row)
        {
            if (previewRow == row && preview != null)
                return;

            float yaw = 140f;
            float pitch = 12f;
            float zoom = 1f;

            if (preview != null)
            {
                // Keep the camera where the user put it when hopping between models.
                yaw = preview.yaw;
                pitch = preview.pitch;
                zoom = preview.zoom;
                preview.Dispose();
                preview = null;
            }

            previewRow = row;

            if (row == null || row.error != null)
                return;

            try
            {
                RCMobyModel model = engine.ReadMoby(row.entry);
                preview = RCMobyPreview.Create(row.entry.source ?? engine, model, vram, settings.importScale, settings.importTextures,
                    settings.cutoutTransparency, settings.importChrome, previewCache);
                preview.showBackfaces = showBackfaces;
                preview.yaw = yaw;
                preview.pitch = pitch;
                preview.zoom = zoom;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Moby Importer] Preview failed for " + row.label + ": " + e.Message);
                preview = null;
            }

            Repaint();
        }

        /// <summary>
        /// Builds at most one thumbnail per repaint so scrolling a large level stays
        /// responsive. Each one is a throwaway preview; the texture caches make the
        /// models after the first cheap.
        /// </summary>
        private void ProcessThumbnailQueue()
        {
            if (thumbnailQueue.Count == 0 || Event.current.type != EventType.Repaint)
                return;

            MobyRow row = thumbnailQueue[0];
            thumbnailQueue.RemoveAt(0);

            if (thumbnails.ContainsKey(row.entry))
                return;

            Texture2D thumbnail = null;

            try
            {
                RCMobyModel model = engine.ReadMoby(row.entry);
                using (RCMobyPreview thumbPreview = RCMobyPreview.Create(row.entry.source ?? engine, model, vram, settings.importScale,
                    settings.importTextures, settings.cutoutTransparency, settings.importChrome, previewCache))
                {
                    thumbnail = thumbPreview.RenderThumbnail(64);
                    if (thumbnail != null)
                        thumbnail.hideFlags = HideFlags.HideAndDontSave;
                }
            }
            catch (Exception)
            {
                // A model that will not build gets a blank slot rather than retrying forever.
            }

            thumbnails[row.entry] = thumbnail;
            Repaint();
        }

        // -------------------------------------------------------------- settings

        private void DrawSettings()
        {
            // Fixed height with its own scrollbar. Left to size itself these rows
            // compete with the list and preview for space, and lose.
            EditorGUILayout.Space(2f);
            settingsScroll = EditorGUILayout.BeginScrollView(settingsScroll, GUILayout.Height(190f));
            DrawSettingsBody();
            EditorGUILayout.EndScrollView();
        }

        private void DrawSettingsBody()
        {
            EditorGUILayout.LabelField("Export settings", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                settings.outputFolder = EditorGUILayout.TextField("Output folder", settings.outputFolder);
                if (GUILayout.Button("Pick", GUILayout.Width(44f)))
                {
                    string picked = EditorUtility.OpenFolderPanel("Output folder", Application.dataPath, "");
                    if (!string.IsNullOrEmpty(picked) && picked.StartsWith(Application.dataPath))
                        settings.outputFolder = "Assets" + picked.Substring(Application.dataPath.Length).Replace('\\', '/');
                }
            }

            EditorGUI.BeginChangeCheck();
            settings.importScale = EditorGUILayout.FloatField(
                new GUIContent("Import scale", "Multiplier applied on top of the model's own size field."),
                settings.importScale);
            bool scaleChanged = EditorGUI.EndChangeCheck();

            settings.importAnimations = EditorGUILayout.Toggle("Import animations", settings.importAnimations);

            using (new EditorGUI.DisabledScope(!settings.importAnimations))
                settings.createAnimatorController = EditorGUILayout.Toggle("Create animator controller", settings.createAnimatorController);

            EditorGUI.BeginChangeCheck();
            settings.importTextures = EditorGUILayout.Toggle("Import textures", settings.importTextures);
            if (!settings.importTextures)
                EditorGUILayout.HelpBox("Everything you export now will be white. Turn this on and export again to add the textures.", MessageType.Warning);

            using (new EditorGUI.DisabledScope(!settings.importTextures))
                settings.cutoutTransparency = EditorGUILayout.Toggle("Alpha clip transparent textures", settings.cutoutTransparency);

            settings.importChrome = EditorGUILayout.Toggle(
                new GUIContent("Import chrome parts",
                    "The shine on metal: a second layer over the painted surface, drawn with the RatchetImport/Chrome shader."),
                settings.importChrome);

            bool looksChanged = EditorGUI.EndChangeCheck();

            settings.rebuildPrefabs = EditorGUILayout.Toggle(
                new GUIContent("Rebuild existing prefabs",
                    "Off: a prefab that is already in the project is kept with everything you added to it, and only its mesh and clips are refreshed."),
                settings.rebuildPrefabs);
            placeInScene = EditorGUILayout.Toggle(
                new GUIContent("Place in open scene", "Also put exported models in the scene, in front of the Scene view camera."), placeInScene);

            if (looksChanged || scaleChanged)
                InvalidatePreviews();
        }

        /// <summary>Settings that change how a model looks invalidate everything already rendered.</summary>
        private void InvalidatePreviews()
        {
            MobyRow current = previewRow;

            // Drop the live preview before the materials it references go away.
            if (preview != null)
            {
                preview.Dispose();
                preview = null;
            }

            // The map is drawn with the same materials.
            mapPage.Close();

            previewCache.DestroyMaterials();
            ClearThumbnails();
            thumbnailQueue.Clear();

            previewRow = null;
            SetPreviewRow(current);
        }

        private void DrawActions()
        {
            int selected = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].selected)
                    selected++;
            }

            // Kept enabled even with an empty selection. A greyed-out button reads as
            // a caption rather than a control, so it explains itself on click instead.
            Color previousBackground = GUI.backgroundColor;
            if (selected > 0)
                GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);

            string label = (selected > 0)
                ? string.Format("Export {0} ticked model(s)", selected)
                : "Export ticked models...";

            bool pressed = GUILayout.Button(label, GUILayout.Height(26f));
            GUI.backgroundColor = previousBackground;

            if (!pressed)
                return;

            if (selected == 0)
            {
                status = "Nothing is ticked. Use the checkbox on the left of each row, or the "
                         + "\"Export this model\" button above the preview to export just the one you are looking at.";
                statusType = MessageType.Info;
                return;
            }

            ImportSelected();
        }

        private void DrawStatus()
        {
            if (!string.IsNullOrEmpty(status))
                EditorGUILayout.HelpBox(status, statusType);
        }

        // -------------------------------------------------------------- loading

        private string GuessStartFolder()
        {
            if (!string.IsNullOrEmpty(enginePath))
            {
                string dir = Path.GetDirectoryName(enginePath);
                if (dir != null && Directory.Exists(dir))
                    return dir;
            }

            return "";
        }

        private void ReleaseLevel()
        {
            mapPage.Close();

            if (preview != null)
            {
                preview.Dispose();
                preview = null;
            }

            previewRow = null;
            thumbnailQueue.Clear();
            ClearThumbnails();
            previewCache.DestroyAll();
            textureBrowser.Reset();
            uiPage.Close();
            soundPage.Close();

            if (vram != null)
            {
                vram.Dispose();
                vram = null;
            }
        }

        private void ClearThumbnails()
        {
            foreach (Texture2D thumbnail in thumbnails.Values)
            {
                if (thumbnail != null)
                    DestroyImmediate(thumbnail);
            }

            thumbnails.Clear();
        }

        private void LoadEngine()
        {
            ReleaseLevel();
            engine = null;
            categories.Clear();
            rows = new List<MobyRow>();
            category = RCModelKind.Moby;
            shipPaint = 0;
            filtered.Clear();
            status = "";

            try
            {
                engine = RCEngineFile.Load(enginePath);
            }
            catch (Exception e)
            {
                status = "Could not read that file: " + e.Message;
                statusType = MessageType.Error;
                return;
            }

            EditorPrefs.SetString(EnginePathKey, enginePath);

            if (engine.vramPath != null)
            {
                try
                {
                    vram = new FileStream(engine.vramPath, FileMode.Open, FileAccess.Read);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Moby Importer] Could not open vram.ps3: " + e.Message);
                }
            }

            if (engine.game == RCGame.Deadlocked)
            {
                status = "This looks like a Deadlocked level. Meshes and skeletons should load, but its animation format differs and is not supported.";
                statusType = MessageType.Warning;
            }
            else if (engine.game == RCGame.Unknown)
            {
                // Only picks the animation dialect, and the skeleton layout is detected
                // per model anyway, so an unrecognised build is not a problem in itself.
                Debug.Log("[Moby Importer] Unrecognised engine magic 0x" + engine.magic.ToString("X8")
                          + "; reading as Ratchet & Clank 1-3.");
            }

            rows = ReadRows(RCModelKind.Moby);
            categories[RCModelKind.Moby] = rows;

            if (string.IsNullOrEmpty(status))
            {
                status = string.Format("Loaded {0} moby models from {1}.", rows.Count,
                    Path.GetFileName(Path.GetDirectoryName(enginePath)));
                statusType = MessageType.Info;
            }
        }

        private List<MobyRow> ReadRows(RCModelKind kind)
        {
            var result = new List<MobyRow>();
            List<RCMobyEntry> entries;

            try
            {
                entries = engine.GetEntries(kind);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return result;
            }

            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    RCMobyEntry entry = entries[i];
                    if (!entry.HasModel)
                        continue;

                    if (EditorUtility.DisplayCancelableProgressBar("Reading models",
                            entry.BaseName, (float) i / entries.Count))
                        break;

                    var row = new MobyRow { entry = entry, label = Label(entry) };

                    try
                    {
                        RCMobyModel model = engine.ReadMoby(entry);
                        row.vertexCount = model.VertexCount;
                        row.triangleCount = model.TriangleCount;
                        row.chromeTriangleCount = model.metalIndices.Length / 3;
                        row.boneCount = model.HasSkeleton ? model.boneCount : 0;
                        row.animationCount = model.animations.Count;

                        if (model.indices.Length == 0 && model.metalIndices.Length == 0)
                            row.error = "no geometry";
                    }
                    catch (Exception e)
                    {
                        row.error = "unreadable: " + e.Message;
                    }

                    result.Add(row);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            return result;
        }

        // ------------------------------------------------------------ importing

        private void ImportSelected()
        {
            var ticked = new List<MobyRow>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].selected)
                    ticked.Add(rows[i]);
            }

            ExportRows(ticked);
        }

        private void SaveSettings()
        {
            EditorPrefs.SetString(OutputFolderKey, settings.outputFolder);
            EditorPrefs.SetFloat(ImportScaleKey, settings.importScale);
        }

        private void ExportRows(List<MobyRow> requested)
        {
            SaveSettings();

            var queue = new List<MobyRow>();
            for (int i = 0; i < requested.Count; i++)
            {
                if (requested[i] != null && requested[i].error == null)
                    queue.Add(requested[i]);
            }

            if (queue.Count == 0)
            {
                status = "Nothing to export - the chosen models are unreadable or have no geometry.";
                statusType = MessageType.Warning;
                return;
            }

            var materialCache = new Dictionary<string, Material>();
            var failures = new List<string>();
            var warnings = new List<string>();
            int imported = 0;
            int kept = 0;
            var prefabs = new List<string>();

            try
            {
                for (int i = 0; i < queue.Count; i++)
                {
                    MobyRow row = queue[i];
                    string name = row.label;

                    if (EditorUtility.DisplayCancelableProgressBar("Importing models", name, (float) i / queue.Count))
                        break;

                    try
                    {
                        RCMobyModel model = engine.ReadMoby(row.entry);
                        RCImportResult result = RCMobyBuilder.Import(engine, row.entry, model, settings,
                            settings.importTextures ? vram : null, materialCache);

                        imported++;
                        prefabs.Add(result.prefabPath);
                        if (result.keptPrefab)
                            kept++;

                        for (int w = 0; w < result.warnings.Count; w++)
                            warnings.Add(name + ": " + result.warnings[w]);
                    }
                    catch (Exception e)
                    {
                        failures.Add(name + ": " + e.Message);
                        Debug.LogError("[Moby Importer] " + name + " failed: " + e);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            for (int i = 0; i < warnings.Count; i++)
                Debug.LogWarning("[Moby Importer] " + warnings[i]);

            if (prefabs.Count > 0)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabs[prefabs.Count - 1]);
                if (asset != null)
                    EditorGUIUtility.PingObject(asset);

                if (placeInScene)
                    PlaceInScene(prefabs);
            }

            if (failures.Count > 0)
            {
                status = string.Format("Imported {0} of {1}. {2} failed - see the console.", imported, queue.Count, failures.Count);
                statusType = MessageType.Warning;
            }
            else
            {
                status = string.Format("Imported {0} model(s) into {1}.{2}{3}", imported, settings.outputFolder,
                    kept > 0 ? " " + kept + " prefab(s) already existed and were kept; their mesh and clips were refreshed." : "",
                    warnings.Count > 0 ? " " + warnings.Count + " warning(s) logged to the console." : "");
                statusType = MessageType.Info;
            }
        }

        /// <summary>Puts prefabs side by side where the Scene view is looking.</summary>
        private static void PlaceInScene(List<string> paths)
        {
            Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            var placed = new List<GameObject>();

            foreach (string path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                var instance = (GameObject) PrefabUtility.InstantiatePrefab(prefab);
                Undo.RegisterCreatedObjectUndo(instance, "Place " + prefab.name);

                var renderer = instance.GetComponentInChildren<Renderer>();
                float half = renderer == null ? 0.5f : renderer.bounds.extents.x;
                at.x += half;
                instance.transform.position = at;
                at.x += half + 0.5f;
                placed.Add(instance);
            }

            Selection.objects = placed.ToArray();
        }
    }
}
