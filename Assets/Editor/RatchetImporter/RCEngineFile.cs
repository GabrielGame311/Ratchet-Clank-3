using System;
using System.Collections.Generic;
using System.IO;

namespace RatchetImport
{
    public enum RCGame
    {
        Unknown = 0,
        RaC1 = 1,
        RaC2 = 2,
        RaC3 = 3,
        Deadlocked = 4
    }

    /// <summary>What a model is and, by extension, which file and layout it comes from.</summary>
    public enum RCModelKind
    {
        Moby = 0,
        Tie = 1,
        Shrub = 2,
        Weapon = 3,
        Armor = 4,
        Ship = 5,
        SceneMoby = 6
    }

    /// <summary>One entry of a texture table. Pixel data lives in vram.ps3 or a .vram file.</summary>
    public sealed class RCTextureHeader
    {
        public int index;
        public int vramPointer;
        public byte mipMapCount;
        public byte compressionFormat; // 0x86 = BC1/DXT1, 0x87 = BC2/DXT3, 0x88 = BC3/DXT5
        public short width;
        public short height;

        /// <summary>Byte length of this texture's slice of vram.ps3 (includes mip chain).</summary>
        public int vramLength;

        /// <summary>File the pixels are in when that is not the level's vram.ps3; null otherwise.</summary>
        public string payloadPath;
    }

    /// <summary>One model that can be previewed and imported.</summary>
    public sealed class RCMobyEntry
    {
        public short modelId;
        public int offset;

        public RCModelKind kind;

        /// <summary>The file this model and its textures come from.</summary>
        public RCEngineFile source;

        /// <summary>Added to every texture id of the model (weapon ids each start from zero).</summary>
        public int textureOffset;

        /// <summary>The cutscene a mobyload model is loaded for, or -1.</summary>
        public int sceneIndex = -1;

        public bool HasModel
        {
            // Ship files hold a single model at offset zero.
            get { return offset != 0 || kind == RCModelKind.Ship; }
        }

        /// <summary>Asset name without the readable part, e.g. Moby_0x1B39. Ids are in hex everywhere.</summary>
        public string BaseName
        {
            get
            {
                switch (kind)
                {
                    case RCModelKind.Armor: return "Armor_" + modelId.ToString("D2");
                    case RCModelKind.Ship:
                        return "Ship_" + modelId + (source != null && source.shipPaint > 0 ? "_Paint" + source.shipPaint.ToString("D2") : "");
                    case RCModelKind.Tie: return "Tie_0x" + ((ushort) modelId).ToString("X4");
                    case RCModelKind.Shrub: return "Shrub_0x" + ((ushort) modelId).ToString("X4");
                    case RCModelKind.Weapon: return "Weapon_0x" + ((ushort) modelId).ToString("X4");
                    default: return "Moby_0x" + ((ushort) modelId).ToString("X4");
                }
            }
        }

        /// <summary>Readable name from the community model lists, or null when nobody has named it.</summary>
        public string KnownName
        {
            get { return source == null ? null : RCNames.Model(source.game, kind, modelId); }
        }
    }

    /// <summary>
    /// Reads a level's engine.ps3 container, or one of the smaller files that carry
    /// models with their own texture table (weapons, armor, ships, cutscene models).
    ///
    /// engine.ps3 opens with a table of section pointers; see <see cref="ReadHeader"/>.
    /// </summary>
    public sealed class RCEngineFile
    {
        public const int TextureHeaderSize = 0x24;
        private const int StaticModelSize = 0x40;

        public string enginePath;
        public string vramPath;
        public byte[] data;
        public RCGame game;

        /// <summary>Folder below the output folder that holds what is imported from this file.</summary>
        public string assetFolder;

        /// <summary>Raw header magic, kept so unrecognised builds can be reported.</summary>
        public uint magic;

