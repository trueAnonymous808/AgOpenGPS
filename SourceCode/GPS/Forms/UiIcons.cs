using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace AgOpenGPS
{
    /// <summary>Small changes drawn on existing button pictures.</summary>
    public static class UiIcons
    {
        private static readonly Color Spark = Color.FromArgb(255, 200, 0);

        /// <summary>A copy of the picture with two yellow four-point stars in the top-right corner, as on the Smart features icon.</summary>
        public static Bitmap WithSparkles(Image src)
        {
            var bmp = new Bitmap(src.Width, src.Height);
            using (var g = Graphics.FromImage(bmp))
            using (var brush = new SolidBrush(Spark))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawImage(src, 0, 0, src.Width, src.Height);
                float w = src.Width, h = src.Height;
                g.FillPolygon(brush, Star(w * 0.84f, h * 0.15f, w * 0.14f));
                g.FillPolygon(brush, Star(w * 0.65f, h * 0.30f, w * 0.07f));
            }
            return bmp;
        }

        /// <summary>The implement's own screen: a terminal with its page and two columns of keys. Red where it gives an alarm, grey where nothing is on it.</summary>
        public static Bitmap ImplementScreen(bool on, bool alarm)
        {
            var bmp = new Bitmap(64, 64);
            Color page = alarm ? Color.FromArgb(255, 214, 60) : on ? Color.FromArgb(245, 250, 245) : Color.FromArgb(168, 174, 184);
            Color drawn = alarm ? Color.FromArgb(200, 30, 30) : on ? Color.FromArgb(46, 140, 66) : Color.FromArgb(112, 118, 128);
            using (var g = Graphics.FromImage(bmp))
            using (var body = new SolidBrush(Color.FromArgb(62, 72, 88)))
            using (var edge = new Pen(Color.FromArgb(24, 30, 40), 1.5f))
            using (var pageBrush = new SolidBrush(page))
            using (var drawnBrush = new SolidBrush(drawn))
            using (var line = new Pen(drawn, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillRectangle(body, 3, 9, 58, 46);
                g.DrawRectangle(edge, 3, 9, 58, 46);
                g.FillRectangle(pageBrush, 7, 13, 34, 38);
                for (int i = 0; i < 8; i++) g.FillRectangle(pageBrush, 44 + i / 4 * 8, 13 + i % 4 * 10, 6, 8);
                if (alarm)
                {
                    g.DrawLine(line, 24, 20, 24, 34);
                    g.FillEllipse(drawnBrush, 21.5f, 40, 5, 5);
                }
                else
                {
                    // a boom with its nozzles
                    g.DrawLine(line, 11, 24, 37, 24);
                    for (int i = 0; i < 4; i++) g.FillPolygon(drawnBrush, new[] { new PointF(12 + i * 8, 28), new PointF(9 + i * 8, 42), new PointF(15 + i * 8, 42) });
                }
            }
            return bmp;
        }

        // a four-point star: long points up, down, left and right, short ones between them
        private static PointF[] Star(float cx, float cy, float r)
        {
            var pts = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                float len = i % 2 == 0 ? r : r * 0.32f;
                pts[i] = new PointF(cx + (float)Math.Sin(a) * len, cy - (float)Math.Cos(a) * len);
            }
            return pts;
        }
    }
}
