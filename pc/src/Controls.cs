using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>Colours shared with the Android app (android/res/values/styles.xml).</summary>
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(0x00, 0x00, 0x00);
        public static readonly Color Surface = Color.FromArgb(0x13, 0x11, 0x17);
        public static readonly Color Raised = Color.FromArgb(0x22, 0x1F, 0x29);
        public static readonly Color Quiet = Color.FromArgb(0x44, 0x3F, 0x50);
        public static readonly Color Text = Color.FromArgb(0xF3, 0xF0, 0xF6);
        public static readonly Color Dim = Color.FromArgb(0xA9, 0xA3, 0xB5);
        public static readonly Color Live = Color.FromArgb(0xFF, 0x70, 0x4D);
        public static readonly Color OnLive = Color.FromArgb(0x24, 0x0D, 0x06);
        public static readonly Color Warn = Color.FromArgb(0xFF, 0xC0, 0x6A);

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>App icon, also used by pc/tools/MakeIcon.cs.</summary>
        public static void Logo(Graphics g, float size) { Logo(g, size, false); }

        public static void Logo(Graphics g, float size, bool muted)
        {
            Color fill = muted ? Quiet : Live, ink = muted ? Text : OnLive;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Brush back = new SolidBrush(fill)) g.FillEllipse(back, 0, 0, size - 0.5f, size - 0.5f);
            Mic(g, size * 0.49f, size * 0.52f, size * 0.037f, ink, fill, muted);
        }

        /// <summary>Draws the microphone glyph in a box of 24 x 24 units centred on (cx, cy).</summary>
        public static void Mic(Graphics g, float cx, float cy, float unit, Color color, Color behind, bool slash)
        {
            GraphicsState saved = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(unit, unit);
            using (Brush b = new SolidBrush(color))
            using (Pen p = new Pen(color, 2f))
            using (Pen gap = new Pen(behind, 5f))
            using (GraphicsPath body = Round(new RectangleF(-3, -10, 6, 12), 2.99f))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.FillPath(b, body);
                g.DrawArc(p, -6, -7, 12, 12, 0, 180);
                g.DrawLine(p, 0, 5, 0, 8.5f);
                if (slash)
                {
                    g.DrawLine(gap, -8, -8, 8, 8);
                    g.DrawLine(p, -8, -8, 8, 8);
                }
            }
            g.Restore(saved);
        }

        /// <summary>The loudspeaker glyph, in the same box as the microphone.</summary>
        public static void Speaker(Graphics g, float cx, float cy, float unit, Color color, Color behind, bool slash)
        {
            GraphicsState saved = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(unit, unit);
            using (Brush b = new SolidBrush(color))
            using (Pen p = new Pen(color, 2f))
            using (Pen gap = new Pen(behind, 5f))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.FillPolygon(b, new PointF[] { new PointF(-9, -3), new PointF(-5, -3), new PointF(0, -8), new PointF(0, 8), new PointF(-5, 3), new PointF(-9, 3) });
                g.DrawArc(p, -4, -4, 8, 8, -45, 90);
                g.DrawArc(p, -8, -8, 16, 16, -45, 90);
                if (slash)
                {
                    g.DrawLine(gap, -8, -8, 8, 8);
                    g.DrawLine(p, -8, -8, 8, 8);
                }
            }
            g.Restore(saved);
        }
    }

    /// <summary>
    /// Mute button surrounded by a ring of bars. New sound enters at the top and travels down both sides,
    /// so the ring shows the last second or so of speech.
    /// </summary>
    sealed class LevelRing : CheckBox
    {
        const int Half = 36;
        readonly float[] history = new float[Half + 1];
        bool live, hover;
        float glow; // follows the sound more slowly than the bars
        public bool Speaker; // shows a loudspeaker instead of a microphone

        public LevelRing()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Appearance = Appearance.Button;
            AccessibleRole = AccessibleRole.CheckButton;
            Cursor = Cursors.Hand;
        }

        /// <summary>Turns -54 dB to 0 dB into 0 to 1.</summary>
        public static float Loudness(float peak)
        {
            return peak <= 0.002f ? 0f : Math.Min(1f, 1f + (float)(20 * Math.Log10(peak)) / 54f);
        }

        public void Push(float peak, bool isLive)
        {
            float level = Loudness(peak);
            bool changed = isLive != live;
            live = isLive;
            for (int i = Half; i > 0; i--)
            {
                if (history[i] != history[i - 1]) changed = true;
                history[i] = history[i - 1];
            }
            float next = Math.Max(level, history[0] * 0.7f);
            if (next < 0.01f) next = 0;
            if (next != history[0]) changed = true;
            history[0] = next;
            float soft = glow + (next - glow) * 0.25f;
            if (Math.Abs(soft - glow) > 0.002f) { glow = soft; changed = true; }
            if (changed) Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float size = Math.Min(Width, Height), c = size / 2f;
            float inner = size * 0.30f, start = size * 0.355f, room = size * 0.125f, dot = size * 0.0125f;
            bool on = live && !Checked;

            for (int i = 0; i < Half * 2; i++)
            {
                int age = Math.Min(i, Half * 2 - i);
                float fade = 1f - age / (float)Half;
                float v = on ? history[age] * (0.35f + 0.65f * fade) : 0f;
                double angle = Math.PI * i / Half - Math.PI / 2;
                float dx = (float)Math.Cos(angle), dy = (float)Math.Sin(angle);
                Color color = on ? Theme.Mix(Theme.Quiet, Theme.Live, Math.Min(1f, 0.15f + v * 1.6f)) : Theme.Raised;
                using (Pen p = new Pen(color, dot * 1.7f))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    float to = start + dot * 0.2f + room * v;
                    g.DrawLine(p, c + dx * start, c + dy * start, c + dx * to, c + dy * to);
                }
            }

            if (on)
            {
                float reach = inner * (1.12f + 0.4f * glow);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(c - reach, c - reach, reach * 2, reach * 2);
                    using (PathGradientBrush b = new PathGradientBrush(p))
                    {
                        ColorBlend blend = new ColorBlend(); // from the edge inwards
                        float edge = 1f - inner / reach;
                        blend.Colors = new Color[] { Color.FromArgb(0, Theme.Live), Color.FromArgb(80, Theme.Live), Color.FromArgb(80, Theme.Live) };
                        blend.Positions = new float[] { 0f, edge, 1f };
                        b.InterpolationColors = blend;
                        g.FillPath(b, p);
                    }
                }
            }
            Color fill = on ? Theme.Live : Theme.Surface;
            if (hover) fill = Theme.Mix(fill, Color.White, 0.08f);
            using (Brush b = new SolidBrush(fill)) g.FillEllipse(b, c - inner, c - inner, inner * 2, inner * 2);
            if (Speaker) Theme.Speaker(g, c, c, size * 0.0125f, on ? Theme.OnLive : Theme.Dim, fill, Checked);
            else Theme.Mic(g, c, c + size * 0.003f, size * 0.0125f, on ? Theme.OnLive : Theme.Dim, fill, Checked);
            if (Focused && ShowFocusCues)
                using (Pen p = new Pen(Theme.Text, size * 0.008f))
                    g.DrawEllipse(p, c - inner * 0.93f, c - inner * 0.93f, inner * 1.86f, inner * 1.86f);
        }
    }

    class FlatButton : Button
    {
        readonly Color fill, ink;
        bool hover;

        public FlatButton(string text, bool primary)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = text;
            AccessibleRole = AccessibleRole.PushButton;
            fill = primary ? Theme.Live : Theme.Raised;
            ink = primary ? Theme.OnLive : Theme.Text;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Theme.Round(r, r.Height * 0.18f))
            {
                using (Brush b = new SolidBrush(hover ? Theme.Mix(fill, Color.White, 0.1f) : fill)) g.FillPath(b, p);
                if (Focused && ShowFocusCues) using (Pen pen = new Pen(Theme.Text, 2f)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ink : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>A symbol from the icon font that comes with Windows 10 and 11.</summary>
    sealed class IconButton : Button
    {
        public const string Gear = "\uE713", Back = "\uE72B", Speaker = "\uE767", Microphone = "\uE720";
        readonly string symbol;
        bool hover;

        public IconButton(string symbol, string name)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            this.symbol = symbol;
            Text = name; // not drawn, but read out by screen readers
            AccessibleRole = AccessibleRole.PushButton;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.Round(new RectangleF(1, 1, Width - 2.5f, Height - 2.5f), Height * 0.18f))
            {
                if (hover) using (Brush b = new SolidBrush(Theme.Raised)) g.FillPath(b, p);
                if (Focused && ShowFocusCues) using (Pen pen = new Pen(Theme.Text, 2f)) g.DrawPath(pen, p);
            }
            using (Font f = new Font("Segoe MDL2 Assets", Height * 0.5f, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, symbol, f, ClientRectangle, hover ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Small symbols for how a device is connected and how full its battery is.</summary>
    static class Symbols
    {
        public static void Draw(Graphics g, Link link, float x, float y, float size, Color color)
        {
            if (link == Link.Bluetooth) Glyph(g, "\uE702", x, y, size, color);
            else if (link == Link.Usb) Glyph(g, "\uE88E", x, y, size, color);
            else if (link == Link.WiFi) Glyph(g, "\uE701", x, y, size, color);
            else if (link == Link.Jack || link == Link.Display)
            {
                // The icon font has neither, so these are drawn in a box of 16 x 16.
                GraphicsState saved = g.Save();
                g.TranslateTransform(x, y);
                g.ScaleTransform(size / 16f, size / 16f);
                using (Brush b = new SolidBrush(color))
                using (Pen p = new Pen(color, 1.4f))
                {
                    if (link == Link.Jack)
                    {
                        g.FillPolygon(b, new PointF[] { new PointF(8, 0), new PointF(9.6f, 2), new PointF(9.6f, 7), new PointF(6.4f, 7), new PointF(6.4f, 2) });
                        g.FillRectangle(b, 5, 8, 6, 5);
                        g.DrawLine(p, 8, 13, 8, 16);
                    }
                    else
                    {
                        g.DrawPolygon(p, new PointF[] { new PointF(1, 4), new PointF(15, 4), new PointF(15, 9), new PointF(12.5f, 12), new PointF(3.5f, 12), new PointF(1, 9) });
                        g.DrawLine(p, 4.5f, 7.5f, 11.5f, 7.5f);
                    }
                }
                g.Restore(saved);
            }
        }

        public static void Battery(Graphics g, int percent, float x, float y, float size, Color color)
        {
            Glyph(g, percent >= 95 ? "\uE83F" : ((char)(0xE850 + percent / 10)).ToString(), x, y, size, color);
        }

        static void Glyph(Graphics g, string symbol, float x, float y, float size, Color color)
        {
            using (Font f = new Font("Segoe MDL2 Assets", size, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, symbol, f, new Point((int)x, (int)y), color, TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Right-click menus in the colours of the window.</summary>
    sealed class DarkMenu : ToolStripProfessionalRenderer
    {
        public DarkMenu() : base(new Colors()) { RoundedEdges = false; }

        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Raised; } }
            public override Color MenuBorder { get { return Theme.Quiet; } }
            public override Color MenuItemBorder { get { return Theme.Quiet; } }
            public override Color MenuItemSelected { get { return Theme.Quiet; } }
        }
    }

    /// <summary>One of the tabs at the top of the window. Being a radio button, it works with the arrow keys.</summary>
    sealed class TabButton : RadioButton
    {
        readonly string symbol;
        bool over;

        public TabButton(string symbol, string text)
        {
            this.symbol = symbol;
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AccessibleRole = AccessibleRole.PageTab;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color ink = Checked || over ? Theme.Text : Theme.Dim;
            float line = Height * 0.075f;
            int bottom = Height - (int)(line * 2);
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            using (Font icons = new Font("Segoe MDL2 Assets", Font.Size, GraphicsUnit.Pixel))
            {
                int icon = TextRenderer.MeasureText(g, symbol, icons, Size.Empty, flags).Width, gap = icon / 2;
                int left = (Width - icon - gap - TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags).Width) / 2;
                TextRenderer.DrawText(g, symbol, icons, new Rectangle(left, 1, icon + 2, bottom), Checked ? Theme.Live : ink, flags);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(left + icon + gap, 0, Width, bottom), ink, flags);
            }
            if (Checked || Focused && ShowFocusCues)
                using (GraphicsPath p = Theme.Round(new RectangleF(0, Height - line - 1, Width - 1, line), line / 2 - 0.1f))
                using (Brush b = new SolidBrush(Checked ? Theme.Live : Theme.Dim)) g.FillPath(b, p);
        }
    }

    sealed class Slider : Control
    {
        readonly int minimum, maximum, mark;
        int value;
        float? level;
        public event EventHandler ValueChanged;

        /// <param name="mark">A value that is easy to hit, shown as a dot.</param>
        public Slider(int minimum, int maximum, int mark)
        {
            this.minimum = value = minimum;
            this.maximum = maximum;
            this.mark = mark;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.Slider;
            Cursor = Cursors.Hand;
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(minimum, Math.Min(maximum, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>A live reading on the same scale, drawn inside the track. Null hides it.</summary>
        public float? Level
        {
            get { return level; }
            set { if (value != level) { level = value; Invalidate(); } }
        }

        float Knob { get { return Height * 0.32f; } }
        float At(float v) { return Knob + (Width - 2 * Knob) * (Math.Max(minimum, Math.Min(maximum, v)) - minimum) / (maximum - minimum); }

        void Follow(int x)
        {
            int v = minimum + (int)Math.Round((x - Knob) / (Width - 2 * Knob) * (maximum - minimum));
            Value = Math.Abs(At(mark) - x) < Knob * 0.7f ? mark : v;
        }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) Follow(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Follow(e.X); base.OnMouseMove(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value--;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value++;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = Knob, y = Height / 2f, thick = Height * 0.2f, x = At(value), dot = thick * 0.3f;
            Line(g, Theme.Raised, thick, k, Width - k, y);
            if (level == null) Line(g, Theme.Live, thick, k, x, y);
            else Line(g, level.Value >= value ? Theme.Live : Theme.Quiet, thick, k, At(level.Value), y);
            using (Brush b = new SolidBrush(Theme.Dim)) g.FillEllipse(b, At(mark) - dot, y - dot, dot * 2, dot * 2);
            using (Brush b = new SolidBrush(Theme.Text)) g.FillEllipse(b, x - k, y - k, 2 * k, 2 * k);
            if (Focused) using (Pen p = new Pen(Theme.Live, 2f)) g.DrawEllipse(p, x - k + 1, y - k + 1, 2 * k - 2, 2 * k - 2);
        }

        static void Line(Graphics g, Color color, float thick, float from, float to, float y)
        {
            if (to - from < 1) return;
            using (Pen p = new Pen(color, thick))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawLine(p, from, y, to, y);
            }
        }
    }

    /// <summary>On/off switch with its label on the left.</summary>
    sealed class Toggle : CheckBox
    {
        public Toggle(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = text;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Font.Height * 1.05f, w = h * 1.75f, y = (Height - h) / 2f, knob = h * (Checked ? 0.76f : 0.5f), line = h * 0.07f;
            RectangleF r = new RectangleF(Width - w - 1, y, w, h);
            using (GraphicsPath p = Theme.Round(r, h / 2 - 0.1f))
            {
                using (Brush b = new SolidBrush(!Checked ? Theme.Back : Enabled ? Theme.Live : Theme.Quiet)) g.FillPath(b, p);
                if (Focused && ShowFocusCues) using (Pen pen = new Pen(Theme.Text, 1.5f)) g.DrawPath(pen, p);
            }
            if (!Checked)
                using (GraphicsPath p = Theme.Round(RectangleF.Inflate(r, -line / 2, -line / 2), (h - line) / 2 - 0.1f))
                using (Pen pen = new Pen(Enabled ? Theme.Quiet : Theme.Raised, line)) g.DrawPath(pen, p);
            float x = Checked ? r.Right - h / 2 : r.X + h / 2, middle = y + h / 2;
            using (Brush b = new SolidBrush(!Enabled ? Theme.Mix(Theme.Quiet, Theme.Dim, 0.3f) : Checked ? Theme.Text : Theme.Dim))
                g.FillEllipse(b, x - knob / 2, middle - knob / 2, knob, knob);
            if (Checked)
                using (Pen pen = new Pen(Theme.OnLive, h * 0.075f))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[] { new PointF(x - h * 0.15f, middle + h * 0.01f), new PointF(x - h * 0.045f, middle + h * 0.115f), new PointF(x + h * 0.155f, middle - h * 0.105f) });
                }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, (int)(Width - w), Height), Enabled ? Theme.Text : Theme.Mix(Theme.Quiet, Theme.Dim, 0.4f),
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>The loudness of the last few seconds, moving to the left.</summary>
    sealed class Waveform : Control
    {
        const float Step = 6; // from bar to bar
        readonly float unit;
        readonly float[] levels = new float[256];
        int at, quiet; // the next place to write, and how many silent bars came last

        public Waveform(float unit)
        {
            this.unit = unit;
            quiet = levels.Length;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.Graphic;
        }

        /// <summary>Adds a bar on the right. Costs nothing while hidden, or while it only shows silence.</summary>
        public void Push(float peak)
        {
            if (!Visible) return;
            float level = LevelRing.Loudness(peak);
            levels[at] = level;
            at = (at + 1) % levels.Length;
            quiet = level > 0 ? 0 : Math.Min(levels.Length, quiet + 1);
            if (quiet < levels.Length) Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Height * 0.12f))
            using (Brush b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
            float step = Step * unit, edge = 18 * unit, middle = Height / 2f, room = Height * 0.34f;
            int count = Math.Min(levels.Length, (int)((Width - 2 * edge) / step) + 1);
            float right = Width / 2f + (count - 1) * step / 2;
            for (int i = 0; i < count; i++)
            {
                float v = levels[(at - 1 - i + 2 * levels.Length) % levels.Length], half = Math.Max(0.1f, v * room);
                Color color = v > 0 ? Theme.Mix(Theme.Quiet, Theme.Live, Math.Min(1f, 0.25f + v * 1.4f)) : Theme.Raised;
                using (Pen pen = new Pen(Theme.Mix(color, Theme.Surface, 0.75f * i / count), 3 * unit)) // older bars fade
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, right - i * step, middle - half, right - i * step, middle + half);
                }
            }
        }
    }

    /// <summary>A row of figures about the connection.</summary>
    sealed class StatsBar : Control
    {
        readonly string[] labels;
        readonly string[] values;
        readonly bool[] poor;
        public Font ValueFont;

        public StatsBar(params string[] labels)
        {
            this.labels = labels;
            values = new string[labels.Length];
            poor = new bool[labels.Length];
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.StaticText;
        }

        /// <param name="value">Null shows a dash.</param>
        /// <param name="isPoor">Draws the figure as a warning.</param>
        public void Set(int index, string value, bool isPoor)
        {
            if (values[index] == value && poor[index] == isPoor) return;
            values[index] = value;
            poor[index] = isPoor;
            string all = "";
            for (int i = 0; i < labels.Length; i++) all += labels[i] + ": " + (values[i] ?? "unknown") + ". ";
            AccessibleName = all;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Height * 0.12f))
            using (Brush b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);

            int cell = Width / labels.Length, big = ValueFont.Height, top = (Height - big - Font.Height) / 2;
            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            for (int i = 0; i < labels.Length; i++)
            {
                Color ink = values[i] == null ? Theme.Quiet : poor[i] ? Theme.Warn : Theme.Text;
                TextRenderer.DrawText(g, values[i] ?? "\u2013", ValueFont, new Rectangle(i * cell, top, cell, big), ink, flags);
                TextRenderer.DrawText(g, labels[i], Font, new Rectangle(i * cell, top + big, cell, Font.Height + 2), Theme.Dim, flags);
            }
        }
    }

    /// <summary>Drop-down list painted dark, because the standard one keeps a light frame.</summary>
    sealed class DarkList : ComboBox
    {
        public DarkList()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate(); // the arrow moves with the right edge
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (Brush b = new SolidBrush(selected ? Theme.Raised : Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
            DrawLabel(e.Graphics, Items[e.Index].ToString(), e.Bounds);
        }

        void DrawLabel(Graphics g, string text, Rectangle r)
        {
            r.Inflate(-Font.Height / 2, 0);
            TextRenderer.DrawText(g, text, Font, r, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x000F) return; // WM_PAINT
            using (Graphics g = Graphics.FromHwnd(Handle))
            {
                g.Clear(Theme.Surface);
                int h = Font.Height;
                DrawLabel(g, SelectedItem == null ? "None" : SelectedItem.ToString(), new Rectangle(0, 0, Width - h, Height));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float x = Width - h, y = Height / 2f, s = h * 0.24f;
                using (Pen p = new Pen(Theme.Dim, h * 0.1f)) g.DrawLines(p, new PointF[] { new PointF(x - s, y - s / 2), new PointF(x, y + s / 2), new PointF(x + s, y - s / 2) });
                if (Focused) using (Pen p = new Pen(Theme.Quiet, 2f)) g.DrawRectangle(p, 1, 1, Width - 2, Height - 2);
            }
        }
    }
}
