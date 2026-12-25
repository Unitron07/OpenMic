using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>Covers the main window. Chooses where else the PC's sound is played.</summary>
    sealed class SoundPage : Panel
    {
        sealed class Row
        {
            public string Id;
            public Toggle On;
            public Slider Volume = new Slider(0, 100, 100), Delay = new Slider(0, CopyChoice.MaxDelay, 0);
            public Label VolumeText = new Label(), DelayText = new Label();
        }

        readonly Settings settings;
        readonly SoundSharer sharer;
        readonly Func<float, int> scale;
        readonly IconButton back = new IconButton(IconButton.Back, "Back");
        readonly Label title = new Label(), mainName = new Label(), warning = new Label();
        readonly Label[] headings = new Label[4];
        readonly Panel list = new Panel();
        readonly List<Row> rows = new List<Row>();
        string signature;

        public event EventHandler Closed, Changed;

        public SoundPage(Settings settings, SoundSharer sharer, Func<float, int> scale, Font titleFont)
        {
            this.settings = settings;
            this.sharer = sharer;
            this.scale = scale;
            BackColor = Theme.Back;
            Visible = false;
            back.Click += delegate { Closed(this, EventArgs.Empty); };
            title.Text = "Sound";
            title.Font = titleFont;
            title.TextAlign = ContentAlignment.MiddleLeft;
            string[] names = { "Windows output", "Also play on", "Volume", "Delay" };
            for (int i = 0; i < names.Length; i++)
            {
                headings[i] = new Label();
                headings[i].Text = names[i];
                headings[i].ForeColor = Theme.Dim;
                Controls.Add(headings[i]);
            }
            mainName.AutoEllipsis = true;
            warning.ForeColor = Theme.Warn;
            list.AutoScroll = true;
            list.HandleCreated += delegate { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };
            Controls.AddRange(new Control[] { back, title, mainName, warning, list });
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string ids);

        public void Open()
        {
            Visible = true;
            BringToFront();
            back.Focus();
        }

        /// <summary>Lists what is plugged in now. The phone always comes first.</summary>
        public void Show(List<AudioDevice> present, string phone, bool phoneCanPlay)
        {
            AudioDevice main = Wasapi.MainOutput();
            string text = main == null ? "None" : main.Name;
            if (mainName.Text != text) mainName.Text = text;
            text = main != null && main.IsCable ? "Choose your headphones or speakers as the Windows output first" : "";
            if (warning.Text != text) warning.Text = text;

            List<string[]> wanted = new List<string[]>();
            wanted.Add(new string[] { SoundSharer.Phone, phone == null ? "Phone" : phoneCanPlay ? phone : phone + " (update its app)" });
            foreach (AudioDevice d in present)
            {
                if (main != null && d.Id == main.Id) continue;
                string error = sharer.Error(d.Id);
                wanted.Add(new string[] { d.Id, error == null ? d.Name : d.Name + " (not available)" });
            }
            string next = "";
            foreach (string[] w in wanted) next += w[0] + "|";
            if (next != signature) { signature = next; Rebuild(wanted); }
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].On.Text != wanted[i][1]) { rows[i].On.Text = wanted[i][1]; rows[i].On.Invalidate(); }
        }

        void Rebuild(List<string[]> wanted)
        {
            list.SuspendLayout();
            while (list.Controls.Count > 0) list.Controls[0].Dispose();
            rows.Clear();
            foreach (string[] w in wanted) rows.Add(Build(w[0], w[1]));
            list.ResumeLayout();
            PerformLayout();
        }

        Row Build(string id, string name)
        {
            CopyChoice saved;
            CopyChoice choice = settings.Copies.TryGetValue(id, out saved) ? saved : new CopyChoice();
            Row r = new Row();
            r.Id = id;
            r.On = new Toggle(name);
            r.On.Checked = choice.On;
            r.Volume.Value = choice.Volume;
            r.Volume.AccessibleName = name + ", volume";
            r.Delay.Value = choice.DelayMs;
            r.Delay.AccessibleName = name + ", delay";
            r.VolumeText.TextAlign = r.DelayText.TextAlign = ContentAlignment.MiddleRight;
            r.VolumeText.ForeColor = r.DelayText.ForeColor = Theme.Dim;
            EventHandler changed = delegate
            {
                choice.On = r.On.Checked;
                choice.Volume = r.Volume.Value;
                choice.DelayMs = r.Delay.Value;
                settings.Copies[id] = choice;
                Describe(r);
                Changed(this, EventArgs.Empty);
            };
            r.On.CheckedChanged += changed;
            r.Volume.ValueChanged += changed;
            r.Delay.ValueChanged += changed;
            Describe(r);
            list.Controls.AddRange(new Control[] { r.On, r.Volume, r.VolumeText, r.Delay, r.DelayText });
            return r;
        }

        static void Describe(Row r)
        {
            r.VolumeText.Text = r.Volume.Value + "%";
            r.DelayText.Text = r.Delay.Value + " ms";
        }

        int S(float units) { return scale(units); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (list.Parent == null) return;
            int margin = S(28), name = S(330), slider = S(140), value = S(62), gap = S(22);
            int volume = name + gap, delay = volume + slider + value + gap;
            back.SetBounds(S(20), S(20), S(36), S(36));
            title.SetBounds(S(64), S(20), S(300), S(36));
            headings[0].SetBounds(margin, S(84), name, S(22));
            mainName.SetBounds(margin, S(112), Width - 2 * margin, S(22));
            warning.SetBounds(margin, S(136), Width - 2 * margin, S(22));
            int top = S(172);
            headings[1].SetBounds(margin, top, name, S(22));
            headings[2].SetBounds(margin + volume, top, slider, S(22));
            headings[3].SetBounds(margin + delay, top, slider, S(22));
            list.SetBounds(margin, top + S(30), Width - margin - S(4), Height - top - S(30 + 16));
            int y = list.AutoScrollPosition.Y;
            foreach (Row r in rows)
            {
                r.On.SetBounds(0, y, name, S(30));
                r.Volume.SetBounds(volume, y, slider, S(30));
                r.VolumeText.SetBounds(volume + slider, y, value - S(8), S(30));
                r.Delay.SetBounds(delay, y, slider, S(30));
                r.DelayText.SetBounds(delay + slider, y, value, S(30));
                y += S(42);
            }
        }
    }
}
