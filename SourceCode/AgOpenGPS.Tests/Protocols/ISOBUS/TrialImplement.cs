using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    /// <summary>The pages of an implement that does not exist, laid out on 200 x 200 (ISO 11783-6 object pool).</summary>
    internal static class TrialImplement
    {
        public const ushort Main = 1000, Alarm = 2000, AutoKey = 5001, OkKey = 5003, Button = 6001, Rate = 9001, Open = 12001, Name = 8001, Tick = 7001, List = 10001;

        // The terminal's library has an implement of its own for tests, on channel 1; only on the terminal's thread.
        [DllImport("isoshim.dll", CallingConvention = CallingConvention.Cdecl)] public static extern int isoshim_test_implement(int terminal, byte[] pool, int len);
        [DllImport("isoshim.dll", CallingConvention = CallingConvention.Cdecl)] public static extern int isoshim_test_show(int implement, ushort mask);

        /// <param name="scale">Of the input number, with the decimals it is shown with.</param>
        public static byte[] Pages(float scale = 0.1f, byte decimals = 1)
        {
            const byte black = 0, white = 1, green = 2, grey = 7, red = 12, yellow = 14;
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            void Add(ushort id, byte kind) { w.Write(id); w.Write(kind); }
            void Font(ushort id, byte size, byte colour) { Add(id, 23); w.Write(new byte[] { colour, size, 0, 0, 0 }); }
            void Words(ushort id, string s, ushort wide, ushort high, ushort font)
            {
                Add(id, 11);
                w.Write(wide); w.Write(high); w.Write(white); w.Write(font); w.Write((byte)1); w.Write((ushort)0xFFFF); w.Write((byte)0);
                w.Write((ushort)s.Length); w.Write(Encoding.ASCII.GetBytes(s)); w.Write((byte)0);
            }
            void Place(params (int Id, int X, int Y)[] children)
            {
                foreach (var c in children) { w.Write((ushort)c.Id); w.Write((short)c.X); w.Write((short)c.Y); }
            }

            Font(23001, 2, black);      // 8 x 12
            Font(23002, 2, red);
            Words(11001, "Trial sprayer", 180, 12, 23001);
            Words(11005, "BOOM", 40, 12, 23001);
            Words(11006, "The tank is empty", 180, 12, 23002);
            Words(11007, "AUTO", 60, 16, 23001);
            Words(11009, "OK", 60, 16, 23001);
            Words(11011, "coarse", 60, 12, 23001);
            Words(11012, "fine", 60, 12, 23001);

            // an output number: how many valves are open
            Add(Open, 12);
            w.Write((ushort)50); w.Write((ushort)14); w.Write(white); w.Write((ushort)23001); w.Write((byte)1); w.Write((ushort)0xFFFF); w.Write(0u);
            w.Write(0); w.Write(1f); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
            // an input number: 50.0 to 400.0 l/ha
            Add(Rate, 9);
            w.Write((ushort)60); w.Write((ushort)18); w.Write(yellow); w.Write((ushort)23001); w.Write((byte)0); w.Write((ushort)0xFFFF); w.Write(1200u);
            w.Write(500u); w.Write(4000u); w.Write(0); w.Write(scale); w.Write(decimals); w.Write((byte)0); w.Write((byte)0); w.Write((byte)1); w.Write((byte)0);
            // an input text of eight letters
            Add(Name, 8);
            w.Write((ushort)80); w.Write((ushort)14); w.Write(yellow); w.Write((ushort)23001); w.Write((ushort)0xFFFF); w.Write((byte)0); w.Write((ushort)0xFFFF); w.Write((byte)0);
            w.Write((byte)8); w.Write(Encoding.ASCII.GetBytes("MIDDLE  ")); w.Write((byte)1); w.Write((byte)0);
            // a tick
            Add(Tick, 7);
            w.Write(yellow); w.Write((ushort)14); w.Write((ushort)23001); w.Write((ushort)0xFFFF); w.Write((byte)0); w.Write((byte)1); w.Write((byte)0);
            // a choice of two
            Add(List, 10);
            w.Write((ushort)60); w.Write((ushort)14); w.Write((ushort)0xFFFF); w.Write((byte)0); w.Write((byte)2); w.Write((byte)1); w.Write((byte)0);
            w.Write((ushort)11011); w.Write((ushort)11012);
            // a button on the page
            Add(Button, 6);
            w.Write((ushort)60); w.Write((ushort)30); w.Write(green); w.Write(black); w.Write((byte)9); w.Write((byte)0); w.Write((byte)1); w.Write((byte)0);
            Place((11005, 4, 8));
            foreach (var key in new[] { (AutoKey, (ushort)11007, (byte)1), (OkKey, (ushort)11009, (byte)3) })
            {
                Add(key.Item1, 5);
                w.Write(grey); w.Write(key.Item3); w.Write((byte)1); w.Write((byte)0);
                Place((key.Item2, 4, 20));
            }
            foreach (var mask in new[] { ((ushort)4001, AutoKey), ((ushort)4002, OkKey) })
            {
                Add(mask.Item1, 4);
                w.Write(grey); w.Write((byte)1); w.Write((byte)0); w.Write(mask.Item2);
            }
            var page = new (int, int, int)[] { (11001, 10, 8), (Name, 10, 30), (Open, 130, 50), (Rate, 10, 80), (Tick, 100, 80), (List, 120, 110), (Button, 10, 150) };
            Add(Main, 1);
            w.Write(white); w.Write((ushort)4001); w.Write((byte)page.Length); w.Write((byte)0);
            Place(page);
            Add(Alarm, 2);
            w.Write(yellow); w.Write((ushort)4002); w.Write((byte)0); w.Write((byte)0); w.Write((byte)1); w.Write((byte)0);
            Place((11006, 5, 80));
            Add(0, 0);
            w.Write(white); w.Write((byte)1); w.Write(Main); w.Write((byte)1); w.Write((byte)0); w.Write((byte)1);
            Place((11009, 0, 0));
            w.Write(Encoding.ASCII.GetBytes("en"));
            return m.ToArray();
        }
    }
}
