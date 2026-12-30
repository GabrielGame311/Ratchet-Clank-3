// Written by Replanetizer. Converts Ratchet & Clank PS3 speech/sound streams (.xvag) to .mp3 so Unity can import them.
//
// XVAG files from the PS3 games hold plain MPEG audio behind a small header, so the conversion only strips
// the header: no re-encoding, no quality loss, and it is fast.
//
// Usage:
//  * Drop .xvag files (or a folder of them) anywhere into Assets: they are converted to .mp3 next to the
//    original automatically (Tools > Replanetizer > XVAG > Auto-convert on import).
//  * Right-click files or folders in the Project window > Replanetizer > Convert XVAG to MP3.
//  * Tools > Replanetizer > XVAG > Convert Folder To MP3... converts a folder outside the project (for example
//    the game's ps3data folder) into a folder you choose, keeping the subfolders.

using System;
using System.Collections.Generic;
using System.IO;

namespace Replanetizer.Cutscenes
{
    /// <summary>XVAG to MP3 conversion without any Unity dependency.</summary>
    public static class ReplanetizerXvag
    {
        /// <summary>Returns the MPEG frames inside an XVAG stream (a playable .mp3), or null with a reason.</summary>
        public static byte[] ToMp3(byte[] xvag, out string error)
        {
            error = null;
            if (xvag == null || xvag.Length < 0x10 || xvag[0] != 'X' || xvag[1] != 'V' || xvag[2] != 'A' || xvag[3] != 'G')
            {
                error = "not an XVAG file";
                return null;
            }

            int codec = FindFmatCodec(xvag);
            if (codec >= 0 && codec != 8)
            {
                error = codec == 9 ? "ATRAC9 audio (PS4/Vita), not MPEG" : $"codec {codec} is not MPEG";
                return null;
            }

            // Header size at 0x04, little endian on the PS3 HD games (big endian on some other builds).
            int headerSize = BitConverter.ToInt32(xvag, 4);
            if (!BitConverter.IsLittleEndian || headerSize <= 0 || headerSize >= xvag.Length)
                headerSize = (xvag[4] << 24) | (xvag[5] << 16) | (xvag[6] << 8) | xvag[7];

            int start = -1;
            if (headerSize > 0 && headerSize + 1 < xvag.Length && IsFrameSync(xvag, headerSize))
            {
                start = headerSize;
            }
            else
            {
                for (int i = 0x20; i + 1 < Math.Min(xvag.Length, 0x1000); i++)
                {
                    if (IsFrameSync(xvag, i))
                    {
                        start = i;
                        break;
                    }
                }
            }

            if (start < 0)
            {
                error = "no MPEG audio found";
                return null;
            }

            byte[] mp3 = new byte[xvag.Length - start];
            Array.Copy(xvag, start, mp3, 0, mp3.Length);
            return mp3;
        }

