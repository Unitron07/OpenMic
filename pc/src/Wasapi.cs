using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenMic
{
    // Minimal Windows Core Audio (WASAPI) declarations. Method order is the COM vtable order.

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        IMMDeviceCollection EnumAudioEndpoints(int dataFlow, int stateMask);
        IMMDevice GetDefaultAudioEndpoint(int dataFlow, int role);
        IMMDevice GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        int GetCount();
        IMMDevice Item(int index);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object Activate(ref Guid iid, int clsCtx, IntPtr activationParams);
        IPropertyStore OpenPropertyStore(int access);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetId();
        int GetState();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid FormatId; public int PropertyId; }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr Value, Extra; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        int GetCount();
        PropertyKey GetAt(int index);
        PropVariant GetValue(ref PropertyKey key);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SampleRate, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;

        public static WaveFormat Pcm16(int rate, int channels)
        {
            WaveFormat f = new WaveFormat();
            f.Tag = 1;
            f.Channels = (ushort)channels;
            f.SampleRate = (uint)rate;
            f.BitsPerSample = 16;
            f.BlockAlign = (ushort)(channels * 2);
            f.BytesPerSecond = (uint)(rate * channels * 2);
            return f;
        }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long period, ref WaveFormat format, IntPtr session);
        int GetBufferSize();
        long GetStreamLatency();
        int GetCurrentPadding();
        [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormat format, out IntPtr closest);
        IntPtr GetMixFormat();
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object GetService(ref Guid iid);
    }

    /// <summary>Windows 10 and later: lets shared audio run with periods shorter than 10 ms.</summary>
    [ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient3
    {
        // IAudioClient
        void Initialize(int shareMode, uint flags, long bufferDuration, long period, IntPtr format, IntPtr session);
        int GetBufferSize();
        long GetStreamLatency();
        int GetCurrentPadding();
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        IntPtr GetMixFormat();
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object GetService(ref Guid iid);
        // IAudioClient2
        int IsOffloadCapable(int category);
        void SetClientProperties(IntPtr properties);
        void GetBufferSizeLimits(IntPtr format, int eventDriven, out long minimum, out long maximum);
        // IAudioClient3
        void GetSharedModeEnginePeriod(IntPtr format, out int normal, out int step, out int minimum, out int maximum);
        void GetCurrentSharedModeEnginePeriod(out IntPtr format, out int period);
        void InitializeSharedAudioStream(uint flags, int period, IntPtr format, IntPtr session);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        IntPtr GetBuffer(int frames);
        void ReleaseBuffer(int frames, int flags);
    }

    public sealed class AudioDevice
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    static class Wasapi
    {
        public const int Render = 0, Capture = 1;
        public const uint EventCallback = 0x00040000, AutoConvert = 0x80000000, GoodResampler = 0x08000000;

        public static List<AudioDevice> List(int flow)
        {
            List<AudioDevice> result = new List<AudioDevice>();
            IMMDeviceCollection all = ((IMMDeviceEnumerator)new MMDeviceEnumeratorCom()).EnumAudioEndpoints(flow, 1);
            int count = all.GetCount();
            for (int i = 0; i < count; i++)
            {
                try
                {
                    IMMDevice d = all.Item(i);
                    AudioDevice a = new AudioDevice();
                    a.Id = d.GetId();
                    a.Name = FriendlyName(d);
                    result.Add(a);
                }
                catch (COMException) { } // unplugged while listing
            }
            return result;
        }

        /// <summary>The device Windows plays normal sound on, or null.</summary>
        public static AudioDevice DefaultOutput()
        {
            try
            {
                IMMDevice d = ((IMMDeviceEnumerator)new MMDeviceEnumeratorCom()).GetDefaultAudioEndpoint(Render, 1);
                AudioDevice a = new AudioDevice();
                a.Id = d.GetId();
                a.Name = FriendlyName(d);
                return a;
            }
            catch (COMException) { return null; }
        }

        static string FriendlyName(IMMDevice device)
        {
            PropertyKey key = new PropertyKey();
            key.FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
            key.PropertyId = 14;
            PropVariant v = device.OpenPropertyStore(0).GetValue(ref key);
            try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Value) : "Unknown device"; }
            finally { PropVariantClear(ref v); }
        }

        public static IAudioClient Open(string id)
        {
            IMMDevice d = ((IMMDeviceEnumerator)new MMDeviceEnumeratorCom()).GetDevice(id);
            Guid iid = typeof(IAudioClient).GUID;
            return (IAudioClient)d.Activate(ref iid, 23, IntPtr.Zero);
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
        [DllImport("avrt.dll", CharSet = CharSet.Unicode, EntryPoint = "AvSetMmThreadCharacteristicsW")]
        public static extern IntPtr AvSetMmThreadCharacteristics(string task, ref int index);
    }

    /// <summary>Plays mono float samples from a callback into one output device, reopening it if it goes away.</summary>
    public sealed class AudioOutput : IDisposable
    {
        public delegate void Fill(float[] buffer, int count);

        readonly string deviceId;
        readonly Fill fill;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        volatile string error;

        public string Error { get { return error; } }

        public AudioOutput(string deviceId, Fill fill)
        {
            this.deviceId = deviceId;
            this.fill = fill;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "Audio output";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        void Run()
        {
            int index = 0;
            Wasapi.AvSetMmThreadCharacteristics("Pro Audio", ref index);
            do
            {
                try { Play(); }
                catch (Exception e) { error = e.Message; }
            } while (!stop.WaitOne(1000));
        }

        void Play()
        {
            int queue;
            bool floats = true;
            IAudioClient client = OpenFast(out queue);
            if (client == null)
            {
                floats = false;
                client = Wasapi.Open(deviceId);
                WaveFormat format = WaveFormat.Pcm16(48000, 2);
                client.Initialize(0, Wasapi.EventCallback | Wasapi.AutoConvert | Wasapi.GoodResampler, 200000, 0, ref format, IntPtr.Zero);
                // One and a half device periods instead of the whole buffer: less delay, still some margin.
                long period, minimum;
                client.GetDevicePeriod(out period, out minimum);
                queue = Math.Min(client.GetBufferSize(), (int)(period * 48000 / 10000000 * 3 / 2));
            }
            using (AutoResetEvent ready = new AutoResetEvent(false))
            {
                try
                {
                    client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
                    Guid iid = typeof(IAudioRenderClient).GUID;
                    IAudioRenderClient render = (IAudioRenderClient)client.GetService(ref iid);

                    float[] mono = new float[queue], wide = new float[queue * 2];
                    short[] narrow = new short[queue * 2];
                    WaitHandle[] waits = new WaitHandle[] { stop, ready };
                    client.Start();
                    error = null;

                    while (true)
                    {
                        int free = queue - client.GetCurrentPadding();
                        if (free > 0)
                        {
                            fill(mono, free);
                            for (int i = 0; i < free; i++)
                            {
                                float v = Math.Max(-1f, Math.Min(1f, mono[i]));
                                if (floats) wide[2 * i] = wide[2 * i + 1] = v;
                                else narrow[2 * i] = narrow[2 * i + 1] = (short)(v * 32767f);
                            }
                            IntPtr p = render.GetBuffer(free);
                            if (floats) Marshal.Copy(wide, 0, p, free * 2);
                            else Marshal.Copy(narrow, 0, p, free * 2);
                            render.ReleaseBuffer(free, 0);
                        }
                        int signalled = WaitHandle.WaitAny(waits, 2000);
                        if (signalled == 0) break;
                        if (signalled == WaitHandle.WaitTimeout) throw new TimeoutException("The audio device stopped responding.");
                    }
                    client.Stop();
                }
                finally { Marshal.ReleaseComObject(client); }
            }
        }

        /// <summary>
        /// Opens the device with its shortest period, or returns null if it cannot do that in 48 kHz stereo.
        /// With VB-CABLE this removes about 30 ms of delay.
        /// </summary>
        IAudioClient OpenFast(out int queue)
        {
            queue = 0;
            IAudioClient client = Wasapi.Open(deviceId);
            IntPtr format = IntPtr.Zero;
            try
            {
                IAudioClient3 fast = client as IAudioClient3;
                if (fast != null)
                {
                    format = fast.GetMixFormat();
                    WaveFormat f = (WaveFormat)Marshal.PtrToStructure(format, typeof(WaveFormat));
                    // The mix format of shared devices is floating point whenever it has 32 bits.
                    if (f.SampleRate == 48000 && f.Channels == 2 && f.BitsPerSample == 32)
                    {
                        int normal, step, minimum, maximum;
                        fast.GetSharedModeEnginePeriod(format, out normal, out step, out minimum, out maximum);
                        if (minimum < normal)
                        {
                            fast.InitializeSharedAudioStream(Wasapi.EventCallback, minimum, format, IntPtr.Zero);
                            queue = Math.Min(client.GetBufferSize(), minimum * 2);
                            return client;
                        }
                    }
                }
            }
            catch (COMException) { } // the ordinary way still works
            catch (NotImplementedException) { }
            finally { if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format); }
            Marshal.ReleaseComObject(client);
            return null;
        }

        public void Dispose()
        {
            stop.Set();
            thread.Join(3000);
        }
    }
}
