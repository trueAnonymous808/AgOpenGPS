using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// The virtual terminal (ISO 11783-6): shows the implements' own screens. It runs on a thread of its own, which raises
    /// every event; calls may come from any thread and are done there in order. Only one can run in the program.
    /// Follows SharpIsoTerm's VirtualTerminalStack (MIT, see THIRD-PARTY-NOTICES.txt).
    /// </summary>
    public sealed class IsobusTerminal : IDisposable
    {
        /// <summary>The standard wants a key that is kept down repeated about every 200 ms.</summary>
        private const int HeldRepeatMs = 200;
        private const int StepMs = 5;
        /// <summary>The window says ten times a second that the finger is still there; without that a press ends.</summary>
        private const int UnconfirmedMs = 600;
        /// <summary>What was sent this long before the link broke may never have arrived.</summary>
        private const int MayBeLostMs = 2000;

        private readonly TerminalPages pages;
        private readonly Action<uint, byte[], bool> send;
        private readonly ConcurrentQueue<Action> work = new ConcurrentQueue<Action>();
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Thread thread;
        private volatile bool stopping;

        /// <summary>A key or button that is down.</summary>
        private sealed class HeldKey
        {
            public string Implement;
            public bool Button;
            public ushort Id;
            public long Again, Confirmed, Ended;
            // Its press as it went over the bus: "still held" and the end go to the same implement and name the same page,
            // whatever is on the screen by then.
            public uint FrameId;
            public byte[] Frame;
        }

        // Only on the terminal's thread. A press is always followed by its end: owed are those whose end was, or may have
        // been, lost with the link.
        private readonly List<HeldKey> held = new List<HeldKey>();
        private readonly List<HeldKey> ended = new List<HeldKey>();
        private readonly List<HeldKey> owed = new List<HeldKey>();
        private bool linkDown = true;
        private string screen, alarms;      // the last messages
        private JObject parsed;
        private int ownAddress = -1;

        /// <param name="send">Takes the frames for the bus: identifier, data, whether it is a 29 bit one.</param>
        public IsobusTerminal(TerminalPages pages, Action<uint, byte[], bool> send)
        {
            this.pages = pages;
            this.send = send;
        }

        /// <summary>What the terminal tells as JSON: "screen", "edit", "workingSets", "alarms", "audio", "volume", "identify".</summary>
        public event Action<string> Message;

        /// <summary>A picture (id, width, height, 4 bytes RGBA a pixel), before the first screen that needs it.</summary>
        public event Action<uint, int, int, byte[]> Picture;

        /// <summary>Something went wrong in a handler or with a file; the terminal runs on.</summary>
        public event Action<Exception> Failed;

        /// <summary>The library itself failed: the terminal has stopped.</summary>
        public event Action Broke;

        /// <summary>The implement's field does not take the text: it was left as it was.</summary>
        public event Action Refused;

        public bool IsRunning => thread != null;

        /// <summary>Only for the tests: runs on the terminal's thread before the first step.</summary>
        internal Action Started;
        /// <summary>Only for the tests: what the library's own implement sends (channel 1).</summary>
        internal Action<uint, byte[], bool> SentByTestImplement;

        /// <summary>Starts it; throws where the library is missing or refuses.</summary>
        public void Start()
        {
            if (thread != null) return;
            stopping = false;
            Exception problem = null;
            using (var ready = new ManualResetEventSlim())
            {
                thread = new Thread(() => Run(p => { problem = p; ready.Set(); })) { IsBackground = true, Name = "IsobusTerminal" };
                thread.Start();
                ready.Wait();
            }
            if (problem == null) return;
            thread.Join();
            thread = null;
            throw problem;
        }

        /// <summary>Takes it off the bus.</summary>
        public void Dispose()
        {
            Thread t = thread;
            if (t == null) return;
            stopping = true;
            wake.Set();
            t.Join();
            thread = null;
        }

        private void Run(Action<Exception> ready)
        {
            // The library calls these as long as it runs: locals that are kept alive to the end.
            var host = new IsoShim.Host
            {
                Send = OnSend,
                Event = OnEvent,
                Message = OnMessage,
                Image = OnImage,
                Save = OnSave,
                Load = OnLoad,
                List = OnList,
                Remove = OnRemove,
            };
            try
            {
                // 12 keys beside the mask, two columns of six, as newer terminals have. A bus adapter falls behind a long
                // burst on a full bus and one lost frame ends the upload: 16 frames at a time.
                var config = new IsoShim.Config { PhysicalKeys = 12, PacketsPerCts = 16 };
                int rc = IsoShim.isoshim_vt_start(ref config, 1, ref host);
                if (rc != 0) throw new InvalidOperationException("The ISOBUS terminal did not start (" + rc + ")");
                Started?.Invoke();
            }
            catch (Exception e)
            {
                ready(e);
                return;
            }
            ready(null);

            bool broke = false;
            try
            {
                while (!stopping)
                {
                    while (work.TryDequeue(out Action call)) Safely(call);
                    IsoShim.isoshim_step();
                    LookAfterHeld();
                    wake.WaitOne(StepMs);
                }
                EndAll();
                IsoShim.isoshim_step();
            }
            catch (Exception e)
            {
                // The guidance goes on without it.
                broke = stopping = true;
                Safely(() => throw e);
            }
            Safely(IsoShim.isoshim_stop);
            GC.KeepAlive(host);
            if (broke) Safely(() => Broke?.Invoke());
        }

        private void Safely(Action call)
        {
            try { call(); }
            catch (Exception e)
            {
                try { Failed?.Invoke(e); } catch (Exception) { }
            }
        }

        /// <summary>Runs it on the terminal's thread, after what was asked before.</summary>
        internal void Do(Action call)
        {
            work.Enqueue(call);
            wake.Set();
        }

        // ---- the bus ----

        /// <summary>A frame from the bus. Any thread.</summary>
        public void Receive(uint id, byte[] data, bool extended)
        {
            Receive(0, id, data, extended);
        }

        internal void Receive(int channel, uint id, byte[] data, bool extended)
        {
            if (thread == null || stopping) return;
            IsoShim.isoshim_receive(channel, id, data, data.Length, extended ? 1 : 0);
            wake.Set();
        }

        /// <summary>The way to the bus is gone: what is sent now is lost, and so may be what was sent last.</summary>
        public void LinkDown() => Do(() =>
        {
            linkDown = true;
            owed.AddRange(held);
            owed.AddRange(ended.Where(k => clock.ElapsedMilliseconds - k.Ended < MayBeLostMs));
            held.Clear();       // the finger has to come again
            ended.Clear();
        });

        /// <summary>The way to the bus is there (again): the keys that were down are ended, and everyone says who they are.</summary>
        public void LinkUp() => Do(() =>
        {
            linkDown = false;
            foreach (HeldKey key in owed) Send(key, IsoShim.Aborted);
            owed.Clear();
            IsoShim.isoshim_link_up();
        });

        // ---- the operator ----

        /// <summary>
        /// A key beside the page or a button on it goes down. Only while it is on the page of this implement: what the
        /// finger saw may just have changed. From now on <see cref="StillDown"/> has to come.
        /// </summary>
        public void Press(string implement, bool button, ushort id) => Do(() =>
        {
            if (linkDown || !IsThere(implement, button, id) || held.Any(k => k.Button == button && k.Id == id)) return;
            long now = clock.ElapsedMilliseconds;
            var key = new HeldKey { Implement = implement, Button = button, Id = id, Again = now + HeldRepeatMs, Confirmed = now };
            held.Add(key);      // first: its frame goes out during the call
            if (!Key(button, id, IsoShim.Pressed)) held.Remove(key);
        });

        /// <summary>The finger is still on what it pressed.</summary>
        public void StillDown() => Do(() =>
        {
            foreach (HeldKey key in held) key.Confirmed = clock.ElapsedMilliseconds;
        });

        /// <summary>It is let go; aborted: the finger slid off it, or something else ended the press.</summary>
        public void Release(bool button, ushort id, bool aborted) => Do(() =>
        {
            HeldKey key = held.Find(k => k.Button == button && k.Id == id);
            if (key != null) End(key, aborted ? IsoShim.Aborted : IsoShim.Released);
        });

        /// <summary>Chooses an input field; an "edit" message says what is in it.</summary>
        public void Open(string implement, ushort id) => Do(() =>
        {
            if (IsShown(implement)) IsoShim.isoshim_select(0, id, 1);
        });

        /// <summary>The value for a number (as it goes over the bus), an on/off field (0 or 1) or a list (which one).</summary>
        public void Enter(string implement, ushort id, uint value) => Do(() =>
        {
            if (IsShown(implement) && IsoShim.isoshim_set_number(0, id, value) != 1) IsoShim.isoshim_escape(0);
        });

        /// <summary>A text. Letters that the implement's alphabet does not have go without their marks.</summary>
        public void Enter(string implement, ushort id, string text) => Do(() =>
        {
            if (!IsShown(implement)) return;
            int Set(string t)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(t);
                return IsoShim.isoshim_set_string(0, id, utf8, utf8.Length);
            }
            if (Set(text) == 1) return;
            string plain = TerminalEntry.Plain(text);
            if (plain != null && Set(plain) == 1) return;
            IsoShim.isoshim_escape(0);
            Refused?.Invoke();
        });

        /// <summary>Leaves the open field as it was.</summary>
        public void Escape() => Do(() => IsoShim.isoshim_escape(0));

        /// <summary>Shows this implement. What was pressed on the one before is let go.</summary>
        public void Show(string implement) => Do(() =>
        {
            if (!ulong.TryParse(implement, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong name)) return;
            EndAll();
            IsoShim.isoshim_activate(0, name);
        });

        /// <summary>
        /// The terminal's own key with which the alarm on the screen is acknowledged: a key without an object, number 0.
        /// </summary>
        public void Acknowledge() => Do(() =>
        {
            JObject now = Current();
            if (linkDown || ownAddress < 0 || alarms == null || (string)now?["kind"] != "alarm") return;
            JToken alarm = JObject.Parse(alarms)["list"].FirstOrDefault(a => (string)a["ws"] == (string)now["ws"]);
            if (alarm == null) return;
            var mask = (ushort)now["mask"];
            foreach (int state in new[] { IsoShim.Pressed, IsoShim.Released })
                send(0x1CE60000u | (uint)alarm["address"] << 8 | (uint)ownAddress,
                    new byte[] { 0, (byte)state, 0xFF, 0xFF, (byte)mask, (byte)(mask >> 8), 0, 0xFF }, true);
        });

        // ---- keys that are down ----

        private JObject Current()
        {
            if (parsed == null && screen != null) parsed = JObject.Parse(screen);
            return parsed;
        }

        private bool IsShown(string implement) => implement != null && (string)Current()?["ws"] == implement;

        private bool IsThere(string implement, bool button, ushort id)
        {
            if (!IsShown(implement)) return false;
            if (!button) return ((Current()["keys"] as JObject)?["keys"] as JArray)?.OfType<JObject>().Any(k => (int)k["o"] == id) == true;
            return (Current()["items"] as JArray)?.OfType<JObject>()
                .Any(i => (string)i["t"] == "hit" && (string)i["kind"] == "button" && (int)i["o"] == id && TerminalPainter.Yes(i, "on")) == true;
        }

        private static bool Key(bool button, ushort id, int state) =>
            (button ? IsoShim.isoshim_button(0, id, state) : IsoShim.isoshim_soft_key(0, id, state)) == 1;

        // The key's own press again, with another state. One whose press never went out needs none.
        private void Send(HeldKey key, int state)
        {
            if (key.Frame == null) return;
            var frame = (byte[])key.Frame.Clone();
            frame[1] = (byte)state;
            send(key.FrameId, frame, true);
        }

        private void End(HeldKey key, int state)
        {
            held.Remove(key);
            // The library runs what the implement wants done on a release; an aborted press has nothing of the kind.
            bool done = (state == IsoShim.Released || key.Frame == null) && Key(key.Button, key.Id, state);
            if (!done) Send(key, state);
            key.Ended = clock.ElapsedMilliseconds;
            ended.RemoveAll(k => key.Ended - k.Ended > MayBeLostMs);
            ended.Add(key);
        }

        private void EndAll()
        {
            foreach (HeldKey key in held.ToList()) End(key, IsoShim.Aborted);
        }

        private void LookAfterHeld()
        {
            if (held.Count == 0) return;
            long now = clock.ElapsedMilliseconds;
            foreach (HeldKey key in held.ToList())
            {
                // Gone from the page (an alarm came up, another implement is shown), or the window does not answer for it.
                if (now - key.Confirmed > UnconfirmedMs || !IsThere(key.Implement, key.Button, key.Id)) End(key, IsoShim.Aborted);
                else if (now >= key.Again)
                {
                    key.Again = now + HeldRepeatMs;
                    Send(key, IsoShim.Held);
                }
            }
        }

        // ---- the library calls ----

        private static byte[] Copy(IntPtr data, int length)
        {
            var bytes = new byte[length];
            if (length > 0) Marshal.Copy(data, bytes, 0, length);
            return bytes;
        }

        private void OnSend(int channel, uint id, IntPtr data, int len, int extended) => Safely(() =>
        {
            byte[] bytes = Copy(data, len);
            if (channel != 0)
            {
                SentByTestImplement?.Invoke(id, bytes, extended != 0);
                return;
            }
            // terminal to implement, a soft key (0) or a button (1), pressed
            if (held.Count > 0 && len == 8 && (id >> 16 & 0xFF) == 0xE6 && bytes[0] <= 1 && bytes[1] == IsoShim.Pressed)
            {
                HeldKey key = held.Find(k => k.Button == (bytes[0] == 1) && k.Id == BitConverter.ToUInt16(bytes, 2));
                if (key != null)
                {
                    key.FrameId = id;
                    key.Frame = bytes;
                }
            }
            send(id, bytes, extended != 0);
        });

        private void OnEvent(int terminal, int kind, int a, int b)
        {
            if (kind == IsoShim.ServerAddress) ownAddress = a;
        }

        private void OnMessage(int terminal, IntPtr json, int len) => Safely(() =>
        {
            string text = Encoding.UTF8.GetString(Copy(json, len));
            if (text.StartsWith("{\"type\":\"screen\"", StringComparison.Ordinal))
            {
                screen = text;
                parsed = null;
            }
            else if (text.StartsWith("{\"type\":\"alarms\"", StringComparison.Ordinal)) alarms = text;
            Message?.Invoke(text);
        });

        private void OnImage(int terminal, uint id, int width, int height, IntPtr rgba) =>
            Safely(() => Picture?.Invoke(id, width, height, Copy(rgba, width * height * 4)));

        private int OnSave(ulong name, IntPtr label, int labelLen, IntPtr data, int len, int append)
        {
            int saved = 0;
            Safely(() => { pages.Save(name, Copy(label, labelLen), Copy(data, len), append != 0); saved = 1; });
            return saved;
        }

        private int OnLoad(ulong name, IntPtr label, int labelLen)
        {
            int found = 0;
            Safely(() =>
            {
                byte[] pool = pages.Load(name, Copy(label, labelLen));
                if (pool == null) return;
                IsoShim.isoshim_reply(pool, pool.Length);
                found = 1;
            });
            return found;
        }

        private void OnList(ulong name, int labelLen) => Safely(() =>
        {
            foreach (byte[] label in pages.List(name, labelLen)) IsoShim.isoshim_reply(label, label.Length);
        });

        private int OnRemove(ulong name, IntPtr label, int labelLen)
        {
            int removed = 0;
            Safely(() => { pages.Remove(name, label == IntPtr.Zero ? null : Copy(label, labelLen), labelLen); removed = 1; });
            return removed;
        }
    }
}