        /// <summary>Converts one file. Returns false with a reason when the file cannot be converted.</summary>
        public static bool ConvertFile(string xvagPath, string mp3Path, out string error)
        {
            byte[] mp3 = ToMp3(File.ReadAllBytes(xvagPath), out error);
            if (mp3 == null) return false;
            string dir = Path.GetDirectoryName(mp3Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(mp3Path, mp3);
            return true;
        }

        /// <summary>True when the .mp3 is missing or older than the .xvag.</summary>
        public static bool NeedsConversion(string xvagPath, string mp3Path)
        {
            return !File.Exists(mp3Path) || File.GetLastWriteTimeUtc(mp3Path) < File.GetLastWriteTimeUtc(xvagPath);
        }

        public static List<string> FindXvagFiles(string directory)
        {
            var result = new List<string>();
            if (Directory.Exists(directory))
                foreach (string f in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                    if (IsXvagPath(f)) result.Add(f);
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static bool IsXvagPath(string path)
        {
            return path.EndsWith(".xvag", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFrameSync(byte[] b, int i)
        {
            return b[i] == 0xFF && (b[i + 1] & 0xE0) == 0xE0;
        }

        /// <summary>Codec id from the "fmat" chunk (8 = MPEG, 9 = ATRAC9), or -1 when there is none.</summary>
        private static int FindFmatCodec(byte[] b)
        {
            int end = Math.Min(b.Length - 16, 0x400);
            for (int i = 8; i < end; i++)
            {
                if (b[i] != 'f' || b[i + 1] != 'm' || b[i + 2] != 'a' || b[i + 3] != 't') continue;
                int le = BitConverter.ToInt32(b, i + 12);
                int be = (b[i + 12] << 24) | (b[i + 13] << 16) | (b[i + 14] << 8) | b[i + 15];
                if (le >= 0 && le < 64) return le;
                if (be >= 0 && be < 64) return be;
                return -1;
            }
            return -1;
        }
    }
}

#if UNITY_EDITOR
namespace Replanetizer.Cutscenes
{
    using UnityEditor;
    using UnityEngine;

    /// <summary>Converts .xvag files to .mp3 when they are imported into the project.</summary>
    public class ReplanetizerXvagImporter : AssetPostprocessor
    {
        private const string AUTO_PREF = "Replanetizer.Xvag.AutoConvert";
        private const string DELETE_PREF = "Replanetizer.Xvag.DeleteAfterConvert";
        private const string AUTO_MENU = "Tools/Replanetizer/XVAG/Auto-convert on import";
        private const string DELETE_MENU = "Tools/Replanetizer/XVAG/Delete .xvag after converting";

        private static readonly List<string> pending = new List<string>();

        private static bool AutoConvert => EditorPrefs.GetBool(AUTO_PREF, true);
        private static bool DeleteAfter => EditorPrefs.GetBool(DELETE_PREF, false);

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (!AutoConvert) return;

            bool any = false;
            foreach (string assetPath in imported)
            {
                if (!ReplanetizerXvag.IsXvagPath(assetPath)) continue;
                if (!ReplanetizerXvag.NeedsConversion(ToFullPath(assetPath), ToFullPath(Mp3PathFor(assetPath)))) continue;
                if (!pending.Contains(assetPath)) pending.Add(assetPath);
                any = true;
            }

            // Writing new assets during an import pass is unsafe; do it once the import has finished.
            if (any)
            {
                EditorApplication.delayCall -= ConvertPending;
                EditorApplication.delayCall += ConvertPending;
            }
        }

        private static void ConvertPending()
        {
            var paths = new List<string>(pending);
            pending.Clear();
            ConvertAssets(paths, false);
        }

        // ------------------------------------------------------------------
        // Menus
        // ------------------------------------------------------------------

        [MenuItem("Assets/Replanetizer/Convert XVAG to MP3", false, 2000)]
        private static void ConvertSelection()
        {
            var paths = new List<string>();
            foreach (string guid in Selection.assetGUIDs)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.IsValidFolder(assetPath))
                {
                    foreach (string full in ReplanetizerXvag.FindXvagFiles(ToFullPath(assetPath)))
                        paths.Add(ToAssetPath(full));
                }
                else if (ReplanetizerXvag.IsXvagPath(assetPath))
                {
                    paths.Add(assetPath);
                }
            }

            if (paths.Count == 0)
            {
                EditorUtility.DisplayDialog("Convert XVAG to MP3", "No .xvag files in the selection.", "OK");
                return;
            }
            ConvertAssets(paths, true);
        }

        [MenuItem("Assets/Replanetizer/Convert XVAG to MP3", true)]
        private static bool ConvertSelectionValidate()
        {
            foreach (string guid in Selection.assetGUIDs)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.IsValidFolder(assetPath) || ReplanetizerXvag.IsXvagPath(assetPath)) return true;
            }
            return false;
        }

