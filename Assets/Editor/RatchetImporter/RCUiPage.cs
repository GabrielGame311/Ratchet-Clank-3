using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// The game's interface art: weapon icons, planets, maps, menu pictures, fonts and button
    /// signs from the global folder, plus the sprites a level brings. Exported as PNG, into
    /// the project as sprites or to any folder on disk.
    /// </summary>
    internal sealed class RCUiPage
    {
        private sealed class Source
        {
            public string label;
            public string path;   // null: the open level's own sprites
            public string vram;
            public string folder;
            public bool menus;   // whole menus instead of single pictures
        }

        /// <summary>What the pictures in hud.ps3 show, by number. Ratchet and Clank 3 only.</summary>
        private static readonly (string name, string file, int[] ranges)[] HudGroups =
        {
            ("Weapon and gadget icons", "Icon", new[] { 389, 516, 566, 606, 612, 630 }),
            ("Planets", "Planet", new[] { 633, 654 }),
            ("Enemies", "Enemy", new[] { 324, 387 }),
            ("Maps", "Map", new[] { 58, 67, 559, 564 }),
            ("Sketches", "Sketch", new[] { 655, 679 })
        };

        private readonly RCTextureBrowser browser = new RCTextureBrowser();
        private readonly RCMenuPage menuPage = new RCMenuPage();
        private readonly List<Source> sources = new List<Source>();
        private string listedFor;
        private int source;
        private int group;
        private RCEngineFile file;
        private RCEngineFile level;
        private HashSet<int> levelSprites;
        private bool asSprites = true;

        public string Status { get { return Menus ? menuPage.status : browser.status; } }
        public MessageType StatusType { get { return Menus ? menuPage.statusType : browser.statusType; } }
        private bool Menus { get { return source < sources.Count && sources[source].menus; } }

        public void Draw(RCEngineFile engine, Stream vram, RCImportSettings settings, Action repaint)
        {
            if (listedFor != engine.enginePath)
            {
                Close();
                listedFor = engine.enginePath;
                level = engine;
                ListSources(engine);
            }

            Source chosen = sources[source];

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Show", GUILayout.Width(36f));
                int picked = EditorGUILayout.Popup(source, sources.ConvertAll(s => s.label).ToArray(), GUILayout.Width(250f));
                if (picked != source)
                {
                    source = picked;
                    group = 0;
                    file = null;
                    browser.Reset();
                    chosen = sources[source];
                }

                if (IsHud(chosen))
                {
                    var names = new List<string> { "Everything" };
                    foreach (var one in HudGroups)
                        names.Add(one.name);
                    names.Add("Other pictures");
                    group = EditorGUILayout.Popup(group, names.ToArray(), GUILayout.Width(180f));
                }

                GUILayout.FlexibleSpace();
                asSprites = GUILayout.Toggle(asSprites, new GUIContent("As sprites", "Import as Sprite (2D and UI), ready for a canvas."), GUILayout.Width(80f));

                if (!chosen.menus && GUILayout.Button(new GUIContent("Export shown", "Every picture in the grid, into the project."), GUILayout.Width(100f)))
                    Export(browser.Shown, settings, null);

                using (new EditorGUI.DisabledScope(browser.Selected.Count == 0))
                {
                    if (!chosen.menus && GUILayout.Button(new GUIContent("Selected to folder...", "PNG files anywhere on disk, outside the project."), GUILayout.Width(140f)))
                    {
                        string target = EditorUtility.OpenFolderPanel("Folder for the PNG files", "", "");
                        if (!string.IsNullOrEmpty(target))
                            Export(browser.Selected, settings, target);
                    }
                }
            }

            if (chosen.menus)
            {
                menuPage.Draw(engine, settings, Import, repaint);
                return;
            }

            if (file == null && !Open(chosen, engine))
            {
                EditorGUILayout.HelpBox(browser.status, MessageType.Warning);
                return;
            }

            browser.only = Wanted(chosen);
            browser.export = ids => Export(ids, settings, null);
            browser.Draw(file, chosen.path == null ? vram : null, settings, repaint);
        }

        public void Close()
        {
            browser.Reset();
            menuPage.Dispose();
            sources.Clear();
            listedFor = null;
            source = 0;
            group = 0;
            file = null;
            level = null;
            levelSprites = null;
        }

        private void ListSources(RCEngineFile engine)
        {
            string global = engine.GlobalDirectory;
            if (global != null && Directory.Exists(global))
            {
                if (engine.game == RCGame.RaC3 && RCMenuArt.Available(global))
                    sources.Add(new Source { label = "Whole menus and Quick Select", menus = true });
                Add("HUD, icons and menu pictures", Path.Combine(global, "hud.ps3"), "UI/Hud");
                Add("Start menu", Path.Combine(global, "boot", "boot.ps3"), "UI/Boot");

                string fonts = Path.Combine(global, "fonts");
                if (Directory.Exists(fonts))
                {
                    foreach (string path in Sorted(fonts, "*pages*.ps3"))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        Add("Font and buttons: " + name.Replace("_pages", "").Replace('_', ' '), path, "UI/Fonts/" + name);
                    }
                }

                string maps = Path.Combine(global, "maps");
                if (Directory.Exists(maps))
                {
                    foreach (string path in Sorted(maps, "*.ps3"))
                        Add("Map: " + Path.GetFileNameWithoutExtension(path), path, "UI/Maps/" + Path.GetFileNameWithoutExtension(path));
                }

                // One lone header describes all of these.
                string credits = Path.Combine(global, "credits_images.ps3");
                if (File.Exists(credits))
                {
                    foreach (string path in Sorted(global, "credits_images*.vram"))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        sources.Add(new Source { label = "Credits: " + name, path = credits, vram = path, folder = "UI/Credits/" + name });
                    }
                }
            }

            sources.Add(new Source { label = "Sprites of this level", folder = "UI/" + engine.assetFolder });
        }

        private static List<string> Sorted(string folder, string pattern)
        {
            var result = new List<string>(Directory.GetFiles(folder, pattern));
            result.Sort((a, b) => EditorUtility.NaturalCompare(a, b));
            return result;
        }

        private void Add(string label, string path, string folder)
        {
            string vram = Path.ChangeExtension(path, ".vram");
            if (File.Exists(path) && File.Exists(vram))
                sources.Add(new Source { label = label, path = path, vram = vram, folder = folder });
        }

        private bool Open(Source chosen, RCEngineFile engine)
        {
            try
            {
                if (chosen.path == null)
                {
                    file = engine;
                    levelSprites = engine.UiTextures();
                }
                else
                {
                    file = engine.OpenTextures(chosen.path, chosen.vram, chosen.folder);
                }
            }
            catch (Exception e)
            {
                browser.status = "Could not read " + chosen.label + ": " + e.Message;
                browser.statusType = MessageType.Warning;
                return false;
            }

            if (file.textures.Count > 0 && (chosen.path != null || levelSprites.Count > 0))
                return true;

            browser.status = "No pictures in " + chosen.label + ".";
            file = null;
            return false;
        }

        private static bool IsHud(Source chosen)
        {
            return chosen.path != null && Path.GetFileName(chosen.path) == "hud.ps3";
        }

        private bool HudApplies(Source chosen)
        {
            return IsHud(chosen) && level.game == RCGame.RaC3 && file != null && file.textures.Count == 830;
        }

        private static bool InGroup(int index, int id)
        {
            int[] ranges = HudGroups[index].ranges;
            for (int i = 0; i < ranges.Length; i += 2)
            {
                if (id >= ranges[i] && id <= ranges[i + 1])
                    return true;
            }

            return false;
        }

        private Func<int, bool> Wanted(Source chosen)
        {
            if (chosen.path == null)
                return id => levelSprites.Contains(id);
            if (group == 0 || !HudApplies(chosen))
                return null;
            if (group <= HudGroups.Length)
                return id => InGroup(group - 1, id);

            return id =>
            {
                for (int i = 0; i < HudGroups.Length; i++)
                {
                    if (InGroup(i, id))
                        return false;
                }

                return true;
            };
        }

        private string FileName(Source chosen, int id)
        {
            string prefix = chosen.path == null ? level.assetFolder : Path.GetFileNameWithoutExtension(chosen.vram);
            if (HudApplies(chosen))
            {
                prefix = "Hud";
                for (int i = 0; i < HudGroups.Length; i++)
                {
                    if (InGroup(i, id))
                        prefix = HudGroups[i].file;
                }
            }

            return RCMobyBuilder.SafeName(prefix + "_" + id.ToString("D3")) + ".png";
        }

        /// <summary>Writes the pictures as PNG: into the project, or to a folder on disk when one is given.</summary>
        internal int Export(ICollection<int> wanted, RCImportSettings settings, string target)
        {
            Source chosen = sources[source];
            var ids = new List<int>(wanted);
            ids.Sort();
            if (file == null || ids.Count == 0)
                return 0;

            string assets = target == null ? RCMobyBuilder.CreateFolders(settings.outputFolder, chosen.folder) : null;
            string folder = target ?? Path.Combine(Directory.GetParent(Application.dataPath).FullName, assets);
            var warnings = new List<string>();
            var written = new List<string>();

            try
            {
                using (FileStream own = chosen.path == null && level.vramPath != null
                           ? new FileStream(level.vramPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite) : null)
                {
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (EditorUtility.DisplayCancelableProgressBar("Exporting pictures", FileName(chosen, ids[i]), (float) i / ids.Count))
                            break;

                        bool hasAlpha;
                        Texture2D picture = RCMobyFactory.DecodeTexture(file, ids[i], own, out hasAlpha, warnings);
                        if (picture == null)
                            continue;

                        string name = FileName(chosen, ids[i]);
                        File.WriteAllBytes(Path.Combine(folder, name), picture.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(picture);
                        written.Add(name);
                    }
                }

                if (assets != null)
                    Import(assets, written);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            foreach (string warning in warnings)
                Debug.LogWarning("[Moby Importer] " + warning);

            if (assets != null && written.Count > 0)
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(assets + "/" + written[written.Count - 1]));

            browser.status = string.Format("Exported {0} of {1} picture(s) to {2}.", written.Count, ids.Count, assets ?? folder);
            browser.statusType = written.Count == ids.Count ? MessageType.Info : MessageType.Warning;
            return written.Count;
        }

        private void Import(string assets, List<string> written)
        {
            foreach (bool configure in new[] { false, true })
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (string name in written)
                    {
                        string path = assets + "/" + name;
                        if (!configure)
                        {
                            AssetDatabase.ImportAsset(path);
                            continue;
                        }

                        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                        if (importer == null)
                            continue;

                        importer.alphaIsTransparency = true;
                        importer.mipmapEnabled = false;
                        importer.maxTextureSize = 8192;
                        importer.wrapMode = TextureWrapMode.Clamp;
                        importer.npotScale = TextureImporterNPOTScale.None;
                        importer.textureType = asSprites ? TextureImporterType.Sprite : TextureImporterType.Default;
                        if (asSprites)
                            importer.spriteImportMode = SpriteImportMode.Single;
                        importer.SaveAndReimport();
                    }
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                }
            }
        }
    }
}
