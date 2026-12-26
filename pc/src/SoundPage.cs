using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>One place the PC's sound is played. Volume and delay only show while it is switched on.</summary>
    sealed class DeviceCard : Panel
    {
        const int Bars = 14;
        readonly Func<float, int> scale;
        readonly string symbol;
        readonly Toggle on = new Toggle("");
        readonly Slider volume = new Slider(0, 100, 100), delay = new Slider(0, CopyChoice.MaxDelay, 0);
        readonly Font small;
        readonly float[] history = new float[Bars];
        string title = "", note = "";
        bool problem, syncing;
        Link link;
        int? battery;

        /// <summary>The Windows output, which has no delay.</summary>
        public readonly bool Main;
        public readonly string Id;
        public readonly CopyChoice Choice;
        public event EventHandler Changed, Resized, Chosen, Dropped;

        public DeviceCard(string id, bool main, string symbol, Link link, CopyChoice choice, Func<float, int> scale, Font font, Font small)
        {
            Id = id;
            Main = main;
            Choice = choice;
            this.symbol = symbol;
            this.link = link;
            this.scale = scale;
            this.small = small;
            Font = font;
            BackColor = Theme.Surface;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            on.Checked = choice.On;
            volume.Value = choice.Volume;
            delay.Value = choice.DelayMs;
            volume.Visible = choice.On;
            delay.Visible = choice.On && !main;
            on.CheckedChanged += delegate
            {
                choice.On = volume.Visible = on.Checked;
                delay.Visible = choice.On && !Main;
                Invalidate();
                if (!syncing) Changed(this, EventArgs.Empty);
                Resized(this, EventArgs.Empty);
            };
            volume.ValueChanged += delegate { choice.Volume = volume.Value; Invalidate(); if (!syncing) Changed(this, EventArgs.Empty); };
            delay.ValueChanged += delegate { choice.DelayMs = delay.Value; Invalidate(); Changed(this, EventArgs.Empty); };
            Controls.AddRange(new Control[] { on, volume, delay });
            bool canBeMain = !main && id != SoundSharer.Phone; // the phone is not a Windows output
            if (!canBeMain && link != Link.Bluetooth) return;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenu();
            menu.ShowImageMargin = false;
            menu.Font = font;
            if (canBeMain) menu.Items.Add("Make Main Device", null, delegate { Chosen(this, EventArgs.Empty); }).ForeColor = Theme.Text;
            if (link == Link.Bluetooth) menu.Items.Add("Disconnect", null, delegate { Dropped(this, EventArgs.Empty); }).ForeColor = Theme.Text;
            ContextMenuStrip = menu;
            Disposed += delegate { menu.Dispose(); };
            if (canBeMain) MouseDoubleClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Chosen(this, EventArgs.Empty); };
        }

        int S(float units) { return scale(units); }
        public int WantedHeight { get { return S(Choice.On ? 106 : 62); } }

        public void Describe(string title, string note, bool problem, Link link, int? battery)
        {
            if (this.title == title && this.note == note && this.problem == problem && this.link == link && this.battery == battery) return;
            this.link = link;
            this.battery = battery;
            this.title = title;
            this.note = note;
            this.problem = problem;
            on.AccessibleName = title;
            on.AccessibleDescription = (link == Link.Unknown ? "" : link + ". ") + (battery == null ? "" : "Battery " + battery + "%");
            volume.AccessibleName = title + ", volume";
            delay.AccessibleName = title + ", delay";
            Invalidate();
        }

        /// <summary>False while there is nothing to switch.</summary>
        public bool Usable { set { if (on.Enabled != value) on.Enabled = value; } }

        /// <summary>Shows a change made elsewhere, such as with the volume keys.</summary>
        public void Sync(bool isOn, int percent)
        {
            syncing = true;
            on.Checked = isOn;
            if (!volume.Capture) volume.Value = percent; // not while it is being dragged
            syncing = false;
        }

        Rectangle Meter { get { return new Rectangle(Width - S(16 + 44 + 16 + 78), S(17), S(78), S(28)); } }

        /// <param name="level">0 to 1.</param>
        public void Push(float level)
        {
            bool changed = false;
            for (int i = 0; i < Bars; i++)
            {
                float next = i < Bars - 1 ? history[i + 1] : Math.Max(level, history[i] * 0.6f);
                if (next < 0.01f) next = 0;
                if (next != history[i]) { history[i] = next; changed = true; }
            }
            if (changed) Invalidate(Meter);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            on.SetBounds(Width - S(16 + 44), S(16), S(44), S(30));
            volume.SetBounds(S(66), S(64), S(Main ? 344 : 124), S(30));
            delay.SetBounds(S(286), S(64), S(124), S(30));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), S(10)))
            using (Brush b = new SolidBrush(BackColor)) g.FillPath(b, p);
            if (Main)
                using (GraphicsPath p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), S(10)))
                using (Pen pen = new Pen(Theme.Live, S(2))) g.DrawPath(pen, p);

            int circle = S(36);
            using (Brush b = new SolidBrush(Choice.On ? Theme.Live : Theme.Raised)) g.FillEllipse(b, S(14), S(13), circle, circle);
            using (Font f = new Font("Segoe MDL2 Assets", S(17), GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, symbol, f, new Rectangle(S(14), S(13) + 1, circle, circle), Choice.On ? Theme.OnLive : Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Rectangle meter = Meter;
            const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
            int width = (Choice.On ? meter.X : Width - S(16 + 44)) - S(64 + 12);
            TextRenderer.DrawText(g, title, Font, new Rectangle(S(64), S(10), width, S(22)), Theme.Text, line);
            int x = S(64), end = x + width, icon = S(13), charge = S(18);
            if (link != Link.Unknown)
            {
                Symbols.Draw(g, link, x, S(34), icon, Theme.Dim);
                x += icon + S(6);
            }
            const TextFormatFlags measure = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding; // with an ellipsis it measures too little
            string percent = battery + "%";
            int room = battery == null ? 0 : S(12) + charge + S(4) + TextRenderer.MeasureText(g, percent, small, Size.Empty, measure).Width;
            int used = Math.Min(end - x - room, TextRenderer.MeasureText(g, note, small, Size.Empty, measure).Width);
            TextRenderer.DrawText(g, note, small, new Rectangle(x, S(31), used, S(18)), problem ? Theme.Warn : Theme.Dim, line);
            if (battery != null)
            {
                Color color = battery <= 15 ? Theme.Warn : Theme.Dim;
                x += used + S(12);
                Symbols.Battery(g, battery.Value, x, S(31), charge, color);
                TextRenderer.DrawText(g, percent, small, new Rectangle(x + charge + S(4), S(31), end - x, S(18)), color, line);
            }
            if (!Choice.On) return;

            float step = meter.Width / (float)Bars, thick = step * 0.5f, middle = meter.Y + meter.Height / 2f;
            for (int i = 0; i < Bars; i++)
            {
                float half = Math.Max(0.1f, (meter.Height - thick) / 2f * history[i]);
                using (Pen p = new Pen(Theme.Mix(Theme.Quiet, Theme.Live, Math.Min(1f, history[i] * 1.6f)), thick))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    float bar = meter.X + step * (i + 0.5f);
                    g.DrawLine(p, bar, middle - half, bar, middle + half);
                }
            }
            Text2(g, "Volume", S(16), S(52), Theme.Dim);
            Text2(g, volume.Value + "%", S(Main ? 414 : 194), S(40), Theme.Text);
            if (Main) return;
            Text2(g, "Delay", S(246), S(42), Theme.Dim);
            Text2(g, delay.Value + " ms", S(414), S(60), Theme.Text);
        }

        void Text2(Graphics g, string text, int x, int width, Color color)
        {
            TextRenderer.DrawText(g, text, small, new Rectangle(x, S(64), width, S(30)), color, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>The Speaker tab: what the PC is playing on the left, where it plays on the right.</summary>
    sealed class SoundPage : Panel
    {
        readonly Settings settings;
        readonly SoundSharer sharer;
        readonly Func<float, int> scale;
        readonly LevelRing ring = new LevelRing();
        readonly OutputMeter meter = new OutputMeter();
        readonly WindowsVolume windows = new WindowsVolume();
        readonly Label status = new Label(), heading = new Label(), warning = new Label();
        readonly Panel list = new Panel();
        readonly List<DeviceCard> cards = new List<DeviceCard>();
        readonly Font cardFont, smallFont;
        string signature, mainId;
        bool mainUsable, phoneReady;
        bool mutedMain; // muted by the ring, so it has to be undone
        int ticks;

        public event EventHandler Changed;

        public SoundPage(Settings settings, SoundSharer sharer, Func<float, int> scale, Font statusFont, Font cardFont, Font smallFont)
        {
            this.settings = settings;
            this.sharer = sharer;
            this.scale = scale;
            this.cardFont = cardFont;
            this.smallFont = smallFont;
            BackColor = Theme.Back;
            Visible = false;
            ring.Speaker = true;
            ring.AccessibleName = "Mute everything";
            ring.CheckedChanged += delegate { MuteAll(ring.Checked); };
            status.Font = statusFont;
            status.TextAlign = ContentAlignment.TopCenter;
            heading.ForeColor = Theme.Dim;
            heading.Text = "Play On";
            warning.ForeColor = Theme.Warn;
            warning.Text = "Choose headphones or speakers as the Windows output first";
            warning.Visible = false;
            list.AutoScroll = true;
            list.HandleCreated += delegate { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };
            Controls.AddRange(new Control[] { ring, status, heading, warning, list });
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

        /// <summary>Puts the ring exactly where the Mic tab has it, so that it stays put when changing tabs.</summary>
        public void Align(Rectangle ringPlace, Rectangle statusPlace)
        {
            ring.Bounds = ringPlace;
            status.Bounds = statusPlace;
        }

        /// <summary>Lists what is plugged in now. The phone always comes first.</summary>
        public void Show(List<AudioDevice> present, string phone, bool phoneCanPlay, Link phoneLink, int? phoneBattery)
        {
            AudioDevice main = Wasapi.MainOutput();
            string id = main == null ? null : main.Id;
            if (id != mainId) Unmute(); // while the previous output is still open
            mainId = id;
            mainUsable = main != null && !main.IsCable;
            // The cable's volume is the volume of the microphone, so that one is left alone.
            windows.Open(mainUsable ? id : null);
            phoneReady = phoneCanPlay;

            List<AudioDevice> wanted = present.FindAll(delegate(AudioDevice d) { return d.Id != mainId; });
            string next = (mainUsable ? mainId : "") + "/";
            foreach (AudioDevice d in wanted) next += d.Id + "|";
            if (next != signature) { signature = next; Rebuild(mainUsable ? main : null, wanted); }

            int at = 0;
            if (mainUsable) cards[at++].Describe(Before(main.Name), "Main Device", false, Connections.Of(main), Battery(main));
            Sync();
            cards[at].Usable = phone != null; // the phone's own choice counts when it connects
            cards[at++].Describe(phone ?? "Phone", phone == null ? "Not connected" : phoneCanPlay ? "Phone" : "Update the phone app", phone != null && !phoneCanPlay,
                phone == null ? Link.Unknown : phoneLink, phone == null ? null : phoneBattery);
            for (int i = 0; i < wanted.Count; i++)
            {
                // "LG ULTRAGEAR (NVIDIA High Definition Audio)": the name, then what it is connected to.
                string name = Before(wanted[i].Name), note = wanted[i].Name.Substring(name.Length).Trim(' ', '(', ')');
                bool failed = sharer.Error(wanted[i].Id) != null;
                cards[at + i].Describe(name, failed ? "Not available" : note, failed, Connections.Of(wanted[i]), Battery(wanted[i]));
            }
            bool warn = main != null && main.IsCable;
            if (warn != warned) { warned = warn; warning.Visible = warn; PerformLayout(); }
            UpdateStatus();
        }

        readonly Dictionary<string, KeyValuePair<DateTime, int?>> batteries = new Dictionary<string, KeyValuePair<DateTime, int?>>();

        /// <summary>Asks again every half a minute, which is more often than headphones report it.</summary>
        int? Battery(AudioDevice d)
        {
            if (Connections.Of(d) != Link.Bluetooth) return null;
            KeyValuePair<DateTime, int?> known;
            if (!batteries.TryGetValue(d.Id, out known) || DateTime.UtcNow - known.Key > TimeSpan.FromSeconds(30))
                batteries[d.Id] = known = new KeyValuePair<DateTime, int?>(DateTime.UtcNow, Connections.Battery(d.Id));
            return known.Value;
        }

        void Drop(string id)
        {
            batteries.Remove(id);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                if (!Connections.Disconnect(id)) System.Diagnostics.Process.Start("ms-settings:bluetooth"); // let the user do it there
            });
        }

        /// <summary>Whether the phone plays along.</summary>
        public bool PhoneOn
        {
            get { CopyChoice c; return settings.Copies.TryGetValue(SoundSharer.Phone, out c) && c.On; }
            set
            {
                DeviceCard card = cards.Find(delegate(DeviceCard x) { return x.Id == SoundSharer.Phone; });
                CopyChoice c;
                if (card != null) c = card.Choice;
                else if (!settings.Copies.TryGetValue(SoundSharer.Phone, out c)) c = new CopyChoice();
                settings.Copies[SoundSharer.Phone] = c;
                if (card != null) card.Sync(value, c.Volume);
                c.On = value;
            }
        }

        bool warned; // Visible is false for everything while the tab is not open

        void UpdateStatus()
        {
            int count = 0;
            foreach (DeviceCard c in cards) if (Plays(c)) count++;
            string text = ring.Checked || count == 0 && mainUsable ? "Muted" : count == 0 ? "Not playing" : count == 1 ? "Playing on 1 device" : "Playing on " + count + " devices";
            if (status.Text != text) status.Text = text;
        }

        static string Before(string name)
        {
            int split = name.IndexOf(" (");
            return split > 0 && name.EndsWith(")") ? name.Substring(0, split) : name;
        }

        void MuteAll(bool mute)
        {
            sharer.Muted = mute;
            int percent;
            bool already;
            if (mute && windows.Read(out percent, out already) && !already) { windows.SetMute(true); mutedMain = true; }
            else if (!mute && mutedMain) { windows.SetMute(false); mutedMain = false; }
            Sync();
            UpdateStatus();
        }

        /// <summary>Undoes the ring's mute, so that closing the program never leaves the PC silent.</summary>
        public void Unmute() { ring.Checked = false; }

        /// <summary>Follows volume and mute changes made in Windows.</summary>
        void Sync()
        {
            int percent;
            bool mute;
            if (cards.Count == 0 || !cards[0].Main || !windows.Read(out percent, out mute)) return;
            if (mutedMain && !mute) { mutedMain = false; Unmute(); }
            if (cards[0].Choice.On == mute || cards[0].Choice.Volume != percent)
            {
                cards[0].Sync(!mute, percent);
                UpdateStatus();
            }
        }

        bool Plays(DeviceCard c) { return c.Choice.On && mainUsable && (c.Main || (c.Id == SoundSharer.Phone ? phoneReady : sharer.Error(c.Id) == null)); }

        /// <summary>Moves the bars. Called about 30 times a second while the tab is open.</summary>
        public void Animate()
        {
            if (++ticks % 6 == 0) Sync();
            float peak = meter.Peak(mainId);
            ring.Push(peak, mainUsable);
            foreach (DeviceCard c in cards)
                c.Push(ring.Checked || !Plays(c) ? 0 : LevelRing.Loudness(peak * c.Choice.Level));
        }

        void Rebuild(AudioDevice main, List<AudioDevice> wanted)
        {
            list.SuspendLayout();
            while (list.Controls.Count > 0) list.Controls[0].Dispose();
            cards.Clear();
            if (main != null)
            {
                CopyChoice now = new CopyChoice();
                bool mute;
                if (windows.Read(out now.Volume, out mute)) now.On = !mute;
                DeviceCard c = Add(main.Id, true, Symbol(main), Connections.Of(main), now);
                c.Changed += delegate { windows.SetPercent(now.Volume); windows.SetMute(!now.On); Sync(); UpdateStatus(); };
            }
            AddCopy(SoundSharer.Phone, "\uE8EA", Link.Unknown);
            foreach (AudioDevice d in wanted) AddCopy(d.Id, Symbol(d), Connections.Of(d));
            list.ResumeLayout();
            PerformLayout();
        }

        static string Symbol(AudioDevice d)
        {
            return d.Shape == 3 || d.Shape == 5 ? "\uE7F6" : d.Shape == 9 ? "\uE7F4" : "\uE7F5"; // headphones, monitor, speakers
        }

        void AddCopy(string id, string symbol, Link link)
        {
            CopyChoice choice;
            if (!settings.Copies.TryGetValue(id, out choice)) choice = new CopyChoice();
            Add(id, false, symbol, link, choice).Changed += delegate { settings.Copies[id] = choice; Changed(this, EventArgs.Empty); };
            cards[cards.Count - 1].Chosen += delegate { BeginInvoke(new Action<string>(Choose), id); }; // the card goes away
        }

        void Choose(string id)
        {
            Unmute();
            if (WindowsOutput.Choose(id)) Changed(this, EventArgs.Empty);
            else System.Diagnostics.Process.Start("ms-settings:sound"); // let the user do it there
        }

        DeviceCard Add(string id, bool main, string symbol, Link link, CopyChoice choice)
        {
            DeviceCard c = new DeviceCard(id, main, symbol, link, choice, scale, cardFont, smallFont);
            c.Resized += delegate { PerformLayout(); };
            c.Dropped += delegate { Drop(id); };
            cards.Add(c);
            list.Controls.Add(c);
            return c;
        }

        int S(float units) { return scale(units); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (list.Parent == null) return;
            int width = S(500), right = Width - S(28) - width, y = S(16);
            heading.SetBounds(right, y, width, S(22));
            y += S(28);
            if (warned)
            {
                warning.SetBounds(right, y, width, S(22));
                y += S(30);
            }
            list.SetBounds(right, y, Width - right - S(4), Height - y - S(12));
            y = list.AutoScrollPosition.Y;
            foreach (DeviceCard c in cards)
            {
                c.SetBounds(0, y, width, c.WantedHeight);
                y += c.WantedHeight + S(10);
            }
        }
    }
}
