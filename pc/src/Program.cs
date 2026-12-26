using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("OpenMic")]
[assembly: AssemblyProduct("OpenMic")]
[assembly: AssemblyDescription("Use your phone as a microphone on your PC")]
[assembly: AssemblyVersion("2.0.0.0")]

namespace OpenMic
{
    /// <summary>Plain key=value settings in %APPDATA%\OpenMic (or the folder in OPENMIC_DATA).</summary>
    public sealed class Settings
    {
        public string DeviceId = "";
        public string InputId = "", InputName = ""; // a microphone on this PC, or empty for the phone
        public int GainDb, GateDb = VoiceChain.GateOff;
        public int Eq;
        public bool LowCut = true, EvenOut, SoftenS, Denoise, Usb;
        public bool StartMinimized = true, CloseToTray;
        public int MuteKey; // a System.Windows.Forms.Keys value, 0 for none
        public string MainOutput = "", StandIn = ""; // see OutputGuard
        public Dictionary<string, CopyChoice> Copies = new Dictionary<string, CopyChoice>(); // by output ID, or "phone"
        public Dictionary<string, string> Phones = new Dictionary<string, string>(), PhoneKeys = new Dictionary<string, string>();
        public string Identity = ""; // see KeyPair.Save

        static string FilePath
        {
            get
            {
                string dir = Environment.GetEnvironmentVariable("OPENMIC_DATA");
                if (string.IsNullOrEmpty(dir))
                    dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenMic");
                return Path.Combine(dir, "settings.txt");
            }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq), value = line.Substring(eq + 1);
                    int number;
                    if (key == "device") s.DeviceId = value;
                    else if (key == "input") s.InputId = value;
                    else if (key == "inputname") s.InputName = value;
                    else if (key == "gain" && int.TryParse(value, out number)) s.GainDb = number;
                    else if (key == "gate" && int.TryParse(value, out number)) s.GateDb = number;
                    else if (key == "lowcut") s.LowCut = value == "1";
                    else if (key == "evenout") s.EvenOut = value == "1";
                    else if (key == "softens") s.SoftenS = value == "1";
                    else if (key == "denoise") s.Denoise = value == "1";
                    else if (key == "eq" && int.TryParse(value, out number) && number >= 0 && number < VoiceChain.EqNames.Length) s.Eq = number;
                    else if (key == "startminimized") s.StartMinimized = value == "1";
                    else if (key == "closetotray") s.CloseToTray = value == "1";
                    else if (key == "mutekey" && int.TryParse(value, out number)) s.MuteKey = number;
                    else if (key == "mainoutput") s.MainOutput = value;
                    else if (key == "standin") s.StandIn = value;
                    else if (key == "usb") s.Usb = value == "1";
                    // Version 1.0 stored a percentage.
                    else if (key == "volume" && int.TryParse(value, out number)) s.GainDb = (int)Math.Round(VoiceChain.Decibels(number / 100f));
                    else if (key.StartsWith("copy.")) s.Copies[key.Substring(5)] = CopyChoice.Parse(value);
                    else if (key.StartsWith("phone.")) s.Phones[key.Substring(6)] = value;
                    else if (key.StartsWith("phonekey.")) s.PhoneKeys[key.Substring(9)] = value;
                    else if (key == "identity") s.Identity = value;
                }
            }
            catch (IOException) { } // first run
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("device=" + DeviceId);
            b.AppendLine("input=" + InputId);
            b.AppendLine("inputname=" + InputName);
            b.AppendLine("gain=" + GainDb);
            b.AppendLine("gate=" + GateDb);
            b.AppendLine("lowcut=" + (LowCut ? 1 : 0));
            b.AppendLine("evenout=" + (EvenOut ? 1 : 0));
            b.AppendLine("softens=" + (SoftenS ? 1 : 0));
            b.AppendLine("denoise=" + (Denoise ? 1 : 0));
            b.AppendLine("eq=" + Eq);
            b.AppendLine("startminimized=" + (StartMinimized ? 1 : 0));
            b.AppendLine("closetotray=" + (CloseToTray ? 1 : 0));
            b.AppendLine("mutekey=" + MuteKey);
            b.AppendLine("mainoutput=" + MainOutput);
            b.AppendLine("standin=" + StandIn);
            b.AppendLine("usb=" + (Usb ? 1 : 0));
            foreach (KeyValuePair<string, CopyChoice> c in Copies) b.AppendLine("copy." + c.Key + "=" + c.Value);
            foreach (KeyValuePair<string, string> p in Phones) b.AppendLine("phone." + p.Key + "=" + p.Value);
            foreach (KeyValuePair<string, string> p in PhoneKeys) b.AppendLine("phonekey." + p.Key + "=" + p.Value);
            b.AppendLine("identity=" + Identity);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, b.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

        [STAThread]
        static void Main(string[] args)
        {
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // For development: a second copy can run on its own port.
            int port;
            if (!int.TryParse(Environment.GetEnvironmentVariable("OPENMIC_PORT"), out port)) port = Receiver.DefaultPort;
            if (port != Receiver.DefaultPort) Startup.Name += " " + port;
            bool first;
            using (new Mutex(true, "OpenMic.SingleInstance." + port, out first))
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "OpenMic.Show." + port))
            {
                if (!first)
                {
                    // It is probably hidden in the tray: bring that window up instead of starting twice.
                    AllowSetForegroundWindow(-1);
                    show.Set();
                    return;
                }
                Startup.Refresh();
                Settings settings = Settings.Load();
                bool hidden = settings.StartMinimized && Array.IndexOf(args, Startup.Argument) >= 0;
                KeyPair identity = KeyPair.Load(settings.Identity);
                if (identity == null)
                {
                    identity = KeyPair.Create();
                    settings.Identity = identity.Save();
                    settings.Save();
                }
                Receiver receiver;
                try { receiver = new Receiver(port, new Dictionary<string, string>(settings.Phones), new Dictionary<string, string>(settings.PhoneKeys), identity); }
                catch (SocketException e)
                {
                    MessageBox.Show("OpenMic could not open UDP port " + port + ".\n\n" + e.Message, "OpenMic");
                    return;
                }
                using (receiver)
                using (UsbLink usb = new UsbLink(port)) Application.Run(new MainForm(settings, receiver, usb, show, hidden));
            }
        }
    }
}
