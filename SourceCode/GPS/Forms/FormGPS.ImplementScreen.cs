using AgLibrary.Logging;
using AgOpenGPS.Properties;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AgOpenGPS
{
    // The implement's own screen (ISOBUS terminal). The CAN adapter belongs to the task controller, which shares the bus on
    // this computer; the button is there when it does. The terminal joins the bus when the button is pressed for the first
    // time, and from then on by itself: a second terminal in the cab is the operator's choice.
    public partial class FormGPS
    {
        private ImplementScreen implementScreen;
        private FormImplementScreen implementWindow;
        private Button btnImplementScreen;
        private Timer implementWatch;
        private volatile bool busShared;
        private volatile bool askingForBus;
        private bool implementScreenBroke;      // not again by itself: the same page would do it again
        internal static int SharedBusPort = BusLink.DefaultPort;

        private void StartImplementScreenWatch()
        {
            implementWatch = new Timer(components) { Interval = 1000 };
            implementWatch.Tick += (s, e) => WatchImplementScreen();
            implementWatch.Start();
        }

        private void WatchImplementScreen()
        {
            if (isShuttingDown || IsDisposed) return;
            bool heard = isobus.IsHeard;
            if (!heard && implementScreen == null) busShared = false;       // perhaps another one the next time
            if (heard && !busShared && implementScreen == null) AskForBus();
            if (busShared && implementScreen == null && !implementScreenBroke && Settings.Default.setIsobus_isImplementScreenOn) SwitchImplementScreenOn();
            ShowImplementButton(heard && busShared || implementScreen != null);
        }

        // Does the task controller share its bus? An older one does not. Off this thread: a "no" takes Windows two seconds.
        private void AskForBus()
        {
            if (askingForBus) return;
            askingForBus = true;
            Task.Run(() =>
            {
                try
                {
                    using (var client = new TcpClient(AddressFamily.InterNetwork))
                    {
                        client.Connect(IPAddress.Loopback, SharedBusPort);
                        busShared = true;
                    }
                }
                catch (SocketException) { }
                finally { askingForBus = false; }
            });
        }

        private void ShowImplementButton(bool visible)
        {
            if (btnImplementScreen == null)
            {
                if (!visible) return;
                btnImplementScreen = new Button
                {
                    Name = "btnImplementScreen",
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty,
                    BackColor = Color.Transparent,
                    FlatStyle = FlatStyle.Flat,
                    UseVisualStyleBackColor = false,
                };
                btnImplementScreen.FlatAppearance.BorderSize = 0;
                btnImplementScreen.FlatAppearance.MouseDownBackColor = Color.Transparent;
                btnImplementScreen.FlatAppearance.MouseOverBackColor = Color.Transparent;
                btnImplementScreen.Click += (s, e) => ToggleImplementWindow();
                panelLeft.SuspendLayout();
                panelLeft.RowStyles.Add(new RowStyle(SizeType.Percent, 10));
                panelLeft.RowCount = panelLeft.RowStyles.Count;
                panelLeft.Controls.Add(btnImplementScreen, 0, panelLeft.RowCount - 1);
                panelLeft.ResumeLayout(true);
                EvenLeftBar();
            }
            btnImplementScreen.Visible = visible;
            string look = implementScreen == null ? "off" : implementScreen.Alarms.Count > 0 ? "alarm" : implementScreen.Page != null ? "on" : "off";
            if ((string)btnImplementScreen.Tag == look) return;
            btnImplementScreen.Tag = look;
            Image old = btnImplementScreen.Image;
            btnImplementScreen.Image = UiIcons.ImplementScreen(look == "on", look == "alarm");
            old?.Dispose();
        }

        private void ToggleImplementWindow()
        {
            if (implementWindow != null)
            {
                implementWindow.Close();
                return;
            }
            implementScreenBroke = false;
            if (implementScreen == null && !SwitchImplementScreenOn()) return;
            if (!Settings.Default.setIsobus_isImplementScreenOn)
            {
                Settings.Default.setIsobus_isImplementScreenOn = true;
                Settings.Default.Save();
            }
            OpenImplementWindow(false);
        }

        private void OpenImplementWindow(bool forAlarm)
        {
            if (implementWindow != null || implementScreen == null || isShuttingDown) return;
            implementWindow = new FormImplementScreen(implementScreen) { GoesWithTheAlarm = forAlarm };
            implementWindow.FormClosed += (s, e) => implementWindow = null;
            implementWindow.SwitchedOff += () =>
            {
                Settings.Default.setIsobus_isImplementScreenOn = false;
                Settings.Default.Save();
                SwitchImplementScreenOff();
            };
            implementWindow.Show(this);
        }

        private bool SwitchImplementScreenOn()
        {
            var s = new ImplementScreen(Path.Combine(RegistrySettings.baseDirectory, "IsobusPages"),
                IPAddress.Loopback.ToString(), SharedBusPort, "AgOpenGPS on " + Environment.MachineName);
            s.Failed += ex => Log.EventWriter("Implement screen: " + ex.Message);
            s.Broke += () =>
            {
                if (!IsHandleCreated) return;
                try { BeginInvoke((Action)(() => { implementScreenBroke = true; SwitchImplementScreenOff(); })); }
                catch (InvalidOperationException) { }       // the program is just closing
            };
            s.Wanted += () =>
            {
                if (!IsHandleCreated) return;
                try { BeginInvoke((Action)(() => OpenImplementWindow(s.Alarms.Count > 0))); }
                catch (InvalidOperationException) { }       // the program is just closing
            };
            try { s.Start(); }
            catch (Exception ex)
            {
                Log.EventWriter("Implement screen does not start: " + ex.Message);
                s.Dispose();
                Settings.Default.setIsobus_isImplementScreenOn = false;     // not again every second
                TimedMessageBox(4000, AgLibrary.Localization.UiTranslator.TrText("Implement screen"), ex.Message);
                return false;
            }
            implementScreen = s;
            return true;
        }

        private void SwitchImplementScreenOff()
        {
            implementWindow?.Close();
            implementScreen?.Dispose();     // lets go of a key that is down, then leaves the bus
            implementScreen = null;
        }
    }
}
