using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// The implement's own screen, without a window: the terminal, its way to the bus, and the last thing it said about
    /// everything a window shows. Its events come from other threads.
    /// </summary>
    public sealed class ImplementScreen : IDisposable
    {
        private readonly object gate = new object();
        private readonly BusLink link;
        private readonly Beeper beeper = new Beeper();
        private string page;
        private JObject edit, implements;
        private JArray alarms = new JArray();
        private bool linked;
        private BusLink.Reason why;
        private string detail = "";
        private string broughtUp, cameFrom;     // the implement that was shown for its alarm, and the one before it
        private string chosen;                  // the one that the operator chose

        public ImplementScreen(string pagesFolder, string host, int port, string name)
        {
            link = new BusLink(host, port, name);
            Terminal = new IsobusTerminal(new TerminalPages(pagesFolder), link.Send);
            Painter = new TerminalPainter();
            Terminal.Message += Heard;
            Terminal.Picture += Painter.AddPicture;
            Beep = beeper.Play;
            Terminal.Failed += e => Failed?.Invoke(e);
            Terminal.Broke += () => Broke?.Invoke();
            link.Received += Terminal.Receive;
            link.Connected += _ => Linked(true, BusLink.Reason.Lost, "");
            link.Down += (reason, text) => Linked(false, reason, text);
        }

        public IsobusTerminal Terminal { get; }
        public TerminalPainter Painter { get; }

        /// <summary>The page or its keys changed.</summary>
        public event Action PageChanged;
        /// <summary>Something else changed: the link, the implements, the alarms, the open field.</summary>
        public event Action Changed;
        /// <summary>An implement gave an alarm that was not there before, or asks which terminal this is.</summary>
        public event Action Wanted;
        public event Action<Exception> Failed;
        /// <summary>The terminal's library failed, the terminal has stopped.</summary>
        public event Action Broke;

        /// <summary>How often, Hz, ms on, ms off. The tests listen here.</summary>
        internal Action<int, int, int, int> Beep;

        /// <summary>The last "screen" message, or null while no implement shows anything.</summary>
        public string Page { get { lock (gate) return page; } }
        /// <summary>The open input field, or null.</summary>
        public JObject Edit { get { lock (gate) return edit; } }
        /// <summary>The implements on the terminal, as in a "workingSets" message.</summary>
        public JArray Implements { get { lock (gate) return implements?["list"] as JArray ?? new JArray(); } }
        /// <summary>The NAME of the implement that is shown, or null.</summary>
        public string Shown { get { lock (gate) return (string)implements?["active"]; } }
        public JArray Alarms { get { lock (gate) return alarms; } }

        /// <summary>By its NAME (ISO 11783-5: function 130). The one of AgOpenGPS has pages of its own.</summary>
        public static bool IsTaskController(string name)
        {
            return ulong.TryParse(name, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong n) && (n >> 40 & 0xFF) == 130;
        }

        public bool IsLinked(out BusLink.Reason reason, out string text)
        {
            lock (gate)
            {
                reason = why;
                text = detail;
                return linked;
            }
        }

        /// <summary>Throws where the terminal's library does not start.</summary>
        public void Start()
        {
            Terminal.Start();
            link.Start();
        }

        public void Dispose()
        {
            Terminal.Dispose();     // first: it still lets go of a key that is down
            link.Dispose();
            beeper.Dispose();
            Painter.Dispose();
        }

        /// <summary>The operator chooses which implement is shown.</summary>
        public void Show(string implement)
        {
            lock (gate)
            {
                broughtUp = null;
                chosen = implement;
            }
            Terminal.Show(implement);
        }

        private void Linked(bool now, BusLink.Reason reason, string text)
        {
            bool before;
            lock (gate)
            {
                // The link is tried again several times a second: only a change is passed on.
                if (linked == now && why == reason && detail == text) return;
                before = linked;
                linked = now;
                why = reason;
                detail = text;
            }
            if (now) Terminal.LinkUp();
            else if (before) Terminal.LinkDown();
            Changed?.Invoke();
        }

        internal void Heard(string json)
        {
            if (json.StartsWith("{\"type\":\"screen\"", StringComparison.Ordinal))
            {
                lock (gate) page = json.Contains("\"kind\":\"") ? json : null;
                PageChanged?.Invoke();
                return;
            }
            JObject m = JObject.Parse(json);
            switch ((string)m["type"])
            {
                case "edit":
                    lock (gate) edit = m["o"] == null || m["o"].Type == JTokenType.Null ? null : m;
                    break;
                case "workingSets":
                    lock (gate) implements = m;
                    // The library has forgotten them all: one that comes again brings its pictures anew.
                    if (((JArray)m["list"]).Count == 0) Painter.Clear();
                    ImplementFirst();
                    break;
                case "alarms":
                    Alarmed((JArray)m["list"]);
                    break;
                case "identify":
                    Wanted?.Invoke();
                    return;
                case "audio":
                    Beep((int)m["activations"], (int)m["frequency"], (int)m["on"], (int)m["off"]);
                    return;
                case "volume":
                    beeper.Volume = (int)m["percent"];
                    return;
                default:
                    return;     // newer than this program
            }
            Changed?.Invoke();
        }

        // The library shows whose pages were there first, and that is AgOpenGPS' own task controller: it is on the bus before
        // any implement. Who opens this screen wants the implement.
        private void ImplementFirst()
        {
            string show;
            lock (gate)
            {
                string shown = (string)implements["active"];
                if (broughtUp != null || shown == chosen || !IsTaskController(shown)) return;
                show = (string)((JArray)implements["list"]).FirstOrDefault(i => !IsTaskController((string)i["name"])
                    && (string)i["state"] == "ready" && TerminalPainter.Yes((JObject)i, "selectable"))?["name"];
            }
            if (show != null) Terminal.Show(show);
        }

        // The library tells of every alarm, but goes on showing the implement that it showed. An alarm has to be seen, the
        // most urgent one first; when it is over, the operator gets back what was there.
        private void Alarmed(JArray list)
        {
            var before = new HashSet<string>();
            string show = null;
            JToken loudest;
            lock (gate)
            {
                foreach (JToken a in alarms) before.Add(a["ws"] + ":" + a["mask"]);
                alarms = list;
                List<JToken> fresh = list.Where(a => !before.Contains(a["ws"] + ":" + a["mask"])).ToList();
                loudest = fresh.OrderBy(a => (int)a["signal"]).FirstOrDefault();
                string shown = (string)implements?["active"];
                JToken own = list.FirstOrDefault(a => (string)a["ws"] == shown), worst = list.OrderBy(a => (int)a["priority"]).FirstOrDefault();
                if (worst == null)
                {
                    if (broughtUp != null && broughtUp == shown) show = cameFrom;
                    broughtUp = null;
                }
                else if (own == null ? fresh.Count > 0 || broughtUp == shown : fresh.Count > 0 && (int)worst["priority"] < (int)own["priority"])
                {
                    if (broughtUp == null) cameFrom = shown;
                    show = broughtUp = (string)worst["ws"];
                }
            }
            if (show != null) Terminal.Show(show);
            if (loudest == null) return;
            switch ((int)loudest["signal"])     // 3: a silent one
            {
                case 0: Beep(5, 1800, 200, 100); break;
                case 1: Beep(3, 1400, 250, 150); break;
                case 2: Beep(1, 1000, 400, 0); break;
            }
            Wanted?.Invoke();
        }

        /// <summary>The implement's beeps. One call at a time.</summary>
        internal sealed class Beeper : IDisposable
        {
            private const int Rate = 22050, LongestMs = 10000;
            private const uint Async = 1, NoDefault = 2, Memory = 4, NoStop = 0x10;
            private readonly Stopwatch clock = Stopwatch.StartNew();
            private GCHandle wave;      // Windows reads the sound from here as long as it sounds
            private long endsAt;

            public int Volume = 100;

            public void Play(int times, int hertz, int onMs, int offMs)
            {
                Stop();
                if (times <= 0 || onMs <= 0) return;
                byte[] sound = Wave(times, hertz, onMs, offMs, Volume).ToArray();
                wave = GCHandle.Alloc(sound, GCHandleType.Pinned);
                // A warning of the program itself that is just sounding is not cut off.
                if (PlaySound(wave.AddrOfPinnedObject(), IntPtr.Zero, Async | NoDefault | Memory | NoStop)) endsAt = clock.ElapsedMilliseconds + sound.Length * 1000L / (Rate * 2) + 300;
                else wave.Free();
            }

            private void Stop()
            {
                if (!wave.IsAllocated) return;
                if (clock.ElapsedMilliseconds < endsAt) PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
                wave.Free();
            }

            public void Dispose() => Stop();

            [DllImport("winmm.dll")]
            private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

            internal static MemoryStream Wave(int times, int hertz, int onMs, int offMs, int volume)
            {
                offMs = Math.Max(0, offMs);
                hertz = Math.Max(100, Math.Min(8000, hertz));
                long all = Math.Min(LongestMs, (long)times * (onMs + (long)offMs));
                int samples = (int)(all * Rate / 1000);
                double loud = 0.4 * Math.Max(0, Math.Min(100, volume)) / 100 * short.MaxValue;
                var stream = new MemoryStream();
                var w = new BinaryWriter(stream);
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + samples * 2);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(Rate);
                w.Write(Rate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(samples * 2);
                for (int i = 0; i < samples; i++)
                {
                    double ms = i * 1000.0 / Rate % (onMs + offMs);
                    w.Write((short)(ms < onMs ? loud * Math.Sin(2 * Math.PI * hertz * i / Rate) : 0));
                }
                stream.Position = 0;
                return stream;
            }
        }
    }
}
