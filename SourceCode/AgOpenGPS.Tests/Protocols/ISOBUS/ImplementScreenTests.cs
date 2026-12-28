using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AgLibrary.Localization;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    /// <summary>
    /// The implement's own screen as the program uses it: over the link, through a gateway that the test plays, to an
    /// implement on the other side of it.
    /// </summary>
    [NonParallelizable]
    public class ImplementScreenTests
    {
        private string folder;
        private TcpListener listener;
        private ImplementScreen screen;
        private volatile BusLinkTests.Gateway gateway;
        private Task bus;
        private int wanted, implementNumber;
        private readonly ConcurrentQueue<int> beeps = new ConcurrentQueue<int>();

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "aog-screen-" + Guid.NewGuid().ToString("N"));
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            wanted = 0;
            screen = new ImplementScreen(folder, "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, "Trial tablet");
            screen.Wanted += () => Interlocked.Increment(ref wanted);
            while (beeps.TryDequeue(out _)) { }
            screen.Beep = (times, hertz, on, off) => beeps.Enqueue(times);
            byte[] pool = TrialImplement.Pages();
            screen.Terminal.Started = () => TrialImplement.isoshim_test_implement(0, pool, pool.Length);
            // what the implement says goes through the gateway to the terminal, and the other way round
            screen.Terminal.SentByTestImplement = (id, data, extended) =>
            {
                try { gateway?.Write(BusLinkTests.Gateway.Frame(0, FromImplements(id), extended, Claimed(id, data))); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            };
        }

        [TearDown]
        public void TearDown()
        {
            screen.Dispose();
            gateway?.Dispose();
            listener.Stop();
            bus?.Wait(5000);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        // Two of the library's test implements in one process do not find the same terminal: only the first is told of it. So
        // the second one gets a terminal of its own to see, at the next address, which is the first one all the same.
        private bool two;
        private int second = -1;     // the second implement's address

        private void ToImplements(uint id, byte[] data, bool extended)
        {
            uint format = id >> 16 & 0xFF, to = id >> 8 & 0xFF;
            bool toAll = format >= 240 || to == 0xFF;
            if (!two || toAll || to != second) screen.Terminal.Receive(1, id, data, extended);
            if (!two || !toAll && to != second) return;
            var twin = (byte[])data.Clone();
            if (format == 0xEE) twin[0] ^= 0x40;        // an address claim: another serial number
            screen.Terminal.Receive(1, id + 1, twin, extended);
        }

        private uint FromImplements(uint id)
        {
            if (!two || (id >> 16 & 0xFF) >= 240 || (id >> 8 & 0xFF) != 0x27) return id;
            second = (int)(id & 0xFF);
            return id - 0x100;
        }

        // The one that claims its address first, or second, is a task controller for the terminal.
        private int controller = -1;
        private readonly ConcurrentQueue<uint> claimed = new ConcurrentQueue<uint>();

        private byte[] Claimed(uint id, byte[] data)
        {
            if ((id >> 16 & 0xFF) != 0xEE) return data;
            uint address = id & 0xFF;
            if (!claimed.Contains(address)) claimed.Enqueue(address);
            if (claimed.ToList().IndexOf(address) != controller) return data;
            data = (byte[])data.Clone();
            data[5] = 130;
            return data;
        }

        private void PlugIn()
        {
            Assert.That(SpinWait.SpinUntil(listener.Pending, 5000), Is.True, "nobody came");
            var g = new BusLinkTests.Gateway(listener.AcceptTcpClient());
            gateway = g;
            g.Greet();
            bus = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        byte[] f = g.ReadUntil(2);
                        ToImplements(BitConverter.ToUInt32(f, 2), f.Skip(10).ToArray(), (f[1] & 1) != 0);
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is OverflowException) { }       // the connection is over
            });
        }

        private static void Wait(string what, Func<bool> done, int ms = 20000)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                Assert.That(clock.ElapsedMilliseconds, Is.LessThan(ms), what + " did not come");
                Thread.Sleep(5);
            }
        }

        private int? Mask => screen.Page == null ? null : (int?)JObject.Parse(screen.Page)["mask"];

        [Test]
        public void FromTheFirstWord_ToAnAlarm_ToACutCable()
        {
            Assert.That(FormImplementScreen.StateText(screen), Is.EqualTo(UiTranslator.TrText("Waiting for the ISOBUS connection")));
            screen.Start();
            PlugIn();
            Wait("the page", () => Mask == TrialImplement.Main);
            Assert.That(FormImplementScreen.StateText(screen), Is.Null, "the page stands there, no text");
            Wait("the implement", () => screen.Shown != null && screen.Implements.Count == 1);
            Assert.That(wanted, Is.Zero);

            screen.Terminal.Do(() => TrialImplement.isoshim_test_show(0, TrialImplement.Alarm));
            Wait("the alarm", () => Mask == TrialImplement.Alarm && screen.Alarms.Count == 1);
            Assert.That(wanted, Is.EqualTo(1), "it asks once to be seen");
            Assert.That(beeps, Is.EqualTo(new[] { 5 }), "and heard, as loud as the implement wants it");
            screen.Terminal.Do(() => TrialImplement.isoshim_test_show(0, TrialImplement.Main));
            Wait("the end of the alarm", () => Mask == TrialImplement.Main && screen.Alarms.Count == 0);
            Assert.That(wanted, Is.EqualTo(1));

            // the task controller is closed: the window says that it waits, and all is there again with it
            BusLinkTests.Gateway old = gateway;
            gateway = null;
            old.Dispose();
            Wait("the end of the link", () => !screen.IsLinked(out _, out _), 3000);
            Assert.That(FormImplementScreen.StateText(screen), Is.EqualTo(UiTranslator.TrText("Waiting for the ISOBUS connection")));
            PlugIn();
            Wait("the link", () => screen.IsLinked(out _, out _), 3000);
            Wait("the page", () => Mask == TrialImplement.Main);
        }

        [Test]
        public void AnAlarmOfTheOtherImplement_IsShown_AndThenWhatWasThereBefore()
        {
            byte[] pool = TrialImplement.Pages();
            two = true;
            screen.Terminal.Started = () =>
            {
                TrialImplement.isoshim_test_implement(0, pool, pool.Length);
                implementNumber = TrialImplement.isoshim_test_implement(0, pool, pool.Length);
            };
            screen.Start();
            PlugIn();
            Wait("both", () => screen.Implements.Count(i => (string)i["state"] == "ready") == 2);
            Assert.That(implementNumber, Is.EqualTo(1));
            // the first one is shown, the alarm comes from the other
            string first = null, second = null;
            Wait("a page", () => (first = screen.Shown) != null && Mask == TrialImplement.Main);
            screen.Terminal.Do(() => TrialImplement.isoshim_test_show(1, TrialImplement.Alarm));
            Wait("an alarm", () => screen.Alarms.Count == 1);
            second = (string)screen.Alarms[0]["ws"];
            if (second == first)
            {
                // (the library numbers them as they came, and shows the one that was ready first)
                screen.Terminal.Do(() => TrialImplement.isoshim_test_show(1, TrialImplement.Main));
                Wait("no alarm", () => screen.Alarms.Count == 0);
                screen.Terminal.Do(() => TrialImplement.isoshim_test_show(0, TrialImplement.Alarm));
                Wait("an alarm", () => screen.Alarms.Count == 1);
                second = (string)screen.Alarms[0]["ws"];
            }
            Assert.That(second, Is.Not.EqualTo(first));
            Wait("the alarm's page", () => screen.Shown == second && Mask == TrialImplement.Alarm);
            screen.Terminal.Do(() =>
            {
                TrialImplement.isoshim_test_show(0, TrialImplement.Main);
                TrialImplement.isoshim_test_show(1, TrialImplement.Main);
            });
            Wait("what was there before", () => screen.Alarms.Count == 0 && screen.Shown == first && Mask == TrialImplement.Main);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void TheImplementComesBeforeTheTaskControllersOwnPages_UnlessTheyAreChosen(int which)
        {
            byte[] pool = TrialImplement.Pages();
            two = true;
            controller = which;
            screen.Terminal.Started = () =>
            {
                TrialImplement.isoshim_test_implement(0, pool, pool.Length);
                TrialImplement.isoshim_test_implement(0, pool, pool.Length);
            };
            screen.Start();
            PlugIn();
            Wait("both", () => screen.Implements.Count(i => (string)i["state"] == "ready") == 2);
            string tc = (string)screen.Implements.Single(i => ImplementScreen.IsTaskController((string)i["name"]))["name"];
            string implement = (string)screen.Implements.Single(i => (string)i["name"] != tc)["name"];
            Wait("the implement's page", () => screen.Shown == implement && Mask == TrialImplement.Main, 5000);
            Thread.Sleep(300);
            Assert.That(screen.Shown, Is.EqualTo(implement));

            // the operator wants to see the other one: it stays, also after an alarm of the implement
            screen.Show(tc);
            Wait("the task controller's page", () => screen.Shown == tc, 5000);
            int alarming = 0;
            for (; ; alarming++)
            {
                int number = alarming;
                Assert.That(number, Is.LessThan(2), "neither of them is the implement");
                screen.Terminal.Do(() => TrialImplement.isoshim_test_show(number, TrialImplement.Alarm));
                Wait("an alarm", () => screen.Alarms.Count == 1);
                if ((string)screen.Alarms[0]["ws"] == implement) break;
                screen.Terminal.Do(() => TrialImplement.isoshim_test_show(number, TrialImplement.Main));
                Wait("no alarm", () => screen.Alarms.Count == 0);
            }
            Wait("the alarm's page", () => screen.Shown == implement, 5000);
            screen.Terminal.Do(() => TrialImplement.isoshim_test_show(alarming, TrialImplement.Main));
            Wait("what the operator chose", () => screen.Alarms.Count == 0 && screen.Shown == tc, 5000);
            Thread.Sleep(300);
            Assert.That(screen.Shown, Is.EqualTo(tc));
        }

        [Test]
        public void TheWindowSaysWhatItWaitsFor()
        {
            screen.Start();
            Assert.That(SpinWait.SpinUntil(listener.Pending, 5000), Is.True);
            using (var g = new BusLinkTests.Gateway(listener.AcceptTcpClient()))
            {
                g.Greet();
                Wait("the link", () => screen.IsLinked(out _, out _));
                string Text(string state, int progress)
                {
                    screen.Heard("{\"type\":\"workingSets\",\"active\":null,\"list\":[{\"name\":\"A0\",\"address\":128,\"state\":\"" + state + "\",\"progress\":" + progress + ",\"selectable\":false}]}");
                    return FormImplementScreen.StateText(screen);
                }
                screen.Heard("{\"type\":\"screen\",\"ws\":null}");
                Assert.That(FormImplementScreen.StateText(screen), Is.EqualTo(UiTranslator.TrText("No implement answers")));
                Assert.That(Text("transferring", 42), Is.EqualTo(UiTranslator.TrText("Loading the implement's screen") + "\n42 %"));
                Assert.That(Text("parsing", 100), Is.EqualTo(UiTranslator.TrText("Loading the implement's screen")));
                Assert.That(Text("failed", 100), Is.EqualTo(UiTranslator.TrText("The implement's screen could not be loaded")));
                Assert.That(Text("ready", 100), Is.EqualTo(UiTranslator.TrText("The implement shows no page yet")), "it is there, but its page is not");
            }
        }

        [Test]
        public void TheImplementsBeep_IsAsLongAsItAsksFor()
        {
            using (MemoryStream w = ImplementScreen.Beeper.Wave(3, 1000, 200, 100, 100))
            {
                byte[] b = w.ToArray();
                Assert.That(BitConverter.ToInt32(b, 40), Is.EqualTo(b.Length - 44));
                Assert.That((b.Length - 44) / 2 / 22050.0, Is.EqualTo(0.9).Within(0.001));
                int Loudest(double from, double to) => Enumerable.Range((int)(from * 22050), (int)((to - from) * 22050)).Max(i => Math.Abs((int)BitConverter.ToInt16(b, 44 + 2 * i)));
                Assert.That(Loudest(0.01, 0.19), Is.GreaterThan(10000));
                Assert.That(Loudest(0.21, 0.29), Is.Zero);
                Assert.That(Loudest(0.31, 0.49), Is.GreaterThan(10000));
            }
            using (MemoryStream w = ImplementScreen.Beeper.Wave(255, 1000, 60000, 60000, 50))
                Assert.That(w.Length, Is.LessThan(22050 * 2 * 11), "ten seconds at the most");
        }
    }
}
