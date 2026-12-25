using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace OpenMic
{
    /// <summary>
    /// Removes everything that is not speech with DeepFilterNet (https://github.com/Rikorose/DeepFilterNet).
    /// Uses the project's own Windows build, a LADSPA plug-in, which is packed inside OpenMic.exe.
    /// </summary>
    public sealed class NoiseRemover
    {
        // SHA-256 of the unpacked library. pc\build.ps1 checks the same value.
        const string Hash = "f97e34275eb884b6076a96d261683d2a43c6b2d97ddf9e346bc06f7c8057eb04";

        // The plug-in works in 10 ms steps on a thread of its own and keeps one step in reserve. Handing it whole
        // steps gives that thread 10 ms to finish, so the audio thread never waits. In total this adds 30 ms.
        const int Block = 480;

        public enum State { Off, Loading, On, Failed }

        volatile State state;
        volatile bool wanted;
        int starting;
        public State Current { get { return !wanted ? State.Off : state == State.Off ? State.Loading : state; } }
        public string Error { get; private set; }

        /// <summary>The first time takes a second or two and happens in the background.</summary>
        public bool Enabled
        {
            get { return wanted; }
            set
            {
                wanted = value;
                if (value && state != State.On && Interlocked.Exchange(ref starting, 1) == 0)
                {
                    state = State.Loading;
                    Thread t = new Thread(Load);
                    t.IsBackground = true;
                    t.Start();
                }
            }
        }

        // One plug-in for the life of the program: it cannot stop its thread, which sleeps when there is no audio.
        IntPtr plugin, input, output;
        RunFunction run;
        readonly float[] pending = new float[Block], ready = new float[Block];
        int at;

        void Load()
        {
            try
            {
                KeepTimersPrecise();
                Environment.SetEnvironmentVariable("RUST_LOG", "off");
                IntPtr library = LoadLibrary(Unpack());
                if (library == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                DescriptorFunction find = Function<DescriptorFunction>(GetProcAddress(library, "ladspa_descriptor"));
                IntPtr descriptor = find(0); // 0 is the mono version
                Descriptor d = (Descriptor)Marshal.PtrToStructure(descriptor, typeof(Descriptor));
                HashSet<int> before = new HashSet<int>(ThreadIds());
                IntPtr p = Function<InstantiateFunction>(d.Instantiate)(descriptor, 48000);
                if (p == IntPtr.Zero) throw new InvalidOperationException("DeepFilterNet did not start");

                ConnectFunction connect = Function<ConnectFunction>(d.ConnectPort);
                input = Marshal.AllocHGlobal(Block * 4);
                output = Marshal.AllocHGlobal(Block * 4);
                connect(p, 0, input);
                connect(p, 1, output);
                // Attenuation limit, processing thresholds (lowest, ERB, deep filter), steps in reserve, post filter
                float[] controls = { 100f, -15f, 35f, 35f, 1f, 0f };
                IntPtr values = Marshal.AllocHGlobal(controls.Length * 4);
                Marshal.Copy(controls, 0, values, controls.Length);
                for (int i = 0; i < controls.Length; i++) connect(p, (uint)(2 + i), values + 4 * i);
                if (d.Activate != IntPtr.Zero) Function<HandleFunction>(d.Activate)(p);
                RaisePriority(before);
                run = Function<RunFunction>(d.Run);
                plugin = p;
                state = State.On;
            }
            catch (Exception e)
            {
                Error = e.Message;
                state = State.Failed;
            }
            finally { Interlocked.Exchange(ref starting, 0); }
        }

        /// <summary>Runs on the audio thread. Leaves the audio alone until everything is loaded.</summary>
        public void Process(float[] x, int count)
        {
            if (!wanted || state != State.On) return;
            for (int i = 0; i < count; i++)
            {
                float v = x[i];
                x[i] = ready[at];
                pending[at] = v;
                if (++at < Block) continue;
                at = 0;
                Marshal.Copy(pending, 0, input, Block);
                run(plugin, Block);
                Marshal.Copy(output, ready, 0, Block);
            }
        }

        static string Unpack()
        {
            string dir = Environment.GetEnvironmentVariable("OPENMIC_DATA");
            if (string.IsNullOrEmpty(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenMic");
            string path = Path.Combine(dir, "deepfilternet-" + Hash.Substring(0, 8) + ".dll");
            if (HasHash(path)) return path;

            Directory.CreateDirectory(dir);
            string partial = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id;
            using (Stream packed = typeof(NoiseRemover).Assembly.GetManifestResourceStream("deepfilternet.gz"))
            {
                if (packed == null) throw new FileNotFoundException("This build does not contain DeepFilterNet");
                using (GZipStream unzip = new GZipStream(packed, CompressionMode.Decompress))
                using (FileStream file = File.Create(partial)) unzip.CopyTo(file);
            }
            if (!HasHash(partial)) { File.Delete(partial); throw new InvalidDataException("The DeepFilterNet library is damaged"); }
            File.Delete(path);
            File.Move(partial, path);
            return path;
        }

        static bool HasHash(string path)
        {
            if (!File.Exists(path)) return false;
            using (SHA256 sha = new SHA256CryptoServiceProvider())
            using (FileStream file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").Equals(Hash, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The plug-in's thread waits with 2 ms sleeps, which are 16 ms long unless a program asks for better.
        /// Windows 11 ignores that request while the window is hidden, unless told not to.
        /// </summary>
        static void KeepTimersPrecise()
        {
            timeBeginPeriod(1);
            uint[] throttling = { 1, 4, 0 }; // version, "ignore timer resolution", off
            try { SetProcessInformation(GetCurrentProcess(), 4, throttling, 12); }
            catch (EntryPointNotFoundException) { }
        }

        static IEnumerable<int> ThreadIds()
        {
            foreach (ProcessThread t in System.Diagnostics.Process.GetCurrentProcess().Threads) yield return t.Id;
        }

        /// <summary>The plug-in's thread does audio work but starts at normal priority, so a game could starve it.</summary>
        static void RaisePriority(HashSet<int> before)
        {
            foreach (ProcessThread t in System.Diagnostics.Process.GetCurrentProcess().Threads)
            {
                if (before.Contains(t.Id)) continue;
                try { t.PriorityLevel = ThreadPriorityLevel.TimeCritical; }
                catch (System.ComponentModel.Win32Exception) { } // it was a short-lived one
                catch (InvalidOperationException) { }
            }
        }

        static T Function<T>(IntPtr address) where T : class
        {
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException("Not a LADSPA plug-in");
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Descriptor
        {
            public uint Id;
            public IntPtr Label;
            public int Properties;
            public IntPtr Name, Maker, Copyright;
            public uint PortCount;
            public IntPtr PortDescriptors, PortNames, PortRangeHints, ImplementationData;
            public IntPtr Instantiate, ConnectPort, Activate, Run, RunAdding, SetRunAddingGain, Deactivate, Cleanup;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr DescriptorFunction(uint index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr InstantiateFunction(IntPtr descriptor, uint rate);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void ConnectFunction(IntPtr plugin, uint port, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void HandleFunction(IntPtr plugin);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void RunFunction(IntPtr plugin, uint count);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr library, string name);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int kind, uint[] value, int size);
        [DllImport("winmm.dll")] static extern int timeBeginPeriod(int milliseconds);
    }
}
