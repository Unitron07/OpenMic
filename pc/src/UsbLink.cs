using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace OpenMic
{
    /// <summary>
    /// USB cable mode. Uses Google's adb tool to make the PC's port reachable from the phone as 127.0.0.1.
    /// Nothing runs until it is switched on.
    /// </summary>
    public sealed class UsbLink : IDisposable
    {
        public enum State { Off, NoAdb, NoPhone, Unauthorized, Ready, Failed }

        readonly int port;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<string, int> linked = new Dictionary<string, int>();
        readonly Thread thread;
        volatile bool enabled, closing;
        volatile State state = State.Off;

        public State Current { get { return state; } }

        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; if (!value) state = State.Off; wake.Set(); }
        }

        public UsbLink(int port)
        {
            this.port = port;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "USB";
            thread.Start();
        }

        static string FindAdb()
        {
            List<string> places = new List<string>();
            string here = AppDomain.CurrentDomain.BaseDirectory;
            places.Add(here);
            places.Add(Path.Combine(here, "platform-tools"));
            foreach (string name in new string[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            {
                string sdk = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrEmpty(sdk)) places.Add(Path.Combine(sdk, "platform-tools"));
            }
            places.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk\platform-tools"));
            places.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            foreach (string place in places)
            {
                try
                {
                    string file = Path.Combine(place.Trim('"', ' '), "adb.exe");
                    if (Path.IsPathRooted(file) && File.Exists(file)) return file;
                }
                catch (ArgumentException) { } // broken PATH entry
            }
            return null;
        }

        void Run()
        {
            while (!closing)
            {
                if (enabled)
                {
                    State next;
                    try { next = Check(); }
                    catch (Exception e) { Debug.WriteLine(e); next = State.Failed; }
                    if (enabled) state = next;
                }
                else Unlink();
                wake.WaitOne(enabled ? 2500 : Timeout.Infinite);
            }
            Unlink();
        }

        State Check()
        {
            string adb = FindAdb();
            if (adb == null) return State.NoAdb;
            string output;
            // The server keeps running and would hold on to a redirected output, so start it without one.
            if (Process.GetProcessesByName("adb").Length == 0) Adb(adb, "start-server", false, 15000, out output);
            if (Adb(adb, "devices", true, 8000, out output) != 0) return State.Failed;

            bool unauthorized = false;
            Dictionary<string, int> present = new Dictionary<string, int>();
            foreach (string line in output.Split('\n'))
            {
                string[] parts = line.Trim().Split('\t');
                if (parts.Length != 2) continue;
                if (parts[1] == "unauthorized") unauthorized = true;
                if (parts[1] != "device") continue;
                int age;
                // Repeated now and then in case adb was restarted by another program.
                if (!linked.TryGetValue(parts[0], out age) || age >= 8)
                {
                    string ignored;
                    if (Adb(adb, "-s \"" + parts[0] + "\" reverse tcp:" + Receiver.DefaultPort + " tcp:" + port, true, 8000, out ignored) != 0) continue;
                    age = 0;
                }
                present[parts[0]] = age + 1;
            }
            linked.Clear();
            foreach (KeyValuePair<string, int> p in present) linked[p.Key] = p.Value;
            return linked.Count > 0 ? State.Ready : unauthorized ? State.Unauthorized : State.NoPhone;
        }

        void Unlink()
        {
            string adb = linked.Count == 0 ? null : FindAdb(), ignored;
            if (adb != null)
                foreach (string serial in linked.Keys)
                {
                    try { Adb(adb, "-s \"" + serial + "\" reverse --remove tcp:" + Receiver.DefaultPort, true, 2000, out ignored); }
                    catch (Exception e) { Debug.WriteLine(e); } // unplugged already
                }
            linked.Clear();
        }

        static int Adb(string file, string arguments, bool read, int timeout, out string output)
        {
            ProcessStartInfo info = new ProcessStartInfo(file, arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = read;
            output = "";
            using (Process p = Process.Start(info))
            {
                System.Threading.Tasks.Task<string> text = read ? p.StandardOutput.ReadToEndAsync() : null;
                if (!p.WaitForExit(timeout))
                {
                    try { p.Kill(); } catch (InvalidOperationException) { }
                    return -1;
                }
                if (read && text.Wait(1000)) output = text.Result;
                return p.ExitCode;
            }
        }

        public void Dispose()
        {
            closing = true;
            enabled = false;
            wake.Set();
            thread.Join(4000);
        }
    }
}