        public int mobyModelPointer;
        public int skyboxPointer;
        public int collisionPointer;
        public int playerAnimationPointer;
        public int tieModelPointer;
        public int tieModelCount;
        public int tiePointer;
        public int tieCount;
        public int shrubModelPointer;
        public int shrubModelCount;
        public int shrubPointer;
        public int shrubCount;
        public int terrainPointer;
        public int gadgetPointer;
        public int gadgetCount;
        public int texturePointer;
        public int textureCount;
        public int lightPointer;
        public int lightCount;

        /// <summary>Which of the ship paint jobs to use; every ship shares the same UV layout.</summary>
        public int shipPaint;

        // Models refer to these two shared textures by the ids -5 and -4. They are added
        // after the level's own; -1 when the global folder is not there.
        private const int ClankTextureId = -5;
        private const int ShipTextureId = -4;
        private int clankTexture = -1;
        private int shipTexture = -1;

        /// <summary>The level an armor file borrows Ratchet's skeleton and animations from.</summary>
        private RCEngineFile level;
        private RCEngineFile openedFrom;
        private RCMobyModel ratchet;

        public readonly List<RCMobyEntry> mobyEntries = new List<RCMobyEntry>();
        public readonly List<RCTextureHeader> textures = new List<RCTextureHeader>();

        public string LevelDirectory
        {
            get { return Path.GetDirectoryName(enginePath); }
        }

        internal string GlobalDirectory
        {
            get
            {
                string root = Path.GetDirectoryName(LevelDirectory);
                return root == null ? null : Path.Combine(root, "global");
            }
        }

        public static RCEngineFile Load(string enginePath)
        {
            if (!File.Exists(enginePath))
                throw new FileNotFoundException("engine file not found", enginePath);

            var engine = new RCEngineFile();
            engine.enginePath = enginePath;
            engine.data = File.ReadAllBytes(enginePath);

            if (engine.data.Length < 0xA4)
                throw new InvalidDataException("File is too small to be an engine container.");

            engine.magic = RCBinary.U32(engine.data, 0xA0);
            engine.game = DetectGame(engine.data);
            engine.assetFolder = RCMobyBuilder.SafeName(Path.GetFileName(Path.GetDirectoryName(enginePath)));
            engine.ReadHeader();

            // vram.ps3 sits next to engine.ps3 in the same level folder.
            string dir = Path.GetDirectoryName(enginePath);
            string candidate = dir == null ? null : Path.Combine(dir, "vram.ps3");
            engine.vramPath = (candidate != null && File.Exists(candidate)) ? candidate : null;

            engine.ReadMobyTable();
            engine.ReadTextureTable(engine.texturePointer, engine.textureCount, engine.vramPath, 0, false);

            string global = engine.GlobalDirectory;
            if (global != null && engine.game != RCGame.RaC1 && engine.game != RCGame.Deadlocked)
            {
                engine.clankTexture = engine.AddSharedTexture(Path.Combine(global, "clank0.ps3"));
                engine.shipTexture = engine.AddSharedTexture(Path.Combine(global, "spaceships", "ship_tex0.ps3"));
            }

            return engine;
        }

