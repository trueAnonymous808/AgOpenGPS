using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    /// <summary>How an implement's page is painted, where it lies, and what a finger on it does.</summary>
    [Apartment(ApartmentState.STA)]
    public class TerminalViewTests
    {
        private TerminalPainter painter;

        [SetUp]
        public void SetUp() => painter = new TerminalPainter();

        [TearDown]
        public void TearDown() => painter.Dispose();

        private Bitmap Paint(string items, int size = 40, int scale = 1)
        {
            var bmp = new Bitmap(size * scale, size * scale, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
                painter.Paint(g, JArray.Parse(items.Replace('\'', '"')), Color.White, size, size, new RectangleF(0, 0, size * scale, size * scale));
            return bmp;
        }

        private static string At(Bitmap b, int x, int y) => ColorTranslator.ToHtml(Color.FromArgb(b.GetPixel(x, y).ToArgb() & 0xFFFFFF));

        private static int Count(Bitmap b, Rectangle where, Func<Color, bool> what)
        {
            int n = 0;
            for (int y = where.Top; y < where.Bottom; y++) for (int x = where.Left; x < where.Right; x++) if (what(b.GetPixel(x, y))) n++;
            return n;
        }

        private static bool Dark(Color c) => c.GetBrightness() < 0.5f;

        // ---- painting ----

        [Test]
        public void ARectangle_HasItsLineInside_AndOnlyTheSidesItAsksFor()
        {
            using (Bitmap b = Paint("[{'t':'rect','x':10,'y':10,'w':20,'h':20,'fill':'#00FF00','line':'#FF0000','lw':2}]"))
            {
                Assert.That(new[] { At(b, 9, 20), At(b, 10, 20), At(b, 11, 20), At(b, 12, 20), At(b, 29, 20), At(b, 30, 20) },
                    Is.EqualTo(new[] { "#FFFFFF", "#FF0000", "#FF0000", "#00FF00", "#FF0000", "#FFFFFF" }));
            }
            using (Bitmap b = Paint("[{'t':'rect','x':10,'y':10,'w':20,'h':20,'line':'#FF0000','lw':2,'sides':1}]"))
                Assert.That(new[] { At(b, 20, 10), At(b, 20, 29), At(b, 10, 20), At(b, 29, 20) }, Is.EqualTo(new[] { "#FF0000", "#FFFFFF", "#FFFFFF", "#FFFFFF" }));
        }

        [Test]
        public void AClip_CutsWhatIsInIt_AndNothingAfterIt()
        {
            using (Bitmap b = Paint("[{'t':'clip','x':0,'y':0,'w':10,'h':40},{'t':'rect','x':0,'y':0,'w':40,'h':10,'fill':'#0000FF'},{'t':'unclip'},"
                + "{'t':'rect','x':0,'y':20,'w':40,'h':10,'fill':'#0000FF'}]"))
                Assert.That(new[] { At(b, 5, 5), At(b, 15, 5), At(b, 35, 25) }, Is.EqualTo(new[] { "#0000FF", "#FFFFFF", "#0000FF" }));
        }

        [Test]
        public void ALinesBits_AreItsDrawnPixels()
        {
            foreach (int bits in new[] { 0xF0F0, 0x0F0F, 0xAAAA, 0x8001, 0x1234, 0xFFFE, 0x0001, 0x7FFF })
            {
                float[] runs = TerminalPainter.Dashes(bits, out int ahead);
                Assert.That(runs.Length % 2, Is.EqualTo(0));
                Assert.That(runs.All(r => r > 0) && runs.Sum() == 16, Is.True);
                var drawn = runs.SelectMany((r, i) => Enumerable.Repeat(i % 2 == 0, (int)r)).ToArray();
                string back = string.Concat(Enumerable.Range(0, 16).Select(p => drawn[(p - ahead + 16) % 16] ? '1' : '0'));
                Assert.That(back, Is.EqualTo(Convert.ToString(bits, 2).PadLeft(16, '0')));
            }
            Assert.That(TerminalPainter.Dashes(0xFFFF, out _), Is.Null);
            using (Bitmap b = Paint("[{'t':'line','x1':0,'y1':10,'x2':40,'y2':10,'line':'#000000','lw':4,'dash':3855}]"))      // 0x0F0F: four left out first
                Assert.That(new[] { Dark(b.GetPixel(1, 10)), Dark(b.GetPixel(6, 10)), Dark(b.GetPixel(9, 10)), Dark(b.GetPixel(14, 10)), Dark(b.GetPixel(17, 10)) },
                    Is.EqualTo(new[] { false, true, false, true, false }));
        }

        [Test]
        public void ASlice_RunsAnticlockwiseFromThreeOClock()
        {
            using (Bitmap b = Paint("[{'t':'ellipse','x':0,'y':0,'w':40,'h':40,'kind':3,'a0':0,'a1':90,'fill':'#0000FF'}]"))
                Assert.That(new[] { At(b, 28, 12), At(b, 12, 12), At(b, 12, 28), At(b, 28, 28) }, Is.EqualTo(new[] { "#0000FF", "#FFFFFF", "#FFFFFF", "#FFFFFF" }));
        }

        [Test]
        public void AnArcFromZeroTo360_IsAWholeCircle()
        {
            using (Bitmap b = Paint("[{'t':'ellipse','x':0,'y':0,'w':40,'h':40,'kind':1,'a0':0,'a1':360,'line':'#0000FF','lw':4}]"))
                Assert.That(new[] { At(b, 20, 2), At(b, 2, 20), At(b, 20, 37), At(b, 37, 20) }, Is.All.EqualTo("#0000FF"));
        }

        [Test]
        public void AThingThatCannotBeDrawn_DoesNotTakeThePageWithIt()
        {
            using (Bitmap b = Paint("[{'t':'rect','x':0,'y':0,'w':10,'h':10,'fill':'#0000FF'},{'t':'rect','x':0,'y':0,'w':40,'h':40,'fill':'#nonono'},"
                + "{'t':'line','x1':5,'y1':5,'x2':5,'y2':5,'line':'#000000','lw':1,'dash':3855},{'t':'image','img':-1},"
                + "{'t':'rect','x':20,'y':20,'w':10,'h':10,'fill':'#0000FF'}]"))
                Assert.That(new[] { At(b, 2, 2), At(b, 25, 25), At(b, 35, 35) }, Is.EqualTo(new[] { "#0000FF", "#0000FF", "#FFFFFF" }));
        }

        [Test]
        public void AText_StandsInItsCells_WhereItIsAskedTo()
        {
            const string t = "[{'t':'text','x':0,'y':0,'w':40,'h':40,'s':'HH','c':'#000000','fw':8,'fh':12,'hj':X,'vj':Y}]";
            foreach (int x in new[] { 0, 1, 2 })
                foreach (int y in new[] { 0, 1, 2 })
                    using (Bitmap b = Paint(t.Replace("X", x.ToString()).Replace("Y", y.ToString()), 40, 4))
                    {
                        var cells = new Rectangle(x * 12 * 4, y * 14 * 4, 16 * 4, 12 * 4);
                        int inside = Count(b, cells, Dark), all = Count(b, new Rectangle(0, 0, 160, 160), Dark);
                        Assert.That(all, Is.GreaterThan(200), "it is written");
                        Assert.That(inside, Is.EqualTo(all), $"in its two cells ({x}, {y})");
                        // both letters are there, each in its own cell
                        Assert.That(Count(b, new Rectangle(cells.X, cells.Y, 32, 48), Dark), Is.GreaterThan(all / 3));
                        Assert.That(Count(b, new Rectangle(cells.X + 32, cells.Y, 32, 48), Dark), Is.GreaterThan(all / 3));
                    }
        }

        [Test]
        public void ALongText_IsBrokenAtItsSpaces()
        {
            Assert.That(TerminalPainter.Lines("The tank is empty", 8, true), Is.EqualTo(new[] { "The tank", "is empty" }));
            Assert.That(TerminalPainter.Lines("Abcdefghij kl", 4, true), Is.EqualTo(new[] { "Abcd", "efgh", "ij", "kl" }));
            Assert.That(TerminalPainter.Lines("a\r\nb\nc", 9, false), Is.EqualTo(new[] { "a", "b", "c" }));
        }

        [Test]
        public void APicture_KeepsItsColours_AndIsNotBlurred()
        {
            painter.AddPicture(7, 2, 1, new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 });
            using (Bitmap b = Paint("[{'t':'image','x':0,'y':0,'w':40,'h':40,'img':7},{'t':'image','x':0,'y':0,'w':40,'h':40,'img':8}]"))
                Assert.That(new[] { At(b, 1, 20), At(b, 19, 20), At(b, 20, 20), At(b, 38, 20) }, Is.EqualTo(new[] { "#FF0000", "#FF0000", "#0000FF", "#0000FF" }));
        }

        // ---- where it lies ----

        [Test]
        public void ThePageAndItsKeys_FillTheWindow_AndNeverLieOnEachOther()
        {
            foreach (Size size in new[] { new Size(700, 500), new Size(1280, 700), new Size(400, 700), new Size(300, 300), new Size(1024, 600) })
                foreach (bool more in new[] { false, true })
                {
                    TerminalView.Places p = TerminalView.Arrange(size, 480, 480, more);
                    var all = p.Keys.Concat(new[] { p.Mask }).Concat(more ? new[] { p.Next } : new RectangleF[0]).ToList();
                    var window = new RectangleF(-0.5f, -0.5f, size.Width + 1, size.Height + 1);
                    Assert.That(all.All(r => window.Contains(r)), Is.True, size + " " + more);
                    for (int i = 0; i < all.Count; i++) for (int j = 0; j < i; j++) Assert.That(RectangleF.Intersect(all[i], all[j]).IsEmpty, Is.True, size + " " + i + " " + j);
                    Assert.That(p.Mask.Width, Is.EqualTo(p.Mask.Height).Within(0.01));
                    Assert.That(p.Next.IsEmpty, Is.EqualTo(!more));
                }
            Assert.That(TerminalView.Arrange(new Size(1280, 700), 480, 480, false).Mask.Height, Is.EqualTo(700).Within(0.1), "as large as the window lets it");
            Assert.That(TerminalView.Arrange(new Size(600, 1200), 480, 480, false).Mask.Width, Is.EqualTo(600).Within(0.1), "upright: the keys lie below");
        }

        // ---- the finger ----

        private static string Screen(int keys, bool enabled = true) =>
            ("{'type':'screen','ws':'A0','mask':1000,'kind':'data','w':480,'h':480,'bg':'#ffffff','items':["
            + "{'t':'hit','o':6001,'x':100,'y':100,'w':100,'h':50,'kind':'button','on':" + (enabled ? "true" : "false") + "},"
            + "{'t':'hit','o':9001,'x':100,'y':300,'w':100,'h':50,'kind':'input','on':true}],"
            + "'keys':{'mask':4000,'w':80,'h':80,'bg':'#c0c0c0','keys':[" + string.Join(",", Enumerable.Range(0, keys)
                .Select(i => i == 1 ? "null" : "{'o':" + (5000 + i) + ",'code':" + i + ",'bg':'#ff0000','items':[]}")) + "]}}").Replace('\'', '"');

        private sealed class Hand : IDisposable
        {
            public readonly TerminalView View;
            public readonly List<string> Did = new List<string>();
            private readonly Size size = new Size(640, 480);     // the page as large as its own pixels, keys of 80 beside it

            public Hand(TerminalPainter painter, string page)
            {
                View = new TerminalView(painter) { Size = size };
                View.Pressed += (implement, button, id) => Did.Add((button ? "button " : "key ") + id);
                View.LetGo += (button, id, aborted) => Did.Add((aborted ? "aborted " : "released ") + id);
                View.FieldTouched += (implement, id) => Did.Add("field " + id);
                Show(page);
            }

            // the page is painted on another thread: until the finger finds it, nothing is under it
            public void Show(string page)
            {
                View.ShowPage(page);
                Thread.Sleep(250);
            }

            public string Do(params (char What, float X, float Y)[] steps)
            {
                Did.Clear();
                foreach (var s in steps)
                {
                    var at = new PointF(s.X, s.Y);
                    if (s.What == 'd') View.FingerDown(at);
                    else if (s.What == 'm') View.FingerMove(at);
                    else if (s.What == 'u') View.FingerUp(at);
                    else View.FingerLost();
                }
                return string.Join(", ", Did);
            }

            public void Dispose() => View.Dispose();
        }

        [Test]
        public void APress_AlwaysHasItsEnd()
        {
            using (var hand = new Hand(painter, Screen(3)))
            {
                Assert.That(hand.Do(('d', 150, 120), ('m', 160, 125), ('u', 160, 125)), Is.EqualTo("button 6001, released 6001"));
                Assert.That(hand.Do(('d', 150, 120), ('m', 300, 125), ('u', 150, 120)), Is.EqualTo("button 6001, aborted 6001"), "it slid off: coming back does not count");
                Assert.That(hand.Do(('d', 520, 40), ('u', 520, 40)), Is.EqualTo("key 5000, released 5000"));
                Assert.That(hand.Do(('d', 520, 40), ('x', 0, 0), ('u', 520, 40)), Is.EqualTo("key 5000, aborted 5000"));
                Assert.That(hand.Do(('d', 520, 200), ('u', 400, 200)), Is.EqualTo("key 5002, aborted 5002"));
                Assert.That(hand.Do(('d', 150, 320), ('u', 150, 320)), Is.EqualTo("field 9001"));
                Assert.That(hand.Do(('d', 520, 120), ('u', 520, 120), ('d', 600, 40), ('u', 600, 40), ('d', 50, 50), ('u', 50, 50)), Is.Empty, "an empty place, a place without a key, the bare page");
                hand.Do(('d', 520, 40));
            }
        }

        // what Windows sends for a finger: down 0x246, up 0x247
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        [Test]
        public void ATouchThatWindowsTakesBack_IsNoRelease_AndOneThatWasForgottenIsNotInTheWay()
        {
            const int primary = 0x2000 << 16, cancelled = 0x8000 << 16;
            using (var hand = new Hand(painter, Screen(3)))
            {
                string Finger(params (int Message, int W)[] steps)
                {
                    hand.Did.Clear();
                    Point at = hand.View.PointToScreen(new Point(520, 40));
                    foreach (var s in steps) SendMessage(hand.View.Handle, s.Message, new IntPtr(unchecked((uint)s.W)), new IntPtr(at.Y << 16 | at.X & 0xFFFF));
                    return string.Join(", ", hand.Did);
                }
                Assert.That(Finger((0x246, 7 | primary), (0x247, 7 | primary)), Is.EqualTo("key 5000, released 5000"));
                Assert.That(Finger((0x246, 8 | primary), (0x247, 8 | primary | cancelled)), Is.EqualTo("key 5000, aborted 5000"));
                Assert.That(Finger((0x246, 9 | primary), (0x246, 10), (0x247, 10), (0x247, 9 | primary)), Is.EqualTo("key 5000, released 5000"), "a second finger does nothing");
                Assert.That(Finger((0x246, 11 | primary), (0x246, 12 | primary), (0x247, 12 | primary)), Is.EqualTo("key 5000, aborted 5000, key 5000, released 5000"), "the end of the first never came");
            }
        }

        [Test]
        public void APageWithoutKeys_CanBeTouched()
        {
            using (var hand = new Hand(painter, Regex.Replace(Screen(0), "\"keys\":\\{.*\\}\\}$", "\"keys\":null}")))
            {
                Assert.That(hand.Do(('d', 150, 120), ('u', 150, 120)), Is.EqualTo("button 6001, released 6001"));
                Assert.That(hand.Do(('d', 520, 40), ('u', 520, 40)), Is.Empty);
            }
        }

        [Test]
        public void AViewThatGoesWithAFingerOnIt_EndsThePress()
        {
            var hand = new Hand(painter, Screen(3));
            hand.Do(('d', 520, 40));
            hand.Dispose();
            Assert.That(hand.Did, Is.EqualTo(new[] { "key 5000", "aborted 5000" }));
        }

        [Test]
        public void WhatIsSwitchedOff_IsNotPressed_AndNothingIsThereWithoutAPage()
        {
            using (var hand = new Hand(painter, Screen(3, false)))
            {
                Assert.That(hand.Do(('d', 150, 120), ('u', 150, 120)), Is.Empty);
                hand.Show(null);
                Assert.That(hand.Do(('d', 520, 40), ('u', 520, 40)), Is.Empty);
            }
        }

        [Test]
        public void MoreThanTwelveKeys_AreTurnedOver()
        {
            using (var hand = new Hand(painter, Screen(20)))
            {
                TerminalView.Places p = TerminalView.Arrange(new Size(640, 480), 480, 480, true);
                (char, float, float) On(char what, RectangleF r) => (what, r.X + r.Width / 2, r.Y + r.Height / 2);
                Assert.That(hand.Do(On('d', p.Keys[0]), On('u', p.Keys[0])), Is.EqualTo("key 5000, released 5000"));
                hand.Do(On('d', p.Next), On('u', p.Next));
                Thread.Sleep(250);
                Assert.That(hand.Do(On('d', p.Keys[0]), On('u', p.Keys[0])), Is.EqualTo("key 5012, released 5012"));
                Assert.That(hand.Do(On('d', p.Keys[11]), On('u', p.Keys[11])), Is.Empty);
                hand.Do(On('d', p.Next), On('u', p.Next));
                Thread.Sleep(250);
                Assert.That(hand.Do(On('d', p.Keys[0]), On('u', p.Keys[0])), Is.EqualTo("key 5000, released 5000"));
            }
        }
    }
}
