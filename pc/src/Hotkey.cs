using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenMic
{
    /// <summary>A key combination that works while other programs are in front.</summary>
    static class Hotkey
    {
        public const int Message = 0x312;
        const int Id = 1;

        /// <returns>False if another program uses this combination.</returns>
        public static bool Register(IntPtr window, Keys keys)
        {
            UnregisterHotKey(window, Id);
            if (keys == Keys.None) return true;
            int modifiers = 0x4000; // no repeats while it is held down
            if ((keys & Keys.Alt) != 0) modifiers |= 1;
            if ((keys & Keys.Control) != 0) modifiers |= 2;
            if ((keys & Keys.Shift) != 0) modifiers |= 4;
            return RegisterHotKey(window, Id, modifiers, (int)(keys & Keys.KeyCode));
        }

        /// <summary>A hotkey no longer reaches other programs, so keys needed for typing must be combined with Ctrl or Alt.</summary>
        public static bool Usable(Keys keys)
        {
            Keys key = keys & Keys.KeyCode;
            if (key == Keys.None || key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return false;
            if ((keys & (Keys.Control | Keys.Alt)) != 0) return true;
            return key >= Keys.F1 && key <= Keys.F24 || key == Keys.Pause || key == Keys.Scroll || key == Keys.Insert
                || key >= Keys.NumPad0 && key <= Keys.Divide || key >= Keys.BrowserBack && key <= Keys.LaunchApplication2;
        }

        public static string Name(Keys keys)
        {
            return keys == Keys.None ? "None" : new KeysConverter().ConvertToString(keys).Replace("+", " + ");
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    }

    /// <summary>Click it, then press the keys. Escape leaves it as it was; Delete and Backspace clear it.</summary>
    sealed class HotkeyButton : FlatButton
    {
        Keys keys;
        bool waiting, taken;

        /// <summary>Waiting for a key press. The current hotkey has to be off, or it would never arrive here.</summary>
        public bool Waiting { get { return waiting; } }
        public event EventHandler Changed;

        public HotkeyButton(Keys keys) : base("", false)
        {
            this.keys = keys;
            AccessibleName = "Mute Hotkey";
            Click += delegate { Wait(!waiting); };
            LostFocus += delegate { if (waiting) Wait(false); };
            Relabel();
        }

        public Keys Value { get { return keys; } }

        /// <summary>Another program already has this combination.</summary>
        public bool Taken { set { if (taken != value) { taken = value; Relabel(); } } }

        void Relabel() { Text = waiting ? "Press Keys" : Hotkey.Name(keys) + (taken ? " (in use)" : ""); }

        void Wait(bool on)
        {
            waiting = on;
            Relabel();
            Changed(this, EventArgs.Empty);
        }

        protected override bool ProcessCmdKey(ref Message m, Keys pressed)
        {
            if (!waiting) return base.ProcessCmdKey(ref m, pressed);
            if (pressed == Keys.Delete || pressed == Keys.Back) keys = Keys.None;
            else if (pressed != Keys.Escape)
            {
                if (!Hotkey.Usable(pressed)) return true; // still building the combination
                keys = pressed;
            }
            Wait(false);
            return true;
        }
    }
}
