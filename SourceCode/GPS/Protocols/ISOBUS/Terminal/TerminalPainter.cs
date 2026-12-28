using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// Paints the terminal's draw lists (a page, a soft key, a choice of a list): the items in order, with no knowledge of
    /// the ISOBUS. Follows SharpIsoTerm's painter/vtpaint.js (MIT, see THIRD-PARTY-NOTICES.txt). Any thread, one at a time.
    /// </summary>
    public sealed class TerminalPainter : IDisposable
    {
        private readonly Dictionary<uint, Bitmap> pictures = new Dictionary<uint, Bitmap>();
        // the standard's fonts are fixed cells: a face whose letters are all as wide
        private readonly FontFamily face = MonospaceFace();

        private static FontFamily MonospaceFace()
        {
            try { return new FontFamily("Consolas"); }
            catch (ArgumentException) { return FontFamily.GenericMonospace; }
        }

        /// <summary>A picture that the draw lists name by its id; 4 bytes RGBA a pixel, row by row.</summary>
        public void AddPicture(uint id, int width, int height, byte[] rgba)
        {
            if (width <= 0 || height <= 0) return;
            var bgra = new byte[width * height * 4];
            for (int i = 0; i < bgra.Length; i += 4)
            {
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = rgba[i + 3];
            }
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            BitmapData bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(bgra, 0, bits.Scan0, bgra.Length);
            bitmap.UnlockBits(bits);
            lock (pictures)
            {
                if (pictures.TryGetValue(id, out Bitmap old)) old.Dispose();
                pictures[id] = bitmap;
            }
        }

        public void Dispose() => Clear();

        /// <summary>Forgets every picture: the library sends those of an implement that comes again anew.</summary>
        public void Clear()
        {
            lock (pictures)
            {
                foreach (Bitmap b in pictures.Values) b.Dispose();
                pictures.Clear();
            }
        }

        /// <summary>The page of a "screen" message, stretched to the place it is given.</summary>
        public void PaintMask(Graphics g, JObject screen, RectangleF place) =>
            Paint(g, (JArray)screen["items"], Colour(screen["bg"]) ?? Color.Black, Number(screen, "w"), Number(screen, "h"), place);

        /// <summary>One soft key of a "screen" message; a place without a key shows the background.</summary>
        public void PaintKey(Graphics g, JObject keys, int index, RectangleF place)
        {
            var key = index < ((JArray)keys["keys"]).Count ? keys["keys"][index] as JObject : null;
            Paint(g, key?["items"] as JArray, Colour((key ?? keys)["bg"]) ?? Color.Gray, Number(keys, "w"), Number(keys, "h"), place);
        }

        /// <summary>A draw list of this size, stretched to the place it is given.</summary>
        public void Paint(Graphics g, JArray items, Color background, float width, float height, RectangleF place)
        {
            if (width <= 0 || height <= 0 || place.Width <= 0 || place.Height <= 0) return;
            lock (pictures) PaintAll(g, items, background, width, height, place);
        }

        private void PaintAll(Graphics g, JArray items, Color background, float width, float height, RectangleF place)
        {
            GraphicsState before = g.Save();
            g.TranslateTransform(place.X, place.Y);
            g.ScaleTransform(place.Width / width, place.Height / height);
            g.SetClip(new RectangleF(0, 0, width, height), CombineMode.Intersect);
            using (var b = new SolidBrush(background)) g.FillRectangle(b, 0, 0, width, height);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            var clips = new Stack<GraphicsState>();
            foreach (JObject item in (items ?? new JArray()).OfType<JObject>())
            {
                if ((string)item["t"] == "clip")
                {
                    clips.Push(g.Save());
                    g.SetClip(Box(item), CombineMode.Intersect);
                }
                else if ((string)item["t"] == "unclip")
                {
                    if (clips.Count > 0) g.Restore(clips.Pop());
                }
                else
                {
                    // One thing that cannot be drawn does not take the page with its keys from the operator.
                    try { Item(g, item); }
                    catch (Exception e) { System.Diagnostics.Trace.WriteLine("ISOBUS item: " + e.Message); }
                }
            }
            g.Restore(before);
        }

        /// <summary>The topmost thing that can be touched at this point of the page, or null.</summary>
        public static JObject Touched(JArray items, float x, float y) =>
            items.OfType<JObject>().LastOrDefault(i => (string)i["t"] == "hit" && Box(i).Contains(x, y));

        internal static RectangleF Box(JObject i) => new RectangleF(Number(i, "x"), Number(i, "y"), Number(i, "w"), Number(i, "h"));

        private static float Number(JObject i, string name, float without = 0) =>
            i[name] is JValue v && v.Value != null ? Convert.ToSingle(v.Value, CultureInfo.InvariantCulture) : without;

        internal static bool Yes(JObject i, string name) => i[name] is JValue v && v.Value is bool yes && yes;

        private static Color? Colour(JToken c)
        {
            string s = (string)c;
            if (s == null || s.Length != 7) return null;
            return Color.FromArgb(unchecked((int)0xFF000000) | int.Parse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The drawn and left out pixels of a line's 16 bits, in turn, beginning with a drawn run (highest bit first).
        /// ahead: how far the bits had to be turned round for that. Null: an unbroken line.
        /// </summary>
        internal static float[] Dashes(int pattern, out int ahead)
        {
            ahead = 0;
            pattern &= 0xFFFF;
            if (pattern == 0 || pattern == 0xFFFF) return null;
            while ((pattern & 0x8000) == 0 || (pattern & 1) != 0)
            {
                pattern = (pattern << 1 | pattern >> 15) & 0xFFFF;
                ahead++;
            }
            var runs = new List<float>();
            for (int bit = 15; bit >= 0; bit--)
            {
                bool drawn = (pattern >> bit & 1) != 0;
                if (drawn != (runs.Count % 2 == 1)) runs.Add(0);
                runs[runs.Count - 1]++;
            }
            return runs.ToArray();
        }

        // The line of an item, or null where it has none.
        private static Pen Line(JObject i)
        {
            float width = Number(i, "lw");
            Color? colour = Colour(i["line"]);
            int pattern = (int)Number(i, "dash", 0xFFFF);
            if (colour == null || width <= 0 || pattern == 0) return null;
            var pen = new Pen(colour.Value, width);
            float[] dashes = Dashes(pattern, out int ahead);
            if (dashes == null) return pen;
            // GDI+ counts them in widths of the line
            pen.DashPattern = dashes.Select(d => d / width).ToArray();
            pen.DashOffset = (16 - ahead) % 16 / width;
            return pen;
        }

        private Brush Filling(JObject i)
        {
            if (Number(i, "pat") > 0)
                return pictures.TryGetValue((uint)i["pat"], out Bitmap picture) ? new TextureBrush(picture, WrapMode.Tile) : null;
            Color? colour = Colour(i["fill"]);
            return colour == null ? null : new SolidBrush(colour.Value);
        }

        private void Item(Graphics g, JObject i)
        {
            RectangleF box = Box(i);
            switch ((string)i["t"])
            {
                case "rect":
                    using (Brush fill = Filling(i)) if (fill != null) g.FillRectangle(fill, box);
                    using (Pen line = Line(i))
                    {
                        if (line == null) break;
                        // The line lies inside the rectangle.
                        float h = line.Width / 2, x0 = box.X + h, y0 = box.Y + h, x1 = box.Right - h, y1 = box.Bottom - h;
                        int sides = (int)Number(i, "sides", 15);
                        if (sides == 15) { g.DrawRectangle(line, x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0)); break; }
                        if ((sides & 1) != 0) g.DrawLine(line, box.X, y0, box.Right, y0);
                        if ((sides & 2) != 0) g.DrawLine(line, x1, box.Y, x1, box.Bottom);
                        if ((sides & 4) != 0) g.DrawLine(line, box.X, y1, box.Right, y1);
                        if ((sides & 8) != 0) g.DrawLine(line, x0, box.Y, x0, box.Bottom);
                    }
                    break;

                case "line":
                    Smooth(g, () => { using (Pen line = Line(i)) if (line != null) g.DrawLine(line, Number(i, "x1"), Number(i, "y1"), Number(i, "x2"), Number(i, "y2")); });
                    break;

                case "ellipse":
                    Smooth(g, () => Ellipse(g, i, box));
                    break;

                case "poly":
                    Smooth(g, () => Polygon(g, i));
                    break;

                case "text":
                    Text(g, i, box);
                    break;

                case "image":
                    if (pictures.TryGetValue((uint)i["img"], out Bitmap picture)) g.DrawImage(picture, box);
                    break;

                case "hit":
                    if (!Yes(i, "on")) using (var grey = new SolidBrush(Color.FromArgb(128, 128, 128, 128))) g.FillRectangle(grey, box);
                    if (Yes(i, "sel"))
                        // The field that is chosen: a frame around it, unbroken while it is open.
                        using (var frame = new Pen(Color.DarkOrange, 2))
                        {
                            if (!Yes(i, "open")) frame.DashPattern = new[] { 2f, 1.5f };
                            g.DrawRectangle(frame, box.X + 1, box.Y + 1, Math.Max(0, box.Width - 2), Math.Max(0, box.Height - 2));
                        }
                    break;

                case "box":     // a thing the library does not draw: shown, so that nobody thinks the page is whole
                    using (var frame = new Pen(Color.Magenta, 1) { DashStyle = DashStyle.Dash })
                    using (var font = new Font(FontFamily.GenericSansSerif, 10, GraphicsUnit.Pixel))
                    {
                        g.DrawRectangle(frame, box.X + 0.5f, box.Y + 0.5f, Math.Max(0, box.Width - 1), Math.Max(0, box.Height - 1));
                        g.DrawString((string)i["label"], font, Brushes.Magenta, box.X + 1, box.Y + 1);
                    }
                    break;
            }
        }

        private static void Smooth(Graphics g, Action draw)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try { draw(); }
            finally { g.SmoothingMode = SmoothingMode.None; }
        }

        private void Ellipse(Graphics g, JObject i, RectangleF box)
        {
            float half = Number(i, "lw") / 2;
            box.Inflate(-half, -half);
            if (box.Width <= 0 || box.Height <= 0) return;
            // kind: 0 whole, 1 open arc, 2 segment, 3 slice. Angles count anticlockwise from three o'clock, those of GDI+ clockwise.
            int kind = (int)Number(i, "kind");
            float a0 = Number(i, "a0"), a1 = Number(i, "a1");
            using (var path = new GraphicsPath())
            {
                if (kind == 0 || a0 == a1) path.AddEllipse(box);
                else
                {
                    a0 = Flattened(a0, box);
                    float sweep = ((Flattened(a1, box) - a0) % 360 + 360) % 360;
                    if (sweep < 0.001f) sweep = 360;        // from 0 to 360: all round
                    if (kind == 3) path.AddPie(box.X, box.Y, box.Width, box.Height, -a0, -sweep);
                    else path.AddArc(box, -a0, -sweep);
                    if (kind == 2) path.CloseFigure();
                }
                if (kind != 1) using (Brush fill = Filling(i)) if (fill != null) g.FillPath(fill, path);
                using (Pen line = Line(i)) if (line != null) g.DrawPath(line, path);
            }
        }

        // The library's angles are those of a circle that was then flattened; GDI+ wants the real ones.
        private static float Flattened(float degrees, RectangleF box)
        {
            double a = degrees * Math.PI / 180;
            return (float)(Math.Atan2(box.Height * Math.Sin(a), box.Width * Math.Cos(a)) * 180 / Math.PI);
        }

        private void Polygon(Graphics g, JObject i)
        {
            float[] p = i["pts"].Select(v => (float)v).ToArray();
            PointF[] points = Enumerable.Range(0, p.Length / 2).Select(k => new PointF(p[2 * k], p[2 * k + 1])).ToArray();
            if (points.Length < 2) return;
            bool closed = Yes(i, "closed");
            if (closed && points.Length > 2) using (Brush fill = Filling(i)) if (fill != null) g.FillPolygon(fill, points, FillMode.Alternate);
            using (Pen line = Line(i))
            {
                if (line == null) return;
                if (closed && points.Length > 2) g.DrawPolygon(line, points);
                else g.DrawLines(line, points);
            }
        }

        /// <summary>The lines of a text in a box that is this many letters wide.</summary>
        internal static List<string> Lines(string text, int perLine, bool wrap)
        {
            var lines = new List<string>();
            foreach (string part in text.Replace("\r\n", "\n").Split('\n', '\r'))
            {
                string rest = part;
                while (wrap && rest.Length > perLine)
                {
                    int cut = rest.LastIndexOf(' ', perLine);
                    if (cut <= 0) cut = perLine;
                    lines.Add(rest.Substring(0, cut));
                    rest = rest.Substring(cut);
                    if (rest.StartsWith(" ")) rest = rest.Substring(1);
                }
                lines.Add(rest);
            }
            return lines;
        }

        private void Text(Graphics g, JObject i, RectangleF box)
        {
            // style: 1 bold, 2 crossed out, 4 underlined, 8 italic, 16 inverted
            int style = (int)Number(i, "style");
            Color colour = Colour(i["c"]) ?? Color.Black;
            Color? background = Colour(i["bg"]);
            if ((style & 16) != 0 && background != null)
            {
                Color c = colour;
                colour = background.Value;
                background = c;
            }
            if (background != null) using (var b = new SolidBrush(background.Value)) g.FillRectangle(b, box);
            float cellW = Number(i, "fw", 8), cellH = Number(i, "fh", 8);
            if (cellW <= 0 || cellH <= 0) return;
            List<string> lines = Lines((string)i["s"] ?? "", Math.Max(1, (int)(box.Width / cellW)), Yes(i, "wrap"));
            lines = lines.Take(Math.Max(1, (int)(box.Height / cellH))).ToList();
            float total = lines.Count * cellH;
            int across = (int)Number(i, "hj"), down = (int)Number(i, "vj");
            float y = down == 1 ? box.Y + (box.Height - total) / 2 : down == 2 ? box.Bottom - total : box.Y;

            FontStyle look = ((style & 1) != 0 ? FontStyle.Bold : 0) | ((style & 8) != 0 ? FontStyle.Italic : 0);
            GraphicsState before = g.Save();
            g.SetClip(box, CombineMode.Intersect);
            using (var font = new Font(face, cellH, look, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(colour))
            using (var pen = new Pen(colour, Math.Max(1, cellH / 12)))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            {
                // Every letter fills its cell: the face is stretched to it.
                float letter = g.MeasureString("MMMMMMMMMM", font, PointF.Empty, format).Width / 10;
                float stretch = letter > 0 ? cellW / letter : 1;
                float top = cellH * 0.8f - cellH * face.GetCellAscent(look) / face.GetEmHeight(look);
                foreach (string line in lines)
                {
                    float width = line.Length * cellW;
                    float x = across == 1 ? box.X + (box.Width - width) / 2 : across == 2 ? box.Right - width : box.X;
                    GraphicsState cell = g.Save();
                    g.TranslateTransform(x, y + top);
                    g.ScaleTransform(stretch, 1);
                    g.DrawString(line, font, brush, 0, 0, format);
                    g.Restore(cell);
                    if ((style & 4) != 0) g.DrawLine(pen, x, y + cellH - 1, x + width, y + cellH - 1);
                    if ((style & 2) != 0) g.DrawLine(pen, x, y + cellH / 2, x + width, y + cellH / 2);
                    y += cellH;
                }
            }
            g.Restore(before);
        }
    }
}
