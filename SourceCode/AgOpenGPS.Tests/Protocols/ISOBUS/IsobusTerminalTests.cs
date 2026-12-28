using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    /// <summary>
    /// The implement's own screen, with the library's own implement in the place of a real one: it hears and sends real
    /// ISOBUS frames, and hands over the pages of <see cref="TrialImplement"/>.
    /// </summary>
    [NonParallelizable]
    public class IsobusTerminalTests
    {
        private string folder;
        private IsobusTerminal terminal;
        private readonly ConcurrentQueue<JObject> told = new ConcurrentQueue<JObject>();
        // what the terminal sent to the implement: the function and the rest of its 8 bytes
        private readonly ConcurrentQueue<byte[]> sent = new ConcurrentQueue<byte[]>();

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "aog-terminal-" + Guid.NewGuid().ToString("N"));
            while (told.TryDequeue(out _)) { }
            while (sent.TryDequeue(out _)) { }
        }

        [TearDown]
        public void TearDown()
        {
            terminal?.Dispose();
            terminal = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private void Start(int implementNumber = 0, bool withImplement = true, byte[] pool = null)
        {
            pool = pool ?? TrialImplement.Pages();
            IsobusTerminal t = null;
            t = terminal = new IsobusTerminal(new TerminalPages(folder), (id, data, extended) =>
            {
                // VT to ECU (PGN 0xE600)
                if ((id >> 16 & 0xFF) == 0xE6) sent.Enqueue(data);
                t.Receive(1, id, data, extended);
            });
            t.Message += json => told.Enqueue(JObject.Parse(json));
            t.SentByTestImplement = (id, data, extended) => t.Receive(0, id, data, extended);
            if (withImplement) t.Started = () => implementNumber = TrialImplement.isoshim_test_implement(0, pool, pool.Length);
            t.Start();
            t.LinkUp();
            Assert.That(implementNumber, Is.EqualTo(0));
        }

        private JObject Wait(string what, Func<JObject, bool> fits, int ms = 20000)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                JObject m = told.FirstOrDefault(fits);
                if (m != null) return m;
                Thread.Sleep(5);
            }
            Assert.Fail(what + " did not come; it told " + string.Join(" ", told.Select(t => (string)t["type"])));
            return null;
        }

        private string shown;       // the implement on the screen

        private JObject WaitForPage(ushort mask = TrialImplement.Main)
        {
            JObject page = Wait("the page", m => (string)m["type"] == "screen" && (int?)m["mask"] == mask);
            shown = (string)page["ws"];
            return page;
        }

        private static bool IsKey(byte[] d, int state, ushort key) => d[0] == 0x00 && d[1] == state && Id(d, 2) == key;

        private void Clear()
        {
            while (told.TryDequeue(out _)) { }
            while (sent.TryDequeue(out _)) { }
        }

        private byte[] WaitSent(string what, Func<byte[], bool> fits, int ms = 3000)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                byte[] m = sent.FirstOrDefault(fits);
                if (m != null) return m;
                Thread.Sleep(5);
            }
            Assert.Fail(what + " was not sent; sent " + string.Join(" ", sent.Where(d => d[0] < 0x10).Select(d => BitConverter.ToString(d))));
            return null;
        }

        private static ushort Id(byte[] d, int at) => BitConverter.ToUInt16(d, at);

        [Test]
        public void TheLibraryIsTheOneThatTheProgramWasWrittenFor()
        {
            Assert.That(IsoShim.isoshim_version(), Is.EqualTo(6));
        }

        [Test]
        public void AnImplementsPageComesUp_AndAFingerOnItReachesTheImplement()
        {
            Start();
            JObject page = WaitForPage();
            JObject alive = Wait("the implement", m => (string)m["type"] == "workingSets" && (string)m["list"].FirstOrDefault()?["state"] == "ready");
            Assert.That((string)alive["active"], Is.EqualTo((string)page["ws"]));

            // the button on the page: pressed, held (repeated), let go
            terminal.Press(shown, true, TrialImplement.Button);
            WaitSent("the press", d => d[0] == 0x01 && d[1] == 1 && Id(d, 2) == TrialImplement.Button);
            WaitSent("held", d => d[0] == 0x01 && d[1] == 2 && Id(d, 2) == TrialImplement.Button);
            Assert.That(sent.First(d => d[0] == 0x01 && d[1] == 2).Skip(2), Is.EqualTo(sent.First(d => d[0] == 0x01 && d[1] == 1).Skip(2)), "the same button, page and number");
            terminal.Release(true, TrialImplement.Button, false);
            WaitSent("the release", d => d[0] == 0x01 && d[1] == 0 && Id(d, 2) == TrialImplement.Button);
            int held = sent.Count(d => d[0] == 0x01 && d[1] == 2);
            Thread.Sleep(500);
            Assert.That(sent.Count(d => d[0] == 0x01 && d[1] == 2), Is.EqualTo(held), "a button that was let go is not repeated");

            // a key beside it, that the finger slides off
            terminal.Press(shown, false, TrialImplement.AutoKey);
            WaitSent("the key", d => d[0] == 0x00 && d[1] == 1 && Id(d, 2) == TrialImplement.AutoKey);
            terminal.Release(false, TrialImplement.AutoKey, true);
            WaitSent("the key aborted", d => d[0] == 0x00 && d[1] == 3 && Id(d, 2) == TrialImplement.AutoKey);
        }

        [Test]
        public void ANumber_AText_ATick_AndAChoice_AreEntered()
        {
            Start();
            WaitForPage();

            terminal.Open(shown, TrialImplement.Rate);
            JObject edit = Wait("the number", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Rate);
            TerminalEntry.Shown(edit, out double least, out double most, out double now);
            Assert.That(new[] { least, most, now }, Is.EqualTo(new[] { 50.0, 400.0, 120.0 }));
            terminal.Enter(shown, TrialImplement.Rate, TerminalEntry.Raw(edit, 180.5).Value);
            byte[] d = WaitSent("the number", x => x[0] == 0x05 && Id(x, 1) == TrialImplement.Rate);
            Assert.That(BitConverter.ToUInt32(d, 4), Is.EqualTo(1805));

            terminal.Open(shown, TrialImplement.Name);
            edit = Wait("the text", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Name);
            Assert.That((string)edit["value"], Is.EqualTo("MIDDLE"));
            terminal.Enter(shown, TrialImplement.Name, TerminalEntry.Allowed(edit, "SOMETHING LONG"));
            Wait("the text on the page", m => (string)m["type"] == "screen" && m["items"]?.Any(i => ((string)i["s"])?.StartsWith("SOMETHIN") == true) == true);

            terminal.Open(shown, TrialImplement.Tick);
            edit = Wait("the tick", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Tick);
            Assert.That((string)edit["kind"], Is.EqualTo("bool"));
            terminal.Enter(shown, TrialImplement.Tick, 1);
            d = WaitSent("the tick", x => x[0] == 0x05 && Id(x, 1) == TrialImplement.Tick);
            Assert.That(BitConverter.ToUInt32(d, 4), Is.EqualTo(1));

            terminal.Open(shown, TrialImplement.List);
            edit = Wait("the choice", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.List);
            Assert.That(edit["options"].Count(), Is.EqualTo(2));
            terminal.Enter(shown, TrialImplement.List, 1);
            d = WaitSent("the choice", x => x[0] == 0x05 && Id(x, 1) == TrialImplement.List);
            Assert.That(BitConverter.ToUInt32(d, 4), Is.EqualTo(1));
        }

        // (the library as it came wrote every number with two decimals: 0.025 became 0.03, and 40 l/ha would have gone out as 33)
        [TestCase(0.025f, 3)]
        [TestCase(0.001f, 3)]
        [TestCase(0.0036f, 2)]
        [TestCase(12.5f, 1)]
        public void AFieldsScale_ArrivesAsTheImplementGaveIt(float scale, int decimals)
        {
            Start(pool: TrialImplement.Pages(scale, (byte)decimals));
            WaitForPage();
            terminal.Open(shown, TrialImplement.Rate);
            JObject edit = Wait("the field", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Rate);
            Assert.That((double)edit["scale"], Is.EqualTo((double)scale).Within(1e-6 * scale));
            TerminalEntry.Shown(edit, out double least, out double most, out double now);
            Assert.That(now, Is.EqualTo(1200 * (double)scale).Within(0.0051));
            Assert.That(now.ToString("F" + decimals, System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo((string)edit["text"]), "as the page shows it");
            Assert.That(TerminalEntry.Raw(edit, 2000 * (double)scale), Is.EqualTo(2000));
        }

        [Test]
        public void AFieldThatIsLeft_KeepsItsValue_AndIsClosed()
        {
            Start();
            WaitForPage();
            terminal.Open(shown, TrialImplement.Rate);
            Wait("the number", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Rate);
            terminal.Enter(shown, TrialImplement.Rate, 9999);      // more than the field takes: it is left as it was
            Wait("the end of it", m => (string)m["type"] == "edit" && m["o"].Type == JTokenType.Null);
            Thread.Sleep(200);
            Assert.That(sent.Any(x => x[0] == 0x05 && Id(x, 1) == TrialImplement.Rate), Is.False);
        }

        [Test]
        public void AKeyThatWasDownWhenTheLinkWent_IsEndedWhenItIsBack()
        {
            Start();
            WaitForPage();
            terminal.Press(shown, false, TrialImplement.AutoKey);
            WaitSent("the key", d => d[0] == 0x00 && d[1] == 1);
            terminal.LinkDown();
            Thread.Sleep(100);
            while (sent.TryDequeue(out _)) { }
            Thread.Sleep(500);
            Assert.That(sent.Any(d => d[0] == 0x00), Is.False, "nothing is repeated into a dead link");
            terminal.LinkUp();
            WaitSent("the end of the press", d => d[0] == 0x00 && d[1] == 3 && Id(d, 2) == TrialImplement.AutoKey);
        }

        [Test]
        public void TheTerminalStopsWithAKeyDown_AndTheImplementHearsOfIt_AndItCanStartAgain()
        {
            Start();
            WaitForPage();
            terminal.Press(shown, false, TrialImplement.AutoKey);
            WaitSent("the key", d => d[0] == 0x00 && d[1] == 1);
            terminal.Dispose();
            Assert.That(sent.Any(d => d[0] == 0x00 && d[1] == 3 && Id(d, 2) == TrialImplement.AutoKey), Is.True);
            while (told.TryDequeue(out _)) { }
            Start();
            WaitForPage();
        }

        [Test]
        public void AFolderThatCannotBeWritten_DoesNotStopTheTerminal()
        {
            File.WriteAllText(folder, "not a folder");
            try
            {
                Start();
                WaitForPage();
            }
            finally
            {
                terminal.Dispose();
                File.Delete(folder);
            }
        }

        // ---- a key never stays down by itself ----

        [Test]
        public void AKeyLetGoJustBeforeTheLinkBroke_IsEndedAgainWhenItIsBack()
        {
            Start();
            WaitForPage();
            terminal.Press(shown, false, TrialImplement.AutoKey);
            WaitSent("the key", d => IsKey(d, 1, TrialImplement.AutoKey));
            terminal.Release(false, TrialImplement.AutoKey, false);
            WaitSent("the release", d => IsKey(d, 0, TrialImplement.AutoKey));
            Clear();
            terminal.LinkDown();        // the release may have been lost with it
            terminal.LinkUp();
            WaitSent("the end of the press", d => IsKey(d, 3, TrialImplement.AutoKey));

            // one that ended long ago is not brought up again
            Thread.Sleep(2100);
            Clear();
            terminal.LinkDown();
            terminal.LinkUp();
            Thread.Sleep(300);
            Assert.That(sent.Any(d => d[0] == 0x00), Is.False);
        }

        [Test]
        public void WithoutAWordFromTheWindow_AHeldKeyEnds()
        {
            Start();
            WaitForPage();
            terminal.Press(shown, false, TrialImplement.AutoKey);
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(100);
                terminal.StillDown();
            }
            Assert.That(sent.Any(d => IsKey(d, 3, TrialImplement.AutoKey)), Is.False, "the finger is there");
            Assert.That(sent.Count(d => IsKey(d, 2, TrialImplement.AutoKey)), Is.InRange(5, 8), "repeated five times a second");
            WaitSent("the end", d => IsKey(d, 3, TrialImplement.AutoKey), 1500);
            int held = sent.Count(d => IsKey(d, 2, TrialImplement.AutoKey));
            Thread.Sleep(500);
            Assert.That(sent.Count(d => IsKey(d, 2, TrialImplement.AutoKey)), Is.EqualTo(held));
            terminal.Release(false, TrialImplement.AutoKey, false);
            Thread.Sleep(100);
            Assert.That(sent.Any(d => IsKey(d, 0, TrialImplement.AutoKey)), Is.False, "it was over already");
        }

        [Test]
        public void AKeyThatGoesFromThePage_IsLetGo_AndOneThatIsNotThereIsNotPressed()
        {
            Start();
            WaitForPage();
            terminal.Press(shown, false, TrialImplement.AutoKey);
            byte[] press = WaitSent("the key", d => IsKey(d, 1, TrialImplement.AutoKey));
            Assert.That(Id(press, 4), Is.EqualTo(TrialImplement.Main));
            terminal.Do(() => TrialImplement.isoshim_test_show(0, TrialImplement.Alarm));
            WaitForPage(TrialImplement.Alarm);
            byte[] end = WaitSent("the end", d => IsKey(d, 3, TrialImplement.AutoKey), 500);
            Assert.That(Id(end, 4), Is.EqualTo(TrialImplement.Main), "of the page on which it was pressed");
            int before = sent.Count(d => d[0] <= 1);

            // the finger comes down on what it saw a moment ago
            terminal.Press(shown, false, TrialImplement.AutoKey);
            terminal.Press(shown, true, TrialImplement.Button);
            terminal.Press("A0", false, TrialImplement.OkKey);
            Thread.Sleep(300);
            Assert.That(sent.Count(d => d[0] <= 1), Is.EqualTo(before), "nothing of the page before, nothing for another implement");
            terminal.Press(shown, false, TrialImplement.OkKey);
            WaitSent("the key of the alarm", d => IsKey(d, 1, TrialImplement.OkKey));
        }

        [Test]
        public void WhenAnotherImplementIsShown_ItsKeyIsLetGo()
        {
            Start();
            WaitForPage();
            terminal.Press(shown, false, TrialImplement.AutoKey);
            WaitSent("the key", d => IsKey(d, 1, TrialImplement.AutoKey));
            terminal.Show(shown);
            WaitSent("the end", d => IsKey(d, 3, TrialImplement.AutoKey), 500);
        }

        // ---- alarms, texts ----

        [Test]
        public void AnAlarmIsAcknowledged_WithTheTerminalsOwnKey()
        {
            Start();
            WaitForPage();
            terminal.Acknowledge();
            Thread.Sleep(200);
            Assert.That(sent.Any(d => d[0] == 0x00), Is.False, "there is no alarm");
            terminal.Do(() => TrialImplement.isoshim_test_show(0, TrialImplement.Alarm));
            WaitForPage(TrialImplement.Alarm);
            terminal.Acknowledge();
            WaitSent("the end of the acknowledgement", d => IsKey(d, 0, 0xFFFF));
            Assert.That(sent.Where(d => d[0] == 0x00), Is.EqualTo(new[]
            {
                new byte[] { 0, 1, 0xFF, 0xFF, TrialImplement.Alarm & 0xFF, TrialImplement.Alarm >> 8, 0, 0xFF },
                new byte[] { 0, 0, 0xFF, 0xFF, TrialImplement.Alarm & 0xFF, TrialImplement.Alarm >> 8, 0, 0xFF },
            }));
        }

        [Test]
        public void LettersThatAnImplementDoesNotHave_LoseTheirMarks_AndATextInAnotherScriptIsRefused()
        {
            Start();
            WaitForPage();
            int refused = 0;
            terminal.Refused += () => Interlocked.Increment(ref refused);
            terminal.Open(shown, TrialImplement.Name);
            Wait("the text", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Name);
            terminal.Enter(shown, TrialImplement.Name, "t\u0171z\u0151");
            Wait("the text on the page", m => (string)m["type"] == "screen" && m["items"]?.Any(i => ((string)i["s"])?.StartsWith("t\u00FCz\u00F6") == true) == true);
            Assert.That(refused, Is.Zero);

            Clear();
            terminal.Open(shown, TrialImplement.Name);
            Wait("the text", m => (string)m["type"] == "edit" && (int?)m["o"] == TrialImplement.Name);
            terminal.Enter(shown, TrialImplement.Name, "\u043F\u043E\u043B\u0435");
            Wait("the end of it", m => (string)m["type"] == "edit" && m["o"].Type == JTokenType.Null);
            Assert.That(SpinWait.SpinUntil(() => refused == 1, 2000), Is.True, "the operator is told");
        }

        [TestCase("\u0150r\u00E1ny \u0141\u00F3d\u017A \u0160\u010D", ExpectedResult = "\u00D6r\u00E1ny L\u00F3dz Sc")]
        [TestCase("\u03B1", ExpectedResult = null)]
        public string ATextIsPutIntoTheLettersOfEveryImplement(string text) => TerminalEntry.Plain(text);

        // ---- the pages that are kept ----

        [Test]
        public void PagesAreKept_ByImplementAndLabel_InParts()
        {
            var pages = new TerminalPages(folder);
            byte[] seven = { 1, 2, 3, 4, 5, 6, 7 }, other = { 9, 9, 9, 9, 9, 9, 9 }, longOne = Enumerable.Repeat((byte)65, 32).ToArray();
            Assert.That(pages.List(5, 7), Is.Empty);
            Assert.That(pages.Load(5, seven), Is.Null);
            pages.Save(5, seven, new byte[] { 1, 2 }, false);
            pages.Save(5, seven, new byte[] { 3 }, true);
            pages.Save(5, other, new byte[] { 4 }, false);
            pages.Save(5, longOne, new byte[] { 5 }, false);
            pages.Save(6, seven, new byte[] { 6 }, false);
            Assert.That(pages.Load(5, seven), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(pages.List(5, 7), Is.EquivalentTo(new[] { seven, other }));
            Assert.That(pages.List(5, 32), Is.EqualTo(new[] { longOne }));
            pages.Save(5, seven, new byte[] { 7 }, false);
            Assert.That(pages.Load(5, seven), Is.EqualTo(new byte[] { 7 }), "a new one replaces it");
            pages.Remove(5, seven, 7);
            Assert.That(pages.Load(5, seven), Is.Null);
            pages.Remove(5, null, 7);
            Assert.That(pages.List(5, 7), Is.Empty);
            Assert.That(pages.List(5, 32).Count, Is.EqualTo(1), "labels of the other length stay");
            Assert.That(pages.Load(6, seven), Is.EqualTo(new byte[] { 6 }), "another implement's stay");
        }

        // ---- values ----

        private static JObject Number(string offset, string scale, int decimals) =>
            JObject.Parse("{\"value\":50,\"min\":0,\"max\":100,\"offset\":" + offset + ",\"scale\":" + scale + ",\"decimals\":" + decimals + "}");

        [Test]
        public void ANumberIsShownWithItsOffsetAndScale_AndGoesBackTheSame()
        {
            foreach (var edit in new[] { Number("0", "0.5", 1), Number("-20", "0.1", 1), Number("10", "-2", 0), Number("0", "1", 0) })
            {
                TerminalEntry.Shown(edit, out double least, out double most, out double now);
                Assert.That(least, Is.LessThan(most));
                Assert.That(TerminalEntry.Raw(edit, now), Is.EqualTo(50u), edit.ToString());
                Assert.That(new[] { TerminalEntry.Raw(edit, least).Value, TerminalEntry.Raw(edit, most).Value }, Is.EquivalentTo(new[] { 0u, 100u }));
                Assert.That(TerminalEntry.Raw(edit, 1e12).Value, Is.InRange(0u, 100u), "never outside what the field takes");
            }
            Assert.That(TerminalEntry.Raw(Number("0", "0", 0), 5), Is.Null);
            Assert.That(TerminalEntry.Raw(Number("0", "1", 0), double.NaN), Is.Null);
        }

        [Test]
        public void ATextLosesWhatTheFieldDoesNotTake()
        {
            JObject F(string rest) => JObject.Parse("{\"length\":4" + rest + "}");
            Assert.That(TerminalEntry.Allowed(F(""), "abcdef"), Is.EqualTo("abcd"));
            Assert.That(TerminalEntry.Allowed(F(",\"chars\":\"0123456789\",\"only\":true"), "a1b2c3"), Is.EqualTo("123"));
            Assert.That(TerminalEntry.Allowed(F(",\"chars\":\"xyz\",\"only\":false"), "xaybzc"), Is.EqualTo("abc"));
        }
    }
}
