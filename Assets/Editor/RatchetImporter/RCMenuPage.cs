using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// Whole menus put together from the game's own panels, pictures, font and texts: main menu, pause,
    /// Quick Select, vendor and so on. The panels are where the game has them. Which text and picture
    /// goes in which box is not stored in any file, that part is laid out here.
    /// </summary>
    internal sealed class RCMenuPage : IDisposable
    {
        private enum Layer { Panels, Lines, Pictures, Texts }

        private sealed class Item
        {
            public Layer layer;
            public int[] shapes;
            public float stretch;
            public int picture = -1;
            public Rect part;
            public Rect box;
            public Color? colour;
            public string text;
            public int textId = -1;
            public float size;
            public TextAnchor anchor;
        }

        private sealed class Menu
        {
            public string name;
            public Color panel, line;
            public readonly List<Item> items = new List<Item>();
        }

        private static readonly string[] Languages = { "English", "English (US)", "French", "German", "Spanish", "Italian" };
        private static readonly string[] Sizes = { "1364 px", "2728 px" };

        private static readonly Color Gold = new Color32(170, 137, 43, 235), Yellow = new Color32(240, 232, 120, 255);
        private static readonly Color Brown = new Color32(108, 84, 32, 235), Orange = new Color32(200, 135, 45, 255);
        private static readonly Color Dark = new Color32(88, 70, 22, 240), Olive = new Color32(200, 185, 70, 255);
        private static readonly Color Rust = new Color32(126, 62, 20, 235), Moss = new Color32(134, 132, 28, 235);
        private static readonly Color Ink = new Color32(255, 243, 190, 255), Hot = new Color32(255, 196, 40, 255);

        /// <summary>A panel and the frame that belongs on it.</summary>
        private static readonly int[][] Pairs =
        {
            new[] { 2, 1 }, new[] { 2, 18 }, new[] { 41, 37 }, new[] { 40, 39 }, new[] { 95, 94 }, new[] { 136, 134 }, new[] { 135, 134 }, new[] { 74, 73 },
            new[] { 36, 35 }, new[] { 32, 31 }, new[] { 46, 45 }, new[] { 66, 65 }, new[] { 34, 33 }, new[] { 68, 67 }, new[] { 72, 71 }, new[] { 99, 98 },
            new[] { 81, 80 }, new[] { 83, 82 }, new[] { 85, 84 }, new[] { 87, 86 }, new[] { 89, 88 }, new[] { 91, 90 }, new[] { 70, 69 }, new[] { 79, 78 },
            new[] { 77, 76 }, new[] { 97, 96 }, new[] { 145, 144 }, new[] { 93, 92 }, new[] { 48, 47 }, new[] { 141, 140 }, new[] { 143, 142 }, new[] { 113, 112 },
            new[] { 116, 115 }, new[] { 44, 43 }, new[] { 122, 120 }, new[] { 123, 121 }, new[] { 119, 118 }, new[] { 124, 125 }, new[] { 127, 126 }, new[] { 107, 106 },
            new[] { 139, 138 }, new[] { 16, 17 }, new[] { 23, 25 }, new[] { 27, 29 }, new[] { 28, 30 }, new[] { 53, 51 }, new[] { 53, 52 }, new[] { 63, 61 },
            new[] { 63, 62 }, new[] { 58, 56 }, new[] { 131, 129 }, new[] { 131, 130 }, new[] { 20, 108 }, new[] { 20, 109 }, new[] { 19, 21 }
        };

        private readonly List<Menu> menus = new List<Menu>();
        private RCMenuArt art;
        private RCEngineFile openFor;
        private int chosen;
        private int language;
        private int size = 1;
        private int hidden;
        private bool ownColours;
        private Color ownPanel = Gold, ownLine = Yellow;
        private float stretch;
        private Vector2 scroll;
        private Texture2D preview;
        private string previewOf;

        internal string status = "";
        internal MessageType statusType = MessageType.Info;
        internal IList<string> Names { get { return menus.ConvertAll(m => m.name); } }

        public void Dispose()
        {
            if (preview != null)
                UnityEngine.Object.DestroyImmediate(preview);
            if (art != null)
                art.Dispose();
            preview = null;
            previewOf = null;
            art = null;
            openFor = null;
            menus.Clear();
        }

        internal void Open(RCEngineFile engine)
        {
            if (openFor == engine && art != null)
                return;

            Dispose();
            openFor = engine;
            art = new RCMenuArt(engine);
            Build();
            chosen = Mathf.Clamp(chosen, 0, menus.Count - 1);
        }

        // --- The menus ---

        private Menu Add(string name, Color panel, Color line)
        {
            var menu = new Menu { name = name, panel = panel, line = line };
            menus.Add(menu);
            return menu;
        }

        private static void Shapes(Menu menu, Layer layer, float stretch, Color? colour, params int[] ids)
        {
            menu.items.Add(new Item { layer = layer, shapes = ids, stretch = stretch, colour = colour });
        }

        private static void Bar(Menu menu, Layer layer, float x0, float y0, float x1, float y1, Color colour)
        {
            menu.items.Add(new Item { layer = layer, box = Rect.MinMaxRect(x0, y0, x1, y1), colour = colour });
        }

        private static void Picture(Menu menu, int id, float x, float y, float w, float h, Rect? part = null)
        {
            menu.items.Add(new Item { layer = Layer.Pictures, picture = id, box = new Rect(x - w / 2f, y - h / 2f, w, h), part = part ?? new Rect(0f, 0f, 1f, 1f) });
        }

        /// <summary>Text by its number in the game's list, so it follows the chosen language.</summary>
        private static void Say(Menu menu, int id, float x0, float y0, float x1, float y1, float size, TextAnchor anchor = TextAnchor.MiddleCenter, Color? colour = null)
        {
            menu.items.Add(new Item { layer = Layer.Texts, textId = id, box = Rect.MinMaxRect(x0, y0, x1, y1), size = size, anchor = anchor, colour = colour });
        }

        private static void Write(Menu menu, string text, float x0, float y0, float x1, float y1, float size, TextAnchor anchor = TextAnchor.MiddleCenter, Color? colour = null)
        {
            menu.items.Add(new Item { layer = Layer.Texts, text = text, box = Rect.MinMaxRect(x0, y0, x1, y1), size = size, anchor = anchor, colour = colour });
        }

        private void Build()
        {
            Menu menu = Add("Main menu", Brown, Orange);
            ListMenu(menu, 1018, new[] { 334, 332, 4582, 263, 354 }, 0);
            menu.items.RemoveAll(i => i.textId == 1018);

            menu = Add("Pause menu", Brown, Orange);
            ListMenu(menu, 5608, new[] { 258, 259, 261, 372, 273, 260, 257, 263 }, 0);

            menu = Add("Quick Select", Rust, Olive);
            Shapes(menu, Layer.Panels, 0f, Moss, 40);
            Shapes(menu, Layer.Panels, 0f, null, 41);
            Shapes(menu, Layer.Lines, 0f, null, 37);
            Wheel(menu, new[] { 404, 409, 419, 494, 424, 469, 489, 414 }, 200f, 128f);
            Say(menu, 2720, -118f, -8f, 118f, 110f, 25f);
            Picture(menu, 404, 0f, -78f, 92f, 92f);

            menu = Add("Quick Select, larger wheel", Gold, Yellow);
            Shapes(menu, Layer.Panels, 0f, null, 2);
            Shapes(menu, Layer.Lines, 0f, null, 1);
            WheelAt(menu, new[] { 404, 409, 419, 494, 424, 469, 489, 414 }, 246f, 222f, 176f, 154f, 104f);
            Say(menu, 2280, -150f, -60f, 150f, 60f, 26f);

            menu = Add("Options", Gold, Yellow);
            Frame(menu, 60, 263, 292, 256);
            Bar(menu, Layer.Lines, -543f, -2f, 543f, 2f, Yellow);
            int[] rows = { 322, 323, 324, 325, 326, 327, 328, 329, 330 };
            for (int i = 0; i < rows.Length; i++)
            {
                float left = i < 5 ? -500f : 40f, top = -28f - (i % 5) * 70f;
                if (i == 3)
                    Bar(menu, Layer.Panels, left - 14f, top - 60f, left + 460f, top, Orange);
                Say(menu, rows[i], left, top - 60f, left + 446f, top, 25f, TextAnchor.MiddleLeft);
            }

            Picture(menu, 219, -330f, 202f, 372f, 340f, new Rect(0f, 0.5f, 0.547f, 0.5f));
            Say(menu, 325, -90f, 250f, 500f, 350f, 34f, TextAnchor.MiddleLeft, Hot);
            Say(menu, 344, -90f, 60f, 500f, 230f, 26f, TextAnchor.UpperLeft);

            menu = Add("Weapons", Gold, Yellow);
            Frame(menu, 60, 258, 292, 256);
            for (int i = 0; i < 20; i++)
            {
                float x = -480f + i % 5 * 118f, y = 325f - i / 5 * 118f;
                Bar(menu, Layer.Lines, x - 56f, y - 56f, x + 56f, y - 53f, Yellow);
                Bar(menu, Layer.Lines, x - 56f, y + 53f, x + 56f, y + 56f, Yellow);
                Bar(menu, Layer.Lines, x - 56f, y - 53f, x - 53f, y + 53f, Yellow);
                Bar(menu, Layer.Lines, x + 53f, y - 53f, x + 56f, y + 53f, Yellow);
                if (i == 1)
                    Bar(menu, Layer.Panels, x - 56f, y - 56f, x + 56f, y + 56f, Orange);
                Picture(menu, 399 + i * 5, x, y, 104f, 104f);
            }

            Bar(menu, Layer.Lines, 73f, -402f, 77f, 402f, Yellow);
            Bar(menu, Layer.Lines, -553f, -112f, 73f, -108f, Yellow);
            Picture(menu, 404, 314f, 210f, 340f, 340f);
            Say(menu, 2720, 90f, -40f, 540f, 30f, 32f, TextAnchor.MiddleCenter, Hot);
            Say(menu, 3224, 100f, -385f, 535f, -60f, 22f, TextAnchor.UpperLeft);
            Say(menu, 376, -520f, -200f, -250f, -140f, 25f, TextAnchor.MiddleLeft);
            Write(menu, "30/30", -240f, -200f, 50f, -140f, 25f, TextAnchor.MiddleLeft, Hot);
            Say(menu, 3906, -520f, -280f, -250f, -220f, 25f, TextAnchor.MiddleLeft);
            Write(menu, "V1", -240f, -280f, 50f, -220f, 25f, TextAnchor.MiddleLeft, Hot);

            menu = Add("Galactic Map", Gold, Yellow);
            Frame(menu, 59, 273, 292, 256);
            Picture(menu, 633, -274f, 178f, 390f, 390f);
            Say(menu, 2999, -535f, -112f, -12f, -40f, 28f, TextAnchor.MiddleCenter, Hot);
            int[] planets = { 2999, 3000, 203, 3002, 232, 207, 3004, 3005 };
            for (int i = 0; i < planets.Length; i++)
            {
                float top = 376f - i * 60f;
                if (i == 0)
                    Bar(menu, Layer.Panels, 14f, top - 54f, 530f, top, Orange);
                Say(menu, planets[i], 34f, top - 54f, 526f, top, 25f, TextAnchor.MiddleLeft);
            }

            Say(menu, 372, -515f, -200f, 515f, -140f, 26f, TextAnchor.MiddleLeft, Hot);
            Say(menu, 2884, -515f, -260f, 515f, -205f, 25f, TextAnchor.MiddleLeft);

            menu = Add("Missions", Gold, Yellow);
            Frame(menu, 59, 372, 292, 256);
            Picture(menu, 224, -274f, 178f, 526f, 414f, new Rect(0f, 0.1f, 1f, 0.8f));
            Say(menu, 2999, -535f, -112f, -12f, -40f, 28f, TextAnchor.MiddleCenter, Hot);
            Bar(menu, Layer.Panels, 14f, 316f, 530f, 376f, Orange);
            Say(menu, 2884, 34f, 316f, 526f, 376f, 25f, TextAnchor.MiddleLeft);
            Say(menu, 3166, -515f, -375f, 515f, -140f, 25f, TextAnchor.UpperLeft);

            menu = Add("Weapon vendor", Dark, Olive);
            Back(menu);
            Shapes(menu, Layer.Panels, 0f, null, 131);
            Shapes(menu, Layer.Lines, 0f, null, 129, 132);
            Picture(menu, 404, -260f, 96f, 440f, 440f);
            int[] stock = { 2720, 185, 184, 2722, 2721, 199 };
            for (int i = 0; i < stock.Length; i++)
            {
                float top = 356f - i * 60f;
                if (i == 0)
                    Bar(menu, Layer.Panels, 14f, top - 54f, 506f, top, Rust);
                Say(menu, stock[i], 30f, top - 54f, 500f, top, 25f, TextAnchor.MiddleLeft);
            }

            Say(menu, 2252, 36f, -90f, 505f, -30f, 25f, TextAnchor.MiddleLeft);
            Say(menu, 1118, 36f, -174f, 505f, -114f, 25f, TextAnchor.MiddleLeft);
            Say(menu, 2720, -460f, -300f, 460f, -230f, 30f, TextAnchor.MiddleCenter, Hot);
            Say(menu, 3224, -470f, -365f, 470f, -290f, 19f);

            menu = Add("Armour vendor", Dark, Olive);
            Back(menu);
            Shapes(menu, Layer.Panels, 0f, null, 131);
            Shapes(menu, Layer.Lines, 0f, null, 130, 133);
            for (int i = 0; i < 4; i++)
            {
                Picture(menu, 203 + i, -372f + i * 248f, 190f, 236f, 236f, new Rect(0.25f, 0f, 0.5f, 1f));
                Say(menu, i == 0 ? 5101 : 5101 + i, -492f + i * 248f, -100f, -252f + i * 248f, 50f, 20f, TextAnchor.UpperCenter);
            }

            Say(menu, 2252, -410f, -172f, -20f, -112f, 25f);
            Say(menu, 2251, 20f, -172f, 410f, -112f, 25f);
            Say(menu, 5101, -460f, -350f, 460f, -260f, 30f, TextAnchor.MiddleCenter, Hot);

            menu = Add("Vendor, two panes", Dark, Olive);
            Back(menu);
            Shapes(menu, Layer.Panels, 0f, null, 20, 19);
            Shapes(menu, Layer.Lines, 0f, null, 108, 21, 110);
            Picture(menu, 404, -262f, 124f, 330f, 330f);
            Say(menu, 2720, 30f, 200f, 500f, 290f, 30f, TextAnchor.MiddleLeft, Hot);
            Say(menu, 2252, -370f, -146f, -10f, -98f, 24f);
            Say(menu, 2251, 10f, -146f, 370f, -98f, 24f);
            Say(menu, 2720, -460f, -410f, 460f, -316f, 30f, TextAnchor.MiddleCenter, Hot);

            menu = Add("In-game display", Brown, Yellow);
            Shapes(menu, Layer.Panels, 0.1f, null, 36, 32);
            Shapes(menu, Layer.Lines, 0.1f, null, 35, 31);
            Shapes(menu, Layer.Panels, 0f, null, 34);
            Shapes(menu, Layer.Lines, 0f, null, 33);
            Picture(menu, 404, 566f, 438f, 92f, 92f);
            Write(menu, "30", 300f, 430f, 500f, 484f, 30f, TextAnchor.MiddleRight);
            Write(menu, "100", -590f, 420f, -470f, 480f, 30f, TextAnchor.MiddleLeft);

            menu = Add("Direction pad", Rust, Olive);
            Shapes(menu, Layer.Panels, 0f, null, 136);
            Shapes(menu, Layer.Lines, 0f, null, 134);
            WheelAt(menu, new[] { 404, 409, 419, 494 }, 118f, 118f, 0f, 0f, 104f);

            menu = Add("Online profile", Gold, Yellow);
            Shapes(menu, Layer.Panels, 0f, null, 23);
            Shapes(menu, Layer.Lines, 0f, null, 25);
            Say(menu, 4804, -560f, 350f, 560f, 430f, 32f, TextAnchor.MiddleCenter, Hot);

            menu = Add("Online lobby", Gold, Yellow);
            Shapes(menu, Layer.Panels, 0f, null, 27);
            Shapes(menu, Layer.Lines, 0f, null, 29);

            menu = Add("Keyboard", Gold, Yellow);
            Shapes(menu, Layer.Lines, 0f, null, 100, 101);

            foreach (int[] pair in Pairs)
            {
                menu = Add("Piece " + pair[0] + " + " + pair[1], Gold, Yellow);
                Shapes(menu, Layer.Panels, -1f, null, pair[0]);
                Shapes(menu, Layer.Lines, -1f, null, pair[1]);
            }

            // Not flat pieces: three moving parts and three lines without any width.
            var used = new HashSet<int> { 54, 64, 75, 111, 117, 137 };
            foreach (int[] pair in Pairs)
                used.UnionWith(pair);
            var rest = new List<int>(art.ShapeIds);
            rest.Sort();
            foreach (int id in rest)
            {
                if (used.Contains(id))
                    continue;

                menu = Add("Piece " + id, Gold, Yellow);
                Shapes(menu, Layer.Lines, -1f, null, id);
            }
        }

        /// <summary>The tall panel with a strip at the top and bottom and one choice a line.</summary>
        private static void ListMenu(Menu menu, int title, int[] rows, int marked)
        {
            Shapes(menu, Layer.Panels, 0f, null, 63);
            Shapes(menu, Layer.Lines, 0f, null, 61, 62);
            Say(menu, title, -300f, 262f, 300f, 342f, 34f, TextAnchor.MiddleCenter, Hot);
            float high = Mathf.Min(66f, 512f / rows.Length), first = rows.Length * high / 2f - 2f;
            for (int i = 0; i < rows.Length; i++)
            {
                float top = first - i * high;
                if (i == marked)
                    Bar(menu, Layer.Panels, -290f, top - high + 4f, 290f, top - 4f, Rust);
                if (i > 0)
                    Bar(menu, Layer.Lines, -290f, top - 1.5f, 290f, top + 1.5f, Orange);
                Say(menu, rows[i], -280f, top - high, 280f, top, 28f, TextAnchor.MiddleCenter, i == marked ? Hot : (Color?) null);
            }

            Say(menu, 292, -300f, -345f, 300f, -265f, 24f);
        }

        /// <summary>The unfolded frame the big menus share.</summary>
        private static void Frame(Menu menu, int inner, int title, int left, int right)
        {
            Bar(menu, Layer.Panels, -553f, -402f, 553f, 402f, Gold);
            Shapes(menu, Layer.Panels, 1f, null, 53);
            Shapes(menu, Layer.Lines, 1f, null, 51, 52, inner);
            Say(menu, title, -270f, 416f, 270f, 486f, 32f, TextAnchor.MiddleCenter, Hot);
            Say(menu, left, -560f, -482f, -200f, -424f, 22f);
            Say(menu, right, 200f, -482f, 560f, -424f, 22f);
        }

        private static void Back(Menu menu)
        {
            Bar(menu, Layer.Panels, -545f, -205f, 545f, 415f, new Color32(60, 48, 16, 215));
        }

        private static void Wheel(Menu menu, int[] icons, float reach, float size)
        {
            WheelAt(menu, icons, reach, reach, reach * 0.707f, reach * 0.707f, size);
        }

        /// <summary>Icons from the top, clockwise. Four of them skip the corners.</summary>
        private static void WheelAt(Menu menu, int[] icons, float across, float up, float cornerX, float cornerY, float size)
        {
            var ways = new[] { new Vector2(0f, up), new Vector2(cornerX, cornerY), new Vector2(across, 0f), new Vector2(cornerX, -cornerY),
                new Vector2(0f, -up), new Vector2(-cornerX, -cornerY), new Vector2(-across, 0f), new Vector2(-cornerX, cornerY) };
            for (int i = 0; i < icons.Length; i++)
            {
                Vector2 at = ways[i * ways.Length / icons.Length];
                Picture(menu, icons[i], at.x, at.y, size, size);
            }
        }

        // --- Drawing ---

        private Rect Bounds(Menu menu)
        {
            Vector2 low = Vector2.positiveInfinity, high = Vector2.negativeInfinity;
            foreach (Item item in menu.items)
            {
                if (item.shapes != null)
                {
                    foreach (int id in item.shapes)
                    {
                        RCMenuArt.Shape shape = art.ReadShape(id, item.stretch < 0f ? stretch : item.stretch);
                        if (shape == null)
                            continue;
                        foreach (Vector2 point in shape.points)
                        {
                            low = Vector2.Min(low, point);
                            high = Vector2.Max(high, point);
                        }
                    }
                }
                else if (item.layer != Layer.Texts)
                {
                    low = Vector2.Min(low, item.box.min);
                    high = Vector2.Max(high, item.box.max);
                }
            }

            if (low.x > high.x)
                return new Rect(-50f, -50f, 100f, 100f);
            return Rect.MinMaxRect(low.x - 6f, low.y - 6f, high.x + 6f, high.y + 6f);
        }

        /// <summary>Draws a menu, or only some of its layers. The size is the same either way, so layers fit on each other.</summary>
        internal Texture2D Render(int index, float scale, int without)
        {
            Menu menu = menus[index];
            art.Load(language);
            Rect area = Bounds(menu);
            scale = Mathf.Min(scale, 8000f / Mathf.Max(area.width, area.height));
            var canvas = new RCMenuCanvas(area, scale);
            for (int layer = 0; layer < 4; layer++)
            {
                if ((without & 1 << layer) != 0)
                    continue;

                foreach (Item item in menu.items)
                {
                    if ((int) item.layer == layer)
                        Draw(canvas, menu, item);
                }
            }

            return canvas.ToTexture();
        }

        private void Draw(RCMenuCanvas canvas, Menu menu, Item item)
        {
            Color colour = item.colour ?? (item.layer == Layer.Panels ? (ownColours ? ownPanel : menu.panel) : (ownColours ? ownLine : menu.line));
            if (item.shapes != null)
            {
                foreach (int id in item.shapes)
                {
                    RCMenuArt.Shape shape = art.ReadShape(id, item.stretch < 0f ? stretch : item.stretch);
                    if (shape != null)
                        canvas.Fill(shape, colour);
                }
            }
            else if (item.layer == Layer.Pictures)
            {
                RCMenuArt.Picture picture = art.Hud(item.picture);
                if (picture != null)
                {
                    canvas.Draw(picture, new Rect(item.part.x * picture.width, item.part.y * picture.height,
                        item.part.width * picture.width, item.part.height * picture.height), item.box, null);
                }
            }
            else if (item.layer == Layer.Texts)
            {
                WriteText(canvas, item);
            }
            else
            {
                canvas.Box(item.box, colour);
            }
        }

        private float Width(string text, float scale)
        {
            float width = 0f;
            foreach (char letter in text)
                width += Step(letter) * scale;
            return width;
        }

        private float Step(char letter)
        {
            RCMenuArt.Glyph glyph;
            if (letter == ' ')
                return 18f;
            return art.Find(letter, out glyph) ? glyph.width + 3f : 0f;
        }

        /// <summary>Breaks lines at the box, shrinks what still does not fit, and draws with the game's own letters.</summary>
        private void WriteText(RCMenuCanvas canvas, Item item)
        {
            string text = item.textId >= 0 ? art.Text(item.textId) : item.text;
            if (string.IsNullOrEmpty(text))
                return;

            float scale = item.size / RCMenuArt.CapHeight;
            List<string> lines;
            while (true)
            {
                lines = new List<string>();
                bool fits = true;
                foreach (string part in text.Split('\x01'))
                {
                    string line = "";
                    foreach (string word in part.Split(' '))
                    {
                        string longer = line.Length == 0 ? word : line + " " + word;
                        if (line.Length > 0 && Width(longer, scale) > item.box.width)
                        {
                            lines.Add(line);
                            longer = word;
                        }

                        line = longer;
                        fits &= Width(line, scale) <= item.box.width;
                    }

                    lines.Add(line);
                }

                if (fits && (lines.Count - 1) * 66f * scale + RCMenuArt.CapHeight * scale <= item.box.height || scale < 0.12f)
                    break;
                scale *= 0.94f;
            }

            float high = (lines.Count - 1) * 66f * scale + RCMenuArt.CapHeight * scale;
            int across = (int) item.anchor % 3, down = (int) item.anchor / 3;
            float top = down == 0 ? item.box.yMax - 6f : down == 1 ? item.box.center.y + high / 2f : item.box.yMin + high;
            Color normal = item.colour ?? Ink;
            bool marked = false;
            foreach (string line in lines)
            {
                float width = Width(line, scale);
                float x = across == 0 ? item.box.xMin : across == 1 ? item.box.center.x - width / 2f : item.box.xMax - width;
                float baseline = top - RCMenuArt.CapHeight * scale;
                foreach (char letter in line)
                {
                    if (letter == '\x0c' || letter == '\x08')
                        marked = letter == '\x0c';

                    RCMenuArt.Glyph glyph;
                    if (art.Find(letter, out glyph))
                    {
                        RCMenuArt.Picture page = art.Page(glyph.page);
                        if (page != null)
                        {
                            float up = baseline + (RCMenuArt.Baseline - glyph.top) * scale;
                            canvas.Draw(page, new Rect(glyph.x, page.height - glyph.y - glyph.height, glyph.width, glyph.height),
                                Rect.MinMaxRect(x, up - glyph.height * scale, x + glyph.width * scale, up), glyph.page == 0 ? (marked ? Hot : normal) : (Color?) null);
                        }
                    }

                    x += Step(letter) * scale;
                }

                top -= 66f * scale;
            }
        }

        // --- Window ---

        internal void Draw(RCEngineFile engine, RCImportSettings settings, Action<string, List<string>> import, Action repaint)
        {
            Open(engine);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Text", GUILayout.Width(30f));
                language = EditorGUILayout.Popup(language, Languages, GUILayout.Width(100f));
                string[] layers = { "Panels", "Lines", "Pictures", "Texts" };
                for (int i = 0; i < 4; i++)
                {
                    bool shown = GUILayout.Toggle((hidden & 1 << i) == 0, layers[i], GUILayout.Width(66f));
                    hidden = shown ? hidden & ~(1 << i) : hidden | 1 << i;
                }

                ownColours = GUILayout.Toggle(ownColours, new GUIContent("Own colours", "Colour the panels and lines yourself."), GUILayout.Width(90f));
                if (ownColours)
                {
                    ownPanel = EditorGUILayout.ColorField(ownPanel, GUILayout.Width(50f));
                    ownLine = EditorGUILayout.ColorField(ownLine, GUILayout.Width(50f));
                }

                GUILayout.FlexibleSpace();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Size", "Width of a menu that fills the screen. Smaller ones follow the same scale."), GUILayout.Width(30f));
                size = EditorGUILayout.Popup(size, Sizes, GUILayout.Width(100f));
                if (menus[chosen].name.StartsWith("Piece"))
                {
                    EditorGUILayout.LabelField(new GUIContent("Stretch", "Many pieces grow with what is in them."), GUILayout.Width(50f));
                    stretch = GUILayout.HorizontalSlider(stretch, 0f, 1f, GUILayout.Width(120f));
                }

                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("Export this", "One PNG with what is shown."), GUILayout.Width(90f)))
                    Export(new[] { chosen }, false, settings, null, import);
                if (GUILayout.Button(new GUIContent("Export layers", "Panels, lines, pictures and texts as one PNG each, the same size, ready to stack on a canvas."), GUILayout.Width(100f)))
                    Export(new[] { chosen }, true, settings, null, import);
                if (GUILayout.Button(new GUIContent("Export all", "Every menu and every piece."), GUILayout.Width(80f)))
                    Export(All(), false, settings, null, import);
                if (GUILayout.Button(new GUIContent("To folder...", "This one as PNG anywhere on disk."), GUILayout.Width(80f)))
                {
                    string target = EditorUtility.OpenFolderPanel("Folder for the PNG files", "", "");
                    if (!string.IsNullOrEmpty(target))
                        Export(new[] { chosen }, false, settings, target, import);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Width(200f));
                for (int i = 0; i < menus.Count; i++)
                {
                    if (GUILayout.Toggle(i == chosen, menus[i].name, EditorStyles.miniButton) && i != chosen)
                    {
                        chosen = i;
                        repaint();
                    }
                }

                EditorGUILayout.EndScrollView();

                Rect view = GUILayoutUtility.GetRect(100f, 100f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                if (Event.current.type == EventType.Repaint)
                {
                    Refresh();
                    EditorGUI.DrawRect(view, new Color(0.08f, 0.09f, 0.14f));
                    if (preview != null)
                    {
                        float fit = Mathf.Min((view.width - 16f) / preview.width, (view.height - 16f) / preview.height, 2f);
                        var box = new Rect(0f, 0f, preview.width * fit, preview.height * fit) { center = view.center };
                        GUI.DrawTexture(box, preview, ScaleMode.StretchToFill, true);
                    }
                }
            }
        }

        private int[] All()
        {
            var all = new int[menus.Count];
            for (int i = 0; i < all.Length; i++)
                all[i] = i;
            return all;
        }

        private void Refresh()
        {
            string wanted = chosen + "|" + language + "|" + hidden + "|" + ownColours + ownPanel + ownLine + "|" + stretch;
            if (wanted == previewOf)
                return;

            previewOf = wanted;
            if (preview != null)
                UnityEngine.Object.DestroyImmediate(preview);
            preview = Render(chosen, 1f, hidden);
        }

        internal int Export(IList<int> wanted, bool layers, RCImportSettings settings, string target, Action<string, List<string>> import)
        {
            const string Home = "UI/Menus";
            string assets = target == null ? RCMobyBuilder.CreateFolders(settings.outputFolder, Home) : null;
            string folder = target ?? Path.Combine(Directory.GetParent(Application.dataPath).FullName, assets);
            var written = new List<string>();
            try
            {
                foreach (int index in wanted)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Exporting menus", menus[index].name, (float) written.Count / wanted.Count))
                        break;

                    for (int layer = 0; layer < (layers ? 4 : 1); layer++)
                    {
                        if (layers && !menus[index].items.Exists(i => (int) i.layer == layer))
                            continue;

                        Texture2D picture = Render(index, size + 1f, layers ? 15 & ~(1 << layer) : hidden);
                        string name = RCMobyBuilder.SafeName(menus[index].name + (layers ? "_" + (layer + 1) + " " + (Layer) layer : "")) + ".png";
                        File.WriteAllBytes(Path.Combine(folder, name), picture.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(picture);
                        written.Add(name);
                    }
                }

                if (assets != null && written.Count > 0)
                    import(assets, written);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (assets != null && written.Count > 0)
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(assets + "/" + written[0]));

            status = string.Format("Exported {0} PNG file(s) to {1}.", written.Count, assets ?? folder);
            statusType = written.Count > 0 ? MessageType.Info : MessageType.Warning;
            return written.Count;
        }
    }
}
