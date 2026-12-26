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
        const string AdbUrl = "https://developer.android.com/tools/releases/platform-tools";

        readonly Settings settings;
        readonly Receiver receiver;
        readonly UsbLink usb;
        readonly VoiceChain voice = new VoiceChain();
        readonly NoiseRemover noise = new NoiseRemover();
        AudioOutput output;
        volatile LocalMic mic; // null while the phone is the microphone

        // "Hear Yourself": a copy of the finished audio, played on the normal speakers.
        AudioOutput monitor;
        readonly JitterBuffer monitorAudio = new JitterBuffer();
        readonly byte[] monitorFrame = new byte[JitterBuffer.FrameSamples * 2];
        int monitorFill;
        uint monitorSequence;
        volatile bool monitorTap;

        // "Record A Test": up to 15 seconds of the finished audio, then played back.
        readonly float[] take = new float[48000 * 15];
        volatile bool recording;
        volatile int takeLength;
        int takeAt;
        AudioOutput player;
        string cableId; // where the finished audio goes; null until the first look
        bool updatingInputs;

        // Shared with the audio thread.
        volatile float peak;
        volatile bool connected;

        // Control.Visible is false for everything while the window is hidden, so remember what should show.
        bool showPair, showCable;
        readonly float scale;
        readonly Label status = new Label(), detail = new Label(), hint = new Label();
        readonly Label gainLabel = new Label(), gateLabel = new Label(), pairText = new Label();
        readonly Panel pairPanel = new Panel();
        readonly FlatButton allow = new FlatButton("Allow", true), block = new FlatButton("Block", false);
        readonly FlatButton getCable = new FlatButton("Get VB-CABLE (free)", true);
        readonly Label inputLabel = new Label();
        readonly DarkList inputs = new DarkList();
        string inputSignature;
        readonly Slider gain = new Slider(-12, 30, 0), gate = new Slider(VoiceChain.GateOff, -20, VoiceChain.GateOff);
        readonly Toggle lowCut = new Toggle("Cut Low Rumble"), evenOut = new Toggle("Even Out Loudness"), usbToggle = new Toggle("USB Cable");
        readonly Toggle denoise = new Toggle("Remove Background Noise"), softenS = new Toggle("Soften S Sounds");
        readonly Label eqLabel = new Label();
        readonly DarkList eq = new DarkList();
        readonly LinkLabel usbText = new LinkLabel();
        readonly FlatButton listen = new FlatButton("Hear Yourself", false);
        readonly FlatButton record = new FlatButton("Record A Test", false);
        readonly StatsBar stats = new StatsBar("Connection", "Ping", "Buffer", "Lost", "Wi-Fi Signal", "Phone Battery");
        readonly Waveform wave; // in the place of the figures while another microphone is used
        readonly LevelRing ring = new LevelRing();
        readonly IconButton gear = new IconButton(IconButton.Gear, "Settings");
        readonly SettingsPage page;
        readonly TabButton micTab = new TabButton(IconButton.Microphone, "Mic"), speakerTab = new TabButton(IconButton.Speaker, "Speaker");
        readonly Panel micPage = new Panel();
        readonly SoundPage soundPage;
        readonly SoundSharer sharer;
        bool phoneSpeaker; // as last shown on the Speaker tab
        List<AudioDevice> real = new List<AudioDevice>();
        bool phoneCanPlay;
        readonly System.Threading.EventWaitHandle showRequest; // set when the program is started a second time
        bool startHidden, exiting;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Icon trayIcon, trayMuted;
        string windowsOutput; // to notice a change quickly
        int ticks;
        readonly System.Windows.Forms.Timer fast = new System.Windows.Forms.Timer(), slow = new System.Windows.Forms.Timer();

        public MainForm(Settings settings, Receiver receiver, UsbLink usb, System.Threading.EventWaitHandle showRequest, bool startHidden)
        {
            this.showRequest = showRequest;
            this.startHidden = startHidden;
            this.settings = settings;
            this.receiver = receiver;
            this.usb = usb;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

            Text = "OpenMic";
            Icon = LoadIcon(Size.Empty);
            Font = Pixels("Segoe UI", 14);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.None; // everything below is laid out with S()
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            wave = new Waveform(scale);
            wave.AccessibleName = "Your voice";
            ring.AccessibleName = "Mute";
            ring.CheckedChanged += delegate { receiver.Muted = ring.Checked; UpdateStatus(); };
            status.Font = Pixels("Segoe UI Semibold", 22);
            status.TextAlign = detail.TextAlign = ContentAlignment.TopCenter;
            detail.ForeColor = inputLabel.ForeColor = gainLabel.ForeColor = gateLabel.ForeColor = eqLabel.ForeColor = Theme.Dim;

            pairPanel.BackColor = Theme.Surface;
            pairPanel.Visible = false;
            allow.Click += delegate { Answer(true); };
            block.Click += delegate { Answer(false); };
            pairPanel.Controls.AddRange(new Control[] { pairText, allow, block });

            inputLabel.Text = "Input";
            inputs.AccessibleName = "Input";
            inputs.ItemHeight = S(32);
            inputs.SelectedIndexChanged += delegate { if (!updatingInputs) InputChosen(); };
            getCable.Visible = false;
            getCable.Click += delegate { Process.Start(CableUrl); };

            gain.AccessibleName = "Gain";
            gain.ValueChanged += delegate { settings.GainDb = gain.Value; ApplyVoice(); };
            gate.AccessibleName = "Noise Gate";
            gate.ValueChanged += delegate { settings.GateDb = gate.Value; ApplyVoice(); };
            lowCut.CheckedChanged += delegate { settings.LowCut = lowCut.Checked; ApplyVoice(); };
            evenOut.CheckedChanged += delegate { settings.EvenOut = evenOut.Checked; ApplyVoice(); };
            softenS.CheckedChanged += delegate { settings.SoftenS = softenS.Checked; ApplyVoice(); };
            denoise.CheckedChanged += delegate { settings.Denoise = noise.Enabled = denoise.Checked; };
            eqLabel.Text = "Voice EQ";
            eqLabel.TextAlign = ContentAlignment.MiddleLeft;
            eq.AccessibleName = "Voice EQ";
            eq.ItemHeight = S(26);
            eq.Items.AddRange(VoiceChain.EqNames);
            eq.SelectedIndexChanged += delegate { settings.Eq = eq.SelectedIndex; ApplyVoice(); };
            listen.Click += delegate { ToggleMonitor(); };
            record.Click += delegate { RecordClicked(); };
            stats.ValueFont = Pixels("Segoe UI Semibold", 17);
            stats.Font = Pixels("Segoe UI", 12);

            usbToggle.CheckedChanged += delegate { settings.Usb = usb.Enabled = usbToggle.Checked; settings.Save(); UpdateStatus(); };
            usbText.ForeColor = Theme.Dim;
            usbText.LinkColor = Theme.Live;
            usbText.ActiveLinkColor = Theme.Text;
            usbText.Links.Clear();
            usbText.LinkClicked += delegate { Process.Start(AdbUrl); };

            page = new SettingsPage(settings, S, status.Font);
            page.Closed += delegate { page.Visible = false; gear.Focus(); };
            page.ForgetPhones += delegate { ForgetPhones(); };
            page.ResetVoice += delegate { ResetVoice(); };
            page.MuteKey.Changed += delegate { settings.MuteKey = (int)page.MuteKey.Value; settings.Save(); RegisterMuteKey(); };
            gear.Click += delegate { page.Open(); };

            sharer = new SoundSharer(settings.Copies, receiver.SendSound);
            soundPage = new SoundPage(settings, sharer, S, status.Font, Pixels("Segoe UI Semibold", 14), Pixels("Segoe UI", 12));
            receiver.PhoneSpeaker = phoneSpeaker = soundPage.PhoneOn;
            soundPage.Changed += delegate
            {
                if (soundPage.PhoneOn != phoneSpeaker) receiver.PhoneSpeaker = phoneSpeaker = soundPage.PhoneOn;
                ApplySound();
            };
            micTab.Font = speakerTab.Font = Pixels("Segoe UI Semibold", 16);
            micTab.Checked = true;
            speakerTab.CheckedChanged += delegate
            {
                if (speakerTab.Checked) ApplySound(); // shows what is plugged in right now
                soundPage.Visible = speakerTab.Checked;
                micPage.Visible = !speakerTab.Checked;
            };

            Controls.AddRange(new Control[] { page, micTab, speakerTab, gear, micPage, soundPage });
            micPage.Controls.AddRange(new Control[] { ring, status, detail, pairPanel, inputLabel, inputs, hint, getCable, gainLabel, gain, gateLabel, gate,
                eqLabel, eq, denoise, lowCut, evenOut, softenS, usbToggle, usbText, listen, record, stats, wave });

            gain.Value = settings.GainDb;
            gate.Value = settings.GateDb;
            lowCut.Checked = settings.LowCut;
            evenOut.Checked = settings.EvenOut;
            softenS.Checked = settings.SoftenS;
            denoise.Checked = settings.Denoise;
            eq.SelectedIndex = settings.Eq;
            usbToggle.Checked = settings.Usb;
            ApplyVoice();

            trayIcon = TrayIcon(false);
            trayMuted = TrayIcon(true);
            tray.Icon = trayIcon;
            tray.Text = "OpenMic";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Restore(); };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Items.Add("Open", null, delegate { Restore(); });
            menu.Items.Add("Exit", null, delegate { exiting = true; Close(); });
            foreach (ToolStripItem item in menu.Items) item.ForeColor = Theme.Text;
            menu.BackColor = Theme.Surface;
            menu.Renderer = new DarkMenu();
            tray.ContextMenuStrip = menu;

            RefreshDevices();
            UpdateStatus();
            Arrange();
            fast.Interval = 33;
            fast.Tick += delegate { if (showRequest.WaitOne(0)) Restore(); UpdateStatus(); };
            fast.Start();
            slow.Interval = 3000;
            slow.Tick += delegate { if (!inputs.DroppedDown) RefreshDevices(); settings.Save(); };
            slow.Start();
        }

        // ---- Layout ------------------------------------------------------

        int S(float units) { return (int)Math.Round(units * scale); }
        Font Pixels(string family, float units) { return new Font(family, units * scale, GraphicsUnit.Pixel); }

        static int TextHeight(Label l, int width)
        {
            return TextRenderer.MeasureText(l.Text, l.Font, new Size(width, 0), TextFormatFlags.WordBreak).Height + 2;
        }

        /// <summary>Ring and status on the left, controls on the right, connection figures along the bottom.</summary>
        void Arrange()
        {
            int top = S(58), margin = S(28), leftWidth = S(290), left = margin, right = left + leftWidth + S(36), width = S(500), h;

            // Right column. Everything but the tabs is placed relative to the page below them.
            int y = S(16);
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
            inputLabel.SetBounds(right, y, width, S(22));
            y += S(26);
            inputs.SetBounds(right, y, width, inputs.Height);
            y += inputs.Height + S(12);
            hint.Visible = hint.Text != "";
            if (hint.Text != "")
            {
                h = TextHeight(hint, width);
                hint.SetBounds(right, y, width, h);
                y += h + S(10);
            }
            if (showCable)
            {
                getCable.SetBounds(right, y, S(180), S(34));
                y += S(46);
            }
            y += S(10);

            gainLabel.SetBounds(right, y, width, S(22));
            y += S(22);
            gain.SetBounds(right, y, width, S(30));
            y += S(38);
            gateLabel.SetBounds(right, y, width, S(22));
            y += S(22);
            gate.SetBounds(right, y, width, S(30));
            y += S(40);
            eqLabel.SetBounds(right, y, S(120), eq.Height);
            eq.SetBounds(right + width - S(180), y, S(180), eq.Height);
            y += eq.Height + S(14);
            int half = (width - S(24)) / 2;
            denoise.SetBounds(right, y, half, S(30));
            lowCut.SetBounds(right + width - half, y, half, S(30));
            y += S(36);
            evenOut.SetBounds(right, y, half, S(30));
            softenS.SetBounds(right + width - half, y, half, S(30));
            y += S(36);
            usbToggle.SetBounds(right, y, half, S(30));
            y += S(34);
            h = TextHeight(usbText, width);
            usbText.SetBounds(right, y, width, h);
            y += h;
            int columns = y;

            // Left column, centred beside the right one
            int ringSize = S(270), statusHeight = TextHeight(status, leftWidth), detailHeight = Math.Max(detail.Font.Height + 2, TextHeight(detail, leftWidth)); // keeps its place while empty
            y = S(16) + Math.Max(0, (columns - S(16) - ringSize - S(8) - statusHeight - S(4) - detailHeight - S(18 + 36)) / 2);
            ring.SetBounds(left + (leftWidth - ringSize) / 2, y, ringSize, ringSize);
            y += ringSize + S(8);
            status.SetBounds(left, y, leftWidth, statusHeight);
            y += statusHeight + S(4);
            detail.SetBounds(left, y, leftWidth, detailHeight);
            y += detailHeight + S(18);
            int button = (leftWidth - S(10)) / 2;
            listen.SetBounds(left, y, button, S(36));
            record.SetBounds(left + leftWidth - button, y, button, S(36));

            y = Math.Max(columns, y + S(36)) + S(24);
            stats.SetBounds(left, y, right + width - left, S(70));
            wave.Bounds = stats.Bounds;
            stats.Visible = settings.InputId == "";
            wave.Visible = settings.InputId != "";
            int height = y + S(70 + 24);

            Size wanted = new Size(right + width + margin, top + height);
            if (ClientSize != wanted) ClientSize = wanted;
            page.SetBounds(0, 0, wanted.Width, wanted.Height);
            micTab.SetBounds(margin, S(14), S(96), S(40));
            speakerTab.SetBounds(margin + S(104), S(14), S(124), S(40));
            gear.SetBounds(wanted.Width - S(20 + 36), S(16), S(36), S(36));
            micPage.SetBounds(0, top, wanted.Width, height);
            soundPage.SetBounds(0, top, wanted.Width, height);
            soundPage.Align(ring.Bounds, status.Bounds);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterMuteKey();
            int on = 1, caption = ColorTranslator.ToWin32(Theme.Back);
            DwmSetWindowAttribute(Handle, 20, ref on, 4);      // dark title bar
            DwmSetWindowAttribute(Handle, 35, ref caption, 4); // same colour as the window (Windows 11)
            SetWindowTheme(inputs.Handle, "DarkMode_CFD", null);
            SetWindowTheme(eq.Handle, "DarkMode_CFD", null);
        }

        // ---- Audio -------------------------------------------------------

        /// <summary>Runs on the audio thread.</summary>
        void FillAudio(float[] buffer, int count)
        {
            LocalMic local = mic;
            if (local != null) local.Read(buffer, count);
            else receiver.Jitter.Read(buffer, count);
            if (connected) noise.Process(buffer, count);
            voice.Process(buffer, count);
            float max = 0f;
            for (int i = 0; i < count; i++)
            {
                if (receiver.Muted) buffer[i] = 0f;
                max = Math.Max(max, Math.Abs(buffer[i]));
            }
            if (max > peak) peak = max;
            if (monitorTap) CopyToMonitor(buffer, count);
            if (recording)
            {
                int n = Math.Min(count, take.Length - takeLength);
                Array.Copy(buffer, 0, take, takeLength, n);
                takeLength += n;
            }
        }

        void CopyToMonitor(float[] buffer, int count)
        {
            for (int i = 0; i < count; i++)
            {
                short v = (short)(buffer[i] * 32767f); // the limiter keeps this in range
                monitorFrame[monitorFill++] = (byte)v;
                monitorFrame[monitorFill++] = (byte)(v >> 8);
                if (monitorFill < monitorFrame.Length) continue;
                monitorFill = 0;
                monitorAudio.Put(monitorSequence++, monitorFrame, 0);
            }
        }

        /// <summary>The normal Windows output, or null after telling the user why it cannot be used.</summary>
        AudioDevice Speakers(string title)
        {
            AudioDevice speakers = Wasapi.MainOutput();
            string problem = null;
            if (speakers == null) problem = "Windows has no speakers or headphones to play on.";
            else if (speakers.IsCable)
                problem = "Windows is using VB-CABLE as its speakers. Choose your headphones as the Windows output first.";
            if (problem == null) return speakers;
            MessageBox.Show(this, problem, title);
            return null;
        }

        /// <summary>One button: record, then play back, then stop.</summary>
        void RecordClicked()
        {
            if (player != null) { StopTest(); return; }
            if (!recording)
            {
                StopMonitor();
                takeLength = 0;
                recording = true;
                UpdateRecordButton();
                return;
            }
            PlayTest();
        }

        void PlayTest()
        {
            recording = false;
            AudioDevice speakers = Speakers("Record A Test");
            takeAt = 0;
            if (speakers != null && takeLength > 0) player = new AudioOutput(speakers.Id, FillPlayback);
            UpdateRecordButton();
        }

        void FillPlayback(float[] buffer, int count)
        {
            for (int i = 0; i < count; i++) buffer[i] = takeAt + i < takeLength ? take[takeAt + i] : 0f;
            takeAt += count;
        }

        void StopTest()
        {
            recording = false;
            if (player != null) { player.Dispose(); player = null; }
            UpdateRecordButton();
        }

        void UpdateRecordButton()
        {
            // Half a second extra, so that the end is not cut off on Bluetooth headphones.
            if (player != null && takeAt > takeLength + 24000) { player.Dispose(); player = null; }
            if (recording && takeLength >= take.Length) { PlayTest(); return; }
            string text = player != null ? "Stop Playing" : recording ? "Play Back (" + takeLength / 48000 + " s)" : "Record A Test";
            if (record.Text != text) record.Text = text;
            bool can = player != null || recording || (connected && output != null);
            if (record.Enabled != can) { record.Enabled = can; record.Invalidate(); }
        }

        void ToggleMonitor()
        {
            if (monitor != null) { StopMonitor(); return; }
            StopTest();
            AudioDevice speakers = Speakers("Hear Yourself");
            if (speakers == null) return;

            if (output == null) monitor = new AudioOutput(speakers.Id, FillAudio); // nothing else is pulling audio
            else
            {
                monitorAudio.Reset();
                monitorTap = true;
                monitor = new AudioOutput(speakers.Id, monitorAudio.Read);
            }
            listen.Text = "Stop Listening";
            ApplySound();
        }

        void StopMonitor()
        {
            if (monitor == null) return;
            monitorTap = false;
            monitor.Dispose();
            monitor = null;
            listen.Text = "Hear Yourself";
            ApplySound();
        }

        void ApplyVoice()
        {
            voice.GainDb = gain.Value;
            voice.GateDb = gate.Value;
            voice.LowCut = lowCut.Checked;
            voice.EvenOut = evenOut.Checked;
            voice.SoftenS = softenS.Checked;
            voice.Eq = Math.Max(0, eq.SelectedIndex);
            gainLabel.Text = "Gain: " + (gain.Value > 0 ? "+" : "") + gain.Value + " dB";
            gateLabel.Text = gate.Value == VoiceChain.GateOff ? "Noise Gate: Off"
                : "Noise Gate: " + gate.Value + " dB";
        }

        void OpenOutput()
        {
            StopTest();
            StopMonitor(); // it depends on which output is pulling the audio
            if (output != null) { output.Dispose(); output = null; }
            if (!string.IsNullOrEmpty(cableId)) output = new AudioOutput(cableId, FillAudio);
        }

        // ---- Devices -----------------------------------------------------

        void RefreshDevices()
        {
            List<AudioDevice> list;
            List<AudioDevice> mics;
            try { list = Wasapi.List(Wasapi.Render); mics = Wasapi.List(Wasapi.Capture); }
            catch (COMException) { return; } // Windows audio service restarting
            real = list.FindAll(delegate(AudioDevice d) { return d.Real; });
            GuardOutput(list);
            ShowInputs(mics.FindAll(delegate(AudioDevice d) { return d.IsMic; }));
            list = list.FindAll(delegate(AudioDevice d) { return d.IsCable; });
            ApplySound();

            AudioDevice now = list.Find(delegate(AudioDevice d) { return d.Id == settings.DeviceId; }) // chosen in an older version
                ?? list.Find(delegate(AudioDevice d) { return d.Name.StartsWith("CABLE Input"); }) ?? (list.Count > 0 ? list[0] : null);
            string id = now == null ? "" : now.Id;
            if (id == cableId) return;
            cableId = id;
            if (now != null) CableName.Apply(now);
            OpenOutput();
            showCable = now == null;
            hint.Text = showCable ? "No virtual microphone installed" : "";
            hint.ForeColor = Theme.Warn;
            getCable.Visible = showCable;
            Arrange();
        }

        /// <summary>The phone first, then the microphones. A chosen one stays in the list while it is unplugged.</summary>
        void ShowInputs(List<AudioDevice> mics)
        {
            if (settings.InputId != "" && !mics.Exists(delegate(AudioDevice d) { return d.Id == settings.InputId; }))
            {
                AudioDevice gone = new AudioDevice();
                gone.Id = settings.InputId;
                gone.Name = settings.InputName;
                mics.Add(gone);
            }
            string signature = "";
            foreach (AudioDevice d in mics) signature += d.Id + d.Name + d.Bus + "|";
            if (signature == inputSignature) return;
            inputSignature = signature;

            updatingInputs = true;
            inputs.Items.Clear();
            inputs.Items.Add("Phone");
            inputs.SelectedIndex = 0;
            foreach (AudioDevice d in mics)
            {
                int i = inputs.Items.Add(d);
                if (d.Id == settings.InputId) inputs.SelectedIndex = i;
            }
            updatingInputs = false;
            if ((mic != null) != (settings.InputId != "")) OpenInput(); // at the start
        }

        void InputChosen()
        {
            AudioDevice d = inputs.SelectedItem as AudioDevice; // null for the phone
            string id = d == null ? "" : d.Id;
            if (id == settings.InputId) return;
            settings.InputId = id;
            settings.InputName = d == null ? "" : d.Name;
            settings.Save();
            OpenInput();
            RefreshDevices(); // drops one that is no longer there
            UpdateStatus();
        }

        void OpenInput()
        {
            StopTest();
            StopMonitor();
            LocalMic old = mic;
            mic = settings.InputId == "" ? null : new LocalMic(settings.InputId);
            if (old != null) old.Dispose();
            Arrange();
        }

        void GuardOutput(List<AudioDevice> all)
        {
            string id = windowsOutput = Wasapi.DefaultId();
            AudioDevice next = OutputGuard.Decide(all.Find(delegate(AudioDevice d) { return d.Id == id; }), real, ref settings.MainOutput, ref settings.StandIn);
            if (next != null && WindowsOutput.Choose(next.Id)) windowsOutput = next.Id;
        }

        void RegisterMuteKey()
        {
            bool free = Hotkey.Register(Handle, page.MuteKey.Waiting ? Keys.None : page.MuteKey.Value);
            page.MuteKey.Taken = !free;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Hotkey.Message) ring.Checked = !ring.Checked;
            base.WndProc(ref m);
        }

        void ApplySound()
        {
            // While hearing yourself, the phone would play your voice into its own microphone, and howl.
            sharer.Apply(real, phoneCanPlay && monitor == null);
            PhoneInfo info = receiver.Phone ?? new PhoneInfo();
            soundPage.Show(real, receiver.ConnectedPhone, phoneCanPlay, receiver.OverUsb ? Link.Usb : info.SignalDbm != null ? Link.WiFi : Link.Unknown, info.BatteryPercent);
        }

        // ---- Status ------------------------------------------------------

        void UpdateStatus()
        {
            string phone = receiver.ConnectedPhone, pending = receiver.PendingPhone;
            string error = output == null ? null : output.Error;

            string oldText = status.Text + detail.Text + pairText.Text + usbText.Text;
            bool oldPair = showPair;
            LocalMic local = mic;
            bool sound = connected = local != null ? local.Live : phone != null;
            bool canPlay = phone != null && receiver.Phone.CanPlay;
            bool speakerNow = receiver.PhoneSpeaker, switched = speakerNow != phoneSpeaker;
            if (switched) soundPage.PhoneOn = phoneSpeaker = speakerNow; // changed on the phone
            if (canPlay != phoneCanPlay || switched) { phoneCanPlay = canPlay; ApplySound(); }
            if (!sound && recording) StopTest();
            UpdateRecordButton();
            UpdateNoise();
            if (local != null) Set(status, !local.Live ? "Microphone unavailable" : receiver.Muted ? "Muted" : "Live");
            else Set(status, phone == null ? "Waiting for phone" : receiver.Phone.SpeakerOnly ? "Phone is a speaker" : receiver.Muted ? "Muted" : "Live from " + phone);
            if (error != null) Set(detail, "Output error: " + error);
            else if (local != null) Set(detail, settings.InputName);
            else if (phone != null) Set(detail, "");
            else Set(detail, LocalAddresses());
            Set(tray, receiver.Muted ? "OpenMic: muted" : sound ? "OpenMic: connected" : "OpenMic: waiting");
            Icon icon = receiver.Muted ? trayMuted : trayIcon;
            if (tray.Icon != icon) tray.Icon = icon;
            if (receiver.NewKey) { receiver.NewKey = false; SavePhones(); }
            if (++ticks % 10 == 0 && Wasapi.DefaultId() != windowsOutput) RefreshDevices(); // a third of a second, not three

            if (pending != null)
            {
                Set(pairText, "\"" + pending + "\" wants to connect");
                if (!showPair) { pairPanel.Visible = showPair = true; page.Visible = false; micTab.Checked = true; Restore(); }
            }
            else if (showPair) pairPanel.Visible = showPair = false;

            UpdateUsb();
            float input = voice.InputPeak;
            voice.InputPeak = 0f;
            inputLevel = Math.Max(VoiceChain.Decibels(input), inputLevel - 1.5f);
            UpdateStats(phone != null);
            gate.Level = sound ? (float?)Math.Max(VoiceChain.GateOff, inputLevel) : VoiceChain.GateOff;
            bool canListen = sound || monitor != null;
            if (listen.Enabled != canListen) { listen.Enabled = canListen; listen.Invalidate(); }

            if (ring.Checked != receiver.Muted) ring.Checked = receiver.Muted; // changed on the phone
            ring.Push(peak, sound);
            wave.Push(sound ? peak : 0f);
            if (speakerTab.Checked && Visible && !page.Visible) soundPage.Animate();
            peak = 0f;
            if (oldPair != showPair || oldText != status.Text + detail.Text + pairText.Text + usbText.Text) Arrange();
        }

        float inputLevel = -100f;

        void UpdateNoise()
        {
            NoiseRemover.State s = noise.Current;
            string text = s == NoiseRemover.State.Loading ? "Loading Noise Removal" : "Remove Background Noise";
            if (denoise.Text != text) { denoise.Text = text; denoise.Invalidate(); }
            if (s != NoiseRemover.State.Failed) return;
            denoise.Checked = false;
            MessageBox.Show(this, "Noise removal could not start.\n\n" + noise.Error, "OpenMic");
        }

        void UpdateUsb()
        {
            string text, link = null;
            switch (usb.Current)
            {
                case UsbLink.State.NoAdb: link = "Download"; text = "adb not found. " + link; break;
                case UsbLink.State.NoPhone: text = "No phone with USB debugging found"; break;
                case UsbLink.State.Unauthorized: text = "Accept the USB debugging prompt on your phone"; break;
                case UsbLink.State.Failed: text = "adb is not responding"; break;
                case UsbLink.State.Ready: text = receiver.OverUsb ? "Connected" : "Ready"; break;
                default: text = usbToggle.Checked ? "Searching" : ""; break;
            }
            if (usbText.Text == text) return;
            usbText.Text = text;
            usbText.Links.Clear();
            if (link != null) usbText.Links.Add(text.Length - link.Length, link.Length);
        }

        // Loss is shown for the last ten seconds: one sample a second, oldest first.
        readonly Queue<long[]> history = new Queue<long[]>();
        int statsAt;

        void UpdateStats(bool connected)
        {
            if (!connected)
            {
                history.Clear();
                for (int i = 0; i < 6; i++) stats.Set(i, null, false);
                return;
            }
            if (history.Count > 0 && unchecked(Environment.TickCount - statsAt) < 1000) return;
            statsAt = Environment.TickCount;

            long[] now = new long[] { receiver.Packets, receiver.Jitter.Lost };
            if (history.Count > 0 && now[0] < history.Peek()[0]) history.Clear(); // new session
            history.Enqueue(now);
            if (history.Count > 11) history.Dequeue();
            long lost = now[1] - history.Peek()[1], total = now[0] - history.Peek()[0] + lost;
            double percent = total > 0 ? 100.0 * lost / total : 0;

            PhoneInfo info = receiver.Phone;
            bool overUsb = receiver.OverUsb;
            int depth = receiver.Jitter.DepthMs;
            stats.Set(0, overUsb ? "USB" : info.SignalDbm != null ? "Wi-Fi" : "Network", false);
            stats.Set(1, info.PingMs == null ? null : info.PingMs.Value.ToString(info.PingMs.Value < 10 ? "0.0" : "0") + " ms", info.PingMs > 50);
            stats.Set(2, (depth + 2) / 5 * 5 + " ms", depth > 100);
            stats.Set(3, percent.ToString("0.0") + "%", percent >= 1);
            stats.Set(4, overUsb || info.SignalDbm == null ? null : SignalName(info.SignalDbm.Value), info.SignalDbm < -72);
            stats.Set(5, info.BatteryPercent == null ? null : info.BatteryPercent + "%", info.BatteryPercent <= 15);
        }

        static string SignalName(int dbm)
        {
            return dbm >= -55 ? "Excellent" : dbm >= -65 ? "Good" : dbm >= -72 ? "Fair" : "Weak";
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
            SavePhones();
            pairPanel.Visible = showPair = false;
            Arrange();
        }

        void SavePhones()
        {
            settings.Phones = receiver.TrustedCopy();
            settings.PhoneKeys = receiver.KeysCopy();
            settings.Save();
        }

        void ForgetPhones()
        {
            if (MessageBox.Show(this, "Forget all paired phones? Each one will have to be allowed again.", "OpenMic",
                MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            receiver.ForgetAll();
            SavePhones();
        }

        void ResetVoice()
        {
            if (MessageBox.Show(this, "Set gain, noise gate, EQ and the voice switches back to normal?", "OpenMic",
                MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Settings normal = new Settings();
            gain.Value = normal.GainDb;
            gate.Value = normal.GateDb;
            eq.SelectedIndex = normal.Eq;
            lowCut.Checked = normal.LowCut;
            evenOut.Checked = normal.EvenOut;
            softenS.Checked = normal.SoftenS;
            denoise.Checked = normal.Denoise;
            settings.Save();
        }

        // ---- Window ------------------------------------------------------

        /// <summary>Keeps the window from appearing when Windows starts OpenMic into the tray.</summary>
        protected override void SetVisibleCore(bool value)
        {
            if (startHidden)
            {
                startHidden = false;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (settings.CloseToTray && !exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnFormClosing(e);
        }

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
            StopTest();
            StopMonitor();
            soundPage.Unmute();
            sharer.Dispose();
            if (output != null) output.Dispose();
            if (mic != null) mic.Dispose();
            settings.Save();
            base.OnFormClosed(e);
        }

        static Icon TrayIcon(bool muted)
        {
            int size = SystemInformation.SmallIconSize.Width;
            using (Bitmap b = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(b)) Theme.Logo(g, size, muted);
                return Icon.FromHandle(b.GetHicon()); // both are kept for as long as the program runs
            }
        }

        static Icon LoadIcon(Size size)
        {
            using (System.IO.Stream ico = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
                return size.IsEmpty ? new Icon(ico) : new Icon(ico, size);
        }
    }
}
