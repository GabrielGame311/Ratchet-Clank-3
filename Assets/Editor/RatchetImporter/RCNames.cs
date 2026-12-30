using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// Readable names for models and levels, from the lists that ship with Replanetizer.
    /// They live as text files in the Names folder, one "id=name" per line, so a name can
    /// be added or corrected without touching code. Model ids are hex, level numbers decimal.
    /// </summary>
    public static class RCNames
    {
        private static readonly Dictionary<string, Dictionary<int, string>> Lists = new Dictionary<string, Dictionary<int, string>>();

        public static string Model(RCGame game, RCModelKind kind, int id)
        {
            if (kind == RCModelKind.Armor || kind == RCModelKind.Ship || kind == RCModelKind.Shrub)
                return null;

            string name;
            return Get(kind == RCModelKind.Tie ? "RC_TieNames" : "RC_MobyNames", game, NumberStyles.HexNumber)
                .TryGetValue((ushort) id, out name) ? name : null;
        }

        public static string Level(RCGame game, int number)
        {
            string name;
            return Get("RC_LevelNames", game, NumberStyles.Integer).TryGetValue(number, out name) ? name : null;
        }

        private static Dictionary<int, string> Get(string prefix, RCGame game, NumberStyles style)
        {
            string file = prefix + (game == RCGame.Unknown ? (int) RCGame.RaC3 : (int) game);

            Dictionary<int, string> list;
            if (Lists.TryGetValue(file, out list))
                return list;

            list = new Dictionary<int, string>();
            Lists[file] = list;

            string[] guids = AssetDatabase.FindAssets(file + " t:TextAsset");
            if (guids.Length == 0)
                return list;

            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(AssetDatabase.GUIDToAssetPath(guids[0]));
            string[] lines = asset.text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < lines.Length; i++)
            {
                int split = lines[i].IndexOf('=');
                int id;
                if (split > 0 && int.TryParse(lines[i].Substring(0, split).Trim('\uFEFF', ' '), style, CultureInfo.InvariantCulture, out id))
                    list[id] = lines[i].Substring(split + 1).Trim();
            }

            return list;
        }
    }
}
