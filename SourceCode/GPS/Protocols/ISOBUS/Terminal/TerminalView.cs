using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// Shows an implement's page with its twelve keys, and takes the finger. The page is painted on a thread of its own,
    /// for a full page takes longer than the steering may wait; what the finger meets is what was painted last.
    /// </summary>
    internal sealed class TerminalView : Control
    {
        private const int PerPage = 12, Shortest = 40;      // keys at a time; ms between two paintings

        /// <summary>Where the page and the keys lie.</summary>
        internal struct Places
        {
            public RectangleF Mask, Next;
            public RectangleF[] Keys;
        }

        private sealed class Painted
        {
            public Bitmap Picture;
            public JObject Screen;
            public Places Places;
            public int First;       // the key on the first place
        }

        private readonly TerminalPainter painter;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly object gate = new object();
        private readonly Thread thread;
        private volatile bool closing;
        // under the gate: what is to be painted, and what was
        private string wanted;
        private Size size;
        private int keyPage;
        private Painted painted;

        // the press that is on (window's thread)
        private bool pressing;
        private bool pressedButton;
        private ushort pressedId;
        private RectangleF pressedPlace;
        private int finger = -1;
        private bool byMouse;
        private readonly System.Windows.Forms.Timer hold = new System.Windows.Forms.Timer { Interval = 100 };

        public TerminalView(TerminalPainter painter)
        {
            this.painter = painter;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            hold.Tick += (s, e) => LookAfterPress();
            thread = new Thread(PaintPages) { IsBackground = true, Name = "IsobusPainter" };
            thread.Start();
        }

        /// <summary>A key (false) or a button on the page (true) of this implement goes down.</summary>
        public event Action<string, bool, ushort> Pressed;
        /// <summary>Ten times a second while the finger is on it.</summary>
        public event Action StillDown;
        /// <summary>It is let go; true at the end: not on its place.</summary>
        public event Action<bool, ushort, bool> LetGo;
        /// <summary>An input field of this implement was touched.</summary>
        public event Action<string, ushort> FieldTouched;

        /// <summary>The "screen" message to show, or null for none. Any thread.</summary>
        public void ShowPage(string json)
        {
            lock (gate) wanted = json;
            wake.Set();
        }

        /// <summary>The largest page with its keys that fits: two columns beside it, or two rows below it.</summary>
        internal static Places Arrange(Size size, float maskW, float maskH, bool more)
        {
            // Six keys lie along the page's side, and half a one that shows the next twelve where there are more.
            float along = more ? 6.5f : 6f;
            float beside = Math.Min(size.Height, size.Width / (1 + 2 / along));
            float below = Math.Min(size.Width, size.Height / (1 + 2 / along));
            bool columns = beside >= below;
            float side = Math.Max(1, Math.Max(beside, below)), key = side / along;
            float left = (size.Width - side - (columns ? 2 * key : 0)) / 2, top = (size.Height - side - (columns ? 0 : 2 * key)) / 2;
            var places = new Places { Keys = new RectangleF[PerPage] };
            // The page keeps its shape in the square.
            float scale = side / Math.Max(maskW, maskH);
            places.Mask = new RectangleF(left + (side - maskW * scale) / 2, top + (side - maskH * scale) / 2, maskW * scale, maskH * scale);
            for (int i = 0; i < PerPage; i++)
            {
                float a = i % 6 * key, b = side + i / 6 * key;
                places.Keys[i] = RectangleF.Inflate(columns ? new RectangleF(left + b, top + a, key, key) : new RectangleF(left + a, top + b, key, key), -2, -2);
            }
            if (more)
                places.Next = RectangleF.Inflate(columns ? new RectangleF(left + side, top + 6 * key, 2 * key, key / 2)
                    : new RectangleF(left + 6 * key, top + side, key / 2, 2 * key), -2, -2);
            return places;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            lock (gate) size = ClientSize;
            wake?.Set();
        }

        // ---- the painter's thread ----

        private void PaintPages()
        {
            string last = null;
            Size lastSize = Size.Empty;
            int lastPage = 0;
            while (true)
            {
                wake.WaitOne();
                if (closing) return;
                string json;
                Size s;
                int first;
                lock (gate)
                {
                    json = wanted;
                    s = size;
                    first = keyPage;
                }
                if (ReferenceEquals(json, last) && s == lastSize && first == lastPage) continue;
                last = json;
                lastSize = s;
                lastPage = first;
                Painted now = null;
                try { now = PaintPage(json, s, first); }
                catch (Exception e) { System.Diagnostics.Trace.WriteLine("ISOBUS page: " + e.Message); }
                Painted before;
                lock (gate)
                {
                    before = painted;
                    painted = now;
                    // The control draws the picture under the same gate.
                    before?.Picture.Dispose();
                }
                if (IsHandleCreated && !closing)
                {
                    try { BeginInvoke((Action)Invalidate); }
                    catch (InvalidOperationException) { }       // it is just closing
                }
                if (closing) return;
                Thread.Sleep(Shortest);
            }
        }

        private Painted PaintPage(string json, Size s, int first)
        {
            if (json == null || s.Width < 10 || s.Height < 10) return null;
            JObject screen = JObject.Parse(json);
            var keys = screen["keys"] as JObject;
            int count = (keys?["keys"] as JArray)?.Count ?? 0;
            if (first * PerPage >= count) first = 0;
            var p = new Painted
            {
                Screen = screen,
                First = first * PerPage,
                Places = Arrange(s, (float)screen["w"], (float)screen["h"], count > PerPage),
                Picture = new Bitmap(s.Width, s.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb),
            };
            try { PaintInto(p, screen, keys); }
            catch (Exception)
            {
                p.Picture.Dispose();
                throw;
            }
            return p;
        }

        private void PaintInto(Painted p, JObject screen, JObject keys)
        {
            using (Graphics g = Graphics.FromImage(p.Picture))
            {
                g.Clear(Color.Black);
                painter.PaintMask(g, screen, p.Places.Mask);
                for (int i = 0; keys != null && i < PerPage; i++) painter.PaintKey(g, keys, p.First + i, p.Places.Keys[i]);
                if (!p.Places.Next.IsEmpty)
                {
                    g.FillRectangle(Brushes.DimGray, p.Places.Next);
                    RectangleF n = p.Places.Next;
                    float r = Math.Min(n.Width, n.Height) / 4, x = n.X + n.Width / 2, y = n.Y + n.Height / 2;
                    g.FillPolygon(Brushes.White, new[] { new PointF(x - r, y - r / 2), new PointF(x + r, y - r / 2), new PointF(x, y + r / 2) });
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            lock (gate)
            {
                if (painted != null) e.Graphics.DrawImageUnscaled(painted.Picture, 0, 0);
            }
            if (pressing) using (var frame = new Pen(Color.Orange, 4)) e.Graphics.DrawRectangle(frame, Rectangle.Round(pressedPlace));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closing)
            {
                FingerLost();
                hold.Dispose();
                closing = true;
                wake.Set();
                thread.Join();
                painted?.Picture.Dispose();
                painted = null;
            }
            base.Dispose(disposing);
        }

        // ---- the finger ----

        internal void FingerDown(PointF at)
        {
            FingerLost();
            Painted p;
            lock (gate) p = painted;
            if (p == null) return;
            if (p.Places.Next.Contains(at))
            {
                lock (gate) keyPage = p.First / PerPage + 1;     // past the last: the first again
                wake.Set();
                return;
            }
            var implement = (string)p.Screen["ws"];
            var keys = (p.Screen["keys"] as JObject)?["keys"] as JArray;
            for (int i = 0; keys != null && i < PerPage; i++)
            {
                if (!p.Places.Keys[i].Contains(at) || p.First + i >= keys.Count || !(keys[p.First + i] is JObject key)) continue;
                Press(implement, false, (ushort)key["o"], p.Places.Keys[i]);
                return;
            }
            RectangleF m = p.Places.Mask;
            if (!m.Contains(at)) return;
            float scale = m.Width / (float)p.Screen["w"];
            JObject hit = TerminalPainter.Touched((JArray)p.Screen["items"], (at.X - m.X) / scale, (at.Y - m.Y) / scale);
            if (hit == null || !TerminalPainter.Yes(hit, "on")) return;
            if ((string)hit["kind"] == "input") FieldTouched?.Invoke(implement, (ushort)hit["o"]);
            else if ((string)hit["kind"] == "button")
            {
                RectangleF box = TerminalPainter.Box(hit);
                Press(implement, true, (ushort)hit["o"], new RectangleF(m.X + box.X * scale, m.Y + box.Y * scale, box.Width * scale, box.Height * scale));
            }
        }

        private void Press(string implement, bool button, ushort id, RectangleF place)
        {
            pressing = true;
            pressedButton = button;
            pressedId = id;
            pressedPlace = place;
            Pressed?.Invoke(implement, button, id);
            hold.Start();
            Invalidate();
        }

        // The end of a touch does not always come (a window came up over this one): then the press ends here.
        private void LookAfterPress()
        {
            Control window = TopLevelControl;
            bool there = window != null && IsWindowEnabled(window.Handle)
                && (finger >= 0 ? GetPointerInfo((uint)finger, out PointerInfo info) && (info.Flags & InContact) != 0 : !byMouse || (MouseButtons & MouseButtons.Left) != 0);
            if (there) StillDown?.Invoke();
            else
            {
                finger = -1;
                FingerLost();
            }
        }

        internal void FingerMove(PointF at)
        {
            if (pressing && !pressedPlace.Contains(at)) FingerLost();
        }

        internal void FingerUp(PointF at) => End(!pressedPlace.Contains(at));

        /// <summary>The press ends without a release: the finger slid off, or the window went.</summary>
        internal void FingerLost() => End(true);

        private void End(bool aborted)
        {
            if (!pressing) return;
            pressing = false;
            byMouse = false;
            hold.Stop();
            LetGo?.Invoke(pressedButton, pressedId, aborted);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || finger >= 0) return;
            FingerDown(e.Location);
            byMouse = pressing;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (finger < 0) FingerMove(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && finger < 0) FingerUp(e.Location);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (finger < 0) FingerLost();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) return;
            finger = -1;
            FingerLost();
        }

        // Windows holds back the mouse messages of a finger until it knows that it is no gesture, so a key that is kept down
        // would only act when it is let go: the finger's own messages come at once.
        protected override void WndProc(ref Message m)
        {
            const int Update = 0x0245, Down = 0x0246, Up = 0x0247, CaptureChanged = 0x024C;
            if (m.Msg != Update && m.Msg != Down && m.Msg != Up && m.Msg != CaptureChanged)
            {
                base.WndProc(ref m);
                return;
            }
            const int Primary = 0x2000, Cancelled = 0x8000;
            int id = (int)(m.WParam.ToInt64() & 0xFFFF), flags = (int)(m.WParam.ToInt64() >> 16 & 0xFFFF);
            long l = m.LParam.ToInt64();
            if (m.Msg == CaptureChanged)
            {
                if (id == finger) FingerLost();
                finger = id == finger ? -1 : finger;
                return;
            }
            Point at = PointToClient(new Point((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF)));
            // The first finger on the glass: one that is still thought to be there has gone without a word.
            if (m.Msg == Down && (finger < 0 || (flags & Primary) != 0))
            {
                finger = id;
                FingerDown(at);
            }
            else if (m.Msg == Update && id == finger) FingerMove(at);
            else if (m.Msg == Up && id == finger)
            {
                // Windows took it back (a palm, a gesture): that is not letting go.
                if ((flags & Cancelled) != 0) FingerLost();
                else FingerUp(at);
                finger = -1;
            }
        }

        private const int InContact = 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct PointerInfo
        {
            public int Type;
            public uint Id, Frame;
            public int Flags;
            public IntPtr Device, Target;
            public Point Pixel, Himetric, PixelRaw, HimetricRaw;
            public uint Time, History;
            public int Input;
            public uint Keys;
            public ulong Counter;
            public int Change;
        }

        [DllImport("user32.dll")]
        private static extern bool GetPointerInfo(uint id, out PointerInfo info);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);
    }
}
