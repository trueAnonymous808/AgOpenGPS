using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using AgOpenGPS.Properties;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using NUnit.Framework;

namespace AgOpenGPS.Tests.Protocols.ISOBUS
{
    /// <summary>The button on the main screen: only with a task controller that shares its bus.</summary>
    [NonParallelizable]
    [Apartment(ApartmentState.STA)]
    public class ImplementButtonTests
    {
        private FormGPS mf;
        private TableLayoutPanel bar;
        private StatusStrip[] strips;
        private TcpListener listener;
        private string folder, folderBefore;

        [SetUp]
        public void SetUp()
        {
            folderBefore = RegistrySettings.baseDirectory;
            folder = Path.Combine(Path.GetTempPath(), "aog-button-" + Guid.NewGuid().ToString("N"));
            RegistrySettings.baseDirectory = folder;
            Settings.Default.setIsobus_isImplementScreenOn = false;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            FormGPS.SharedBusPort = ((IPEndPoint)listener.LocalEndpoint).Port;

            mf = (FormGPS)FormatterServices.GetUninitializedObject(typeof(FormGPS));
            bar = new TableLayoutPanel();
            for (int i = 0; i < 6; i++) bar.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
            strips = new[] { new StatusStrip(), new StatusStrip(), new StatusStrip() };
            Field("panelLeft").SetValue(mf, bar);
            Field("statusStripLeft").SetValue(mf, strips[0]);
            Field("statusStrip2").SetValue(mf, strips[1]);
            Field("statusStrip1").SetValue(mf, strips[2]);
            Field("isobus").SetValue(mf, new CISOBUS(mf));
        }

        [TearDown]
        public void TearDown()
        {
            Call("SwitchImplementScreenOff");
            Settings.Default.setIsobus_isImplementScreenOn = false;
            RegistrySettings.baseDirectory = folderBefore;
            FormGPS.SharedBusPort = BusLink.DefaultPort;
            listener.Stop();
            bar.Dispose();
            foreach (StatusStrip s in strips) s.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private static FieldInfo Field(string name) => typeof(FormGPS).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private void Call(string method) => typeof(FormGPS).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mf, null);

        // A second of the main screen's clock, and what was asked for in it.
        private void Second(bool taskController)
        {
            typeof(CISOBUS).GetField("timestamp", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(Field("isobus").GetValue(mf), taskController ? DateTimeOffset.Now : default);
            Call("WatchImplementScreen");
            Assert.That(SpinWait.SpinUntil(() => !(bool)Field("askingForBus").GetValue(mf), 10000), Is.True);
        }

        private Button Seen => Field("btnImplementScreen").GetValue(mf) is Button b && b.Visible ? b : null;

        private bool IsOn => Field("implementScreen").GetValue(mf) != null;

        [Test]
        public void WithoutATaskController_NobodyIsAsked()
        {
            Second(false);
            Second(false);
            Assert.That(listener.Pending(), Is.False);
            Assert.That(Seen, Is.Null);
        }

        [Test]
        public void ATaskControllerThatKeepsItsBus_GivesNoButton()
        {
            listener.Stop();
            Second(true);
            Second(true);
            Assert.That(Seen, Is.Null);
        }

        [Test]
        public void TheButtonComesWithTheBus_TheTerminalOnlyWhenItIsWanted()
        {
            Second(true);
            Second(true);
            Assert.That(Seen, Is.Not.Null);
            Assert.That(bar.RowStyles.Count, Is.EqualTo(7), "a row of its own");
            Assert.That(bar.GetRow(Seen), Is.EqualTo(6));
            Assert.That(IsOn, Is.False, "a second terminal in the cab is the operator's choice");
            using (TcpClient asked = listener.AcceptTcpClient())
                Assert.That(asked.GetStream().ReadByte(), Is.EqualTo(-1), "asked, and gone without a word");

            Second(false);
            Assert.That(Seen, Is.Null, "the task controller was closed");

            // switched on once: from now on it joins the bus by itself
            Settings.Default.setIsobus_isImplementScreenOn = true;
            Second(true);
            Second(true);
            Assert.That(IsOn, Is.True);
            Assert.That(Seen, Is.Not.Null);
            using (listener.AcceptTcpClient()) { }
            Assert.That(SpinWait.SpinUntil(listener.Pending, 5000), Is.True, "the terminal does not come");
            using (var g = new BusLinkTests.Gateway(listener.AcceptTcpClient()))
                Assert.That(Encoding.UTF8.GetString(g.Greet()), Does.Contain("AgOpenGPS on "));

            Second(false);
            Assert.That(Seen, Is.Not.Null, "it waits for the task controller, and says so in its window");
            Settings.Default.setIsobus_isImplementScreenOn = false;
            Call("SwitchImplementScreenOff");
            Second(false);
            Assert.That(Seen, Is.Null);
            Assert.That(bar.RowStyles.Count, Is.EqualTo(7), "the row is there only once");
        }
    }
}
