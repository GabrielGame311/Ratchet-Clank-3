using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RatchetImport
{
    // In the order they are listed.
    public enum RCCutsceneKind
    {
        /// <summary>levelN/scene[i]: people talking in a level.</summary>
        Scene,

        /// <summary>The Rangers' ship lets Ratchet out at the start of a level. Rebuilt, see <see cref="RCDropship"/>.</summary>
        Dropoff,

        /// <summary>The Rangers' ship leaves a continue point. Rebuilt as well.</summary>
        Takeoff,

        /// <summary>global/space_scene[i]: aboard the ship between planets.</summary>
        Space,

        /// <summary>global/transitionN: the shots shown while a planet loads.</summary>
        Transition
    }

    /// <summary>One cutscene that can be played or exported. Folders that hold several give one each.</summary>
    public sealed class RCCutsceneRef
    {
        public RCCutsceneKind kind;

        /// <summary>The scene's own folder; the level's for the dropship scenes.</summary>
        public string path;

        /// <summary>The engine.ps3 of the level it belongs to, or null for the ones every level shares.</summary>
        public string levelEngine;

        public int index;
        public int segment;
        public int segmentCount = 1;
        public string label = "";

        /// <summary>Who is in it, for the list.</summary>
        public string actors = "";

        public bool IsGlobal
        {
            get { return levelEngine == null; }
        }

        /// <summary>The same name that Replanetizer gives it.</summary>
        public string Name
        {
            get
            {
                switch (kind)
                {
                    case RCCutsceneKind.Dropoff: return "dropship_dropoff";
                    case RCCutsceneKind.Takeoff: return "dropship" + (index + 1) + "_takeoff";
                    case RCCutsceneKind.Transition: return "transition" + index + "_shot" + (segment + 1);
                    default:
                        return (kind == RCCutsceneKind.Space ? "space_scene" : "scene") + index
                            + (segmentCount > 1 ? "_part" + (segment + 1) : "");
                }
            }
        }

        public string Title
        {
            get
            {
                string note = label.Length > 0 ? "  (" + label + ")" : "";
                string part = segmentCount > 1 ? "  part " + (segment + 1) + " of " + segmentCount : "";

                switch (kind)
                {
                    case RCCutsceneKind.Dropoff: return "Dropship drop-off" + note;
                    case RCCutsceneKind.Takeoff: return "Dropship takeoff " + (index + 1) + note;
                    case RCCutsceneKind.Transition: return "Loading transition " + index + "  shot " + (segment + 1) + " of " + segmentCount + note;
                    case RCCutsceneKind.Space: return "Space scene " + index + part;
                    default: return "Scene " + index + part;
                }
            }
        }
    }

    public struct RCCameraFrame
    {
        public Vector3 position;
        public Quaternion rotation;

        /// <summary>Vertical, in degrees.</summary>
        public float fieldOfView;
    }

    public sealed class RCCutsceneActor
    {
        public short modelId;

        /// <summary>How many bones the scene moves. A model can have more or fewer.</summary>
        public int boneCount;

        public readonly List<RCFrame> frames = new List<RCFrame>();

        /// <summary>Where the actor stands, one per frame.</summary>
        public readonly List<Vector3> positions = new List<Vector3>();

        /// <summary>The scene's poses for a model, with bones the scene does not know left at rest.</summary>
        internal RCAnimation AnimationFor(RCMobyModel model)
        {
            // Speed is given in sixtieths of a second per frame.
            var animation = new RCAnimation { speed = RCCutscene.ActorRate / 60f };
            int bones = model.boneCount;
            Quaternion[] rest = null;

            foreach (RCFrame frame in frames)
            {
                int known = frame.rotations.Length;
                if (known >= bones)
                {
                    animation.frames.Add(frame);
                    continue;
                }

                if (rest == null)
                {
                    rest = new Quaternion[bones];
                    for (int i = 0; i < bones; i++)
                        rest[i] = RCMobyFactory.RestRotation(model, i);
                }

                var padded = new RCFrame
                {
                    speed = frame.speed,
                    rotations = (Quaternion[]) rest.Clone(),
                    translations = new Vector3[bones],
                    hasTranslation = new bool[bones],
                    scales = new Vector3[bones],
                    hasScale = new bool[bones]
                };

                Array.Copy(frame.rotations, padded.rotations, known);
                Array.Copy(frame.translations, padded.translations, known);
                Array.Copy(frame.hasTranslation, padded.hasTranslation, known);
                Array.Copy(frame.scales, padded.scales, known);
                Array.Copy(frame.hasScale, padded.hasScale, known);
                animation.frames.Add(padded);
            }

            return animation;
        }
    }

    /// <summary>Things that move as one, such as the parts of the dropship. One place per actor frame.</summary>
    public sealed class RCCutsceneMover
    {
        public string name;
        public readonly List<Vector3> positions = new List<Vector3>();
        public readonly List<Quaternion> rotations = new List<Quaternion>();
    }

    /// <summary>An object without moves of its own: asteroids, ship parts.</summary>
    public sealed class RCCutsceneProp
    {
        public short modelId;
        public string name;

        /// <summary>The level model it is, when the scene is built from the level's own objects.</summary>
        public RCMobyEntry entry;

        /// <summary>Relative to its mover when it has one.</summary>
        public Matrix4x4 matrix;

        public int mover = -1;

        /// <summary>The level object that this is, to be hidden while the scene plays. -1 for none.</summary>
        public int replaces = -1;
    }

    /// <summary>
    /// A cutscene ready to play. Everything is in Unity space at the scale of the game.
    ///
    /// Scene files are split in chunks (big endian):
    ///   0x00 camera frames in all   0x08 always -6   0x0C actor count (n)
    ///   0x10 n + 1 offsets: the camera frames, then one section per actor
    ///   camera frame (0x20): position, pad, rotation, tangent of half the field of view
    ///   actor section: 0x00 model id, 0x0C offset of the positions, 0x2C one offset per
    ///     frame (from 0x10 into the section) to an ordinary animation frame
    /// The last frame of a chunk repeats the first one of the next.
    /// </summary>
    public sealed class RCCutscene
    {
        public const float CameraRate = 60f;
        public const float ActorRate = 30f;

        public RCCutsceneRef source;

        public readonly List<RCCameraFrame> camera = new List<RCCameraFrame>();
        public readonly List<RCCutsceneActor> actors = new List<RCCutsceneActor>();
        public readonly List<RCCutsceneProp> props = new List<RCCutsceneProp>();
        public readonly List<RCCutsceneMover> movers = new List<RCCutsceneMover>();

        /// <summary>The file with the models of a loading transition, which brings its own; null otherwise.</summary>
        public RCEngineFile ownFile;

        public float Duration
        {
            get
            {
                float length = camera.Count / CameraRate;
                foreach (RCCutsceneActor actor in actors)
                    length = Mathf.Max(length, actor.frames.Count / ActorRate);
                foreach (RCCutsceneMover mover in movers)
                    length = Mathf.Max(length, mover.positions.Count / ActorRate);
                return length;
            }
        }

        /// <summary>The two frames around a moment and how far it is between them.</summary>
        public static float FrameAt(float time, int count, out int a, out int b)
        {
            float f = Mathf.Max(0f, time * ActorRate);
            a = Mathf.Clamp(Mathf.FloorToInt(f), 0, Mathf.Max(0, count - 1));
            b = Mathf.Min(a + 1, Mathf.Max(0, count - 1));
            return a == b ? 0f : f - a;
        }

        // ------------------------------------------------------------- finding

        private static readonly Regex SceneFolder = new Regex(@"^scene\[(\d+)\]$", RegexOptions.IgnoreCase);
        private static readonly Regex SpaceFolder = new Regex(@"^space_scene\[(\d+)\]$", RegexOptions.IgnoreCase);
        private static readonly Regex TransitionFolder = new Regex(@"^transition(\d+)$", RegexOptions.IgnoreCase);

        /// <summary>The scene folders of a level. The _pal copies next to them hold the same scenes at 50 Hz.</summary>
        public static List<RCCutsceneRef> InLevel(string enginePath, RCGame game)
        {
            return InFolder(Path.GetDirectoryName(enginePath), SceneFolder, RCCutsceneKind.Scene, enginePath, game);
        }

        /// <summary>The scenes in the global folder: aboard the ship, and the loading transitions.</summary>
        public static List<RCCutsceneRef> Shared(string globalFolder, RCGame game)
        {
            List<RCCutsceneRef> result = InFolder(globalFolder, SpaceFolder, RCCutsceneKind.Space, null, game);

            foreach (var folder in Numbered(globalFolder, TransitionFolder))
            {
                string file = Path.Combine(folder.Value, "engine.ps3");
                if (!File.Exists(file))
                    continue;

                byte[] data = File.ReadAllBytes(file);
                List<List<(int offset, int size)>> shots = Shots(data);

                for (int i = 0; i < shots.Count; i++)
                {
                    List<short> ids = ActorIds(data, shots[i][0].offset);
                    List<short> first = ActorIds(data, shots[0][0].offset);

                    result.Add(new RCCutsceneRef
                    {
                        kind = RCCutsceneKind.Transition,
                        path = folder.Value,
                        index = folder.Key,
                        segment = i,
                        segmentCount = shots.Count,
                        label = first.Contains(0x1E01) ? "Galactic Rangers dropship"
                            : first.Exists(id => id >= 0x0D54 && id <= 0x0D56) ? "Player ship"
                            : first.Contains(0) ? "Ratchet & Clank"
                            : RCBinary.I32(data, 0x14) >= 20 ? "Asteroids" : "",
                        actors = Names(ids, game)
                    });
                }
            }

            return result;
        }

        private static List<RCCutsceneRef> InFolder(string parent, Regex pattern, RCCutsceneKind kind, string levelEngine, RCGame game)
        {
            var result = new List<RCCutsceneRef>();

            foreach (var folder in Numbered(parent, pattern))
            {
                List<List<string>> segments = Segments(folder.Value);
                for (int i = 0; i < segments.Count; i++)
                {
                    result.Add(new RCCutsceneRef
                    {
                        kind = kind,
                        path = folder.Value,
                        levelEngine = levelEngine,
                        index = folder.Key,
                        segment = i,
                        segmentCount = segments.Count,
                        actors = Names(ActorIds(segments[i][0]), game)
                    });
                }
            }

            return result;
        }

        private static SortedDictionary<int, string> Numbered(string parent, Regex pattern)
        {
            var result = new SortedDictionary<int, string>();
            if (parent == null || !Directory.Exists(parent))
                return result;

            foreach (string folder in Directory.GetDirectories(parent))
            {
                Match match = pattern.Match(Path.GetFileName(folder));
                if (match.Success)
                    result[int.Parse(match.Groups[1].Value)] = folder;
            }

            return result;
        }

        /// <summary>
        /// The chunk files of a folder in playing order. Some folders hold two scenes after
        /// each other, with a tiny file of filler between them.
        /// </summary>
        private static List<List<string>> Segments(string folder)
        {
            var result = new List<List<string>>();
            List<string> current = null;

            for (int i = 0; ; i++)
            {
                string path = Path.Combine(folder, "chunk" + i + ".ps3");
                if (!File.Exists(path))
                    return result;

                if (!IsChunk(ReadHead(path, 0x10), 0))
                {
                    current = null;
                    continue;
                }

                if (current == null)
                    result.Add(current = new List<string>());
                current.Add(path);
            }
        }

        private static bool IsChunk(byte[] data, int offset)
        {
            return RCBinary.InRange(data, offset, 0x10) && RCBinary.I32(data, offset + 0x08) == -6
                && RCBinary.I32(data, offset + 0x0C) >= 0 && RCBinary.I32(data, offset + 0x0C) <= 256;
        }

        private static byte[] ReadHead(string path, int length)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return ReadAt(file, 0, length);
        }

        private static byte[] ReadAt(FileStream file, int offset, int length)
        {
            var result = new byte[length];
            file.Seek(offset, SeekOrigin.Begin);
            int read = 0;
            int n;
            while (read < length && (n = file.Read(result, read, length - read)) > 0)
                read += n;
            return result;
        }

        /// <summary>The model ids in a chunk file, without reading all of it.</summary>
        private static List<short> ActorIds(string path)
        {
            var result = new List<short>();
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int count = RCBinary.I32(ReadAt(file, 0x0C, 4), 0);
                byte[] offsets = ReadAt(file, 0x14, count * 4);
                for (int i = 0; i < count; i++)
                    result.Add((short) RCBinary.I32(ReadAt(file, RCBinary.I32(offsets, i * 4), 4), 0));
            }

            return result;
        }

        private static List<short> ActorIds(byte[] data, int start)
        {
            var result = new List<short>();
            int count = RCBinary.I32(data, start + 0x0C);
            for (int i = 0; i < count; i++)
                result.Add((short) RCBinary.I32(data, start + RCBinary.I32(data, start + 0x14 + i * 4)));
            return result;
        }

        /// <summary>The shots of a loading transition: each a list of chunks inside the one file.</summary>
        private static List<List<(int offset, int size)>> Shots(byte[] data)
        {
            var result = new List<List<(int, int)>>();
            if (!RCBinary.InRange(data, 0, 0x70))
                return result;

            for (int slot = 0; slot < 10; slot++)
            {
                int table = RCBinary.I32(data, 0x3C + slot * 4);
                if (table <= 0)
                    break;

                var chunks = new List<(int, int)>();
                for (int o = table; RCBinary.InRange(data, o, 8); o += 8)
                {
                    int offset = RCBinary.I32(data, o);
                    int size = RCBinary.I32(data, o + 4);
                    if (offset <= 0 || size < 0x30 || !RCBinary.InRange(data, offset, size) || !IsChunk(data, offset))
                        break;
                    chunks.Add((offset, size));
                }

                if (chunks.Count == 0)
                    break;
                result.Add(chunks);
            }

            return result;
        }

        // --------------------------------------------------------------- names

        private static string Names(List<short> ids, RCGame game)
        {
            var names = new List<string>();
            foreach (short id in ids)
            {
                string name = ActorName(id, game);
                if (!names.Contains(name))
                    names.Add(name);
            }

            return string.Join(", ", names);
        }

        public static string ActorName(short id, RCGame game)
        {
            // These only exist in the loading transitions, which the community lists leave out.
            switch (id)
            {
                case 0x1E01: return "Galactic Rangers Dropship";
                case 0x1F46:
                case 0x1F47: return "Atmosphere Cloud";
            }

            string name = RCNames.Model(game, RCModelKind.Moby, id);
            if (!string.IsNullOrEmpty(name))
                return name.Trim();

            return id >= 0x0D54 && id <= 0x0D56 ? "Player Ship" : "Moby_0x" + ((ushort) id).ToString("X4");
        }

        // ------------------------------------------------------------- reading

        /// <summary><paramref name="engine"/> is the level the scene belongs to, or any level for a shared one.</summary>
        public static RCCutscene Load(RCCutsceneRef source, RCEngineFile engine)
        {
            RCCutscene scene;

            switch (source.kind)
            {
                case RCCutsceneKind.Dropoff:
                    scene = RCDropship.Dropoff(engine);
                    break;

                case RCCutsceneKind.Takeoff:
                    scene = RCDropship.Takeoff(engine, source.index);
                    break;

                case RCCutsceneKind.Transition:
                    scene = LoadTransition(source, engine);
                    break;

                default:
                    scene = new RCCutscene();
                    List<string> chunks = Segments(source.path)[source.segment];
                    for (int i = 0; i < chunks.Count; i++)
                    {
                        byte[] data = File.ReadAllBytes(chunks[i]);
                        scene.ReadChunk(data, 0, data.Length, i == chunks.Count - 1);
                    }
                    break;
            }

            scene.source = source;
            return scene;
        }

        private static RCCutscene LoadTransition(RCCutsceneRef source, RCEngineFile engine)
        {
            var scene = new RCCutscene { ownFile = engine.OpenTransition(Path.Combine(source.path, "engine.ps3"), source.index) };
            byte[] data = scene.ownFile.data;
            List<(int offset, int size)> chunks = Shots(data)[source.segment];

            for (int i = 0; i < chunks.Count; i++)
                scene.ReadChunk(data, chunks[i].offset, chunks[i].size, i == chunks.Count - 1);

            // Placed objects (0x28): model id, position, rotation, scale, colour.
            int count = RCBinary.I32(data, 0x14);
            int table = RCBinary.I32(data, 0x1C);

            for (int i = 0; i < count && RCBinary.InRange(data, table + i * 0x28, 0x28); i++)
            {
                int o = table + i * 0x28;
                short id = (short) RCBinary.I32(data, o);
                scene.props.Add(new RCCutsceneProp
                {
                    modelId = id,
                    name = ActorName(id, engine.game),
                    matrix = Matrix4x4.TRS(RCMobyFactory.SwapYZ(RCBinary.V3(data, o + 0x04)),
                        RCMobyFactory.SwapYZ(Euler(RCBinary.V3(data, o + 0x10))), Vector3.one * RCBinary.F32(data, o + 0x1C))
                });
            }

            return scene;
        }

        /// <summary>The game's Euler angles: around X first, then Y, then Z.</summary>
        internal static Quaternion Euler(Vector3 radians)
        {
            return RCLevelFile.Axis(2, radians.z) * RCLevelFile.Axis(1, radians.y) * RCLevelFile.Axis(0, radians.x);
        }

        internal static RCCameraFrame CameraFrame(Vector3 position, Vector3 rotation, float halfTangent)
        {
            // At zero rotation the game's camera looks straight down.
            Quaternion q = Euler(new Vector3(rotation.x - Mathf.PI / 2f, rotation.y, rotation.z));

            return new RCCameraFrame
            {
                position = RCMobyFactory.SwapYZ(position),
                rotation = Quaternion.LookRotation(RCMobyFactory.SwapYZ(q * new Vector3(0f, 1f, 0f)),
                    RCMobyFactory.SwapYZ(q * new Vector3(0f, 0f, 1f))),
                fieldOfView = halfTangent > 0f ? 2f * Mathf.Atan(halfTangent) * Mathf.Rad2Deg : 45f
            };
        }

        private void ReadChunk(byte[] data, int start, int length, bool last)
        {
            if (!IsChunk(data, start))
                throw new InvalidDataException("This is not a cutscene file.");

            int count = RCBinary.I32(data, start + 0x0C);
            var offsets = new int[count + 2];
            for (int i = 0; i <= count; i++)
                offsets[i] = RCBinary.I32(data, start + 0x10 + i * 4);
            offsets[count + 1] = length;

            int cameraRows = (offsets[1] - offsets[0]) / 0x20;
            int cameraFrames = cameraRows - (last ? 0 : 1);
            for (int i = 0; i < cameraFrames; i++)
            {
                int o = start + offsets[0] + i * 0x20;
                camera.Add(CameraFrame(RCBinary.V3(data, o), RCBinary.V3(data, o + 0x10), RCBinary.F32(data, o + 0x1C)));
            }

            var used = new HashSet<RCCutsceneActor>();
            var problems = new List<string>();

            for (int s = 1; s <= count; s++)
            {
                int section = start + offsets[s];
                short id = (short) RCBinary.I32(data, section);
                int positions = RCBinary.I32(data, section + 0x0C);
                int frames = (offsets[s + 1] - positions) / 0x10;

                // Actors run at half the camera's rate. A count far from that means that there is
                // other data after the positions of the last actor.
                int expected = (cameraRows + 1) / 2;
                if (cameraRows > 0 && frames > expected + 1)
                    frames = expected;
                if (positions <= offsets[s] || frames <= 0)
                    continue;

                // An actor normally keeps its place in the list through all the chunks.
                RCCutsceneActor actor = s <= actors.Count && actors[s - 1].modelId == id && !used.Contains(actors[s - 1])
                    ? actors[s - 1]
                    : actors.Find(a => a.modelId == id && !used.Contains(a));

                if (actor == null)
                    actors.Add(actor = new RCCutsceneActor { modelId = id });
                used.Add(actor);

                for (int f = 0; f < frames - (last ? 0 : 1); f++)
                {
                    int frame = section + 0x10 + RCBinary.I32(data, section + 0x2C + f * 4);
                    if (frame < section || !RCBinary.InRange(data, frame, 0x10))
                        break;

                    // The rotations come first, eight bytes each, and run up to the scales.
                    if (actor.boneCount == 0)
                        actor.boneCount = RCBinary.U16(data, frame + 0x08) / 8;

                    RCFrame pose = RCMobyModel.ReadFrame(data, frame, actor.boneCount, problems);
                    if (pose == null)
                        break;

                    actor.frames.Add(pose);
                    actor.positions.Add(RCMobyFactory.SwapYZ(RCBinary.V3(data, start + positions + f * 0x10)));
                }
            }

            if (problems.Count > 0)
                Debug.LogWarning("[Moby Importer] " + problems[0]);
        }
    }

    /// <summary>
    /// Finds the model for each actor. Scenes only name a model id, and the same id can be
    /// several models (Clank has a different skeleton from scene to scene), some of them in
    /// other levels.
    /// </summary>
    internal sealed class RCActorModels
    {
        private readonly RCEngineFile engine;
        private readonly Dictionary<RCEngineFile, List<RCMobyEntry>[]> entries = new Dictionary<RCEngineFile, List<RCMobyEntry>[]>();
        private readonly Dictionary<RCMobyEntry, RCMobyModel> parsed = new Dictionary<RCMobyEntry, RCMobyModel>();
        private readonly Dictionary<string, RCEngineFile> others = new Dictionary<string, RCEngineFile>();
        private readonly Dictionary<(short, int, int), RCMobyEntry> found = new Dictionary<(short, int, int), RCMobyEntry>();
        private Dictionary<short, List<string>> index;

        public RCActorModels(RCEngineFile engine)
        {
            this.engine = engine;
        }

        /// <summary>Ratchet's armors, in the order of their files.</summary>
        public List<RCMobyEntry> Armors
        {
            get { return Entries(engine)[(int) RCModelKind.Armor]; }
        }

        public RCMobyModel Read(RCMobyEntry entry)
        {
            RCMobyModel model;
            if (!parsed.TryGetValue(entry, out model))
            {
                try
                {
                    model = entry.source.ReadMoby(entry);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Moby Importer] " + entry.BaseName + " could not be read: " + e.Message);
                    model = new RCMobyModel();
                }

                parsed[entry] = model;
            }

            return model;
        }

        public RCMobyEntry Find(RCCutscene scene, short id, int bones)
        {
            if (scene.ownFile != null)
            {
                RCMobyEntry own = null;
                foreach (RCMobyEntry entry in scene.ownFile.mobyEntries)
                {
                    if (entry.modelId != id || !entry.HasModel || Read(entry).VertexCount == 0)
                        continue;
                    if (own == null || (bones > 0 && Read(own).boneCount != bones && Read(entry).boneCount == bones))
                        own = entry;
                }

                if (own != null)
                    return own;
            }

            int number = scene.source.kind == RCCutsceneKind.Scene ? scene.source.index : -1;
            var key = (id, bones, number);
            RCMobyEntry result;
            if (found.TryGetValue(key, out result))
                return result;

            result = Best(engine, id, bones, number);

            if (result == null || (bones > 0 && Read(result).boneCount != bones))
            {
                List<string> levels;
                Index().TryGetValue(id, out levels);

                foreach (string path in levels ?? new List<string>())
                {
                    if (Path.GetFullPath(path).Equals(Path.GetFullPath(engine.enginePath), StringComparison.OrdinalIgnoreCase))
                        continue;

                    RCMobyEntry candidate = Best(Other(path), id, bones, -1);
                    if (candidate == null)
                        continue;

                    if (bones <= 0 || Read(candidate).boneCount == bones)
                    {
                        result = candidate;
                        break;
                    }

                    result = result ?? candidate;
                }
            }

            found[key] = result;
            return result;
        }

        /// <summary>
        /// A model with the right skeleton first, then one loaded for this very scene, then
        /// the nearest skeleton.
        /// </summary>
        private RCMobyEntry Best(RCEngineFile file, short id, int bones, int sceneNumber)
        {
            if (file == null)
                return null;

            RCMobyEntry best = null;
            (int, int, int) bestRank = default;

            foreach (RCMobyEntry entry in Candidates(file, id))
            {
                RCMobyModel model = Read(entry);
                if (model.VertexCount == 0)
                    continue;

                var rank = (bones <= 0 || model.boneCount == bones ? 0 : 1,
                    sceneNumber >= 0 && entry.sceneIndex == sceneNumber ? 0 : 1,
                    bones <= 0 ? 0 : Math.Abs(model.boneCount - bones));

                if (best == null || rank.CompareTo(bestRank) < 0)
                {
                    best = entry;
                    bestRank = rank;
                }
            }

            return best;
        }

        private IEnumerable<RCMobyEntry> Candidates(RCEngineFile file, short id)
        {
            List<RCMobyEntry>[] lists = Entries(file);

            // In the level Ratchet is only a skeleton; his armors carry the mesh.
            if (id == 0 && lists[(int) RCModelKind.Armor].Count > 0)
                yield return lists[(int) RCModelKind.Armor][0];

            foreach (RCModelKind kind in new[] { RCModelKind.Moby, RCModelKind.SceneMoby, RCModelKind.Weapon })
            {
                foreach (RCMobyEntry entry in lists[(int) kind])
                {
                    if (entry.modelId == id && entry.HasModel)
                        yield return entry;
                }
            }

            foreach (RCMobyEntry entry in lists[(int) RCModelKind.Ship])
            {
                if (0x0D54 + entry.modelId == id)
                    yield return entry;
            }
        }

        private List<RCMobyEntry>[] Entries(RCEngineFile file)
        {
            List<RCMobyEntry>[] lists;
            if (entries.TryGetValue(file, out lists))
                return lists;

            lists = new List<RCMobyEntry>[7];
            foreach (RCModelKind kind in new[] { RCModelKind.Moby, RCModelKind.SceneMoby, RCModelKind.Weapon, RCModelKind.Armor, RCModelKind.Ship })
                lists[(int) kind] = file.GetEntries(kind);

            // A level without Ratchet has no skeleton for his armors.
            if (!file.mobyEntries.Exists(e => e.modelId == 0 && e.HasModel))
                lists[(int) RCModelKind.Armor].Clear();

            entries[file] = lists;
            return lists;
        }

        private RCEngineFile Other(string path)
        {
            RCEngineFile file;
            if (!others.TryGetValue(path, out file))
            {
                try
                {
                    file = RCEngineFile.LoadOther(path);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Moby Importer] Could not read " + path + ": " + e.Message);
                }

                others[path] = file;
            }

            return file;
        }

        /// <summary>Which levels have which models, from the tables at the start of their files.</summary>
        private Dictionary<short, List<string>> Index()
        {
            if (index != null)
                return index;

            index = new Dictionary<short, List<string>>();
            string root = Path.GetDirectoryName(engine.LevelDirectory);
            if (root == null)
                return index;

            string[] folders = Directory.GetDirectories(root, "level*");
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);

            foreach (string folder in folders)
            {
                string path = Path.Combine(folder, "engine.ps3");
                if (!File.Exists(path))
                    continue;

                var ids = new HashSet<short>();
                using (var file = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                {
                    int table = RCBinary.I32(file.ReadBytes(4), 0);
                    if (table > 0 && table + 4 <= file.BaseStream.Length)
                    {
                        file.BaseStream.Position = table;
                        AddIds(ids, file, RCBinary.I32(file.ReadBytes(4), 0), 8, 2, true);
                    }
                }

                foreach (string mobyload in Directory.GetFiles(folder, "mobyload*.ps3"))
                {
                    using (var file = new BinaryReader(new FileStream(mobyload, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    {
                        byte[] head = file.ReadBytes(0x10);
                        if (head.Length == 0x10)
                            AddIds(ids, file, RCBinary.I32(head, 0), 0x0C, 6, false);
                    }
                }

                foreach (short id in ids)
                {
                    List<string> list;
                    if (!index.TryGetValue(id, out list))
                        index[id] = list = new List<string>();
                    list.Add(path);
                }
            }

            return index;
        }

        private static void AddIds(HashSet<short> ids, BinaryReader file, int count, int size, int at, bool withZero)
        {
            if (count <= 0 || count > 4096)
                return;

            byte[] table = file.ReadBytes(count * size);
            for (int o = 0; o + size <= table.Length; o += size)
            {
                short id = RCBinary.I16(table, o + at);
                if (id != 0 || withZero)
                    ids.Add(id);
            }
        }
    }
}
