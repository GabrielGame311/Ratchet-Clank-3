using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>One placed object: which model, and its transform in Unity space.</summary>
    public sealed class RCPlacement
    {
        public short modelId;

        /// <summary>The game's own instance id for mobies, the list index for ties and shrubs.</summary>
        public int id;

        public Matrix4x4 matrix;
    }

    /// <summary>
    /// A path through the level: what platforms, ships, enemies and cameras follow, or a rail
    /// that Ratchet grinds on.
    /// </summary>
    public sealed class RCSpline
    {
        /// <summary>The number the game knows it by.</summary>
        public int id;

        /// <summary>A rail to grind on, which the game keeps in a list of its own.</summary>
        public bool rail;

        /// <summary>Ends where it starts. The first point is not repeated at the end.</summary>
        public bool closed;

        public readonly List<Vector3> points = new List<Vector3>();

        /// <summary>Only for several paths joined into one, in the order they are followed.</summary>
        public List<RCSpline> parts;

        /// <summary>Which of the parts are followed backwards.</summary>
        public List<bool> reversed;

        public string Name
        {
            get
            {
                if (parts == null)
                    return (rail ? "GrindRail_" : "Spline_") + id.ToString("D3");

                string name = "Spline";
                for (int i = 0; i < parts.Count; i++)
                {
                    // Long enough to tell them apart, short enough for a file name.
                    if (i == 12)
                        return name + "_and_" + (parts.Count - i) + "_more_" + parts[parts.Count - 1].id.ToString("D3");
                    name += (parts[i].rail ? "_R" : "_") + parts[i].id.ToString("D3");
                }

                return name;
            }
        }

        /// <summary>
        /// One path of several, in the order given. Each is turned the way that leaves the
        /// shortest gaps, but the game's own direction is kept unless turning is clearly better.
        /// </summary>
        public static RCSpline Join(List<RCSpline> paths)
        {
            const float TurnCost = 5f;
            int count = paths.Count;
            var cost = new float[count, 2];
            var from = new int[count, 2];

            for (int i = 0; i < count; i++)
            {
                for (int way = 0; way < 2; way++)
                {
                    cost[i, way] = way * TurnCost;
                    if (i == 0)
                        continue;

                    float forward = cost[i - 1, 0] + Vector3.Distance(paths[i - 1].End(false), paths[i].Start(way == 1));
                    float backward = cost[i - 1, 1] + Vector3.Distance(paths[i - 1].End(true), paths[i].Start(way == 1));
                    from[i, way] = backward < forward ? 1 : 0;
                    cost[i, way] += Mathf.Min(forward, backward);
                }
            }

            var turned = new bool[count];
            int chosen = cost[count - 1, 1] < cost[count - 1, 0] ? 1 : 0;
            for (int i = count - 1; i >= 0; i--)
            {
                turned[i] = chosen == 1;
                chosen = from[i, chosen];
            }

            var joined = new RCSpline { id = paths[0].id, parts = new List<RCSpline>(paths), reversed = new List<bool>(turned) };
            for (int i = 0; i < count; i++)
            {
                var points = new List<Vector3>(paths[i].points);
                if (paths[i].closed)
                    points.Add(points[0]);
                if (turned[i])
                    points.Reverse();
                joined.points.AddRange(points);
            }

            return joined;
        }

        private Vector3 Start(bool backwards)
        {
            return closed || !backwards ? points[0] : points[points.Count - 1];
        }

        private Vector3 End(bool backwards)
        {
            return closed || backwards ? points[0] : points[points.Count - 1];
        }

        /// <summary>
        /// Paths where one ends just where the next begins, such as the way a ship comes and
        /// the way it leaves. Only where there is no doubt about which one follows.
        /// </summary>
        public static List<List<RCSpline>> FindChains(List<RCSpline> all)
        {
            const float Reach = 3f;
            List<RCSpline> open = all.FindAll(s => !s.closed && !s.rail && s.points.Count > 1);
            var next = new Dictionary<RCSpline, RCSpline>();
            var before = new Dictionary<RCSpline, RCSpline>();

            foreach (RCSpline path in open)
            {
                List<RCSpline> after = open.FindAll(o => o != path && Vector3.Distance(path.End(false), o.Start(false)) < Reach);
                if (after.Count != 1 || open.FindAll(o => o != after[0] && Vector3.Distance(o.End(false), after[0].Start(false)) < Reach).Count != 1)
                    continue;
                next[path] = after[0];
                before[after[0]] = path;
            }

            var chains = new List<List<RCSpline>>();
            var used = new HashSet<RCSpline>();

            // From the first one, and then the ones that go round and have none, from the lowest number.
            for (int round = 0; round < 2; round++)
            {
                foreach (RCSpline first in open)
                {
                    if (used.Contains(first) || !next.ContainsKey(first) || round == 0 && before.ContainsKey(first))
                        continue;

                    var chain = new List<RCSpline>();
                    for (RCSpline at = first; at != null && used.Add(at); next.TryGetValue(at, out at))
                        chain.Add(at);
                    chains.Add(chain);
                }
            }

            return chains;
        }

        public float Length
        {
            get
            {
                float length = closed ? Vector3.Distance(points[points.Count - 1], points[0]) : 0f;
                for (int i = 1; i < points.Count; i++)
                    length += Vector3.Distance(points[i - 1], points[i]);
                return length;
            }
        }
    }

    /// <summary>A mesh whose submeshes are keyed by texture id or surface type.</summary>
    internal sealed class RCMeshData
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<Color32> colors = new List<Color32>();
        public readonly SortedDictionary<int, List<int>> triangles = new SortedDictionary<int, List<int>>();

        public List<int> Submesh(int key)
        {
            List<int> list;
            if (!triangles.TryGetValue(key, out list))
                triangles[key] = list = new List<int>();
            return list;
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.indexFormat = vertices.Count > 65535
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16;

            mesh.SetVertices(vertices);
            if (normals.Count > 0)
                mesh.SetNormals(normals);
            if (uvs.Count > 0)
                mesh.SetUVs(0, uvs);
            if (colors.Count > 0)
                mesh.SetColors(colors);

            mesh.subMeshCount = triangles.Count;
            int i = 0;
            foreach (List<int> list in triangles.Values)
                mesh.SetTriangles(list, i++, false);

            mesh.RecalculateBounds();
            if (uvs.Count > 0 && normals.Count > 0)
                mesh.RecalculateTangents();
            return mesh;
        }
    }

    public struct RCLight
    {
        public Color color;
        public Vector3 direction;
    }

    /// <summary>
    /// The parts of a level that are not models: where everything stands, the terrain,
    /// the collision, the sky, the lights and the fog. Everything is returned in Unity
    /// space (Y up) at the scale of the game.
    /// </summary>
    public sealed class RCLevelFile
    {
        private readonly RCEngineFile engine;
        private readonly byte[] data;

        /// <summary>Problems worth telling the user about.</summary>
        public readonly List<string> warnings = new List<string>();

        public bool hasFog;
        public Color fogColor;
        public float fogStart;
        public float fogEnd;

        /// <summary>Mean baked light on the terrain, the closest thing the game has to an ambient colour.</summary>
        public Color meanTerrainColor = Color.gray;

        public RCLevelFile(RCEngineFile engine)
        {
            this.engine = engine;
            data = engine.data;
        }

        // ---------------------------------------------------------- placements

        public List<RCPlacement> ReadTies()
        {
            return ReadStatics(engine.tiePointer, engine.tieCount);
        }

        public List<RCPlacement> ReadShrubs()
        {
            return ReadStatics(engine.shrubPointer, engine.shrubCount);
        }

        /// <summary>Tie and shrub instances (0x70 bytes): a 4x4 matrix in row-vector order, model id at 0x50.</summary>
        private List<RCPlacement> ReadStatics(int pointer, int count)
        {
            var result = new List<RCPlacement>();
            if (count <= 0 || !RCBinary.InRange(data, pointer, count * 0x70))
                return result;

            for (int i = 0; i < count; i++)
            {
                int o = pointer + i * 0x70;
                var m = Matrix4x4.identity;

                for (int row = 0; row < 3; row++)
                {
                    for (int col = 0; col < 4; col++)
                        m[row, col] = RCBinary.F32(data, o + (col * 4 + row) * 4);
                }

                result.Add(new RCPlacement { id = i, modelId = (short) RCBinary.I32(data, o + 0x50), matrix = RCMobyFactory.SwapYZ(m) });
            }

            return result;
        }

        /// <summary>
        /// Moby instances from the gameplay file next to engine.ps3. Rotation is stored as
        /// Euler angles applied X first, then Y, then Z.
        /// </summary>
        public List<RCPlacement> ReadMobies()
        {
            var result = new List<RCPlacement>();
            byte[] file = GameplayFile();

            if (file == null)
            {
                warnings.Add("No gameplay_ntsc next to engine.ps3, so no mobies could be placed.");
                return result;
            }

            int size, pointer, at, idAt, modelAt;
            switch (engine.game)
            {
                case RCGame.RaC1: size = 0x78; pointer = 0x44; at = 0x30; idAt = 0x0C; modelAt = 0x18; break;
                case RCGame.Deadlocked: size = 0x70; pointer = 0x30; at = 0x28; idAt = 0x08; modelAt = 0x10; break;
                default: size = 0x88; pointer = 0x4C; at = 0x40; idAt = 0x10; modelAt = 0x28; break;
            }

            ReadFog(file);

            int table = RCBinary.I32(file, pointer);
            if (table <= 0 || !RCBinary.InRange(file, table, 0x10))
                return result;

            int count = RCBinary.I32(file, table);
            if (count < 0 || !RCBinary.InRange(file, table + 0x10, count * size))
            {
                warnings.Add("The moby list is outside the gameplay file.");
                return result;
            }

            for (int i = 0; i < count; i++)
            {
                int o = table + 0x10 + i * size;
                float scale = RCBinary.F32(file, o + modelAt + 0x04);
                Vector3 euler = RCBinary.V3(file, o + at + 0x0C);

                Quaternion rotation = Axis(2, euler.z) * Axis(1, euler.y) * Axis(0, euler.x);

                result.Add(new RCPlacement
                {
                    id = RCBinary.I32(file, o + idAt),
                    modelId = (short) RCBinary.I32(file, o + modelAt),
                    matrix = Matrix4x4.TRS(RCMobyFactory.SwapYZ(RCBinary.V3(file, o + at)),
                        RCMobyFactory.SwapYZ(rotation), Vector3.one * scale)
                });
            }

            return result;
        }

        /// <summary>The gameplay file next to engine.ps3, or null.</summary>
        internal byte[] GameplayFile()
        {
            foreach (string name in new[] { "gameplay_ntsc", "gameplay_pal" })
            {
                string path = Path.Combine(engine.LevelDirectory, name);
                if (File.Exists(path))
                    return File.ReadAllBytes(path);
            }

            return null;
        }

        /// <summary>
        /// The level's paths and grind rails. Both lists open with a count and where the points
        /// begin; the rails have 0x20 bytes each of their own before the offsets.
        /// </summary>
        public List<RCSpline> ReadSplines()
        {
            var result = new List<RCSpline>();
            byte[] file = GameplayFile();
            if (file == null)
                return result;

            int splines, rails;
            switch (engine.game)
            {
                case RCGame.RaC1: splines = 0x70; rails = 0x74; break;
                case RCGame.Deadlocked: splines = 0x5C; rails = 0x60; break;
                default: splines = 0x78; rails = 0x7C; break;
            }

            ReadSplines(file, splines, false, result);
            ReadSplines(file, rails, true, result);
            return result;
        }

        private void ReadSplines(byte[] file, int pointer, bool rail, List<RCSpline> result)
        {
            int table = RCBinary.InRange(file, pointer, 4) ? RCBinary.I32(file, pointer) : 0;
            if (table <= 0 || !RCBinary.InRange(file, table, 0x10))
                return;

            int count = RCBinary.I32(file, table);
            int start = table + RCBinary.I32(file, table + 0x04);
            int offsets = table + 0x10 + (rail ? count * 0x20 : 0);

            if (count < 0 || count > 0xFFFF || !RCBinary.InRange(file, offsets, count * 4))
            {
                warnings.Add("The list of " + (rail ? "grind rails" : "splines") + " is outside the gameplay file.");
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int o = start + RCBinary.I32(file, offsets + i * 4);
                int points = RCBinary.InRange(file, o, 0x10) ? RCBinary.I32(file, o) : -1;
                if (points < 0 || points > 0xFFFF || !RCBinary.InRange(file, o + 0x10, points * 0x10))
                {
                    warnings.Add((rail ? "Grind rail " : "Spline ") + i + " points outside the file.");
                    continue;
                }

                var spline = new RCSpline { id = i, rail = rail };
                for (int p = 0; p < points; p++)
                    spline.points.Add(RCMobyFactory.SwapYZ(RCBinary.V3(file, o + 0x10 + p * 0x10)));

                if (points > 3 && Vector3.Distance(spline.points[0], spline.points[points - 1]) < 0.01f)
                {
                    spline.closed = true;
                    spline.points.RemoveAt(points - 1);
                }

                if (points > 0)
                    result.Add(spline);
            }
        }

        internal static Quaternion Axis(int axis, float radians)
        {
            float s = Mathf.Sin(radians * 0.5f);
            return new Quaternion(axis == 0 ? s : 0f, axis == 1 ? s : 0f, axis == 2 ? s : 0f, Mathf.Cos(radians * 0.5f));
        }

        /// <summary>
        /// Fog distances are stored times 1024, its strengths as 255 minus the amount. The
        /// game stops thickening at a set strength; Unity's linear fog always reaches full,
        /// so its end is moved out until both agree at the game's far distance.
        /// </summary>
        private void ReadFog(byte[] file)
        {
            int o = RCBinary.I32(file, 0x00);
            if (engine.game == RCGame.Deadlocked || o <= 0 || !RCBinary.InRange(file, o, 0x28))
                return;

            fogColor = new Color32((byte) RCBinary.I32(file, o + 0x0C), (byte) RCBinary.I32(file, o + 0x10),
                (byte) RCBinary.I32(file, o + 0x14), 255);

            float near = RCBinary.F32(file, o + 0x18) / 1024f;
            float far = RCBinary.F32(file, o + 0x1C) / 1024f;
            float strength = 1f - RCBinary.F32(file, o + 0x24) / 255f;

            hasFog = far > near && strength > 0.02f;
            fogStart = near;
            fogEnd = hasFog ? near + (far - near) / strength : far;
        }

        // ------------------------------------------------------------- terrain

        /// <summary>
        /// Terrain and collision files: the level itself, plus chunk1.ps3 and up on big
        /// levels. chunk0.ps3 repeats what is in engine.ps3.
        /// </summary>
        internal List<(string name, byte[] data, int terrain, int collision)> Chunks()
        {
            var result = new List<(string, byte[], int, int)> { ("Main", data, engine.terrainPointer, engine.collisionPointer) };

            for (int i = 1; i < 5; i++)
            {
                string path = Path.Combine(engine.LevelDirectory, "chunk" + i + ".ps3");
                if (!File.Exists(path))
                    continue;

                byte[] chunk = File.ReadAllBytes(path);
                if (RCBinary.InRange(chunk, 0, 8))
                    result.Add(("Chunk" + i, chunk, RCBinary.I32(chunk, 0x00), RCBinary.I32(chunk, 0x04)));
            }

            return result;
        }

        /// <summary>
        /// Terrain is stored as hundreds of small fragments with their vertices already in
        /// place. They are merged into square tiles, so Unity can still skip what is off
        /// screen without drawing hundreds of separate objects.
        /// </summary>
        internal SortedDictionary<string, RCMeshData> ReadTerrain(byte[] file, int pointer, float scale, float tileSize)
        {
            var tiles = new SortedDictionary<string, RCMeshData>(StringComparer.Ordinal);
            if (pointer <= 0 || !RCBinary.InRange(file, pointer, 0x60))
                return tiles;

            int heads = RCBinary.I32(file, pointer);
            int count = RCBinary.U16(file, pointer + 0x06);
            if (!RCBinary.InRange(file, heads, count * 0x30))
            {
                warnings.Add("The terrain list is outside the file.");
                return tiles;
            }

            double r = 0, g = 0, b = 0;
            long colored = 0;

            for (int i = 0; i < count; i++)
            {
                int o = heads + i * 0x30;
                int configs = RCBinary.I32(file, o + 0x10);
                int configCount = RCBinary.I32(file, o + 0x14);
                int firstVertex = RCBinary.U16(file, o + 0x18);
                int vertexCount = RCBinary.U16(file, o + 0x1A);
                int slot = RCBinary.U16(file, o + 0x22);

                if (slot > 3 || !RCBinary.InRange(file, configs, configCount * 0x10))
                {
                    warnings.Add("Terrain fragment " + i + " could not be read.");
                    continue;
                }

                int vertices = RCBinary.I32(file, pointer + 0x08 + slot * 4) + firstVertex * 0x1C;
                int colors = RCBinary.I32(file, pointer + 0x18 + slot * 4) + firstVertex * 0x04;
                int uvs = RCBinary.I32(file, pointer + 0x28 + slot * 4) + firstVertex * 0x08;
                int indices = RCBinary.I32(file, pointer + 0x38 + slot * 4);

                if (!RCBinary.InRange(file, vertices, vertexCount * 0x1C) || !RCBinary.InRange(file, uvs, vertexCount * 8)
                    || !RCBinary.InRange(file, colors, vertexCount * 4))
                {
                    warnings.Add("Terrain fragment " + i + " points outside the file.");
                    continue;
                }

                string tile = Mathf.FloorToInt(RCBinary.F32(file, o) / tileSize) + "_"
                    + Mathf.FloorToInt(RCBinary.F32(file, o + 0x04) / tileSize);

                RCMeshData mesh;
                if (!tiles.TryGetValue(tile, out mesh))
                    tiles[tile] = mesh = new RCMeshData();

                int start = mesh.vertices.Count;

                for (int v = 0; v < vertexCount; v++)
                {
                    int vo = vertices + v * 0x1C;
                    mesh.vertices.Add(RCMobyFactory.SwapYZ(RCBinary.V3(file, vo)) * scale);
                    mesh.normals.Add(RCMobyFactory.SwapYZ(RCBinary.V3(file, vo + 0x0C)).normalized);
                    mesh.uvs.Add(new Vector2(RCBinary.F32(file, uvs + v * 8), 1f - RCBinary.F32(file, uvs + v * 8 + 4)));

                    int c = colors + v * 4;
                    mesh.colors.Add(new Color32(file[c], file[c + 1], file[c + 2], file[c + 3]));
                    r += file[c]; g += file[c + 1]; b += file[c + 2];
                    colored++;
                }

                for (int c = 0; c < configCount; c++)
                {
                    int co = configs + c * 0x10;
                    int first = RCBinary.I32(file, co + 0x04);
                    int size = RCBinary.I32(file, co + 0x08);
                    if (size <= 0 || !RCBinary.InRange(file, indices + first * 2, size * 2))
                        continue;

                    List<int> target = mesh.Submesh(RCBinary.I32(file, co));

                    for (int t = 0; t + 2 < size; t += 3)
                    {
                        int io = indices + (first + t) * 2;
                        int i0 = RCBinary.U16(file, io) - firstVertex;
                        int i1 = RCBinary.U16(file, io + 2) - firstVertex;
                        int i2 = RCBinary.U16(file, io + 4) - firstVertex;

                        if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= vertexCount || i1 >= vertexCount || i2 >= vertexCount)
                            continue;

                        AddTriangle(mesh, target, start + i0, start + i1, start + i2);
                    }
                }
            }

            if (colored > 0)
                meanTerrainColor = new Color((float) (r / colored / 255), (float) (g / colored / 255), (float) (b / colored / 255));

            return tiles;
        }

        /// <summary>Winding follows the vertex normals, for the reasons given in <see cref="RCMobyFactory"/>.</summary>
        private static void AddTriangle(RCMeshData mesh, List<int> target, int a, int b, int c)
        {
            Vector3 face = Vector3.Cross(mesh.vertices[b] - mesh.vertices[a], mesh.vertices[c] - mesh.vertices[a]);
            bool reverse = Vector3.Dot(face, mesh.normals[a] + mesh.normals[b] + mesh.normals[c]) <= 0f;

            target.Add(a);
            target.Add(reverse ? c : b);
            target.Add(reverse ? b : c);
        }

        // ----------------------------------------------------------- collision

        /// <summary>Invisible walls that stop the player but nobody else. Not a type of the game's own.</summary>
        public const int PlayerOnlySurface = 0x100;

        /// <summary>Surface types as named by the community; the value is the low five bits of the type byte.</summary>
        public static string SurfaceName(int type)
        {
            switch (type)
            {
                case 0x00: return "Water";
                case 0x01: return "Lava";
                case 0x02: return "MagneticRamp";
                case 0x03: return "Quicksand";
                case 0x04: return "WaterSlide";
                case 0x05: return "GrindRail";
                case 0x07: return "Ice";
                case 0x08: return "SlideOff";
                case 0x09: return "NoLedgeGrab";
                case 0x0A: return "NoWallJump";
                case 0x0B: return "DeathMud";
                case 0x0C: return "SlideOffNoJump";
                case 0x0D: return "DeathIce";
                case 0x0E: return "WaterRipples";
                case 0x0F: return "WallJump";
                case 0x11: return "ElectricRamp";
                case 0x1F: return "Default";
                case PlayerOnlySurface: return "PlayerOnly";
                default: return "Type_" + type.ToString("X2");
            }
        }

        /// <summary>
        /// Collision is a grid of 4x4x4 cells, each listing the faces that touch it, so a
        /// face appears once per cell it crosses. The copies are dropped here. Returns one
        /// mesh per surface type.
        /// </summary>
        internal SortedDictionary<int, RCMeshData> ReadCollision(byte[] file, int pointer, float scale)
        {
            var result = new SortedDictionary<int, RCMeshData>();
            if (pointer <= 0 || !RCBinary.InRange(file, pointer, 0x10))
                return result;

            ReadPlayerCollision(file, pointer, scale, result);

            int root = RCBinary.I32(file, pointer);
            if (root <= 0)
                return result;

            root += pointer;

            var welded = new Dictionary<int, Dictionary<Vector3Int, int>>();
            var seen = new HashSet<(int, int, int, int)>();
            var corner = new Vector3[256];

            int zShift = RCBinary.U16(file, root);
            int zCount = RCBinary.U16(file, root + 2);

            for (int z = 0; z < zCount; z++)
            {
                int yo = RCBinary.I32(file, root + 4 + z * 4);
                if (yo == 0)
                    continue;

                yo += root;
                int yShift = RCBinary.U16(file, yo);
                int yCount = RCBinary.U16(file, yo + 2);

                for (int y = 0; y < yCount; y++)
                {
                    int xo = RCBinary.I32(file, yo + 4 + y * 4);
                    if (xo == 0)
                        continue;

                    xo += root;
                    int xShift = RCBinary.U16(file, xo);
                    int xCount = RCBinary.U16(file, xo + 2);

                    for (int x = 0; x < xCount; x++)
                    {
                        int cell = RCBinary.I32(file, xo + 4 + x * 4);
                        if (cell == 0)
                            continue;

                        cell += root;
                        int faceCount = RCBinary.U16(file, cell);
                        int vertexCount = file[cell + 2];
                        int quadCount = file[cell + 3];

                        int vertices = cell + 4;
                        int faces = vertices + vertexCount * 0x0C;
                        int quads = faces + faceCount * 4;
                        if (!RCBinary.InRange(file, vertices, vertexCount * 0x0C + faceCount * 4 + quadCount))
                            continue;

                        var center = new Vector3(4f * (xShift + x + 0.5f), 4f * (yShift + y + 0.5f), 4f * (zShift + z + 0.5f));
                        for (int v = 0; v < vertexCount; v++)
                            corner[v] = RCBinary.V3(file, vertices + v * 0x0C) / 1024f + center;

                        for (int f = 0; f < faceCount; f++)
                        {
                            int fo = faces + f * 4;
                            int type = file[fo + 3] & 0x1F;

                            RCMeshData mesh;
                            if (!result.TryGetValue(type, out mesh))
                            {
                                result[type] = mesh = new RCMeshData();
                                welded[type] = new Dictionary<Vector3Int, int>();
                            }

                            int a = Weld(mesh, welded[type], corner[file[fo]], scale);
                            int b = Weld(mesh, welded[type], corner[file[fo + 1]], scale);
                            int c = Weld(mesh, welded[type], corner[file[fo + 2]], scale);
                            AddFace(mesh, seen, type, a, b, c);

                            if (f < quadCount)
                                AddFace(mesh, seen, type, a, c, Weld(mesh, welded[type], corner[file[quads + f]], scale));
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// The player's own collision: a count, then from 0x10 one 0x10 byte entry per piece
        /// (bounding sphere, triangle and vertex counts, data offset). Vertices are three
        /// u16 in 1/64 units, triangles three bytes; both are padded to a multiple of four.
        /// </summary>
        private static void ReadPlayerCollision(byte[] file, int pointer, float scale, SortedDictionary<int, RCMeshData> result)
        {
            int start = RCBinary.I32(file, pointer + 0x04);
            if (start <= 0 || !RCBinary.InRange(file, pointer + start, 0x10))
                return;

            start += pointer;
            int count = RCBinary.I32(file, start);
            if (count <= 0 || !RCBinary.InRange(file, start + 0x10, count * 0x10))
                return;

            var mesh = new RCMeshData();
            var known = new Dictionary<Vector3Int, int>();
            var seen = new HashSet<(int, int, int, int)>();
            var index = new int[3];

            for (int i = 0; i < count; i++)
            {
                int o = start + 0x10 + i * 0x10;
                int triangleCount = RCBinary.U16(file, o + 0x08);
                int vertexCount = RCBinary.U16(file, o + 0x0A);
                int vertices = start + RCBinary.I32(file, o + 0x0C);
                int triangles = vertices + vertexCount * 8;
                if (!RCBinary.InRange(file, vertices, vertexCount * 8 + triangleCount * 4))
                    continue;

                for (int t = 0; t < triangleCount; t++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int v = vertices + file[triangles + t * 4 + k] * 8;
                        index[k] = Weld(mesh, known, new Vector3(RCBinary.U16(file, v), RCBinary.U16(file, v + 2),
                            RCBinary.U16(file, v + 4)) / 64f, scale);
                    }

                    AddFace(mesh, seen, PlayerOnlySurface, index[0], index[1], index[2]);
                }
            }

            result[PlayerOnlySurface] = mesh;
        }

        private static int Weld(RCMeshData mesh, Dictionary<Vector3Int, int> known, Vector3 p, float scale)
        {
            var key = new Vector3Int(Mathf.RoundToInt(p.x * 256f), Mathf.RoundToInt(p.y * 256f), Mathf.RoundToInt(p.z * 256f));

            int index;
            if (known.TryGetValue(key, out index))
                return index;

            index = mesh.vertices.Count;
            mesh.vertices.Add(RCMobyFactory.SwapYZ(p) * scale);
            known[key] = index;
            return index;
        }

        private static void AddFace(RCMeshData mesh, HashSet<(int, int, int, int)> seen, int type, int a, int b, int c)
        {
            if (a == b || b == c || a == c)
                return;

            // Rotate the smallest index to the front, which leaves the facing alone.
            while (a > b || a > c)
            {
                int first = a;
                a = b;
                b = c;
                c = first;
            }

            if (!seen.Add((type, a, b, c)))
                return;

            List<int> target = mesh.Submesh(0);
            target.Add(a);
            target.Add(b);
            target.Add(c);
        }

        // ------------------------------------------------------- sky and light

        /// <summary>
        /// The sky: layered shells around the camera, drawn in order. The submesh keys count
        /// up in that order; <paramref name="textureIds"/> gives each one's texture, zero
        /// meaning plain vertex colours.
        /// </summary>
        internal RCMeshData ReadSky(List<int> textureIds)
        {
            int o = engine.skyboxPointer;
            int head = engine.game == RCGame.Deadlocked ? 0x20 : 0x1C;
            if (o <= 0 || !RCBinary.InRange(data, o, head))
                return null;

            int shellCount = RCBinary.I16(data, o + 0x06);
            int vertices = RCBinary.I32(data, o + head - 0x08);
            int indices = RCBinary.I32(data, o + head - 0x04);
            int vertexCount = (indices - vertices) / 0x18;

            if (shellCount <= 0 || vertexCount <= 0 || !RCBinary.InRange(data, vertices, vertexCount * 0x18)
                || !RCBinary.InRange(data, o + head, shellCount * 4))
                return null;

            var mesh = new RCMeshData();

            for (int v = 0; v < vertexCount; v++)
            {
                int vo = vertices + v * 0x18;
                mesh.vertices.Add(RCMobyFactory.SwapYZ(RCBinary.V3(data, vo)));
                mesh.uvs.Add(new Vector2(RCBinary.F32(data, vo + 0x0C), 1f - RCBinary.F32(data, vo + 0x10)));
                mesh.colors.Add(new Color32(data[vo + 0x14], data[vo + 0x15], data[vo + 0x16], data[vo + 0x17]));
            }

            for (int i = 0; i < shellCount; i++)
            {
                int shell = RCBinary.I32(data, o + head + i * 4);
                if (!RCBinary.InRange(data, shell, 0x10))
                    continue;

                int configCount = RCBinary.I16(data, shell + 0x02);
                if (!RCBinary.InRange(data, shell + 0x10, configCount * 0x10))
                    continue;

                for (int c = 0; c < configCount; c++)
                {
                    int co = shell + 0x10 + c * 0x10;
                    int first = RCBinary.I32(data, co + 0x04);
                    int size = RCBinary.I32(data, co + 0x08);
                    if (size <= 0 || !RCBinary.InRange(data, indices + first * 2, size * 2))
                        continue;

                    List<int> target = mesh.Submesh(textureIds.Count);
                    textureIds.Add(RCBinary.I32(data, co));

                    for (int t = 0; t + 2 < size; t += 3)
                    {
                        int io = indices + (first + t) * 2;
                        int a = RCBinary.U16(data, io);
                        int b = RCBinary.U16(data, io + 2);
                        int d = RCBinary.U16(data, io + 4);
                        if (a >= vertexCount || b >= vertexCount || d >= vertexCount)
                            continue;

                        target.Add(a);
                        target.Add(b);
                        target.Add(d);
                    }
                }
            }

            return textureIds.Count > 0 ? mesh : null;
        }

        /// <summary>The level's main light: a set of two directional lights (0x40 bytes).</summary>
        public List<RCLight> ReadLights()
        {
            var result = new List<RCLight>();
            if (engine.lightCount <= 0 || !RCBinary.InRange(data, engine.lightPointer, 0x40))
                return result;

            for (int i = 0; i < 2; i++)
            {
                int o = engine.lightPointer + i * 0x20;
                Vector3 color = RCBinary.V3(data, o);
                Vector3 direction = RCMobyFactory.SwapYZ(RCBinary.V3(data, o + 0x10));

                if (color.sqrMagnitude > 1e-4f && direction.sqrMagnitude > 1e-4f)
                    result.Add(new RCLight { color = new Color(color.x, color.y, color.z), direction = direction.normalized });
            }

            return result;
        }
    }
}