        /// <summary>Which game a file is from, without reading the rest of it.</summary>
        public static RCGame PeekGame(string enginePath)
        {
            var head = new byte[0xA4];
            using (var file = new FileStream(enginePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (file.Read(head, 0, head.Length) < head.Length)
                    return RCGame.Unknown;
            }

            return DetectGame(head);
        }

        private static RCGame DetectGame(byte[] data)
        {
            uint magic = RCBinary.U32(data, 0xA0);
            switch (magic)
            {
                case 0x00000001: return RCGame.RaC1;
                case 0xEAA90001: return RCGame.RaC2;
                case 0xEAA60001: return RCGame.RaC3;
                case 0x008E008D: return RCGame.Deadlocked;
                default: return RCGame.Unknown;
            }
        }

        /// <summary>Section pointers. Deadlocked orders them differently from the first three games.</summary>
        private void ReadHeader()
        {
            bool dl = game == RCGame.Deadlocked;

            mobyModelPointer = RCBinary.I32(data, 0x00);
            skyboxPointer = RCBinary.I32(data, dl ? 0x14 : 0x10);
            collisionPointer = RCBinary.I32(data, dl ? 0x18 : 0x14);
            playerAnimationPointer = RCBinary.I32(data, dl ? 0x1C : 0x18);
            tieModelPointer = RCBinary.I32(data, dl ? 0x20 : 0x1C);
            tieModelCount = RCBinary.I32(data, dl ? 0x24 : 0x20);
            tiePointer = RCBinary.I32(data, dl ? 0x28 : 0x24);
            tieCount = RCBinary.I32(data, dl ? 0x2C : 0x28);
            shrubModelPointer = RCBinary.I32(data, dl ? 0x34 : 0x2C);
            shrubModelCount = RCBinary.I32(data, dl ? 0x38 : 0x30);
            shrubPointer = RCBinary.I32(data, dl ? 0x3C : 0x34);
            shrubCount = RCBinary.I32(data, dl ? 0x40 : 0x38);
            terrainPointer = RCBinary.I32(data, dl ? 0x48 : 0x3C);
            gadgetPointer = RCBinary.I32(data, dl ? 0x58 : 0x4C);
            gadgetCount = RCBinary.I32(data, dl ? 0x5C : 0x50);
            texturePointer = RCBinary.I32(data, dl ? 0x60 : 0x54);
            textureCount = RCBinary.I32(data, dl ? 0x64 : 0x58);
            lightPointer = RCBinary.I32(data, dl ? 0x68 : 0x5C);
            lightCount = RCBinary.I32(data, dl ? 0x6C : 0x60);
        }

        /// <summary>
        /// Moby table: an int32 count followed by count 8-byte slots
        /// (int16 padding, int16 model id, int32 offset into engine.ps3).
        /// </summary>
        private void ReadMobyTable()
        {
            if (!RCBinary.InRange(data, mobyModelPointer, 4))
                throw new InvalidDataException("Moby model table pointer is out of range.");

            int count = RCBinary.I32(data, mobyModelPointer);
            if (count < 0 || !RCBinary.InRange(data, mobyModelPointer + 4, count * 0x08))
                throw new InvalidDataException("Moby model table is out of range (count " + count + ").");

            for (int i = 0; i < count; i++)
            {
                int slot = mobyModelPointer + 4 + i * 0x08;
                mobyEntries.Add(new RCMobyEntry
                {
                    modelId = RCBinary.I16(data, slot + 0x02),
                    offset = RCBinary.I32(data, slot + 0x04),
                    source = this
                });
            }
        }

        /// <summary>
        /// Reads a texture table. <paramref name="payloadBase"/> is where the pixel data
        /// starts inside the payload file; it is only non-zero for cutscene model files,
        /// which carry their pixels themselves.
        /// </summary>
        private void ReadTextureTable(int pointer, int count, string payload, int payloadBase, bool ownPayload)
        {
            if (count <= 0 || !RCBinary.InRange(data, pointer, count * TextureHeaderSize))
                return;

            int first = textures.Count;

            for (int i = 0; i < count; i++)
            {
                int o = pointer + i * TextureHeaderSize;
                textures.Add(new RCTextureHeader
                {
                    index = first + i,
                    vramPointer = payloadBase + RCBinary.I32(data, o + 0x00),
                    mipMapCount = data[o + 0x05],
                    compressionFormat = data[o + 0x06],
                    width = RCBinary.I16(data, o + 0x18),
                    height = RCBinary.I16(data, o + 0x1A),
                    payloadPath = ownPayload ? payload : null
                });
            }

            // A texture's payload runs until the next texture's offset; the last one
            // runs to the end of the file.
            long payloadLength = (payload != null && File.Exists(payload)) ? new FileInfo(payload).Length : 0;
            for (int i = first; i < textures.Count; i++)
            {
                long end = (i < textures.Count - 1) ? textures[i + 1].vramPointer : payloadLength;
                textures[i].vramLength = (int) Math.Max(0, end - textures[i].vramPointer);
            }
        }

        /// <summary>Appends a texture that has a file of its own (a lone header plus .vram). Returns its index.</summary>
        private int AddSharedTexture(string path)
        {
            if (!File.Exists(path))
                return -1;

            RCEngineFile file = Open(path, null);
            file.ReadTextureTable(0, 1, Path.ChangeExtension(path, ".vram"), 0, true);
            if (file.textures.Count == 0)
                return -1;

            file.textures[0].index = textures.Count;
            textures.Add(file.textures[0]);
            return file.textures[0].index;
        }

        // ---------------------------------------------------------- categories

        /// <summary>All models of one kind that belong to this level.</summary>
        public List<RCMobyEntry> GetEntries(RCModelKind kind)
        {
            switch (kind)
            {
                case RCModelKind.Tie: return StaticEntries(kind, tieModelPointer, tieModelCount);
                case RCModelKind.Shrub: return StaticEntries(kind, shrubModelPointer, shrubModelCount);
                case RCModelKind.Weapon: return WeaponEntries();
                case RCModelKind.Armor: return ArmorEntries();
                case RCModelKind.Ship: return ShipEntries();
                case RCModelKind.SceneMoby: return SceneMobyEntries();
                default: return mobyEntries;
            }
        }

        private List<RCMobyEntry> StaticEntries(RCModelKind kind, int pointer, int count)
        {
            var result = new List<RCMobyEntry>();
            if (count <= 0 || !RCBinary.InRange(data, pointer, count * StaticModelSize))
                return result;

            for (int i = 0; i < count; i++)
            {
                int o = pointer + i * StaticModelSize;
                result.Add(new RCMobyEntry { kind = kind, source = this, offset = o, modelId = RCBinary.I16(data, o + 0x30) });
            }

            return result;
        }

        /// <summary>
        /// Weapons live in global/gadgets.ps3 (Ratchet and Clank 1 keeps them in the level).
        /// There every model numbers its textures from zero, so the ids are shifted by
        /// what the models before it used.
        /// </summary>
        private List<RCMobyEntry> WeaponEntries()
        {
            var result = new List<RCMobyEntry>();

            if (gadgetCount > 0 && RCBinary.InRange(data, gadgetPointer, gadgetCount * 0x10))
            {
                for (int i = 0; i < gadgetCount; i++)
                {
                    int o = gadgetPointer + i * 0x10;
                    result.Add(new RCMobyEntry
                    {
                        kind = RCModelKind.Weapon,
                        source = this,
                        modelId = RCBinary.I16(data, o + 0x02),
                        offset = RCBinary.I32(data, o + 0x04)
                    });
                }
            }

            string path = GlobalDirectory == null ? null : Path.Combine(GlobalDirectory, "gadgets.ps3");
            if (game == RCGame.RaC1 || game == RCGame.Deadlocked || path == null || !File.Exists(path))
                return result;

            RCEngineFile file = Open(path, "global_weapons");
            byte[] d = file.data;
            if (!RCBinary.InRange(d, 0, 0x3D0))
                return result;

            int count = Math.Min(RCBinary.I32(d, 0x3C0), 0x240 / 4);
            int texturesAt = RCBinary.I32(d, 0x3C4);
            file.ReadTextureTable(texturesAt, (d.Length - texturesAt) / TextureHeaderSize,
                Path.ChangeExtension(path, ".vram"), 0, true);

            int textureOffset = 0;
            for (int i = 0; i < count; i++)
            {
                int id = RCBinary.I32(d, 0x240 + i * 4);
                if (id == 0)
                    continue;

                var entry = new RCMobyEntry
                {
                    kind = RCModelKind.Weapon,
                    source = file,
                    modelId = (short) id,
                    offset = RCBinary.I32(d, i * 4),
                    textureOffset = textureOffset
                };

                result.Add(entry);
                textureOffset += RCMobyModel.TextureSpan(d, entry.offset);
            }

            return result;
        }

        /// <summary>Ratchet's armors. The files hold only a mesh; the skeleton and moves come from the level.</summary>
        private List<RCMobyEntry> ArmorEntries()
        {
            var result = new List<RCMobyEntry>();
            string folder = GlobalDirectory == null ? null : Path.Combine(GlobalDirectory, "armor");
            if (folder == null || !Directory.Exists(folder) || game == RCGame.Deadlocked)
                return result;

            // armorN_j.ps3 are the Japanese copies of the same armors.
            for (short i = 0; i < 100; i++)
            {
                string path = Path.Combine(folder, "armor" + i + ".ps3");
                if (!File.Exists(path))
                    continue;

                RCEngineFile file = Open(path, "global_armor");
                if (!RCBinary.InRange(file.data, 0, 0x10))
                    continue;

                file.level = this;
                file.assetFolder = "global_armor/" + "Armor_" + i.ToString("D2");
                file.ReadTextureTable(RCBinary.I32(file.data, 0x04), RCBinary.I32(file.data, 0x08),
                    Path.ChangeExtension(path, ".vram"), 0, true);

                result.Add(new RCMobyEntry
                {
                    kind = RCModelKind.Armor,
                    source = file,
                    modelId = i,
                    offset = RCBinary.I32(file.data, 0x00)
                });
            }

            return result;
        }

        /// <summary>The player's ship: three bodies that share one list of paint jobs, one file each.</summary>
        private List<RCMobyEntry> ShipEntries()
        {
            var result = new List<RCMobyEntry>();
            string folder = GlobalDirectory == null ? null : Path.Combine(GlobalDirectory, "spaceships");
            if (folder == null || !Directory.Exists(folder))
                return result;

            var paints = new List<RCTextureHeader>();
            for (int i = 0; i < 32; i++)
            {
                string path = Path.Combine(folder, "ship_tex" + i + ".ps3");
                if (!File.Exists(path))
                    continue;

                RCEngineFile file = Open(path, null);
                file.ReadTextureTable(0, 1, Path.ChangeExtension(path, ".vram"), 0, true);
                paints.AddRange(file.textures);
            }

            for (short i = 0; i < 3; i++)
            {
                string path = Path.Combine(folder, "ship_bodies" + i + ".ps3");
                if (!File.Exists(path))
                    continue;

                RCEngineFile file = Open(path, "global_ships");
                file.textures.AddRange(paints);
                result.Add(new RCMobyEntry { kind = RCModelKind.Ship, source = file, modelId = i, offset = 0 });
            }

            return result;
        }

        /// <summary>mobyloadN.ps3: models the level only loads for cutscene N.</summary>
        private List<RCMobyEntry> SceneMobyEntries()
        {
            var result = new List<RCMobyEntry>();

            for (int i = 0; i < 32; i++)
            {
                string path = Path.Combine(LevelDirectory, "mobyload" + i + ".ps3");
                if (!File.Exists(path))
                    continue;

                RCEngineFile file = Open(path, assetFolder + "/scene" + i);
                byte[] d = file.data;
                if (!RCBinary.InRange(d, 0, 0x10))
                    continue;

                int count = RCBinary.I32(d, 0x00);
                file.ReadTextureTable(RCBinary.I32(d, 0x08), RCBinary.I32(d, 0x04), path, RCBinary.I32(d, 0x0C), true);

                if (count < 0 || !RCBinary.InRange(d, 0x10, count * 0x0C))
                    continue;

                for (int m = 0; m < count; m++)
                {
                    int id = RCBinary.I32(d, 0x14 + m * 0x0C);
                    if (id == 0)
                        continue;

                    var entry = new RCMobyEntry
                    {
                        kind = RCModelKind.SceneMoby,
                        source = file,
                        sceneIndex = i,
                        modelId = (short) id,
                        offset = RCBinary.I32(d, 0x10 + m * 0x0C)
                    };

                    // Zero here means the model's textures are not in this file. Only Clank
                    // has that; his are shared by the whole game.
                    if (RCBinary.I32(d, 0x18 + m * 0x0C) == 0)
                    {
                        if (file.clankTexture < 0)
                            file.clankTexture = file.AddSharedTexture(Path.Combine(GlobalDirectory ?? "", "clank0.ps3"));
                        if (file.clankTexture >= 0)
                            entry.textureOffset = file.clankTexture;
                    }

                    result.Add(entry);
                }
            }

            return result;
        }

        /// <summary>
        /// A loading transition (global/transitionN/engine.ps3): its own small container with
        /// models, a sky and textures in engine.vram.
        /// </summary>
        internal RCEngineFile OpenTransition(string path, int index)
        {
            RCEngineFile file = Open(path, "global_transition" + index);
            file.skyboxPointer = RCBinary.I32(file.data, 0x08);
            file.mobyModelPointer = RCBinary.I32(file.data, 0x10);
            file.ReadTextureTable(RCBinary.I32(file.data, 0x2C), RCBinary.I32(file.data, 0x28), Path.ChangeExtension(path, ".vram"), 0, true);
            if (file.mobyModelPointer > 0)
                file.ReadMobyTable();
            return file;
        }

        /// <summary>
        /// A file that is only pictures, such as global/hud.ps3: texture headers, sometimes
        /// behind a small table of its own, with the pixels in a .vram of the same name.
        /// </summary>
        internal RCEngineFile OpenTextures(string path, string vram, string folder)
        {
            RCEngineFile file = Open(path, folder);

            // Every header has the same flags at 0x10, which is what tells where they begin.
            for (int o = 0; o + TextureHeaderSize <= file.data.Length; o += 4)
            {
                int count = 0;
                while (RCBinary.InRange(file.data, o + count * TextureHeaderSize, TextureHeaderSize)
                       && RCBinary.U32(file.data, o + count * TextureHeaderSize + 0x10) == 0x0000AAE4)
                    count++;

                if (count == 0)
                    continue;

                file.ReadTextureTable(o, count, vram, 0, true);
                o += count * TextureHeaderSize - 4;
            }

            return file;
        }

        /// <summary>The textures the level's interface sprites use.</summary>
        internal HashSet<int> UiTextures()
        {
            var result = new HashSet<int>();
            int head = game == RCGame.Deadlocked ? RCBinary.I32(data, 0x80) : RCBinary.I32(data, 0x74);
            if (head <= 0 || !RCBinary.InRange(data, head, 0x10))
                return result;

            int count = RCBinary.I16(data, head + 0x02);
            int sprites = RCBinary.I32(data, head + 0x08);
            if (count <= 0 || !RCBinary.InRange(data, sprites, count * 4))
                return result;

            for (int i = 0; i < count; i++)
            {
                int id = RCBinary.I32(data, sprites + i * 4);
                if (id >= 0 && id < textures.Count)
                    result.Add(id);
            }

            return result;
        }

        /// <summary>
        /// Which models use each sound of the level's bank. Header: 0x04 offset and 0x06 count
        /// of the level's own sounds, then the same pair per model in the order of the table.
        /// </summary>
        internal Dictionary<int, List<string>> SoundOwners()
        {
            var result = new Dictionary<int, List<string>>();
            int config = RCBinary.I32(data, game == RCGame.Deadlocked ? 0x54 : 0x48);
            if (config <= 0 || !RCBinary.InRange(data, config, 8 + mobyEntries.Count * 4))
                return result;

            for (int i = -1; i < mobyEntries.Count; i++)
            {
                int list = config + (ushort) RCBinary.I16(data, config + 0x08 + i * 4);
                int count = RCBinary.I16(data, config + 0x0A + i * 4);
                if (count <= 0 || !RCBinary.InRange(data, list, count * 4))
                    continue;

                string name = i < 0 ? "Level background"
                    : mobyEntries[i].KnownName ?? "Moby " + ((ushort) mobyEntries[i].modelId).ToString("X4");

                for (int k = 0; k < count; k++)
                {
                    int sound = RCBinary.I32(data, list + k * 4);
                    List<string> names;
                    if (!result.TryGetValue(sound, out names))
                        result[sound] = names = new List<string>();
                    if (!names.Contains(name))
                        names.Add(name);
                }
            }

            return result;
        }

        /// <summary>The weapon names by their slot in global/gadgets.ps3.</summary>
        internal Dictionary<int, string> WeaponSlots()
        {
            var result = new Dictionary<int, string>();
            string path = GlobalDirectory == null ? null : Path.Combine(GlobalDirectory, "gadgets.ps3");
            if (path == null || !File.Exists(path))
                return result;

            var head = new byte[0x3D0];
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (file.Read(head, 0, head.Length) < head.Length)
                    return result;
            }

            int count = Math.Min(RCBinary.I32(head, 0x3C0), 0x240 / 4);
            for (int i = 0; i < count; i++)
            {
                int id = RCBinary.I32(head, 0x240 + i * 4);
                if (id != 0)
                    result[i] = RCNames.Model(game, RCModelKind.Weapon, id) ?? "Weapon " + id.ToString("X4");
            }

            return result;
        }

