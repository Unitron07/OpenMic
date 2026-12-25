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

        public static WaveFormat Float(int rate, int channels)
        {
            WaveFormat f = Pcm16(rate, channels);
            f.Tag = 3;
            f.BitsPerSample = 32;
            f.BlockAlign *= 2;
            f.BytesPerSecond *= 2;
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

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long time);
        void ReleaseBuffer(int frames);
        int GetNextPacketSize();
    }

    public sealed class AudioDevice
    {
        public string Id, Name;
        /// <summary>Real headphones or speakers: not a virtual cable, and not the call-quality twin of a Bluetooth headset.</summary>
        public bool Real;
        /// <summary>Windows' "form factor": 1 speakers, 3 headphones, 5 headset, 8 digital, 9 monitor or TV.</summary>
        public int Shape;

        /// <summary>VB-CABLE's normal input, including the extra cables A to D. Not its 16-channel twin.</summary>
        public bool IsCable { get { return System.Text.RegularExpressions.Regex.IsMatch(Name, @"^CABLE(-[A-D])? Input\b"); } }
        public override string ToString() { return Name; }
    }

    static class Wasapi
    {
        public const int Render = 0, Capture = 1;
        public const uint EventCallback = 0x00040000, Loopback = 0x00020000, AutoConvert = 0x80000000, GoodResampler = 0x08000000;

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
                    result.Add(Describe(d));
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
                return Describe(d);
            }
            catch (COMException) { return null; }
        }

        /// <summary>The output whose sound is shared: the default one, or for tests the one named in OPENMIC_MAIN.</summary>
        public static AudioDevice MainOutput()
        {
            string name = Environment.GetEnvironmentVariable("OPENMIC_MAIN");
            return string.IsNullOrEmpty(name) ? DefaultOutput() : List(Render).Find(delegate(AudioDevice d) { return d.Name.Contains(name); });
        }

        static AudioDevice Describe(IMMDevice d)
        {
            AudioDevice a = new AudioDevice();
            a.Id = d.GetId();
            a.Name = Text(d, 14) ?? "Unknown device";
            string bus = Text(d, 24); // what the driver hangs on: USB, HDAUDIO, BTHENUM, or ROOT for software
            a.Shape = Shape(d);
            a.Real = bus != "ROOT" && bus != "BTHHFENUM";
            return a;
        }

        static int Shape(IMMDevice device)
        {
            PropertyKey key = new PropertyKey();
            key.FormatId = new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E");
            PropVariant v = device.OpenPropertyStore(0).GetValue(ref key);
            try { return v.Type == 19 ? (int)v.Value : 0; }
            finally { PropVariantClear(ref v); }
        }

        static string Text(IMMDevice device, int property)
        {
            PropertyKey key = new PropertyKey();
            key.FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
            key.PropertyId = property;
            PropVariant v = device.OpenPropertyStore(0).GetValue(ref key);
            try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Value) : null; }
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

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        float GetPeakValue();
    }

    /// <summary>Reads how loud an output is at the moment. Costs almost nothing, as Windows measures this anyway.</summary>
    sealed class OutputMeter
    {
        string openId;
        IAudioMeterInformation meter;

        public float Peak(string id)
        {
            try
            {
                if (id != openId)
                {
                    if (meter != null) Marshal.ReleaseComObject(meter);
                    meter = null;
                    openId = id;
                    if (id == null) return 0;
                    Guid iid = typeof(IAudioMeterInformation).GUID;
                    meter = (IAudioMeterInformation)((IMMDeviceEnumerator)new MMDeviceEnumeratorCom()).GetDevice(id).Activate(ref iid, 23, IntPtr.Zero);
                }
                return meter == null ? 0 : meter.GetPeakValue();
            }
            catch (COMException) { openId = null; return 0; } // unplugged; opened again next time
        }
    }

    /// <summary>Plays mono or stereo float samples from a callback into one output device, reopening it if it goes away.</summary>
    public sealed class AudioOutput : IDisposable
    {
        /// <param name="count">Frames: with stereo, twice as many values.</param>
        public delegate void Fill(float[] buffer, int count);

        readonly string deviceId;
        readonly Fill fill;
        readonly int channels;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        volatile string error;

        public string Error { get { return error; } }

        public AudioOutput(string deviceId, Fill fill, int channels = 1)
        {
            this.channels = channels;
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

                    float[] samples = new float[queue * channels], wide = new float[queue * 2];
                    short[] narrow = new short[queue * 2];
                    WaitHandle[] waits = new WaitHandle[] { stop, ready };
                    client.Start();
                    error = null;

                    while (true)
                    {
                        int free = queue - client.GetCurrentPadding();
                        if (free > 0)
                        {
                            fill(samples, free);
                            for (int i = 0; i < free * 2; i++)
                            {
                                float v = Math.Max(-1f, Math.Min(1f, samples[channels == 2 ? i : i / 2]));
                                if (floats) wide[i] = v;
                                else narrow[i] = (short)(v * 32767f);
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
