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
            IAudioClient client = Wasapi.Open(deviceId);
            using (AutoResetEvent ready = new AutoResetEvent(false))
            {
                try
                {
                    WaveFormat format = WaveFormat.Pcm16(48000, 2);
                    client.Initialize(0, Wasapi.EventCallback | Wasapi.AutoConvert | Wasapi.GoodResampler, 200000, 0, ref format, IntPtr.Zero);
                    client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
                    Guid iid = typeof(IAudioRenderClient).GUID;
                    IAudioRenderClient render = (IAudioRenderClient)client.GetService(ref iid);

                    int size = client.GetBufferSize();
                    float[] mono = new float[size];
                    short[] stereo = new short[size * 2];
                    WaitHandle[] waits = new WaitHandle[] { stop, ready };
                    client.Start();
                    error = null;

                    while (true)
                    {
                        int free = size - client.GetCurrentPadding();
                        if (free > 0)
                        {
                            fill(mono, free);
                            for (int i = 0; i < free; i++)
                            {
                                float v = Math.Max(-1f, Math.Min(1f, mono[i]));
                                stereo[2 * i] = stereo[2 * i + 1] = (short)(v * 32767f);
                            }
                            IntPtr p = render.GetBuffer(free);
                            Marshal.Copy(stereo, 0, p, free * 2);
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

        public void Dispose()
        {
            stop.Set();
            thread.Join(3000);
        }
    }
}