        /// <summary>
        /// Another level of the same game, to borrow models from. Its textures are read
        /// from its own vram.ps3, whichever level is open.
        /// </summary>
        internal static RCEngineFile LoadOther(string enginePath)
        {
            RCEngineFile file = Load(enginePath);
            foreach (RCTextureHeader texture in file.textures)
                texture.payloadPath = texture.payloadPath ?? file.vramPath;
            return file;
        }

        private RCEngineFile Open(string path, string folder)
        {
            return new RCEngineFile { openedFrom = this, enginePath = path, data = File.ReadAllBytes(path), game = game, assetFolder = folder };
        }

        // -------------------------------------------------------------- models

        public RCMobyModel ReadMoby(RCMobyEntry entry)
        {
            RCEngineFile file = entry.source ?? this;
            RCMobyModel model;

            switch (entry.kind)
            {
                case RCModelKind.Tie:
                    return RCMobyModel.ParseStatic(file.data, entry.offset, entry.modelId, 0x18);

                case RCModelKind.Shrub:
                    return RCMobyModel.ParseStatic(file.data, entry.offset, entry.modelId, 0x10);

                case RCModelKind.Armor:
                    return RCMobyModel.ParseArmor(file.data, entry.offset, file.level.Ratchet());

                case RCModelKind.Ship:
                    model = RCMobyModel.Parse(file.data, 0, entry.modelId, true);
                    for (int i = 0; i < model.textureConfigs.Count; i++)
                        model.textureConfigs[i].textureId = Math.Max(0, Math.Min(file.shipPaint, file.textures.Count - 1));
                    return model;

                default:
                    model = RCMobyModel.Parse(file.data, entry.offset, entry.modelId);
                    for (int i = 0; i < model.textureConfigs.Count; i++)
                    {
                        RCTextureConfig config = model.textureConfigs[i];
                        if (config.textureId >= 0)
                            config.textureId += entry.textureOffset;
                        else if (config.textureId == ClankTextureId && file.clankTexture >= 0)
                            config.textureId = file.clankTexture;
                        else if (config.textureId == ShipTextureId && file.shipTexture >= 0)
                            config.textureId = file.shipTexture;
                    }
                    return model;
            }
        }

        /// <summary>
        /// Ratchet's skeleton and moves. In the level he has no mesh (the armors carry it),
        /// and his animations sit in a table of their own.
        /// </summary>
        private RCMobyModel Ratchet()
        {
            if (ratchet == null)
            {
                RCMobyEntry entry = mobyEntries.Find(e => e.modelId == 0 && e.HasModel);
                if (entry == null)
                    throw new InvalidDataException("This level has no Ratchet to take the skeleton from.");

                ratchet = RCMobyModel.Parse(data, entry.offset, 0);
                ratchet.ReadPlayerAnimations(data, playerAnimationPointer);
            }

            return ratchet;
        }

        /// <summary>
        /// The level this file was opened from, or itself. The picture that chrome parts
        /// reflect is always the first texture of the level, whatever file the model is in.
        /// </summary>
        public RCEngineFile Level
        {
            get { return openedFrom ?? this; }
        }

        /// <summary>The level whose clips and controller an armor uses, or null for other models.</summary>
        public RCEngineFile AnimationOwner
        {
            get { return level; }
        }
    }
}