        [MenuItem("Tools/Replanetizer/XVAG/Convert Folder To MP3...", false, 100)]
        private static void ConvertExternalFolder()
        {
            string source = EditorUtility.OpenFolderPanel("Folder with .xvag files (searched with subfolders)", "", "");
            if (string.IsNullOrEmpty(source)) return;

            List<string> files = ReplanetizerXvag.FindXvagFiles(source);
            if (files.Count == 0)
            {
                EditorUtility.DisplayDialog("Convert XVAG to MP3", "No .xvag files found in\n" + source, "OK");
                return;
            }

            string target = EditorUtility.SaveFolderPanel($"Where to put the {files.Count} .mp3 files (subfolders are kept)", Application.dataPath, Path.GetFileName(source));
            if (string.IsNullOrEmpty(target)) return;

            int done = 0, skipped = 0;
            var failed = new List<string>();
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    string relative = files[i].Substring(source.Length).TrimStart('/', '\\');
                    if (EditorUtility.DisplayCancelableProgressBar("Converting XVAG to MP3", relative, (float)i / files.Count))
                        break;

                    string mp3 = Path.Combine(target, Path.ChangeExtension(relative, ".mp3"));
                    if (!ReplanetizerXvag.NeedsConversion(files[i], mp3)) { skipped++; continue; }
                    if (ReplanetizerXvag.ConvertFile(files[i], mp3, out string error)) done++;
                    else failed.Add($"{relative}: {error}");
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (IsInsideProject(target)) AssetDatabase.Refresh();
            Report(done, skipped, failed, target);
        }

        [MenuItem(AUTO_MENU, false, 200)]
        private static void ToggleAuto() => EditorPrefs.SetBool(AUTO_PREF, !AutoConvert);

        [MenuItem(AUTO_MENU, true)]
        private static bool ToggleAutoValidate()
        {
            Menu.SetChecked(AUTO_MENU, AutoConvert);
            return true;
        }

        [MenuItem(DELETE_MENU, false, 201)]
        private static void ToggleDelete() => EditorPrefs.SetBool(DELETE_PREF, !DeleteAfter);

        [MenuItem(DELETE_MENU, true)]
        private static bool ToggleDeleteValidate()
        {
            Menu.SetChecked(DELETE_MENU, DeleteAfter);
            return true;
        }

        // ------------------------------------------------------------------
        // Conversion of project assets
        // ------------------------------------------------------------------

        private static void ConvertAssets(List<string> assetPaths, bool force)
        {
            int done = 0, skipped = 0;
            var failed = new List<string>();
            var converted = new List<string>();

            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    string assetPath = assetPaths[i];
                    if (assetPaths.Count > 20 && EditorUtility.DisplayCancelableProgressBar("Converting XVAG to MP3", assetPath, (float)i / assetPaths.Count))
                        break;

                    string xvag = ToFullPath(assetPath);
                    string mp3 = ToFullPath(Mp3PathFor(assetPath));
                    if (!File.Exists(xvag)) continue;
                    if (!force && !ReplanetizerXvag.NeedsConversion(xvag, mp3)) { skipped++; continue; }

                    if (ReplanetizerXvag.ConvertFile(xvag, mp3, out string error))
                    {
                        done++;
                        converted.Add(assetPath);
                    }
                    else
                    {
                        failed.Add($"{assetPath}: {error}");
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.StopAssetEditing();
            }

            if (DeleteAfter)
            {
                foreach (string assetPath in converted)
                    AssetDatabase.DeleteAsset(assetPath);
            }

            AssetDatabase.Refresh();
            Report(done, skipped, failed, null);
        }

        private static void Report(int done, int skipped, List<string> failed, string target)
        {
            string where = string.IsNullOrEmpty(target) ? "" : $" to {target}";
            Debug.Log($"[Replanetizer] Converted {done} XVAG file(s) to MP3{where}" + (skipped > 0 ? $", {skipped} already up to date" : "") + ".");
            foreach (string f in failed)
                Debug.LogWarning("[Replanetizer] Could not convert " + f);
        }

        private static string Mp3PathFor(string assetPath) => Path.ChangeExtension(assetPath, ".mp3");

        private static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        private static string ToFullPath(string assetPath) => Path.Combine(ProjectRoot, assetPath);

        private static string ToAssetPath(string fullPath)
        {
            string root = ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            string p = fullPath.Replace('\\', '/');
            return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p.Substring(root.Length) : p;
        }

        private static bool IsInsideProject(string fullPath)
        {
            string assets = Application.dataPath.Replace('\\', '/').TrimEnd('/');
            return fullPath.Replace('\\', '/').StartsWith(assets, StringComparison.OrdinalIgnoreCase);
        }
    }
}
#endif
