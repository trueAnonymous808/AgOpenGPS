using AgOpenGPS.Forms;
using AgOpenGPS.Forms.Navigation;
using AgOpenGPS.Helpers;
using AgOpenGPS.Properties;
using AgOpenGPS.Protocols.ISOBUS.Terminal;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AgOpenGPS
{
    /// <summary>
    /// The implement's own screen, as on a factory terminal: its page, its keys, and which implement is shown. It can be
    /// closed at any time; the terminal runs on (<see cref="ImplementScreen"/>).
    /// </summary>
    internal sealed class FormImplementScreen : Form
    {
        private readonly ImplementScreen screen;
        private readonly TerminalView view;
        private readonly Label state;
        private readonly FlowLayoutPanel choices;
        private readonly Button acknowledge;
        private int updating;
        private ushort? touched;        // the field that the finger opened, and when
        private int touchedAt;
        private Form entry;             // the window in which a value is entered

        /// <summary>The operator does not want the terminal any more.</summary>
        public event Action SwitchedOff;

        /// <summary>It was opened for an alarm and nobody has touched it: it goes with the alarm.</summary>
        public bool GoesWithTheAlarm { get; set; }

        public FormImplementScreen(ImplementScreen screen)
        {
            this.screen = screen;
            Name = "FormImplementScreen";
            Text = NavUi.Tr("Implement screen");
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = NavUi.WindowBack;
            Font = new Font("Segoe UI Semibold", 13f);
            MinimumSize = new Size(360, 320);
            Location = Settings.Default.setWindow_implementScreenLocation;
            Size = Settings.Default.setWindow_implementScreenSize;

            view = new TerminalView(screen.Painter) { Dock = DockStyle.Fill };
            state = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
            var bar = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(3) };
            choices = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            Button off = NavUi.Tile(NavUi.Tr("Switch off"), 0, 0, 150, 40, 12f);
            off.Dock = DockStyle.Right;
            off.Click += (s, e) =>
            {
                // An implement that works from this screen would lose it.
                if (FormDialog.ShowQuestion(Text, NavUi.Tr("Switch the implement's screen off? The implement can then not be operated from here."),
                    DialogSeverity.Warning) == DialogResult.OK) SwitchedOff?.Invoke();
            };
            // The key that every terminal has for alarms: some alarm pages bring none of their own.
            acknowledge = NavUi.Tile("\u2714 ACK", 0, 0, 110, 40, 12f);
            NavUi.Accent(acknowledge, Color.FromArgb(255, 205, 205), Color.Firebrick);
            acknowledge.Dock = DockStyle.Left;
            acknowledge.Visible = false;
            acknowledge.Click += (s, e) => screen.Terminal.Acknowledge();
            bar.Controls.Add(choices);
            bar.Controls.Add(acknowledge);
            bar.Controls.Add(off);
            Controls.Add(view);
            Controls.Add(state);
            Controls.Add(bar);

            view.Pressed += (implement, button, id) =>
            {
                GoesWithTheAlarm = false;
                screen.Terminal.Press(implement, button, id);
            };
            view.StillDown += screen.Terminal.StillDown;
            view.LetGo += screen.Terminal.Release;
            view.FieldTouched += (implement, id) =>
            {
                GoesWithTheAlarm = false;
                touched = id;
                touchedAt = Environment.TickCount;
                screen.Terminal.Open(implement, id);
                Later();        // it may be open already: the implement can do that itself
            };
            screen.Terminal.Refused += Refused;
            screen.PageChanged += PageChanged;
            screen.Changed += Later;
        }

        // It comes up by itself for an alarm: what is being typed in another window is not to be lost.
        protected override bool ShowWithoutActivation => true;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!ScreenHelper.IsOnScreen(Bounds)) Location = Screen.FromControl(Owner ?? this).WorkingArea.Location;
            PageChanged();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            screen.PageChanged -= PageChanged;
            screen.Changed -= Later;
            screen.Terminal.Refused -= Refused;
            if (WindowState == FormWindowState.Normal)
            {
                Settings.Default.setWindow_implementScreenLocation = Location;
                Settings.Default.setWindow_implementScreenSize = Size;
            }
            base.OnFormClosed(e);
        }

        // On the terminal's thread, many times a second when the implement works.
        private void PageChanged()
        {
            view.ShowPage(screen.Page);
            Later();
        }

        private void Refused()
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke((Action)(() => (Owner as FormGPS)?.TimedMessageBox(3000, Text, NavUi.Tr("The implement does not take this text")))); }
            catch (InvalidOperationException) { }       // it is just closing
        }

        private void Later()
        {
            if (!IsHandleCreated || Interlocked.Exchange(ref updating, 1) == 1) return;
            try { BeginInvoke((Action)Bring); }
            catch (InvalidOperationException) { }       // it is just closing
        }

        // Everything as the terminal has it now.
        private void Bring()
        {
            Interlocked.Exchange(ref updating, 0);
            if (IsDisposed) return;
            string text = StateText(screen);
            if (text != state.Text) state.Text = text ?? "";
            state.Visible = text != null;
            view.Visible = text == null;
            acknowledge.Visible = text == null && screen.Page?.Contains("\"kind\":\"alarm\"") == true;
            BringChoices();
            if (GoesWithTheAlarm && screen.Alarms.Count == 0)
            {
                Close();
                return;
            }
            BringEntry();
        }

        /// <summary>What stands in the place of the page while there is none.</summary>
        internal static string StateText(ImplementScreen screen)
        {
            if (!screen.IsLinked(out BusLink.Reason why, out string detail))
                return why == BusLink.Reason.Busy ? NavUi.Tr("Another terminal is using the connection:") + "\n" + detail
                    : NavUi.Tr("Waiting for the ISOBUS connection");
            if (screen.Page != null) return null;
            JToken loading = screen.Implements.FirstOrDefault(i => (string)i["state"] != "ready") ?? screen.Implements.FirstOrDefault();
            switch ((string)loading?["state"])
            {
                case "transferring":
                    return NavUi.Tr("Loading the implement's screen") + "\n" + (int)loading["progress"] + " %";
                case "parsing":
                    return NavUi.Tr("Loading the implement's screen");
                case "failed":
                    return NavUi.Tr("The implement's screen could not be loaded");
                case "ready":
                    return NavUi.Tr("The implement shows no page yet");
                default:
                    return NavUi.Tr("No implement answers");
            }
        }

        // A button for each implement where there are more; one that gives an alarm is red.
        private void BringChoices()
        {
            var alarms = new HashSet<string>(screen.Alarms.Select(a => (string)a["ws"]));
            List<JToken> all = screen.Implements.Where(i => TerminalPainter.Yes((JObject)i, "selectable") || alarms.Contains((string)i["name"])).ToList();
            if (all.Count < 2) all.Clear();
            all = all.OrderBy(i => ImplementScreen.IsTaskController((string)i["name"])).ToList();
            string shown = screen.Shown;
            string now = string.Join(";", all.Select(i => (string)i["name"] + alarms.Contains((string)i["name"]) + (shown == (string)i["name"])));
            if ((string)choices.Tag == now) return;
            choices.Tag = now;
            foreach (Control c in choices.Controls.Cast<Control>().ToList()) c.Dispose();
            foreach (JToken i in all)
            {
                string name = (string)i["name"];
                // "TC" is what every terminal calls it, in every language
                string title = ImplementScreen.IsTaskController(name) ? "TC" : NavUi.Tr("Implement") + " " + (int)i["address"];
                Button b = NavUi.Tile(title, 0, 0, 150, 38, 12f);
                b.Margin = new Padding(0, 0, 4, 0);
                if (alarms.Contains(name)) NavUi.Accent(b, Color.FromArgb(255, 205, 205), Color.Firebrick);
                else if (name == shown) NavUi.Accent(b, Color.FromArgb(214, 226, 242), Color.RoyalBlue);
                b.Click += (s, e) =>
                {
                    GoesWithTheAlarm = false;
                    screen.Show(name);
                };
                choices.Controls.Add(b);
            }
        }

        // ---- values ----

        private void BringEntry()
        {
            JObject edit = screen.Edit;
            if (entry != null)
            {
                // The implement closed the field, or went on to another one, while the value was being entered.
                if (edit == null || (string)edit["o"] != (string)entry.Tag) entry.Close();
                return;
            }
            // One that the implement opened itself is only marked on the page: no window comes up over the guidance for it.
            if (edit == null || touched != (ushort)edit["o"]) return;
            touched = null;
            if (Environment.TickCount - touchedAt > 2000) return;
            switch ((string)edit["kind"])
            {
                case "number":
                    TerminalEntry.Shown(edit, out double least, out double most, out double now);
                    using (var f = new FormNumeric(least, most, now))
                        Answer(edit, f, () => f.ReturnValue == now ? (uint)(long)edit["value"] : TerminalEntry.Raw(edit, f.ReturnValue));
                    break;
                case "string":
                    using (var f = new FormKeyboard((string)edit["value"] ?? ""))
                        Answer(edit, f, null, () => TerminalEntry.Allowed(edit, f.ReturnString ?? ""));
                    break;
                case "bool":
                    uint other = (int)edit["value"] == 0 ? 1u : 0u;
                    screen.Terminal.Enter((string)edit["ws"], (ushort)edit["o"], other);       // a tick is just turned over
                    break;
                case "list":
                    float w = (float)edit["w"], h = (float)edit["h"], scale = Math.Max(1, 56 / Math.Max(1, h));
                    Choose(edit, ((JArray)edit["options"]).Select(o =>
                    {
                        if (!(o is JArray items)) return null;
                        var picture = new Bitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale));
                        using (Graphics g = Graphics.FromImage(picture))
                            screen.Painter.Paint(g, items, Color.White, w, h, new RectangleF(0, 0, picture.Width, picture.Height));
                        return picture;
                    }).ToList());
                    break;
                default:
                    screen.Terminal.Escape();
                    break;
            }
        }

        private void Answer(JObject edit, Form form, Func<uint?> number, Func<string> text = null)
        {
            entry = form;
            form.Tag = (string)edit["o"];
            bool ok;
            try { ok = form.ShowDialog(this) == DialogResult.OK; }
            finally { entry = null; }
            if (!ReferenceEquals(screen.Edit, edit)) { Later(); return; }     // it is not open any more
            ushort id = (ushort)edit["o"];
            uint? value = ok ? number?.Invoke() : null;
            if (value != null) screen.Terminal.Enter((string)edit["ws"], id, value.Value);
            else if (ok && text != null) screen.Terminal.Enter((string)edit["ws"], id, text());
            else screen.Terminal.Escape();
        }

        // The choices of a list, as the implement draws them.
        private void Choose(JObject edit, List<Bitmap> pictures)
        {
            uint? chosen = null;
            int width = pictures.Where(p => p != null).Select(p => p.Width).DefaultIfEmpty(100).Max() + 24;
            int height = pictures.Count(p => p != null) * 74 + 16;
            using (Form f = NavUi.Window(NavUi.Tr("Implement screen"), Math.Max(240, Math.Min(width + 48, 900)), Math.Min(height, 560)))
            {
                var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
                f.Controls.Add(list);
                for (int i = 0; i < pictures.Count; i++)
                {
                    if (pictures[i] == null) continue;
                    uint which = (uint)i;
                    Button b = NavUi.Tile("", 0, 0, width, pictures[i].Height + 12);
                    b.Image = pictures[i];
                    b.BackColor = Color.White;
                    b.Margin = new Padding(0, 0, 0, 6);
                    if (i == (int)edit["value"]) NavUi.Accent(b, Color.White, Color.RoyalBlue);
                    b.Click += (s, e) =>
                    {
                        chosen = which;
                        f.DialogResult = DialogResult.OK;
                    };
                    list.Controls.Add(b);
                }
                Answer(edit, f, () => chosen);
            }
            foreach (Bitmap p in pictures) p?.Dispose();
        }
    }
}
