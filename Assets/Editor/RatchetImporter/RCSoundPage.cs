using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RatchetImport
{
    /// <summary>
    /// Every sound of the game: the effects of the open level named after the model they belong
    /// to, the weapons, the menus, and all speech. Listen, then export one, the ticked ones or
    /// everything shown.
    /// </summary>
    internal sealed class RCSoundPage
    {
        private const string SoundFolderKey = "RatchetImport.SoundFolder";
        private const float RowHeight = 20f;

        private static readonly string[] Sources = { "Effects of this level", "Weapons and gadgets", "Menus", "Speech in this level", "Cutscenes of this level", "Help voice", "Space and travel" };
        private static readonly string[] Languages = { "English", "French", "German", "Italian", "Spanish", "Japanese" };
        private const string LanguageLetters = "efgisj";
        private static readonly string[] Formats = { "WAV", "MP3" };

        internal sealed class Row
        {
            public string group;
            public string name;
            public string path;
            public RCSound.Sample sample; // null: the whole file is one sound
            public bool ticked;
        }

        private readonly List<Row> rows = new List<Row>();
        private readonly List<Row> shown = new List<Row>();
        private readonly RCSoundPlayer player = new RCSoundPlayer();
        private readonly Dictionary<string, byte[]> banks = new Dictionary<string, byte[]>();
        private string listedFor;
        private string shownFor;
        private int source;
        private int language;
        private int format;
        private string filter = "";
        private Vector2 scroll;
        private Row playing;
        private string soundFolder;
        private static bool? ffmpeg;

        public string status = "";
        public MessageType statusType = MessageType.Info;

        internal List<Row> Rows { get { return rows; } }

        public void Update(Action repaint)
        {
            if (player.Update())
            {
                player.Play(0f);
                repaint();
            }
        }

        public void Close()
        {
            player.Dispose();
            rows.Clear();
            shown.Clear();
            banks.Clear();
            playing = null;
            listedFor = null;
            shownFor = null;
            status = "";
        }

        public void Draw(RCEngineFile engine, RCImportSettings settings)
        {
            if (soundFolder == null)
                soundFolder = EditorPrefs.GetString(SoundFolderKey, "");

            DrawFolder();
            List(engine);

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                source = EditorGUILayout.Popup(source, Sources, EditorStyles.toolbarPopup, GUILayout.Width(170f));
                if (source == 4 || source == 5 || source == 6)
                    language = EditorGUILayout.Popup(language, Languages, EditorStyles.toolbarPopup, GUILayout.Width(80f));
                filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField, GUILayout.MinWidth(120f));

                if (GUILayout.Button("Tick shown", EditorStyles.toolbarButton, GUILayout.Width(76f)))
                    shown.ForEach(row => row.ticked = true);
                if (GUILayout.Button("Clear", EditorStyles.toolbarButton, GUILayout.Width(46f)))
                    rows.ForEach(row => row.ticked = false);

                format = EditorGUILayout.Popup(format, Formats, EditorStyles.toolbarPopup, GUILayout.Width(52f));

                List<Row> ticked = rows.FindAll(row => row.ticked);
                using (new EditorGUI.DisabledScope(ticked.Count == 0))
                {
                    if (GUILayout.Button("Export " + ticked.Count + " ticked", EditorStyles.toolbarButton, GUILayout.Width(120f)))
                        Export(ticked, engine, settings, null);
                }

                using (new EditorGUI.DisabledScope(shown.Count == 0))
                {
                    if (GUILayout.Button("Export all " + shown.Count, EditorStyles.toolbarButton, GUILayout.Width(110f)))
                        Export(shown, engine, settings, null);
                    if (GUILayout.Button(new GUIContent("To folder...", "The ticked sounds, or all shown when none is ticked, to a folder outside the project."),
                            EditorStyles.toolbarButton, GUILayout.Width(76f)))
                    {
                        string target = EditorUtility.OpenFolderPanel("Folder for the sounds", "", "");
                        if (!string.IsNullOrEmpty(target))
                            Export(ticked.Count > 0 ? ticked : shown, engine, settings, target);
                    }
                }
            }

            DrawRows(engine, settings);
        }

        private void DrawFolder()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Sound folder", "The game's own ps3data folder. The sounds are not in the archive the levels come from."), GUILayout.Width(80f));
                string typed = EditorGUILayout.DelayedTextField(soundFolder);
                if (GUILayout.Button("Browse", GUILayout.Width(64f)))
                {
                    string picked = EditorUtility.OpenFolderPanel("The game's ps3data folder", soundFolder, "");
                    if (!string.IsNullOrEmpty(picked))
                        typed = picked;
                }

                if (typed == soundFolder)
                    return;

                soundFolder = typed;
                EditorPrefs.SetString(SoundFolderKey, soundFolder);
                listedFor = null;
            }
        }

        // --------------------------------------------------------------- the list

        /// <summary>The ps3data folder that has sounds: next to the level, or the folder picked for them.</summary>
        private string Root(RCEngineFile engine)
        {
            string own = Path.GetDirectoryName(engine.LevelDirectory);
            if (own != null && File.Exists(Path.Combine(engine.LevelDirectory, "sound.bnk")))
                return own;

            if (string.IsNullOrEmpty(soundFolder))
            {
                string guess = RCSound.GuessFolder();
                if (guess != null)
                {
                    soundFolder = guess;
                    EditorPrefs.SetString(SoundFolderKey, guess);
                }
            }

            return !string.IsNullOrEmpty(soundFolder) && Directory.Exists(soundFolder) ? soundFolder : null;
        }

        internal void Show(RCEngineFile engine, int wantedSource, int wantedLanguage)
        {
            source = wantedSource;
            language = wantedLanguage;
            if (soundFolder == null)
                soundFolder = EditorPrefs.GetString(SoundFolderKey, "");
            List(engine);
        }

        private void List(RCEngineFile engine)
        {
            string key = engine.enginePath + "|" + source + "|" + language;
            if (listedFor != key)
            {
                string folder = soundFolder;
                Close();
                listedFor = key;
                scroll = Vector2.zero;

                string root = Root(engine);
                if (root == null)
                {
                    status = "Pick the game's ps3data folder above (RPCS3: dev_hdd0/game/NPEA00387/USRDIR/rc3/ps3data).";
                    statusType = MessageType.Warning;
                    listedFor = folder == soundFolder ? key : null;
                    return;
                }

                try
                {
                    Fill(engine, root);
                }
                catch (Exception e)
                {
                    status = "Could not read the sounds: " + e.Message;
                    statusType = MessageType.Warning;
                }

                if (rows.Count == 0 && status.Length == 0)
                {
                    status = "There are none of these in " + root + ".";
                    statusType = MessageType.Info;
                }
            }

            if (shownFor == key + filter)
                return;

            shownFor = key + filter;
            shown.Clear();
            foreach (Row row in rows)
            {
                if (filter.Length == 0 || row.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || row.group.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    shown.Add(row);
            }
        }

        private void Fill(RCEngineFile engine, string root)
        {
            string level = Path.Combine(root, Path.GetFileName(engine.LevelDirectory));
            string global = Path.Combine(root, "global");
            char letter = LanguageLetters[language];

            switch (source)
            {
                case 0:
                    AddLevel(engine, Path.Combine(level, "sound.bnk"));
                    foreach (string path in Files(level, "chunkbank*.bnk"))
                    {
                        if (!path.EndsWith("_j.bnk"))
                            AddBank(path, Path.GetFileNameWithoutExtension(path), "Area sounds " + Path.GetFileNameWithoutExtension(path));
                    }

                    break;

                case 1:
                    AddWeapons(engine, Path.Combine(global, "gadgets"));
                    break;

                case 2:
                    AddBank(Path.Combine(global, "boot", "sound.bnk"), "Menu", "Menu");
                    break;

                case 3:
                    foreach (string path in Files(Path.Combine(level, "audiowad"), "speech*.*"))
                    {
                        bool japanese = Path.GetFileNameWithoutExtension(path).EndsWith("_j");
                        if (path.EndsWith(".xvag"))
                            rows.Add(new Row { group = japanese ? "Speech, Japanese" : "Speech", name = Path.GetFileNameWithoutExtension(path), path = path });
                    }

                    break;

                case 4:
                    foreach (string scene in Folders(level, "scene*"))
                    {
                        foreach (string path in Files(scene, "speech_*" + letter + ".xvag"))
                            rows.Add(new Row { group = Path.GetFileName(scene), name = Path.GetFileName(scene) + "_" + Path.GetFileNameWithoutExtension(path), path = path });
                    }

                    break;

                case 5:
                    foreach (string path in Files(Path.Combine(global, "audiowad"), "help*_" + letter + ".xvag"))
                        rows.Add(new Row { group = "Help voice", name = Path.GetFileNameWithoutExtension(path), path = path });
                    break;

                case 6:
                    foreach (string path in Files(Path.Combine(global, "audiowad"), "*.xvag"))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        if (name.StartsWith("in_out") || name.StartsWith("space") && (name.EndsWith("_" + letter) || name.EndsWith("_" + letter + "_r")))
                            rows.Add(new Row { group = name.StartsWith("space") ? "Space" : "Travel", name = name, path = path });
                    }

                    break;
            }
        }

        private static List<string> Files(string folder, string pattern)
        {
            var result = new List<string>();
            if (Directory.Exists(folder))
                result.AddRange(Directory.GetFiles(folder, pattern));
            result.Sort((a, b) => EditorUtility.NaturalCompare(a, b));
            return result;
        }

        private static List<string> Folders(string folder, string pattern)
        {
            var result = new List<string>();
            if (Directory.Exists(folder))
                result.AddRange(Directory.GetDirectories(folder, pattern));
            result.Sort((a, b) => EditorUtility.NaturalCompare(a, b));
            return result;
        }

        private byte[] Bank(string path)
        {
            byte[] data;
            if (!banks.TryGetValue(path, out data))
                banks[path] = data = File.ReadAllBytes(path);
            return data;
        }

        private void AddBank(string path, string name, string group)
        {
            if (!File.Exists(path))
                return;

            foreach (RCSound.Sample sample in RCSound.Samples(Bank(path)))
                rows.Add(new Row { group = group, name = Named(name, sample), path = path, sample = sample });
        }

        private static string Named(string name, RCSound.Sample sample)
        {
            return name + "_" + sample.sound.ToString("D3") + (sample.variants > 1 ? "_" + (sample.variant + 1) : "");
        }

        /// <summary>The level's bank. The engine file lists which sounds each model uses.</summary>
        private void AddLevel(RCEngineFile engine, string path)
        {
            if (!File.Exists(path))
                return;

            Dictionary<int, List<string>> owners = engine.SoundOwners();
            var unknown = new List<Row>();

            foreach (RCSound.Sample sample in RCSound.Samples(Bank(path)))
            {
                List<string> names;
                bool known = owners.TryGetValue(sample.sound, out names);
                string owner = known ? names[0] : "Not tied to a model";
                var row = new Row { group = owner, path = path, sample = sample, name = Named(known ? owner : "Sound", sample) };
                if (known && names.Count > 1)
                    row.group += "  (also " + string.Join(", ", names.GetRange(1, Math.Min(3, names.Count - 1))) + (names.Count > 4 ? ", ..." : "") + ")";
                (known ? rows : unknown).Add(row);
            }

            rows.Sort((a, b) =>
            {
                int order = EditorUtility.NaturalCompare(a.group, b.group);
                return order != 0 ? order : EditorUtility.NaturalCompare(a.name, b.name);
            });
            rows.AddRange(unknown);
        }

        /// <summary>gadgets/soundN.bnk belongs to the weapon in slot N of gadgets.ps3.</summary>
        private void AddWeapons(RCEngineFile engine, string folder)
        {
            Dictionary<int, string> names = engine.WeaponSlots();
            var seen = new HashSet<long>();

            foreach (string path in Files(folder, "sound*.bnk"))
            {
                int slot;
                if (!int.TryParse(Path.GetFileNameWithoutExtension(path).Substring(5), out slot))
                    continue;

                string name;
                bool known = names.TryGetValue(slot, out name);

                // Empty slots all carry a copy of the same large bank.
                if (!known && !seen.Add(new FileInfo(path).Length))
                    continue;

                AddBank(path, known ? name : "Gadget", known ? name : "Shared gadget sounds");
            }
        }

        private void DrawRows(RCEngineFile engine, RCImportSettings settings)
        {
            Rect area = GUILayoutUtility.GetRect(100f, 10000f, 120f, 10000f);
            GUI.Box(area, GUIContent.none, EditorStyles.helpBox);

            var content = new Rect(0f, 0f, area.width - 18f, shown.Count * RowHeight);
            scroll = GUI.BeginScrollView(area, scroll, content);
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / RowHeight));
            int last = Mathf.Min(shown.Count - 1, Mathf.CeilToInt((scroll.y + area.height) / RowHeight));

            for (int i = first; i <= last; i++)
            {
                Row row = shown[i];
                float y = i * RowHeight;
                if (row == playing)
                    EditorGUI.DrawRect(new Rect(0f, y, content.width, RowHeight), new Color(0.3f, 0.55f, 0.9f, 0.35f));
                else if (i % 2 == 1)
                    EditorGUI.DrawRect(new Rect(0f, y, content.width, RowHeight), new Color(0.5f, 0.5f, 0.5f, 0.08f));

                row.ticked = GUI.Toggle(new Rect(4f, y + 1f, 18f, 18f), row.ticked, GUIContent.none);
                using (new EditorGUI.DisabledScope(!RCSoundPlayer.Available))
                {
                    if (GUI.Button(new Rect(24f, y + 1f, 42f, 18f), "Play", EditorStyles.miniButton))
                        Play(row);
                }

                GUI.Label(new Rect(72f, y + 1f, content.width * 0.42f, 18f), row.name);
                GUI.Label(new Rect(78f + content.width * 0.42f, y + 1f, content.width * 0.4f - 60f, 18f), row.group, EditorStyles.miniLabel);
                if (row.sample != null)
                    GUI.Label(new Rect(content.width - 118f, y + 1f, 52f, 18f), row.sample.Seconds.ToString("0.0") + " s", EditorStyles.miniLabel);
                if (GUI.Button(new Rect(content.width - 62f, y + 1f, 58f, 18f), "Export", EditorStyles.miniButton))
                    Export(new List<Row> { row }, engine, settings, null);
            }

            GUI.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(shown.Count + " sounds" + (playing != null ? "   ·   playing " + playing.name : ""), EditorStyles.miniLabel);
                using (new EditorGUI.DisabledScope(playing == null))
                {
                    if (GUILayout.Button("Stop", EditorStyles.miniButton, GUILayout.Width(50f)))
                    {
                        player.Stop();
                        playing = null;
                    }
                }
            }
        }

        // ------------------------------------------------------- play and export

        private void Play(Row row)
        {
            playing = row;
            if (row.sample == null)
                player.Load(row.path);
            else
                player.Load(target => RCSound.WriteSample(Bank(row.path), row.sample, target), row.name);
        }

        /// <summary>Writes the sounds, into the project or to a folder on disk. Speech is MP3 already and stays so.</summary>
        internal int Export(List<Row> wanted, RCEngineFile engine, RCImportSettings settings, string target)
        {
            bool mp3 = format == 1;
            if (mp3 && !HasFfmpeg())
            {
                mp3 = false;
                Debug.LogWarning("[Moby Importer] ffmpeg was not found, so the effects are written as WAV.");
            }

            string where = source == 0 || source == 3 || source == 4 ? engine.assetFolder : "global";
            string assets = target == null ? RCMobyBuilder.CreateFolders(settings.outputFolder, where + "/Sounds") : null;
            string root = target ?? Path.Combine(Directory.GetParent(Application.dataPath).FullName, assets);
            var written = new List<string>();
            string problem = null;

            try
            {
                for (int i = 0; i < wanted.Count; i++)
                {
                    Row row = wanted[i];
                    if (EditorUtility.DisplayCancelableProgressBar("Exporting sounds", row.name, (float) i / wanted.Count))
                        break;

                    string group = row.group;
                    int also = group.IndexOf("  (also ", StringComparison.Ordinal);
                    if (also >= 0)
                        group = group.Substring(0, also);

                    string folder = Path.Combine(root, RCMobyBuilder.SafeName(group).Trim().TrimEnd('.'));
                    string path = Path.Combine(folder, RCMobyBuilder.SafeName(row.name));

                    try
                    {
                        Directory.CreateDirectory(folder);
                        string file = row.sample == null ? RCSound.Convert(row.path, path) : RCSound.WriteSample(Bank(row.path), row.sample, path);
                        if (file != null && mp3 && file.EndsWith(".wav"))
                            file = ToMp3(file);
                        if (file != null)
                            written.Add(file);
                    }
                    catch (Exception e)
                    {
                        problem = row.name + ": " + e.Message;
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (assets != null)
                AssetDatabase.Refresh();

            if (assets != null && written.Count > 0)
            {
                string last = written[written.Count - 1].Replace('\\', '/');
                int at = last.IndexOf("/" + assets + "/", StringComparison.Ordinal);
                if (at >= 0)
                    EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(last.Substring(at + 1)));
            }

            status = string.Format("Exported {0} of {1} sound(s) to {2}.{3}", written.Count, wanted.Count, assets ?? target, problem == null ? "" : " " + problem);
            statusType = written.Count == wanted.Count ? MessageType.Info : MessageType.Warning;
            return written.Count;
        }

        internal static bool HasFfmpeg()
        {
            if (ffmpeg == null)
                ffmpeg = Ffmpeg("-version");
            return ffmpeg.Value;
        }

        private static string ToMp3(string wav)
        {
            string mp3 = Path.ChangeExtension(wav, ".mp3");
            if (!Ffmpeg("-y -loglevel error -i \"" + wav + "\" -codec:a libmp3lame -q:a 2 \"" + mp3 + "\"") || !File.Exists(mp3))
                return wav;

            File.Delete(wav);
            return mp3;
        }

        private static bool Ffmpeg(string arguments)
        {
            try
            {
                // Nothing is redirected: a pipe that nobody empties can hang the editor.
                using (Process process = Process.Start(new ProcessStartInfo("ffmpeg", arguments) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    if (process.WaitForExit(20000))
                        return process.ExitCode == 0;
                    process.Kill();
                    return false;
                }
            }
            catch (Exception)
            {
                return false; // not installed
            }
        }
    }
}
