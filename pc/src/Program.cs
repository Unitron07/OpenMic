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
[assembly: AssemblyVersion("1.0.0.0")]

namespace OpenMic
{
    /// <summary>Plain key=value settings in %APPDATA%\OpenMic (or the folder in OPENMIC_DATA).</summary>
    public sealed class Settings
    {
        public string DeviceId = "";
        public int VolumePercent = 100;
        public Dictionary<string, string> Phones = new Dictionary<string, string>();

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
                    int volume;
                    if (key == "device") s.DeviceId = value;
                    else if (key == "volume" && int.TryParse(value, out volume)) s.VolumePercent = Math.Max(0, Math.Min(400, volume));
                    else if (key.StartsWith("phone.")) s.Phones[key.Substring(6)] = value;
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
            b.AppendLine("volume=" + VolumePercent);
            foreach (KeyValuePair<string, string> p in Phones) b.AppendLine("phone." + p.Key + "=" + p.Value);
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
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (new Mutex(true, "OpenMic.SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("OpenMic is already running. Look for its icon near the clock.", "OpenMic");
                    return;
                }
                Settings settings = Settings.Load();
                Receiver receiver;
                try { receiver = new Receiver(Receiver.DefaultPort, new Dictionary<string, string>(settings.Phones)); }
                catch (SocketException e)
                {
                    MessageBox.Show("OpenMic could not open UDP port " + Receiver.DefaultPort + ".\n\n" + e.Message, "OpenMic");
                    return;
                }
                using (receiver) Application.Run(new MainForm(settings, receiver));
            }
        }
    }
}
