using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>Colours shared with the Android app (android/res/values/styles.xml).</summary>
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(0x16, 0x14, 0x1A);
        public static readonly Color Surface = Color.FromArgb(0x24, 0x21, 0x2B);
        public static readonly Color Raised = Color.FromArgb(0x31, 0x2D, 0x3A);
        public static readonly Color Quiet = Color.FromArgb(0x4A, 0x45, 0x57);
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

        public LevelRing()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Appearance = Appearance.Button;
            AccessibleRole = AccessibleRole.CheckButton;
            Cursor = Cursors.Hand;
        }

        public void Push(float peak, bool isLive)
        {
            // -54 dB to 0 dB
            float level = peak <= 0.002f ? 0f : Math.Min(1f, 1f + (float)(20 * Math.Log10(peak)) / 54f);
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

            Color fill = on ? Theme.Live : Theme.Surface;
            if (hover) fill = Theme.Mix(fill, Color.White, 0.08f);
            using (Brush b = new SolidBrush(fill)) g.FillEllipse(b, c - inner, c - inner, inner * 2, inner * 2);
            Theme.Mic(g, c, c + size * 0.003f, size * 0.0125f, on ? Theme.OnLive : Theme.Dim, fill, Checked);
            if (Focused && ShowFocusCues)
                using (Pen p = new Pen(Theme.Text, size * 0.008f))
                    g.DrawEllipse(p, c - inner * 0.93f, c - inner * 0.93f, inner * 1.86f, inner * 1.86f);
        }
    }

    sealed class FlatButton : Button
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
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    sealed class Slider : Control
    {
        int value;
        public int Maximum = 400, Mark = 100;
        public event EventHandler ValueChanged;

        public Slider()
        {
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
                int v = Math.Max(0, Math.Min(Maximum, value));
                if (v == this.value) return;
                this.value = v;
                AccessibleDescription = v + "%";
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        float Knob { get { return Height * 0.38f; } }

        void Follow(int x)
        {
            int v = (int)Math.Round((x - Knob) / (Width - 2 * Knob) * Maximum);
            Value = Math.Abs(v - Mark) <= Maximum / 60 ? Mark : v; // easy to get back to 100 %
        }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) Follow(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Follow(e.X); base.OnMouseMove(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value -= 5;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value += 5;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = Knob, y = Height / 2f, thick = Height * 0.2f, span = Width - 2 * k;
            float x = k + span * value / Maximum, mark = k + span * Mark / Maximum;
            using (Pen track = new Pen(Theme.Raised, thick))
            using (Pen done = new Pen(Theme.Live, thick))
            {
                track.StartCap = track.EndCap = done.StartCap = done.EndCap = LineCap.Round;
                g.DrawLine(track, k, y, Width - k, y);
                if (x > k + 1) g.DrawLine(done, k, y, x, y);
            }
            using (Brush b = new SolidBrush(Theme.Quiet)) g.FillEllipse(b, mark - thick * 0.3f, y - thick * 0.3f, thick * 0.6f, thick * 0.6f);
            using (Brush b = new SolidBrush(Theme.Text)) g.FillEllipse(b, x - k, y - k, 2 * k, 2 * k);
            if (Focused) using (Pen p = new Pen(Theme.Live, 2f)) g.DrawEllipse(p, x - k + 1, y - k + 1, 2 * k - 2, 2 * k - 2);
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
                DrawLabel(g, SelectedItem == null ? "Choose a device" : SelectedItem.ToString(), new Rectangle(0, 0, Width - h, Height));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float x = Width - h, y = Height / 2f, s = h * 0.24f;
                using (Pen p = new Pen(Theme.Dim, h * 0.1f)) g.DrawLines(p, new PointF[] { new PointF(x - s, y - s / 2), new PointF(x, y + s / 2), new PointF(x + s, y - s / 2) });
                if (Focused) using (Pen p = new Pen(Theme.Quiet, 2f)) g.DrawRectangle(p, 1, 1, Width - 2, Height - 2);
            }
        }
    }
}
