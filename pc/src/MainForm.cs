using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenMic
{
    public sealed class MainForm : Form
    {
        const string CableUrl = "https://vb-audio.com/Cable/";

        readonly Settings settings;
        readonly Receiver receiver;
        AudioOutput output;
        string deviceSignature = "";
        bool updatingDevices;

        // Shared with the audio thread.
        volatile float gain = 1f;
        volatile bool muted;
        volatile float peak;

        // Control.Visible is false for everything while the window is hidden, so remember what should show.
        bool showPair, showCable;
        readonly float scale;
        readonly Label status = new Label(), detail = new Label(), hint = new Label();
        readonly Label deviceLabel = new Label(), volumeLabel = new Label(), pairText = new Label();
        readonly Panel pairPanel = new Panel();
        readonly FlatButton allow = new FlatButton("Allow", true), block = new FlatButton("Block", false);
        readonly FlatButton getCable = new FlatButton("Get VB-CABLE (free)", true);
        readonly DarkList devices = new DarkList();
        readonly Slider volume = new Slider();
        readonly LevelRing ring = new LevelRing();
        readonly LinkLabel forget = new LinkLabel();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer fast = new System.Windows.Forms.Timer(), slow = new System.Windows.Forms.Timer();

        public MainForm(Settings settings, Receiver receiver)
        {
            this.settings = settings;
            this.receiver = receiver;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

            Text = "OpenMic";
            Icon = DrawIcon();
            Font = Pixels("Segoe UI", 14);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.None; // everything below is laid out with S()
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            ring.AccessibleName = "Mute";
            ring.CheckedChanged += delegate { muted = ring.Checked; UpdateStatus(); };
            status.Font = Pixels("Segoe UI Semibold", 22);
            status.TextAlign = detail.TextAlign = ContentAlignment.TopCenter;
            detail.ForeColor = deviceLabel.ForeColor = volumeLabel.ForeColor = Theme.Dim;

            pairPanel.BackColor = Theme.Surface;
            pairPanel.Visible = false;
            allow.Click += delegate { Answer(true); };
            block.Click += delegate { Answer(false); };
            pairPanel.Controls.AddRange(new Control[] { pairText, allow, block });

            deviceLabel.Text = "Send the phone's audio to";
            devices.AccessibleName = "Audio device";
            devices.ItemHeight = S(32);
            devices.SelectedIndexChanged += delegate { if (!updatingDevices) DeviceChosen(); };
            getCable.Visible = false;
            getCable.Click += delegate { Process.Start(CableUrl); };
            volume.AccessibleName = "Volume";
            volume.ValueChanged += delegate { SetVolume(volume.Value); };

            forget.Text = "Forget paired phones";
            forget.LinkColor = Theme.Dim;
            forget.ActiveLinkColor = Theme.Live;
            forget.LinkBehavior = LinkBehavior.HoverUnderline;
            forget.TextAlign = ContentAlignment.BottomLeft;
            forget.LinkClicked += delegate { ForgetPhones(); };

            Controls.AddRange(new Control[] { ring, status, detail, pairPanel, deviceLabel, devices, hint, getCable, volumeLabel, volume, forget });

            volume.Value = settings.VolumePercent;
            SetVolume(settings.VolumePercent);

            tray.Icon = Icon;
            tray.Text = "OpenMic";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Restore(); };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Items.Add("Open", null, delegate { Restore(); });
            menu.Items.Add("Exit", null, delegate { Close(); });
            foreach (ToolStripItem item in menu.Items) item.ForeColor = Theme.Text;
            menu.BackColor = Theme.Surface;
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenu());
            tray.ContextMenuStrip = menu;

            RefreshDevices();
            UpdateStatus();
            Arrange();
            fast.Interval = 33;
            fast.Tick += delegate { UpdateStatus(); };
            fast.Start();
            slow.Interval = 3000;
            slow.Tick += delegate { if (!devices.DroppedDown) RefreshDevices(); };
            slow.Start();
        }

        // ---- Layout ------------------------------------------------------

        int S(float units) { return (int)Math.Round(units * scale); }
        Font Pixels(string family, float units) { return new Font(family, units * scale, GraphicsUnit.Pixel); }

        static int TextHeight(Label l, int width)
        {
            return TextRenderer.MeasureText(l.Text, l.Font, new Size(width, 0), TextFormatFlags.WordBreak).Height + 2;
        }

        /// <summary>Ring and status on the left, controls on the right. The window only grows if the right side needs it.</summary>
        void Arrange()
        {
            int margin = S(28), leftWidth = S(290), left = margin, right = left + leftWidth + S(36), width = S(370), h;

            // Right column
            int y = margin;
            if (showPair)
            {
                int pad = S(16), inner = width - 2 * pad;
                h = TextHeight(pairText, inner);
                pairText.SetBounds(pad, pad, inner, h);
                allow.SetBounds(pad, pad + h + S(12), S(100), S(34));
                block.SetBounds(pad + S(108), pad + h + S(12), S(100), S(34));
                pairPanel.SetBounds(right, y, width, h + S(46) + 2 * pad);
                using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, pairPanel.Width, pairPanel.Height), S(8))) pairPanel.Region = new Region(p);
                y += pairPanel.Height + S(24);
            }
            deviceLabel.SetBounds(right, y, width, S(22));
            y += S(26);
            devices.SetBounds(right, y, width, devices.Height);
            y += devices.Height + S(10);
            h = TextHeight(hint, width);
            hint.SetBounds(right, y, width, h);
            y += h + S(12);
            if (showCable)
            {
                getCable.SetBounds(right, y, S(180), S(34));
                y += S(46);
            }
            y += S(14);
            volumeLabel.SetBounds(right, y, width, S(22));
            y += S(26);
            volume.SetBounds(right, y, width, S(28));
            y += S(28 + 24);
            int height = Math.Max(S(400), y + S(22) + margin);
            forget.SetBounds(right, height - margin - S(22), width, S(22));

            // Left column, centred vertically
            int ringSize = S(250), statusHeight = TextHeight(status, leftWidth), detailHeight = TextHeight(detail, leftWidth);
            y = (height - ringSize - S(8) - statusHeight - S(4) - detailHeight) / 2;
            ring.SetBounds(left + (leftWidth - ringSize) / 2, y, ringSize, ringSize);
            y += ringSize + S(8);
            status.SetBounds(left, y, leftWidth, statusHeight);
            y += statusHeight + S(4);
            detail.SetBounds(left, y, leftWidth, detailHeight);

            Size wanted = new Size(right + width + margin, height);
            if (ClientSize != wanted) ClientSize = wanted;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1, caption = ColorTranslator.ToWin32(Theme.Back);
            DwmSetWindowAttribute(Handle, 20, ref on, 4);      // dark title bar
            DwmSetWindowAttribute(Handle, 35, ref caption, 4); // same colour as the window (Windows 11)
            SetWindowTheme(devices.Handle, "DarkMode_CFD", null);
        }

        sealed class DarkMenu : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
            public override Color MenuBorder { get { return Theme.Raised; } }
            public override Color MenuItemBorder { get { return Theme.Raised; } }
            public override Color MenuItemSelected { get { return Theme.Raised; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Raised; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Raised; } }
        }

        // ---- Audio -------------------------------------------------------

        /// <summary>Runs on the audio thread.</summary>
        void FillAudio(float[] buffer, int count)
        {
            receiver.Jitter.Read(buffer, count);
            float g = muted ? 0f : gain, max = 0f;
            for (int i = 0; i < count; i++)
            {
                buffer[i] *= g;
                float a = Math.Abs(buffer[i]);
                if (a > max) max = a;
            }
            if (max > peak) peak = max;
        }

        void OpenOutput()
        {
            if (output != null) { output.Dispose(); output = null; }
            AudioDevice d = devices.SelectedItem as AudioDevice;
            if (d != null) output = new AudioOutput(d.Id, FillAudio);
        }

        // ---- Devices -----------------------------------------------------

        /// <summary>The microphone that other apps should select, or null if this is not VB-CABLE.</summary>
        static string MicrophoneFor(string outputName)
        {
            if (outputName.StartsWith("CABLE Input")) return outputName.Replace("CABLE Input", "CABLE Output");
            return null;
        }

        void RefreshDevices()
        {
            List<AudioDevice> list;
            try { list = Wasapi.List(Wasapi.Render); }
            catch (COMException) { return; } // Windows audio service restarting

            string signature = "";
            foreach (AudioDevice d in list) signature += d.Id + d.Name + "|";
            if (signature == deviceSignature) return;
            deviceSignature = signature;

            AudioDevice current = devices.SelectedItem as AudioDevice;
            string wanted = settings.DeviceId;
            int select = -1, cable = -1;
            updatingDevices = true;
            devices.Items.Clear();
            foreach (AudioDevice d in list)
            {
                int i = devices.Items.Add(d);
                if (d.Id == wanted) select = i;
                if (d.Name.StartsWith("CABLE Input")) cable = i;
            }
            // Only VB-CABLE is ever chosen automatically: anything else might be real speakers.
            devices.SelectedIndex = select >= 0 ? select : cable;
            updatingDevices = false;

            AudioDevice now = devices.SelectedItem as AudioDevice;
            if ((now == null ? null : now.Id) != (current == null ? null : current.Id)) OpenOutput();
            UpdateHint();
        }

        void DeviceChosen()
        {
            AudioDevice d = devices.SelectedItem as AudioDevice;
            if (d == null) return;
            settings.DeviceId = d.Id;
            settings.Save();
            OpenOutput();
            UpdateHint();
        }

        void UpdateHint()
        {
            AudioDevice d = devices.SelectedItem as AudioDevice;
            string mic = d == null ? null : MicrophoneFor(d.Name);
            bool haveCable = false;
            foreach (object item in devices.Items) if (item.ToString().StartsWith("CABLE Input")) haveCable = true;

            if (mic != null) hint.Text = "In Discord, games or OBS, choose this microphone:\n" + mic;
            else if (d == null) hint.Text = "Install VB-CABLE to give Windows a virtual microphone. OpenMic selects it once it is installed.";
            else hint.Text = "This is not VB-CABLE, so you may just hear yourself. Choose \"CABLE Input\" to use the phone as a microphone.";
            hint.ForeColor = mic != null ? Theme.Text : Theme.Warn;
            getCable.Visible = showCable = !haveCable && mic == null;
            Arrange();
        }

        // ---- Status ------------------------------------------------------

        void UpdateStatus()
        {
            string phone = receiver.ConnectedPhone, pending = receiver.PendingPhone;
            string error = output == null ? null : output.Error;

            string oldText = status.Text + detail.Text + pairText.Text;
            bool oldPair = showPair;
            Set(status, phone == null ? "Waiting for your phone" : muted ? "Muted" : "Live from " + phone);
            if (error != null) Set(detail, "Audio device problem: " + error);
            else if (phone != null)
                Set(detail, "Buffer " + receiver.Jitter.DepthMs / 10 * 10 + " ms, " + receiver.Jitter.Lost + " packets lost");
            else Set(detail, "Open OpenMic on your phone,\non the same Wi-Fi as this PC.\nThis PC: " + LocalAddresses());
            Set(tray, phone != null ? "OpenMic: connected" : "OpenMic: waiting");

            if (pending != null)
            {
                Set(pairText, "\"" + pending + "\" wants to be this PC's microphone. Allow it only if this is your phone.");
                if (!showPair) { pairPanel.Visible = showPair = true; Restore(); }
            }
            else if (showPair) pairPanel.Visible = showPair = false;

            ring.Push(peak, phone != null);
            peak = 0f;
            if (oldPair != showPair || oldText != status.Text + detail.Text + pairText.Text) Arrange();
        }

        static void Set(Label l, string text) { if (l.Text != text) l.Text = text; }
        static void Set(NotifyIcon t, string text) { if (t.Text != text) t.Text = text; }

        string cachedAddresses = "";
        int addressesAt = Environment.TickCount - 10000;

        string LocalAddresses()
        {
            if (unchecked(Environment.TickCount - addressesAt) < 5000) return cachedAddresses;
            addressesAt = Environment.TickCount;
            List<string> found = new List<string>();
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties p = nic.GetIPProperties();
                if (p.GatewayAddresses.Count == 0) continue; // skips virtual machine and VPN adapters
                foreach (UnicastIPAddressInformation a in p.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork) found.Add(a.Address.ToString());
            }
            cachedAddresses = found.Count == 0 ? "not on a network" : string.Join(", ", found.ToArray());
            return cachedAddresses;
        }

        void Answer(bool allow)
        {
            receiver.AnswerPending(allow);
            settings.Phones = receiver.TrustedCopy();
            settings.Save();
            pairPanel.Visible = showPair = false;
            Arrange();
        }

        void ForgetPhones()
        {
            if (MessageBox.Show(this, "Forget all paired phones? Each one will have to be allowed again.", "OpenMic",
                MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            receiver.ForgetAll();
            settings.Phones.Clear();
            settings.Save();
        }

        void SetVolume(int percent)
        {
            gain = percent / 100f;
            volumeLabel.Text = "Volume: " + percent + "%";
            settings.VolumePercent = percent;
        }

        // ---- Window ------------------------------------------------------

        void Restore()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) Hide(); // stays available from the tray icon
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            fast.Stop();
            slow.Stop();
            tray.Visible = false;
            if (output != null) output.Dispose();
            settings.Save();
            base.OnFormClosed(e);
        }

        static Icon DrawIcon()
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                using (Brush back = new SolidBrush(Theme.Live))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillEllipse(back, 0, 0, 31, 31);
                    Theme.Mic(g, 15.5f, 16.5f, 1.15f, Theme.OnLive, Theme.Live, false);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }
}
