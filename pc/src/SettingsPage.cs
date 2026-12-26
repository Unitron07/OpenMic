using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>Covers the main window. Holds what is set once and then left alone.</summary>
    sealed class SettingsPage : Panel
    {
        const string ProjectUrl = "https://github.com/Unitron07/OpenMic";

        readonly Func<float, int> scale;
        readonly IconButton back = new IconButton(IconButton.Back, "Back");
        readonly Label title = new Label(), version = new Label();
        readonly Label[] headings = new Label[3];
        readonly Toggle startup = new Toggle("Run At Startup"), minimized = new Toggle("Start Minimized To Tray");
        readonly Toggle closeToTray = new Toggle("Close Button Minimizes To Tray");
        readonly Label muteLabel = new Label();
        public readonly HotkeyButton MuteKey;
        readonly FlatButton forget = new FlatButton("Forget Paired Phones", false), reset = new FlatButton("Reset Voice Settings", false);
        readonly LinkLabel project = new LinkLabel(), releases = new LinkLabel();
        bool loading;

        public event EventHandler Closed, ForgetPhones, ResetVoice;

        public SettingsPage(Settings settings, Func<float, int> scale, Font titleFont)
        {
            this.scale = scale;
            BackColor = Theme.Back;
            Visible = false;

            back.Click += delegate { Closed(this, EventArgs.Empty); };
            title.Text = "Settings";
            title.Font = titleFont;
            title.TextAlign = ContentAlignment.MiddleLeft;
            string[] names = { "Windows", "Phones And Voice", "About" };
            for (int i = 0; i < names.Length; i++)
            {
                headings[i] = new Label();
                headings[i].Text = names[i];
                headings[i].ForeColor = Theme.Dim;
                Controls.Add(headings[i]);
            }

            startup.CheckedChanged += delegate
            {
                minimized.Enabled = startup.Checked;
                if (loading || Startup.Set(startup.Checked)) return;
                MessageBox.Show(FindForm(), "Windows did not allow changing the startup apps.", "OpenMic");
                LoadStartup();
            };
            minimized.Checked = settings.StartMinimized;
            minimized.CheckedChanged += delegate { settings.StartMinimized = minimized.Checked; settings.Save(); };
            closeToTray.Checked = settings.CloseToTray;
            closeToTray.CheckedChanged += delegate { settings.CloseToTray = closeToTray.Checked; settings.Save(); };
            muteLabel.Text = "Mute Hotkey";
            muteLabel.TextAlign = ContentAlignment.MiddleLeft;
            MuteKey = new HotkeyButton((Keys)settings.MuteKey);
            forget.Click += delegate { ForgetPhones(this, EventArgs.Empty); };
            reset.Click += delegate { ResetVoice(this, EventArgs.Empty); };

            version.Text = "OpenMic " + typeof(SettingsPage).Assembly.GetName().Version.ToString(3);
            Link(project, "Project Page", ProjectUrl);
            Link(releases, "New Versions", ProjectUrl + "/releases");
            Controls.AddRange(new Control[] { back, title, startup, minimized, closeToTray, muteLabel, MuteKey, forget, reset, version, project, releases });
            LoadStartup();
        }

        void Link(LinkLabel l, string text, string url)
        {
            l.Text = text;
            l.LinkColor = Theme.Live;
            l.ActiveLinkColor = Theme.Text;
            l.LinkBehavior = LinkBehavior.HoverUnderline;
            l.AutoSize = true;
            l.LinkClicked += delegate { Process.Start(url); };
        }

        /// <summary>Reads it from Windows, because it can also be changed in Task Manager.</summary>
        void LoadStartup()
        {
            loading = true;
            startup.Checked = Startup.Enabled;
            minimized.Enabled = startup.Checked;
            loading = false;
        }

        public void Open()
        {
            LoadStartup();
            Visible = true;
            BringToFront();
            back.Focus();
        }

        int S(float units) { return scale(units); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (MuteKey == null) return;
            int margin = S(28), column = (Width - 2 * margin - S(48)) / 2, right = margin + column + S(48);
            back.SetBounds(S(20), S(20), S(36), S(36));
            title.SetBounds(S(64), S(20), S(300), S(36));

            int y = S(84);
            headings[0].SetBounds(margin, y, column, S(22));
            y += S(30);
            startup.SetBounds(margin, y, column, S(30));
            minimized.SetBounds(margin + S(20), y + S(36), column - S(20), S(30));
            closeToTray.SetBounds(margin, y + S(72), column, S(30));
            muteLabel.SetBounds(margin, y + S(114), column / 2, S(36));
            MuteKey.SetBounds(margin + column - S(180), y + S(114), S(180), S(36));

            y = S(84);
            headings[1].SetBounds(right, y, column, S(22));
            y += S(30);
            forget.SetBounds(right, y, S(200), S(36));
            reset.SetBounds(right, y + S(46), S(200), S(36));
            y += S(46 + 36 + 32);
            headings[2].SetBounds(right, y, column, S(22));
            version.SetBounds(right, y + S(28), column, S(22));
            project.Location = new Point(right, y + S(54));
            releases.Location = new Point(project.Right + S(16), y + S(54));
        }
    }
}
