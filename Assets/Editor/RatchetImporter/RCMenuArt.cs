using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// What the game draws its menus from: the panel shapes in hudw3d.ps3, the font, the texts and
    /// the pictures in hud.ps3. Positions are in the game's own screen units, 1280 by 1024 with the
    /// middle of the screen at zero and y up.
    /// </summary>
    internal sealed class RCMenuArt : IDisposable
    {
        internal struct Glyph
        {
            public int page, x, y, width, height, top;
        }

        internal sealed class Picture
        {
            public int width, height;
            public Color32[] pixels;
        }

        internal sealed class Shape
        {
            public Vector2[] points;
            public int[][] faces;
        }

        internal const float CapHeight = 44f;
        internal const float Baseline = 52f;

        /// <summary>Shapes the game stores as a half and draws twice, and as a quarter and draws four times.</summary>
        private static readonly HashSet<int> Halves = new HashSet<int>
        {
            1, 2, 18, 19, 20, 21, 22, 37, 38, 39, 40, 41, 108, 109, 129, 130, 131, 134, 135, 136
        };

        private static readonly HashSet<int> Quarters = new HashSet<int> { 73, 74 };

        private readonly string global;
        private readonly byte[] data;
        private readonly Dictionary<int, int> offsets = new Dictionary<int, int>();
        private readonly RCEngineFile pictures;
        private readonly RCEngineFile pages;
        private readonly Dictionary<int, Picture> pictureCache = new Dictionary<int, Picture>();
        private readonly Dictionary<int, Picture> pageCache = new Dictionary<int, Picture>();
        private readonly Glyph[] glyphs;
        private readonly Dictionary<int, string> texts = new Dictionary<int, string>();
        private readonly List<string> warnings = new List<string>();
        private int language = -1;

        internal static bool Available(string global)
        {
            return global != null && File.Exists(Path.Combine(global, "hudw3d.ps3")) && File.Exists(Path.Combine(global, "hud.ps3"))
                   && File.Exists(Path.Combine(global, "all_text[0].ps3")) && File.Exists(FontPath(global, "metrics_e.ps3"));
        }

        private static string FontPath(string global, string part)
        {
            return Path.Combine(global, "fonts", "eurostile_demi_" + part);
        }

        internal RCMenuArt(RCEngineFile engine)
        {
            global = engine.GlobalDirectory;
            data = File.ReadAllBytes(Path.Combine(global, "hudw3d.ps3"));
            int count = RCBinary.I32(data, 0x18);
            for (int i = 0; i < count && RCBinary.InRange(data, 0x1C + i * 8, 8); i++)
                offsets[RCBinary.I32(data, 0x1C + i * 8)] = RCBinary.I32(data, 0x20 + i * 8);

            pictures = engine.OpenTextures(Path.Combine(global, "hud.ps3"), Path.Combine(global, "hud.vram"), "UI/Hud");
            pages = engine.OpenTextures(FontPath(global, "pages_e.ps3"), FontPath(global, "pages_e.vram"), "UI/Fonts");
            glyphs = ReadGlyphs(File.ReadAllBytes(FontPath(global, "metrics_e.ps3")));
        }

        internal ICollection<int> ShapeIds { get { return offsets.Keys; } }

        public void Dispose()
        {
            pictureCache.Clear();
            pageCache.Clear();
        }

        // --- Shapes ---

        /// <summary>
        /// The outline of one panel. Many have two sizes stored, the smallest and the widest; stretch
        /// goes between them. Others unfold over several frames, and 1 is the last one.
        /// </summary>
        internal Shape ReadShape(int id, float stretch)
        {
            int at;
            if (!offsets.TryGetValue(id, out at) || !RCBinary.InRange(data, at, 0x30))
                return null;

            int points = RCBinary.U16(data, at), quads = RCBinary.U16(data, at + 2);
            int bones = RCBinary.U16(data, at + 4), frames = RCBinary.U16(data, at + 8), stride = RCBinary.U16(data, at + 10);
            float scale = RCBinary.F32(data, at + 0x0C);
            int vertices = at + RCBinary.I32(data, at + 0x10), colours = RCBinary.I32(data, at + 0x24);
            int faces = at + RCBinary.I32(data, at + 0x14) + 4 * Mathf.Max(1, colours);
            int poses = at + RCBinary.I32(data, at + 0x20);
            if (!RCBinary.InRange(data, vertices, points * 4) || !RCBinary.InRange(data, faces, quads * 4))
                return null;

            bool posed = bones > 0 && frames > 0 && colours > 0 && RCBinary.InRange(data, poses, stride * (frames - 1) + bones * 24);
            float when = Mathf.Clamp01(stretch) * (frames - 1);
            int first = posed ? Mathf.FloorToInt(when) : 0, second = posed ? Mathf.Min(first + 1, frames - 1) : 0;

            var result = new List<Vector2>();
            for (int i = 0; i < points; i++)
            {
                uint packed = RCBinary.U32(data, vertices + i * 4);
                int bone = (int) (packed >> 28);
                float x = ((int) (packed << 4) >> 18) * scale, y = ((int) (packed << 18) >> 18) * scale;
                var point = new Vector3(y, 0f, x);
                if (posed && bone < bones)
                    point = Vector3.Lerp(Pose(poses + first * stride, bone, point, scale), Pose(poses + second * stride, bone, point, scale), when - first);
                result.Add(new Vector2(-point.x, point.z));
            }

            var loops = new List<int[]>();
            for (int i = 0; i < quads; i++)
            {
                var loop = new int[4];
                bool inside = true;
                for (int k = 0; k < 4; k++)
                {
                    loop[k] = data[faces + i * 4 + k];
                    inside &= loop[k] < points;
                }

                if (inside)
                    loops.Add(loop);
            }

            if (Halves.Contains(id) || Quarters.Contains(id))
                Mirror(result, loops, new Vector2(-1f, 1f));
            if (Quarters.Contains(id))
                Mirror(result, loops, new Vector2(1f, -1f));
            return new Shape { points = result.ToArray(), faces = loops.ToArray() };
        }

        private static void Mirror(List<Vector2> points, List<int[]> faces, Vector2 way)
        {
            int count = points.Count, had = faces.Count;
            for (int i = 0; i < count; i++)
                points.Add(Vector2.Scale(points[i], way));
            for (int i = 0; i < had; i++)
                faces.Add(Array.ConvertAll(faces[i], k => k + count));
        }

        /// <summary>Rotation, scale, position and parent of each bone, 24 bytes a piece.</summary>
        private Vector3 Pose(int frame, int bone, Vector3 point, float scale)
        {
            for (int guard = 0; bone >= 0 && guard < 16; guard++)
            {
                int o = frame + bone * 24;
                var turn = new Quaternion(RCBinary.I16(data, o) / 32767f, RCBinary.I16(data, o + 2) / 32767f,
                    RCBinary.I16(data, o + 4) / 32767f, RCBinary.I16(data, o + 6) / 32767f);
                var size = new Vector3(RCBinary.I16(data, o + 8), RCBinary.I16(data, o + 10), RCBinary.I16(data, o + 12)) / 4096f;
                var move = new Vector3(RCBinary.I16(data, o + 16), RCBinary.I16(data, o + 18), RCBinary.I16(data, o + 20)) * (scale / 4f);
                point = turn * Vector3.Scale(point, size) + move;
                int parent = RCBinary.I16(data, o + 22);
                bone = parent < bone ? parent : -1;
            }

            return point;
        }

        // --- Font ---

        private static Glyph[] ReadGlyphs(byte[] metrics)
        {
            var result = new Glyph[RCBinary.I32(metrics, 0)];
            for (int i = 0; i < result.Length && RCBinary.InRange(metrics, 4 + i * 8, 8); i++)
            {
                int o = 4 + i * 8;
                uint bits = RCBinary.U32(metrics, o + 4);
                int top = (int) (bits >> 10 & 63);
                result[i] = new Glyph
                {
                    page = RCBinary.U16(metrics, o),
                    x = (RCBinary.U16(metrics, o + 2) & 255) * 4,
                    y = (int) (bits & 63) * 4,
                    width = (int) (bits >> 23 & 63) * 4,
                    height = (int) (bits >> 16 & 127) * 2,
                    top = (top > 47 ? top - 64 : top) * 2
                };
            }

            return result;
        }

        internal bool Find(char letter, out Glyph glyph)
        {
            glyph = letter < glyphs.Length ? glyphs[letter] : default(Glyph);
            return glyph.width > 0 && glyph.height > 0;
        }

        internal Picture Page(int number)
        {
            return Cached(pageCache, pages, number);
        }

        internal Picture Hud(int number)
        {
            return Cached(pictureCache, pictures, number);
        }

        private Picture Cached(Dictionary<int, Picture> cache, RCEngineFile file, int number)
        {
            Picture picture;
            if (cache.TryGetValue(number, out picture))
                return picture;

            if (number >= 0 && number < file.textures.Count)
            {
                bool alpha;
                Texture2D texture = RCMobyFactory.DecodeTexture(file, number, null, out alpha, warnings);
                if (texture != null)
                {
                    picture = new Picture { width = texture.width, height = texture.height, pixels = texture.GetPixels32() };
                    UnityEngine.Object.DestroyImmediate(texture);
                }
            }

            cache[number] = picture;
            return picture;
        }

        // --- Texts ---

        internal void Load(int number)
        {
            if (language == number)
                return;

            language = number;
            texts.Clear();
            string path = Path.Combine(global, "all_text[" + number + "].ps3");
            if (!File.Exists(path))
                return;

            byte[] file = File.ReadAllBytes(path);
            int count = RCBinary.I32(file, 0) / 16;
            for (int i = 0; i < count && RCBinary.InRange(file, i * 16, 16); i++)
            {
                int start = RCBinary.I32(file, i * 16), end = start;
                if (start < 0 || start >= file.Length)
                    continue;

                var text = new StringBuilder();
                for (; end < file.Length && file[end] != 0; end++)
                    text.Append((char) file[end]);
                texts[RCBinary.I32(file, i * 16 + 4)] = text.ToString();
            }
        }

        internal string Text(int id)
        {
            string text;
            return texts.TryGetValue(id, out text) ? text : "";
        }
    }

    /// <summary>A picture under construction: shapes, pictures and text laid on top of each other with clean edges.</summary>
    internal sealed class RCMenuCanvas
    {
        private const int Fine = 2;

        internal readonly int width, height;
        private readonly Rect area;
        private readonly float scale;
        private readonly float[] rgba;
        private byte[] mask;

        internal RCMenuCanvas(Rect area, float scale)
        {
            this.area = area;
            this.scale = scale;
            width = Mathf.Max(1, Mathf.CeilToInt(area.width * scale));
            height = Mathf.Max(1, Mathf.CeilToInt(area.height * scale));
            rgba = new float[width * height * 4];
        }

        internal Texture2D ToTexture()
        {
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32((byte) (Mathf.Clamp01(rgba[i * 4]) * 255f + 0.5f), (byte) (Mathf.Clamp01(rgba[i * 4 + 1]) * 255f + 0.5f),
                    (byte) (Mathf.Clamp01(rgba[i * 4 + 2]) * 255f + 0.5f), (byte) (Mathf.Clamp01(rgba[i * 4 + 3]) * 255f + 0.5f));
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        private void Blend(int pixel, float r, float g, float b, float a)
        {
            if (a <= 0f)
                return;

            int o = pixel * 4;
            float under = rgba[o + 3] * (1f - a), total = a + under;
            rgba[o] = (r * a + rgba[o] * under) / total;
            rgba[o + 1] = (g * a + rgba[o + 1] * under) / total;
            rgba[o + 2] = (b * a + rgba[o + 2] * under) / total;
            rgba[o + 3] = total;
        }

        /// <summary>Fills every face as one surface, so see-through panels get no seams.</summary>
        internal void Fill(RCMenuArt.Shape shape, Color colour)
        {
            int wide = width * Fine, high = height * Fine;
            if (mask == null)
                mask = new byte[wide * high];
            else
                Array.Clear(mask, 0, mask.Length);

            float fine = scale * Fine;
            int low = high, top = -1;
            var x = new float[4];
            var y = new float[4];
            var cuts = new float[4];
            foreach (int[] face in shape.faces)
            {
                float from = float.MaxValue, to = float.MinValue;
                for (int i = 0; i < 4; i++)
                {
                    x[i] = (shape.points[face[i]].x - area.xMin) * fine;
                    y[i] = (shape.points[face[i]].y - area.yMin) * fine;
                    from = Mathf.Min(from, y[i]);
                    to = Mathf.Max(to, y[i]);
                }

                int first = Mathf.Max(0, Mathf.CeilToInt(from - 0.5f)), last = Mathf.Min(high - 1, Mathf.FloorToInt(to - 0.5f));
                low = Mathf.Min(low, first);
                top = Mathf.Max(top, last);
                for (int row = first; row <= last; row++)
                {
                    float line = row + 0.5f;
                    int found = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        int k = (i + 1) & 3;
                        if (y[i] <= line != y[k] <= line)
                            cuts[found++] = x[i] + (line - y[i]) / (y[k] - y[i]) * (x[k] - x[i]);
                    }

                    if (found > 2)
                        Array.Sort(cuts, 0, found);
                    for (int i = 0; i + 1 < found; i += 2)
                    {
                        float a = Mathf.Min(cuts[i], cuts[i + 1]), b = Mathf.Max(cuts[i], cuts[i + 1]);
                        int left = Mathf.Max(0, Mathf.CeilToInt(a - 0.5f)), right = Mathf.Min(wide - 1, Mathf.FloorToInt(b - 0.5f));
                        for (int c = left; c <= right; c++)
                            mask[row * wide + c] = 1;
                    }
                }
            }

            for (int row = low / Fine; row < height && row * Fine <= top; row++)
            {
                for (int c = 0; c < width; c++)
                {
                    int o = row * Fine * wide + c * Fine;
                    int hits = mask[o] + mask[o + 1] + mask[o + wide] + mask[o + wide + 1];
                    if (hits > 0)
                        Blend(row * width + c, colour.r, colour.g, colour.b, colour.a * hits / 4f);
                }
            }
        }

        internal void Box(Rect box, Color colour)
        {
            Fill(new RCMenuArt.Shape
            {
                points = new[] { box.min, new Vector2(box.xMax, box.yMin), box.max, new Vector2(box.xMin, box.yMax) },
                faces = new[] { new[] { 0, 1, 2, 3 } }
            }, colour);
        }

        /// <summary>Draws part of a picture into a box. With a tint only the picture's alpha is used.</summary>
        internal void Draw(RCMenuArt.Picture picture, Rect part, Rect box, Color? tint)
        {
            if (picture == null || box.width <= 0f || box.height <= 0f)
                return;

            float x0 = (box.xMin - area.xMin) * scale, y0 = (box.yMin - area.yMin) * scale, w = box.width * scale, h = box.height * scale;
            int tries = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(part.width / w, part.height / h)), 1, 6) + 1;
            for (int row = Mathf.Max(0, Mathf.FloorToInt(y0)); row < Mathf.Min(height, Mathf.CeilToInt(y0 + h)); row++)
            {
                for (int c = Mathf.Max(0, Mathf.FloorToInt(x0)); c < Mathf.Min(width, Mathf.CeilToInt(x0 + w)); c++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int i = 0; i < tries * tries; i++)
                    {
                        float u = (c + (i % tries + 0.5f) / tries - x0) / w, v = (row + (i / tries + 0.5f) / tries - y0) / h;
                        if (u < 0f || v < 0f || u >= 1f || v >= 1f)
                            continue;

                        Sample(picture, part, u, v, ref r, ref g, ref b, ref a);
                    }

                    if (a <= 0f)
                        continue;

                    float cover = a / (tries * tries);
                    if (tint.HasValue)
                        Blend(row * width + c, tint.Value.r, tint.Value.g, tint.Value.b, cover * tint.Value.a);
                    else
                        Blend(row * width + c, r / a, g / a, b / a, cover);
                }
            }
        }

        private static void Sample(RCMenuArt.Picture picture, Rect part, float u, float v, ref float r, ref float g, ref float b, ref float a)
        {
            float x = part.xMin + u * part.width - 0.5f, y = part.yMin + v * part.height - 0.5f;
            int left = Mathf.FloorToInt(x), low = Mathf.FloorToInt(y);
            for (int i = 0; i < 4; i++)
            {
                int px = Mathf.Clamp(left + (i & 1), (int) part.xMin, (int) part.xMax - 1), py = Mathf.Clamp(low + (i >> 1), (int) part.yMin, (int) part.yMax - 1);
                float weight = ((i & 1) == 0 ? 1f - (x - left) : x - left) * ((i >> 1) == 0 ? 1f - (y - low) : y - low);
                Color32 colour = picture.pixels[py * picture.width + px];
                float alpha = weight * colour.a / 255f;
                r += colour.r / 255f * alpha;
                g += colour.g / 255f * alpha;
                b += colour.b / 255f * alpha;
                a += alpha;
            }
        }
    }
}
