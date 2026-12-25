using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>One place the PC's sound can also be played. Volume and delay only show while it is switched on.</summary>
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
        bool problem;

        public readonly string Id;
        public readonly CopyChoice Choice;
        public event EventHandler Changed, Resized;

        public DeviceCard(string id, string symbol, CopyChoice choice, Func<float, int> scale, Font font, Font small)
        {
            Id = id;
            Choice = choice;
            this.symbol = symbol;
            this.scale = scale;
            this.small = small;
            Font = font;
            BackColor = Theme.Surface;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            on.Checked = choice.On;
            volume.Value = choice.Volume;
            delay.Value = choice.DelayMs;
            volume.Visible = delay.Visible = choice.On;
            on.CheckedChanged += delegate
            {
                choice.On = volume.Visible = delay.Visible = on.Checked;
                Changed(this, EventArgs.Empty);
                Resized(this, EventArgs.Empty);
            };
            volume.ValueChanged += delegate { choice.Volume = volume.Value; Invalidate(); Changed(this, EventArgs.Empty); };
            delay.ValueChanged += delegate { choice.DelayMs = delay.Value; Invalidate(); Changed(this, EventArgs.Empty); };
            Controls.AddRange(new Control[] { on, volume, delay });
        }

        int S(float units) { return scale(units); }
        public int WantedHeight { get { return S(Choice.On ? 106 : 62); } }

        public void Describe(string title, string note, bool problem)
        {
            if (this.title == title && this.note == note && this.problem == problem) return;
            this.title = title;
            this.note = note;
            this.problem = problem;
            on.AccessibleName = title;
            volume.AccessibleName = title + ", volume";
            delay.AccessibleName = title + ", delay";
            Invalidate();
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
            volume.SetBounds(S(66), S(64), S(124), S(30));
            delay.SetBounds(S(286), S(64), S(124), S(30));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), S(10)))
            using (Brush b = new SolidBrush(BackColor)) g.FillPath(b, p);

            int circle = S(36);
            using (Brush b = new SolidBrush(Choice.On ? Theme.Live : Theme.Raised)) g.FillEllipse(b, S(14), S(13), circle, circle);
            using (Font f = new Font("Segoe MDL2 Assets", S(17), GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, symbol, f, new Rectangle(S(14), S(13) + 1, circle, circle), Choice.On ? Theme.OnLive : Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Rectangle meter = Meter;
            const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
            int width = (Choice.On ? meter.X : Width - S(16 + 44)) - S(64 + 12);
            TextRenderer.DrawText(g, title, Font, new Rectangle(S(64), S(10), width, S(22)), Theme.Text, line);
            TextRenderer.DrawText(g, note, small, new Rectangle(S(64), S(31), width, S(18)), problem ? Theme.Warn : Theme.Dim, line);
            if (!Choice.On) return;

            float step = meter.Width / (float)Bars, thick = step * 0.5f, middle = meter.Y + meter.Height / 2f;
            for (int i = 0; i < Bars; i++)
            {
                float half = Math.Max(0.1f, (meter.Height - thick) / 2f * history[i]);
                using (Pen p = new Pen(Theme.Mix(Theme.Quiet, Theme.Live, Math.Min(1f, history[i] * 1.6f)), thick))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    float x = meter.X + step * (i + 0.5f);
                    g.DrawLine(p, x, middle - half, x, middle + half);
                }
            }
            Text2(g, "Volume", S(16), S(52), Theme.Dim);
            Text2(g, volume.Value + "%", S(194), S(40), Theme.Text);
            Text2(g, "Delay", S(246), S(42), Theme.Dim);
            Text2(g, delay.Value + " ms", S(414), S(60), Theme.Text);
        }

        void Text2(Graphics g, string text, int x, int width, Color color)
        {
            TextRenderer.DrawText(g, text, small, new Rectangle(x, S(64), width, S(30)), color, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>The Speaker tab: what the PC is playing on the left, where else to play it on the right.</summary>
    sealed class SoundPage : Panel
    {
        readonly Settings settings;
        readonly SoundSharer sharer;
        readonly Func<float, int> scale;
        readonly LevelRing ring = new LevelRing();
        readonly OutputMeter meter = new OutputMeter();
        readonly Label status = new Label(), detail = new Label(), heading = new Label(), warning = new Label();
        readonly Panel list = new Panel();
        readonly List<DeviceCard> cards = new List<DeviceCard>();
        readonly Font cardFont, smallFont;
        string signature, mainId;
        bool mainUsable, phoneReady;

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
            ring.AccessibleName = "Mute copies";
            ring.CheckedChanged += delegate { sharer.Muted = ring.Checked; UpdateStatus(); };
            status.Font = statusFont;
            status.TextAlign = detail.TextAlign = ContentAlignment.TopCenter;
            detail.ForeColor = heading.ForeColor = Theme.Dim;
            heading.Text = "Also play on";
            warning.ForeColor = Theme.Warn;
            warning.Text = "Choose headphones or speakers as the Windows output first";
            warning.Visible = false;
            list.AutoScroll = true;
            list.HandleCreated += delegate { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };
            Controls.AddRange(new Control[] { ring, status, detail, heading, warning, list });
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

        /// <summary>Puts the ring exactly where the Mic tab has it, so that it stays put when changing tabs.</summary>
        public void Align(Rectangle ringPlace, Rectangle statusPlace)
        {
            ring.Bounds = ringPlace;
            status.Bounds = statusPlace;
            detail.SetBounds(statusPlace.X, statusPlace.Bottom + S(4), statusPlace.Width, S(44));
        }

        /// <summary>Lists what is plugged in now. The phone always comes first.</summary>
        public void Show(List<AudioDevice> present, string phone, bool phoneCanPlay)
        {
            AudioDevice main = Wasapi.MainOutput();
            mainId = main == null ? null : main.Id;
            mainUsable = main != null && !main.IsCable;
            phoneReady = phoneCanPlay;
            string text = main == null ? "No Windows output" : main.Name;
            if (detail.Text != text) detail.Text = text;

            List<AudioDevice> wanted = present.FindAll(delegate(AudioDevice d) { return d.Id != mainId; });
            string next = "";
            foreach (AudioDevice d in wanted) next += d.Id + "|";
            if (next != signature) { signature = next; Rebuild(wanted); }

            cards[0].Describe(phone ?? "Phone", phone == null ? "Not connected" : phoneCanPlay ? "Phone" : "Update the phone app", phone != null && !phoneCanPlay);
            for (int i = 0; i < wanted.Count; i++)
            {
                // "LG ULTRAGEAR (NVIDIA High Definition Audio)": the name, then what it is connected to.
                string name = wanted[i].Name, note = "";
                int split = name.IndexOf(" (");
                if (split > 0 && name.EndsWith(")")) { note = name.Substring(split + 2, name.Length - split - 3); name = name.Substring(0, split); }
                bool failed = sharer.Error(wanted[i].Id) != null;
                cards[i + 1].Describe(name, failed ? "Not available" : note, failed);
            }
            bool warn = main != null && main.IsCable;
            if (warn != warned) { warned = warn; warning.Visible = warn; PerformLayout(); }
            UpdateStatus();
        }

        bool warned; // Visible is false for everything while the tab is not open

        void UpdateStatus()
        {
            int count = 0;
            foreach (DeviceCard c in cards) if (Plays(c)) count++;
            string text = ring.Checked ? "Copies muted" : count == 0 ? "Playing on 1 device" : "Playing on " + (count + 1) + " devices";
            if (status.Text != text) status.Text = text;
        }

        bool Plays(DeviceCard c) { return c.Choice.On && mainUsable && (c.Id == SoundSharer.Phone ? phoneReady : sharer.Error(c.Id) == null); }

        /// <summary>Moves the bars. Called about 30 times a second while the tab is open.</summary>
        public void Animate()
        {
            float peak = meter.Peak(mainId);
            ring.Push(peak, mainUsable);
            foreach (DeviceCard c in cards)
                c.Push(ring.Checked || !Plays(c) ? 0 : LevelRing.Loudness(peak * c.Choice.Level));
        }

        void Rebuild(List<AudioDevice> wanted)
        {
            list.SuspendLayout();
            while (list.Controls.Count > 0) list.Controls[0].Dispose();
            cards.Clear();
            Add(SoundSharer.Phone, "\uE8EA");
            foreach (AudioDevice d in wanted)
                Add(d.Id, d.Shape == 3 || d.Shape == 5 ? "\uE7F6" : d.Shape == 9 ? "\uE7F4" : "\uE7F5"); // headphones, monitor, speakers
            list.ResumeLayout();
            PerformLayout();
        }

        void Add(string id, string symbol)
        {
            CopyChoice choice;
            if (!settings.Copies.TryGetValue(id, out choice)) choice = new CopyChoice();
            DeviceCard c = new DeviceCard(id, symbol, choice, scale, cardFont, smallFont);
            c.Changed += delegate { settings.Copies[id] = choice; Changed(this, EventArgs.Empty); };
            c.Resized += delegate { PerformLayout(); };
            cards.Add(c);
            list.Controls.Add(c);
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
