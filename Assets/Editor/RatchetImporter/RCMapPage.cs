using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RatchetImport
{
    /// <summary>
    /// The "Map and cutscenes" page: fly around in a map, play its cutscenes in place, click on
    /// what stands there, and export one, some or all of the cutscenes, objects and paths.
    /// </summary>
    internal sealed class RCMapPage
    {
        private const string SoundFolderKey = "RatchetImport.SoundFolder";
        private const float RowHeight = 34f;
        private const float HeaderHeight = 22f;

        private sealed class Row
        {
            /// <summary>Null for a heading.</summary>
            public RCCutsceneRef scene;
            public string title;
            public bool selected;
        }

        /// <summary>What the page needs from the window around it.</summary>
        public Action repaint;
        public Action<string> openLevel;
        public Action drawSettings;
        public Func<List<string>> levelEngines;
        public Func<string, string> levelTitle;

        public string status = "";
        public MessageType statusType = MessageType.Info;

        private RCEngineFile engine;
        private Stream vram;
        private RCImportSettings settings;
        private RCSceneOptions sceneOptions;
        private RCPreviewCache cache;
        private bool placeInScene;

        private RCLevelView view;
        private bool viewFailed;
        private readonly RCViewOptions viewOptions = new RCViewOptions();
        private RCActorModels models;

        // The list
        private readonly List<Row> rows = new List<Row>();
        private readonly List<Row> shown = new List<Row>();
        private string listedFor;
        private bool allMaps;
        private string filter = "";
        private Vector2 scroll;

        // What the list shows: cutscenes, objects or paths
        private const int CutsceneList = 0, ObjectList = 1, SplineList = 2, ShipList = 3;
        private int list;
        private readonly List<RCMapItem> found = new List<RCMapItem>();
        private string foundFor;
        private Vector2 itemScroll;
        private float itemListHeight = 400f;
        private bool placeItems = true;

        private const string JoinKey = "RatchetImport.JoinSplines";
        private bool joinSplines = true;
        private const string ShipKey = "RatchetImport.SplinesForShips";
        private bool splinesForShips = true;

        // Playing
        private RCCutsceneRef current;
        private RCCutsceneRef startWhenOpen;
        private bool playing;
        private float time;
        private float speed = 1f;
        private int armor;
        private bool allArmors = true;
        private string soundFolder;
        private bool soundOn = true;
        private string language = "speech_e";
        private List<string> sounds = new List<string>();
        private readonly RCSoundPlayer player = new RCSoundPlayer();

        // Flying
        private readonly HashSet<KeyCode> held = new HashSet<KeyCode>();
        private float flySpeed = 25f;
        private bool looking;
        private double lastUpdate;

        // ------------------------------------------------------------- driving

        public void Draw(RCEngineFile level, Stream levelVram, RCImportSettings importSettings, RCSceneOptions scenes,
            RCPreviewCache previewCache, bool place)
        {
            Attach(level, levelVram, importSettings, scenes, previewCache);
            placeInScene = place;

            // Building takes a while and shows a progress bar, which must not happen in the
            // middle of laying out the window.
            if (view == null && !viewFailed && Event.current.type == EventType.Repaint)
                EditorApplication.delayCall += Open;

            DrawHeader();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(330f)))
                {
                    DrawListTabs();
                    if (list == CutsceneList)
                    {
                        DrawListTools();
                        DrawList();
                    }
                    else
                    {
                        DrawItemTools();
                        DrawItems();
                    }
                }

                GUILayout.Space(4f);

                using (new EditorGUILayout.VerticalScope())
                {
                    DrawView();
                    DrawChosen();
                    DrawPlayer();
                    DrawExportOptions();
                    drawSettings();
                }
            }
        }

        private void Attach(RCEngineFile level, Stream levelVram, RCImportSettings importSettings, RCSceneOptions scenes,
            RCPreviewCache previewCache)
        {
            settings = importSettings;
            sceneOptions = scenes;
            cache = previewCache;

            if (engine != level)
            {
                Close();
                engine = level;
                vram = levelVram;
            }

            if (soundFolder == null)
                soundFolder = EditorPrefs.GetString(SoundFolderKey, "");
        }

        /// <summary>Called all the time by the window, also when nothing is drawn.</summary>
        public void Update(bool visible)
        {
            double now = EditorApplication.timeSinceStartup;
            float delta = Mathf.Min(0.1f, (float) (now - lastUpdate));
            lastUpdate = now;

            if (!visible)
            {
                Pause();
                held.Clear();
                return;
            }

            if (player.Update() && playing)
                StartSound();

            if (view == null)
                return;

            if (playing && view.Scene != null)
            {
                time += delta * speed;
                float length = view.Scene.Duration;

                if (time >= length)
                {
                    time = length;
                    Pause();
                }

                view.SetTime(time);
                repaint();
            }

            if (held.Count > 0 && !view.FollowingScene)
            {
                Fly(delta);
                repaint();
            }
        }

        /// <summary>Lets go of everything that belongs to the open level.</summary>
        public void Close()
        {
            Pause();
            player.Dispose();
            if (view != null)
                view.Dispose();
            view = null;
            viewFailed = false;
            models = null;
            engine = null;
            vram = null;
            current = null;
            sounds.Clear();
            held.Clear();
            looking = false;
            found.Clear();
            foundFor = null;
        }

        private void Open()
        {
            if (view != null || viewFailed || engine == null)
                return;

            RCLevelView built = null;
            try
            {
                built = new RCLevelView(engine, vram, settings, cache);
                joinSplines = EditorPrefs.GetBool(JoinKey, true);
                splinesForShips = EditorPrefs.GetBool(ShipKey, true);
                built.ListSplines(joinSplines);
                models = new RCActorModels(engine);
                RefreshList();
            }
            catch (Exception e)
            {
                viewFailed = true;
                Debug.LogException(e);
                Say("The map could not be shown: " + e.Message, MessageType.Error);
            }

            view = built;

            if (view != null && startWhenOpen != null)
                Play(startWhenOpen);
            startWhenOpen = null;
            repaint();
        }

        private void Say(string text, MessageType type)
        {
            status = text;
            statusType = type;
        }

        // -------------------------------------------------------------- header

        private void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                List<string> levels = levelEngines();
                int at = levels.IndexOf(engine.enginePath);

                using (new EditorGUI.DisabledScope(levels.Count < 2))
                {
                    if (GUILayout.Button(new GUIContent("◀", "Previous map"), GUILayout.Width(28f)))
                        Later(() => openLevel(levels[(Mathf.Max(at, 0) + levels.Count - 1) % levels.Count]));
                    if (GUILayout.Button(new GUIContent("▶", "Next map"), GUILayout.Width(28f)))
                        Later(() => openLevel(levels[(at + 1) % levels.Count]));
                }

                GUILayout.Label(levelTitle(engine.enginePath), EditorStyles.largeLabel);
                GUILayout.FlexibleSpace();

                Toggle(ref viewOptions.terrain, "Terrain");
                Toggle(ref viewOptions.ties, "Ties");
                Toggle(ref viewOptions.shrubs, "Shrubs");
                Toggle(ref viewOptions.mobies, "Mobies");
                Toggle(ref viewOptions.sky, "Sky");
                Toggle(ref viewOptions.fog, "Fog");
                Toggle(ref viewOptions.splines, "Splines");
            }
        }

        private static void Toggle(ref bool value, string label)
        {
            value = GUILayout.Toggle(value, label, EditorStyles.miniButton, GUILayout.Width(56f));
        }

        /// <summary>For things that show dialogs or swap the level, which upsets a window that is being laid out.</summary>
        private void Later(Action action)
        {
            EditorApplication.delayCall += () =>
            {
                action();
                repaint();
            };
        }

        // ---------------------------------------------------------------- list

        private void RefreshList()
        {
            string key = allMaps ? "*" : engine.enginePath;
            if (listedFor == key)
                return;

            listedFor = key;
            rows.Clear();
            scroll = Vector2.zero;

            List<string> levels = levelEngines();
            var wanted = new List<string>();
            if (allMaps)
                wanted.AddRange(levels);
            if (!wanted.Contains(engine.enginePath))
                wanted.Add(engine.enginePath);

            try
            {
                for (int i = 0; i < wanted.Count; i++)
                {
                    if (allMaps && EditorUtility.DisplayCancelableProgressBar("Looking for cutscenes", levelTitle(wanted[i]), (float) i / wanted.Count))
                        break;

                    try
                    {
                        AddRows(levelTitle(wanted[i]), ScenesOf(wanted[i]));
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Moby Importer] " + wanted[i] + " was skipped: " + e.Message);
                    }
                }

                if (engine.game == RCGame.RaC3)
                    AddRows("Shared by all maps", RCCutscene.Shared(engine.GlobalDirectory, engine.game));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private List<RCCutsceneRef> ScenesOf(string enginePath)
        {
            List<RCCutsceneRef> scenes = RCCutscene.InLevel(enginePath, engine.game);
            scenes.AddRange(RCDropship.Find(enginePath == engine.enginePath ? engine : RCEngineFile.Load(enginePath)));
            return scenes;
        }

        private void AddRows(string heading, List<RCCutsceneRef> scenes)
        {
            if (scenes.Count == 0)
                return;

            rows.Add(new Row { title = heading });
            foreach (RCCutsceneRef scene in scenes)
                rows.Add(new Row { scene = scene, title = scene.Title });
        }

        private void DrawListTools()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField);
                bool all = GUILayout.Toggle(allMaps, new GUIContent("All maps", "List the cutscenes of every map, under the map's name."),
                    EditorStyles.toolbarButton, GUILayout.Width(70f));
                if (all != allMaps)
                {
                    allMaps = all;
                    if (view != null)
                        Later(RefreshList);
                }
            }

            shown.Clear();
            Row heading = null;
            foreach (Row row in rows)
            {
                if (row.scene == null)
                {
                    heading = row;
                    continue;
                }

                if (filter.Length > 0 && !Matches(row.title) && !Matches(row.scene.actors) && !Matches(heading.title))
                    continue;

                if (heading != null && !shown.Contains(heading))
                    shown.Add(heading);
                shown.Add(row);
            }

            List<RCCutsceneRef> ticked = Scenes(rows, true);
            List<RCCutsceneRef> listed = Scenes(shown, false);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("All", EditorStyles.miniButtonLeft))
                    shown.ForEach(r => r.selected = true);
                if (GUILayout.Button("None", EditorStyles.miniButtonRight))
                    rows.ForEach(r => r.selected = false);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                Color before = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);

                using (new EditorGUI.DisabledScope(ticked.Count == 0 || view == null))
                {
                    if (GUILayout.Button("Export " + ticked.Count + " ticked", GUILayout.Height(26f)))
                        Later(() => Export(ticked));
                }

                using (new EditorGUI.DisabledScope(listed.Count == 0 || view == null))
                {
                    if (GUILayout.Button("Export all " + listed.Count, GUILayout.Height(26f)))
                        Later(() => Export(listed));
                }

                GUI.backgroundColor = before;
            }
        }

        private bool Matches(string text)
        {
            return text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static List<RCCutsceneRef> Scenes(List<Row> from, bool tickedOnly)
        {
            var result = new List<RCCutsceneRef>();
            foreach (Row row in from)
            {
                if (row.scene != null && (row.selected || !tickedOnly))
                    result.Add(row.scene);
            }

            return result;
        }

        private void DrawList()
        {
            Rect area = GUILayoutUtility.GetRect(330f, 330f, 60f, 10000f);
            GUI.Box(area, GUIContent.none, EditorStyles.helpBox);

            float height = 0f;
            foreach (Row row in shown)
                height += row.scene == null ? HeaderHeight : RowHeight;

            scroll = GUI.BeginScrollView(area, scroll, new Rect(0f, 0f, area.width - 18f, height));
            float y = 0f;

            foreach (Row row in shown)
            {
                var rect = new Rect(0f, y, area.width - 18f, row.scene == null ? HeaderHeight : RowHeight);
                y += rect.height;

                if (rect.yMax < scroll.y || rect.y > scroll.y + area.height)
                    continue;

                if (row.scene == null)
                {
                    EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.22f));
                    GUI.Label(new Rect(6f, rect.y + 2f, rect.width - 8f, 18f), row.title, EditorStyles.boldLabel);
                    continue;
                }

                if (row.scene == current)
                    EditorGUI.DrawRect(rect, new Color(0.24f, 0.37f, 0.59f, 0.55f));

                var tick = new Rect(5f, rect.y + 9f, 16f, 16f);
                row.selected = EditorGUI.Toggle(tick, row.selected);
                GUI.Label(new Rect(26f, rect.y + 1f, rect.width - 28f, 17f), row.title);
                GUI.Label(new Rect(26f, rect.y + 16f, rect.width - 28f, 16f),
                    new GUIContent(row.scene.actors, row.scene.actors), EditorStyles.miniLabel);

                if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition)
                    && !tick.Contains(Event.current.mousePosition))
                {
                    RCCutsceneRef scene = row.scene;
                    Later(() => Play(scene));
                    Event.current.Use();
                }
            }

            GUI.EndScrollView();

            if (shown.Count == 0 && view != null)
                GUI.Label(new Rect(area.x + 8f, area.y + 6f, area.width - 16f, 32f),
                    rows.Count == 0 ? "No cutscenes here." : "Nothing matches the search.", EditorStyles.wordWrappedMiniLabel);
        }

        // ---------------------------------------------------- objects and paths

        private void DrawListTabs()
        {
            int picked = GUILayout.Toolbar(list, new[]
            {
                "Cutscenes",
                view == null ? "Objects" : "Objects (" + view.objects.Count + ")",
                view == null ? "Splines" : "Splines (" + view.splines.Count + ")",
                view == null ? "Ships" : "Ships (" + view.ships.Count + ")"
            });

            if (picked != list)
                ShowList(picked);
        }

        private void ShowList(int which)
        {
            if (list == which)
                return;

            list = which;
            filter = "";
            itemScroll = Vector2.zero;
            GUIUtility.keyboardControl = 0;
            if (list == SplineList)
                viewOptions.splines = true;
        }

        private List<RCMapItem> Items
        {
            get { return list == ObjectList ? view.objects : list == ShipList ? view.ships : view.splines; }
        }

        private void DrawItemTools()
        {
            filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField);
            FindItems();

            List<RCMapItem> all = view == null ? found : Items;
            List<RCMapItem> ticked = all.FindAll(i => i.ticked);
            string what = list == ObjectList ? "objects" : list == ShipList ? "ships" : "splines";

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("All", EditorStyles.miniButtonLeft))
                    found.ForEach(i => i.ticked = true);
                if (GUILayout.Button("None", EditorStyles.miniButtonRight))
                    all.ForEach(i => i.ticked = false);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                Color before = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);

                using (new EditorGUI.DisabledScope(ticked.Count == 0))
                {
                    if (GUILayout.Button("Export " + ticked.Count + " ticked", GUILayout.Height(26f)))
                        Later(() => ExportItems(ticked));
                }

                using (new EditorGUI.DisabledScope(found.Count == 0))
                {
                    if (GUILayout.Button(new GUIContent("Export all " + found.Count, "All the " + what + " in the list below. Search to list fewer."),
                            GUILayout.Height(26f)))
                    {
                        var listed = new List<RCMapItem>(found);
                        Later(() => ExportItems(listed));
                    }
                }

                GUI.backgroundColor = before;
            }

            if (list == SplineList)
                DrawJoinTools(ticked);

            placeItems = EditorGUILayout.ToggleLeft(new GUIContent("Put them in the open scene, where they stand in the map",
                "Under an object with the map's name. Without this only the prefabs are made."), placeItems);
        }

        /// <summary>Several paths as one: the ones that belong together by themselves, or the ticked ones.</summary>
        private void DrawJoinTools(List<RCMapItem> ticked)
        {
            using (new EditorGUI.DisabledScope(ticked.Count < 2))
            {
                RCMapItem first = null;
                foreach (RCMapItem item in ticked)
                {
                    if (first == null || item.tickedAs < first.tickedAs)
                        first = item;
                }

                string label = ticked.Count < 2 ? "Tick two or more to export them as one"
                    : "Export ticked as ONE, starting with " + first.title;
                if (GUILayout.Button(new GUIContent(label, "One spline through all the ticked ones, in the order you ticked them. "
                        + "The start, the order and the direction can be changed afterwards in the Inspector."), GUILayout.Height(22f)))
                    Later(() => ExportJoined(ticked));
            }

            bool ships = EditorGUILayout.ToggleLeft(new GUIContent("Two joined ones become a dropship's way in and out",
                "Exported as two splines of their own with a DropshipRoute: the ship flies in, stops, drops its enemies and leaves. "
                + "Speed, waiting and enemies are set in the Inspector. Without this they become one plain spline."), splinesForShips);
            if (ships != splinesForShips)
            {
                splinesForShips = ships;
                EditorPrefs.SetBool(ShipKey, ships);
            }

            bool join = EditorGUILayout.ToggleLeft(new GUIContent("Join those that belong together",
                "Where one ends just where the next begins, such as the way a ship comes and the way it leaves."), joinSplines);
            if (join == joinSplines)
                return;

            joinSplines = join;
            EditorPrefs.SetBool(JoinKey, join);
            Later(() =>
            {
                if (view != null)
                    view.ListSplines(join);
                foundFor = null;
            });
        }

        /// <summary>One spline of several, in the order they were ticked.</summary>
        public List<GameObject> ExportJoined(List<RCMapItem> items)
        {
            var paths = new List<RCSpline>();
            var inOrder = new List<RCMapItem>(items);
            inOrder.Sort((a, b) => a.tickedAs.CompareTo(b.tickedAs));

            foreach (RCMapItem item in inOrder)
            {
                if (item.spline.parts != null)
                    paths.AddRange(item.spline.parts);
                else
                    paths.Add(item.spline);
            }

            return paths.Count < 2 ? new List<GameObject>() : ExportItems(new List<RCMapItem> { RCLevelView.Item(RCSpline.Join(paths)) });
        }

        /// <summary>Searches again only when something has changed; a map can hold thousands of objects.</summary>
        private void FindItems()
        {
            string key = view == null ? null : list + filter;
            if (key == foundFor)
                return;

            foundFor = key;
            found.Clear();
            if (view == null)
                return;

            foreach (RCMapItem item in Items)
            {
                if (filter.Length == 0 || Matches(item.title) || Matches(item.detail))
                    found.Add(item);
            }
        }

        private void DrawItems()
        {
            Rect area = GUILayoutUtility.GetRect(330f, 330f, 60f, 10000f);
            GUI.Box(area, GUIContent.none, EditorStyles.helpBox);
            if (Event.current.type == EventType.Repaint)
                itemListHeight = area.height;

            itemScroll = GUI.BeginScrollView(area, itemScroll, new Rect(0f, 0f, area.width - 18f, found.Count * RowHeight));
            int first = Mathf.Max(0, Mathf.FloorToInt(itemScroll.y / RowHeight));
            int last = Mathf.Min(found.Count, first + Mathf.CeilToInt(area.height / RowHeight) + 1);

            for (int i = first; i < last; i++)
            {
                RCMapItem item = found[i];
                var rect = new Rect(0f, i * RowHeight, area.width - 18f, RowHeight);

                if (view != null && item == view.Chosen)
                    EditorGUI.DrawRect(rect, new Color(0.24f, 0.37f, 0.59f, 0.55f));

                var tick = new Rect(5f, rect.y + 9f, 16f, 16f);
                item.ticked = EditorGUI.Toggle(tick, item.ticked);
                GUI.Label(new Rect(26f, rect.y + 1f, rect.width - 28f, 17f), item.title);
                GUI.Label(new Rect(26f, rect.y + 16f, rect.width - 28f, 16f), item.detail, EditorStyles.miniLabel);

                if (view != null && Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition)
                    && !tick.Contains(Event.current.mousePosition))
                {
                    view.Chosen = item;
                    LookAt(item);
                    repaint();
                    Event.current.Use();
                }
            }

            GUI.EndScrollView();

            if (found.Count == 0 && view != null)
                GUI.Label(new Rect(area.x + 8f, area.y + 6f, area.width - 16f, 32f),
                    filter.Length > 0 ? "Nothing matches the search." : list == ObjectList ? "No objects here."
                        : list == ShipList ? "The Galactic Rangers' dropship does not stop on this map." : "No splines here.",
                    EditorStyles.wordWrappedMiniLabel);
        }

        private void LookAt(RCMapItem item)
        {
            if (item.ship != null)
            {
                // Its own path is always shown
            }
            else if (item.spline != null)
                viewOptions.splines = true;
            else if (item.kind == RCModelKind.Moby)
                viewOptions.mobies = true;
            else if (item.kind == RCModelKind.Tie)
                viewOptions.ties = true;
            else
                viewOptions.shrubs = true;

            Pause();
            view.Focus(item);
        }

        /// <summary>What was clicked in the picture. With Ctrl it is ticked too, or unticked.</summary>
        private void Click(Rect rect, Vector2 mouse, bool tick)
        {
            RCMapItem item = view.Pick(rect, mouse);
            view.Chosen = item;
            if (item == null)
                return;

            if (tick)
                item.ticked = !item.ticked;

            ShowList(item.spline != null ? SplineList : ObjectList);
            FindItems();
            if (!found.Contains(item))
            {
                filter = "";
                FindItems();
            }

            // Scrolled so that it is in the middle of the list.
            itemScroll.y = Mathf.Max(0f, found.IndexOf(item) * RowHeight - itemListHeight * 0.5f);
        }

        /// <summary>The line under the picture about what was clicked.</summary>
        private void DrawChosen()
        {
            RCMapItem item = view == null ? null : view.Chosen;

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                if (item == null)
                {
                    GUILayout.Label("Click on something in the map to export only that.", EditorStyles.miniLabel, GUILayout.Height(20f));
                    return;
                }

                GUILayout.Label(item.title, EditorStyles.boldLabel, GUILayout.Height(20f));
                GUILayout.Label(item.detail, EditorStyles.miniLabel, GUILayout.Height(20f));
                GUILayout.FlexibleSpace();

                if (GUILayout.Button("Look at", GUILayout.Width(60f), GUILayout.Height(20f)))
                    LookAt(item);

                item.ticked = GUILayout.Toggle(item.ticked, new GUIContent("Tick", "Tick several and export them together. Ctrl + click in the map does the same."),
                    GUILayout.Width(44f));

                Color before = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);
                if (GUILayout.Button(item.ship != null ? "Export this ship" : item.spline != null ? "Export this spline" : "Export this object", GUILayout.Width(150f), GUILayout.Height(20f)))
                    Later(() => ExportItems(new List<RCMapItem> { item }));
                GUI.backgroundColor = before;
            }
        }

        /// <summary>
        /// Exports objects or paths from the open map. Returns them as they stand in the scene, or
        /// the prefabs when they are not placed.
        /// </summary>
        public List<GameObject> ExportItems(List<RCMapItem> items)
        {
            var made = new List<GameObject>();
            if (engine == null || items.Count == 0)
                return made;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Say("Leave play mode first.", MessageType.Warning);
                return made;
            }

            Pause();
            var ships = new List<RCShipStop>();
            var paths = new List<RCSpline>();
            var things = new List<(RCModelKind, RCPlacement)>();
            foreach (RCMapItem item in items)
            {
                if (item.ship != null)
                    ships.Add(item.ship);
                else if (item.spline != null)
                    paths.Add(item.spline);
                else
                    things.Add((item.kind, item.placement));
            }

            try
            {
                int placed = 0, failed = 0;
                bool stopped = false;
                var warnings = new List<string>();

                if (things.Count > 0)
                {
                    RCSceneResult result = RCSceneBuilder.AddObjects(engine, vram, settings, sceneOptions, things, placeItems, made);
                    placed += result.placed;
                    failed = result.failed;
                    stopped = result.cancelled;
                    warnings = result.warnings;
                }

                if (paths.Count > 0)
                    placed += RCSplineBuilder.Export(engine, paths, settings, sceneOptions, placeItems, splinesForShips, made);

                if (ships.Count > 0)
                    placed += RCShips.Export(engine, ships, settings, sceneOptions, placeItems, made);

                foreach (string warning in warnings)
                    Debug.LogWarning("[Moby Importer] " + warning);

                string what = items.Count == 1 ? items[0].title : items.Count + (ships.Count > 0 ? " ships" : things.Count == 0 ? " splines" : " objects");
                int there = made.Count - placed;
                Say(stopped ? "Stopped." : (made.Count == 0 ? "Could not export " : "Exported ") + what + " to " + settings.outputFolder + "."
                    + (!placeItems ? "" : placed > 0 ? " " + placed + " put in the open scene under " + engine.assetFolder + ". Save the scene to keep "
                        + (placed == 1 ? "it." : "them.") : "")
                    + (placeItems && there > 0 ? " " + there + " stood there already." : "")
                    + (failed > 0 ? " " + failed + " model(s) failed, see the console." : "")
                    + (warnings.Count > 0 && failed == 0 ? " " + warnings.Count + " warning(s) in the console." : "")
                    + (things.Count == 0 || settings.importTextures ? "" : " Without textures: \"Import textures\" is off."),
                    failed > 0 || made.Count == 0 ? MessageType.Warning : MessageType.Info);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Say("The export failed: " + e.Message, MessageType.Error);
            }

            if (made.Count > 0)
            {
                Selection.objects = made.ToArray();
                EditorGUIUtility.PingObject(made[0]);
                if (placeItems && SceneView.lastActiveSceneView != null)
                    SceneView.lastActiveSceneView.FrameSelected();
            }

            return made;
        }

        // ------------------------------------------------------------- playing

        private void Play(RCCutsceneRef scene)
        {
            if (view == null || engine == null)
                return;

            // A scene from another map plays in that map.
            if (scene.levelEngine != null && scene.levelEngine != engine.enginePath)
            {
                startWhenOpen = scene;
                openLevel(scene.levelEngine);
                return;
            }

            try
            {
                Pause();
                EditorUtility.DisplayProgressBar("Opening the cutscene", scene.Title, 0.4f);
                List<string> missing = view.SetScene(RCCutscene.Load(scene, engine), models, Armor());
                current = scene;
                view.followScene = true;
                Say(missing.Count > 0 ? "No model was found for: " + string.Join(", ", missing) : "", MessageType.Warning);
                LoadSound();
                time = 0f;
                playing = true;
            }
            catch (Exception e)
            {
                current = null;
                view.SetScene(null, models, null);
                Debug.LogException(e);
                Say("That cutscene could not be read: " + e.Message, MessageType.Error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private RCMobyEntry Armor()
        {
            return armor < models.Armors.Count ? models.Armors[armor] : null;
        }

        private void Pause()
        {
            playing = false;
            player.Stop();
        }

        private void Resume()
        {
            if (time >= view.Scene.Duration - 0.01f)
                time = 0f;
            playing = true;
            StartSound();
        }

        private void StartSound()
        {
            player.Stop();
            if (soundOn && speed == 1f)
                player.Play(time);
        }

        private void LoadSound()
        {
            sounds = FindSounds(current);
            player.Load(Sound(sounds));
        }

        private List<string> FindSounds(RCCutsceneRef scene)
        {
            List<string> found = RCSound.Find(scene, soundFolder);

            if (found.Count == 0 && soundFolder.Length == 0 && scene.kind != RCCutsceneKind.Takeoff && scene.kind != RCCutsceneKind.Dropoff)
            {
                string guess = RCSound.GuessFolder();
                if (guess != null)
                {
                    SetSoundFolder(guess);
                    found = RCSound.Find(scene, soundFolder);
                }
            }

            return found;
        }

        /// <summary>The file in the chosen language, or the first there is.</summary>
        private string Sound(List<string> files)
        {
            return files.Count == 0 ? null : files.Find(f => Path.GetFileNameWithoutExtension(f) == language) ?? files[0];
        }

        private void SetSoundFolder(string folder)
        {
            soundFolder = folder;
            EditorPrefs.SetString(SoundFolderKey, folder);
        }

        private void DrawPlayer()
        {
            bool ready = view != null && view.Scene != null;

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!ready))
                {
                    if (GUILayout.Button(playing ? "Pause" : "Play", GUILayout.Width(56f)))
                    {
                        if (playing)
                            Pause();
                        else
                            Resume();
                    }

                    float length = ready ? view.Scene.Duration : 0f;
                    EditorGUI.BeginChangeCheck();
                    float moved = GUILayout.HorizontalSlider(time, 0f, Mathf.Max(length, 0.01f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        time = moved;
                        view.SetTime(time);
                        if (playing)
                            StartSound();
                    }

                    GUILayout.Label(string.Format("{0:0.0} / {1:0.0} s", ready ? time : 0f, length), EditorStyles.miniLabel, GUILayout.Width(86f));

                    if (GUILayout.Button(new GUIContent("Close scene", "Back to only the map."), GUILayout.Width(84f)))
                    {
                        Pause();
                        player.Load(null);
                        view.SetScene(null, models, null);
                        current = null;
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!ready))
                {
                    if (ready)
                    {
                        bool follow = GUILayout.Toggle(view.followScene, new GUIContent("Scene camera",
                            "Off: fly around freely while the scene plays."), EditorStyles.miniButton, GUILayout.Width(96f));
                        if (follow != view.followScene)
                        {
                            if (follow)
                                view.followScene = true;
                            else
                                view.TakeOverCamera();
                        }
                    }
                    else
                    {
                        GUILayout.Toggle(true, "Scene camera", EditorStyles.miniButton, GUILayout.Width(96f));
                    }
                }

                GUILayout.Label("Speed", EditorStyles.miniLabel, GUILayout.Width(36f));
                float chosen = EditorGUILayout.IntPopup(Mathf.RoundToInt(speed * 100f), new[] { "0.25x", "0.5x", "1x", "2x" },
                    new[] { 25, 50, 100, 200 }, GUILayout.Width(58f)) / 100f;
                if (chosen != speed)
                {
                    speed = chosen;
                    if (playing)
                        StartSound();
                }

                bool sound = GUILayout.Toggle(soundOn, new GUIContent("Sound", "Only at normal speed."), EditorStyles.miniButton, GUILayout.Width(52f));
                if (sound != soundOn)
                {
                    soundOn = sound;
                    if (playing)
                        StartSound();
                }

                if (sounds.Count > 0)
                {
                    int at = Mathf.Max(0, sounds.IndexOf(Sound(sounds)));
                    int picked = EditorGUILayout.Popup(at, sounds.ConvertAll(RCSound.Label).ToArray(), GUILayout.Width(130f));
                    if (picked != at)
                    {
                        language = Path.GetFileNameWithoutExtension(sounds[picked]);
                        player.Load(sounds[picked]);
                    }
                }
                else if (ready)
                {
                    GUILayout.Label("no sound found", EditorStyles.miniLabel, GUILayout.Width(90f));
                }

                GUILayout.FlexibleSpace();

                using (new EditorGUI.DisabledScope(!ready))
                {
                    Color before = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.40f, 0.72f, 0.42f);
                    if (GUILayout.Button("Export this cutscene", GUILayout.Width(150f)))
                    {
                        var one = new List<RCCutsceneRef> { current };
                        Later(() => Export(one));
                    }

                    GUI.backgroundColor = before;
                }
            }
        }

        private void DrawExportOptions()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Sound folder", "The game's own ps3data folder, with level1/scene[0]/speech_e.xvag "
                    + "and so on. Speech is not part of the extracted archive."), GUILayout.Width(80f));
                string typed = EditorGUILayout.DelayedTextField(soundFolder);
                if (GUILayout.Button("Pick", GUILayout.Width(44f)))
                {
                    string picked = EditorUtility.OpenFolderPanel("The game's ps3data folder", soundFolder, "");
                    if (!string.IsNullOrEmpty(picked))
                        typed = picked;
                }

                if (typed != soundFolder)
                {
                    SetSoundFolder(typed);
                    if (current != null)
                        LoadSound();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                List<RCMobyEntry> armors = models == null ? new List<RCMobyEntry>() : models.Armors;
                EditorGUILayout.LabelField("Ratchet wears", GUILayout.Width(80f));

                using (new EditorGUI.DisabledScope(armors.Count == 0))
                {
                    int picked = EditorGUILayout.Popup(armor, armors.ConvertAll(a => "Armor " + a.modelId).ToArray(), GUILayout.Width(90f));
                    if (picked != armor && armors.Count > 0)
                    {
                        armor = picked;
                        if (view.Scene != null)
                        {
                            view.SetScene(view.Scene, models, Armor());
                            view.SetTime(time);
                        }
                    }
                }

                allArmors = GUILayout.Toggle(allArmors, new GUIContent("Export the other armors too",
                    "Added below Ratchet, switched off. They share his skeleton, so to change armor switch his renderer off and one of them on."));
                GUILayout.FlexibleSpace();
            }
        }

        // ---------------------------------------------------------------- view

        private void DrawView()
        {
            Rect rect = GUILayoutUtility.GetRect(100f, 10000f, 160f, 10000f);

            if (view == null)
            {
                GUI.Box(rect, viewFailed ? "The map could not be shown." : "Opening the map ...", EditorStyles.helpBox);
                return;
            }

            CopyOptions(viewOptions, view.options);
            HandleInput(rect);
            view.Draw(rect);

            string title = levelTitle(engine.enginePath);
            if (view.Scene != null)
                title = (current.IsGlobal ? "" : title + "   ·   ") + current.Title;

            Shadowed(new Rect(rect.x + 8f, rect.y + 6f, rect.width - 16f, 20f), title, EditorStyles.boldLabel);
            Shadowed(new Rect(rect.x + 8f, rect.yMax - 20f, rect.width - 16f, 16f), view.FollowingScene
                ? "drag to look around yourself"
                : string.Format("click to choose   ·   drag to look   ·   hold right button + WASD, Q/E to fly   ·   scroll: speed {0:0}   ·   Shift: faster", flySpeed),
                EditorStyles.miniLabel);
        }

        private static void Shadowed(Rect rect, string text, GUIStyle style)
        {
            Color before = GUI.contentColor;
            GUI.contentColor = Color.black;
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, style);
            GUI.contentColor = Color.white;
            GUI.Label(rect, text, style);
            GUI.contentColor = before;
        }

        private static void CopyOptions(RCViewOptions from, RCViewOptions to)
        {
            to.terrain = from.terrain;
            to.ties = from.ties;
            to.shrubs = from.shrubs;
            to.mobies = from.mobies;
            to.sky = from.sky;
            to.fog = from.fog;
            to.splines = from.splines;
        }

        /// <summary>The same controls as Unity's own Scene view.</summary>
        private void HandleInput(Rect rect)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID("RCMapView".GetHashCode(), FocusType.Keyboard, rect);

            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (!rect.Contains(e.mousePosition))
                        return;
                    GUIUtility.hotControl = id;
                    GUIUtility.keyboardControl = id;
                    looking = true;
                    pressed = e.mousePosition;
                    dragged = false;
                    e.Use();
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id)
                        return;

                    // A hand that shakes a little is still a click.
                    if (!dragged && Vector2.Distance(e.mousePosition, pressed) < 4f)
                    {
                        e.Use();
                        return;
                    }

                    dragged = true;
                    view.TakeOverCamera();

                    if (e.button == 2)
                    {
                        view.position += view.Rotation * new Vector3(-e.delta.x, e.delta.y, 0f) * (flySpeed * 0.002f);
                    }
                    else
                    {
                        view.yaw += e.delta.x * 0.2f;
                        view.pitch = Mathf.Clamp(view.pitch + e.delta.y * 0.2f, -89f, 89f);
                    }

                    repaint();
                    e.Use();
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id)
                        return;
                    GUIUtility.hotControl = 0;
                    looking = false;
                    if (e.button == 0 && !dragged && held.Count == 0)
                        Click(rect, e.mousePosition, e.control || e.command);
                    held.Clear();
                    repaint();
                    e.Use();
                    break;

                case EventType.ScrollWheel:
                    if (!rect.Contains(e.mousePosition))
                        return;
                    flySpeed = Mathf.Clamp(flySpeed * (1f - e.delta.y * 0.05f), 1f, 400f);
                    repaint();
                    e.Use();
                    break;

                case EventType.KeyDown:
                    if (!looking || !IsFlyKey(e.keyCode))
                        return;
                    view.TakeOverCamera();
                    held.Add(e.keyCode);
                    e.Use();
                    break;

                case EventType.KeyUp:
                    if (held.Remove(e.keyCode))
                        e.Use();
                    break;
            }

            if (looking)
                fast = e.shift;
        }

        private bool fast;
        private bool dragged;
        private Vector2 pressed;

        private static bool IsFlyKey(KeyCode key)
        {
            return key == KeyCode.W || key == KeyCode.A || key == KeyCode.S || key == KeyCode.D || key == KeyCode.Q || key == KeyCode.E;
        }

        private void Fly(float delta)
        {
            var move = new Vector3((held.Contains(KeyCode.D) ? 1f : 0f) - (held.Contains(KeyCode.A) ? 1f : 0f),
                (held.Contains(KeyCode.E) ? 1f : 0f) - (held.Contains(KeyCode.Q) ? 1f : 0f),
                (held.Contains(KeyCode.W) ? 1f : 0f) - (held.Contains(KeyCode.S) ? 1f : 0f));
            view.position += view.Rotation * move * (flySpeed * (fast ? 4f : 1f) * delta);
        }

        // ----------------------------------------------------------- exporting

        /// <summary>Exports scenes from any maps, keeping only one other map in memory at a time.</summary>
        public List<string> Export(List<RCCutsceneRef> scenes)
        {
            List<string> prefabs = ExportFiles(scenes);
            Show(prefabs);
            return prefabs;
        }

        /// <summary>
        /// Exports the level's own cutscenes and puts them in the open scene, under the level, so
        /// they stand where they happen. Ones that are there already are left alone.
        /// Returns the "Cutscenes" object, or null if the level has none.
        /// </summary>
        public GameObject AddToLevel(RCEngineFile level, Stream levelVram, RCImportSettings importSettings, RCSceneOptions scenes,
            RCPreviewCache previewCache)
        {
            Attach(level, levelVram, importSettings, scenes, previewCache);

            List<RCCutsceneRef> found = ScenesOf(engine.enginePath);
            if (found.Count == 0)
            {
                Say(engine.assetFolder + " has no cutscenes of its own.", MessageType.Info);
                return null;
            }

            List<string> prefabs = ExportFiles(found);
            if (prefabs.Count == 0)
                return null;

            Transform root = RCSceneBuilder.FindLevel(engine);
            Transform home = root == null ? null : root.Find("Cutscenes");
            if (root == null)
            {
                foreach (GameObject go in SceneManager.GetActiveScene().GetRootGameObjects())
                {
                    if (go.name == "Cutscenes")
                        home = go.transform;
                }
            }

            if (home == null)
            {
                home = new GameObject("Cutscenes").transform;
                Undo.RegisterCreatedObjectUndo(home.gameObject, "Add cutscenes");
                home.SetParent(root, false);
            }

            var present = new HashSet<string>();
            foreach (Transform child in home)
                present.Add(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(child.gameObject));

            // Only one is on, or they would all start at once.
            bool first = present.Count == 0;
            int added = 0;

            foreach (string path in prefabs)
            {
                if (present.Contains(path))
                    continue;

                var instance = (GameObject) PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path), home);
                Undo.RegisterCreatedObjectUndo(instance, "Add " + instance.name);

                // The level is turned already, or not, and the scene has to follow it.
                if (root != null)
                    instance.transform.localRotation = Quaternion.identity;

                instance.SetActive(first);
                first = false;
                added++;
            }

            EditorSceneManager.MarkSceneDirty(home.gameObject.scene);
            Say(status + " " + added + " put under " + (root == null ? "" : root.name + "/") + "Cutscenes in the open scene"
                + (added < prefabs.Count ? ", the others were there already." : "."), statusType);
            return home.gameObject;
        }

        private List<string> ExportFiles(List<RCCutsceneRef> scenes)
        {
            var prefabs = new List<string>();
            if (engine == null || scenes.Count == 0)
                return prefabs;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Say("Leave play mode first.", MessageType.Warning);
                return prefabs;
            }

            Pause();
            int failed = 0;
            int kept = 0;
            int warnings = 0;
            bool stopped = false;
            var materials = new Dictionary<string, Material>();

            RCEngineFile file = engine;
            RCActorModels cast = models ?? new RCActorModels(engine);

            try
            {
                for (int i = 0; i < scenes.Count && !stopped; i++)
                {
                    RCCutsceneRef scene = scenes[i];
                    string map = scene.levelEngine == null ? "" : levelTitle(scene.levelEngine) + ": ";
                    if (EditorUtility.DisplayCancelableProgressBar("Exporting cutscenes (" + (i + 1) + " of " + scenes.Count + ")",
                            map + scene.Title, (float) i / scenes.Count))
                    {
                        stopped = true;
                        break;
                    }

                    try
                    {
                        if (scene.levelEngine != null && scene.levelEngine != file.enginePath)
                        {
                            // Other levels open their own texture file when it is needed.
                            file = scene.levelEngine == engine.enginePath ? engine : RCEngineFile.LoadOther(scene.levelEngine);
                            cast = file == engine && models != null ? models : new RCActorModels(file);
                        }

                        var options = new RCCutsceneOptions
                        {
                            turned = sceneOptions.matchCutscenes,
                            armor = armor,
                            allArmors = allArmors,
                            sound = Sound(FindSounds(scene))
                        };

                        RCCutsceneResult result = RCCutsceneBuilder.Export(file, file == engine ? vram : null, RCCutscene.Load(scene, file), cast,
                            settings, options, materials);

                        prefabs.Add(result.prefabPath);
                        if (result.keptPrefab)
                            kept++;

                        foreach (string warning in result.warnings)
                            Debug.LogWarning("[Moby Importer] " + scene.Name + ": " + warning);
                        warnings += result.warnings.Count;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        Debug.LogError("[Moby Importer] " + map + scene.Title + " failed: " + e);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            Say((stopped ? "Stopped. " : "") + "Exported " + prefabs.Count + " of " + scenes.Count + " cutscene(s) to " + settings.outputFolder + "."
                + (kept > 0 ? " " + kept + " existed already: the prefab and timeline were kept, the animation and sound renewed." : "")
                + (failed > 0 ? " " + failed + " failed, see the console." : "")
                + (warnings > 0 ? " " + warnings + " warning(s) in the console." : "")
                + (settings.importTextures ? "" : " Without textures: \"Import textures\" is off. Turn it on and export again to add them."),
                failed > 0 ? MessageType.Warning : MessageType.Info);
            return prefabs;
        }

        private void Show(List<string> prefabs)
        {
            if (prefabs.Count == 0)
                return;

            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(prefabs[prefabs.Count - 1]));
            if (!placeInScene)
                return;

            // Everything stands where it does in the map, so the prefabs go in as they are.
            // Only the first is left on, or they would all start at once.
            for (int i = 0; i < prefabs.Count; i++)
            {
                var instance = (GameObject) PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabs[i]));
                instance.SetActive(i == 0);
                Undo.RegisterCreatedObjectUndo(instance, "Place " + instance.name);
                if (i == 0)
                    Selection.activeGameObject = instance;
            }
        }
    }
}
