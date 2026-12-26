using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenMic
{
    /// <summary>Records a microphone that is connected to the PC, as 48 kHz mono. Reopens it if it goes away.</summary>
    public sealed class LocalMic : IDisposable
    {
        readonly string deviceId;
        readonly CopyBuffer buffer = new CopyBuffer();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        float[] stereo = new float[960];
        volatile bool live;

        /// <summary>Whether sound is arriving.</summary>
        public bool Live { get { return live; } }

        public LocalMic(string deviceId)
        {
            this.deviceId = deviceId;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "Local microphone";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>Runs on the audio thread that plays the result.</summary>
        public void Read(float[] mono, int count)
        {
            if (stereo.Length < count * 2) stereo = new float[count * 2];
            buffer.Read(stereo, count);
            for (int i = 0; i < count; i++) mono[i] = stereo[2 * i];
        }

        void Run()
        {
            int index = 0;
            Wasapi.AvSetMmThreadCharacteristics("Pro Audio", ref index);
            do
            {
                try { Record(); }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); } // unplugged, or in use by another program; try again
                live = false;
            } while (!stop.WaitOne(500));
        }

        void Record()
        {
            IAudioClient client = Wasapi.Open(deviceId);
            using (AutoResetEvent ready = new AutoResetEvent(false))
            {
                try
                {
                    // Windows converts the rate and mixes the channels down.
                    WaveFormat format = WaveFormat.Float(48000, 1);
                    client.Initialize(0, Wasapi.EventCallback | Wasapi.AutoConvert | Wasapi.GoodResampler, 1000000, 0, ref format, IntPtr.Zero);
                    client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
                    Guid iid = typeof(IAudioCaptureClient).GUID;
                    IAudioCaptureClient capture = (IAudioCaptureClient)client.GetService(ref iid);
                    float[] mono = new float[480], both = new float[960];
                    WaitHandle[] waits = new WaitHandle[] { stop, ready };
                    client.Start();
                    while (true)
                    {
                        int signalled = WaitHandle.WaitAny(waits, 2000);
                        if (signalled == 0) break;
                        if (signalled == WaitHandle.WaitTimeout) throw new TimeoutException("The microphone stopped responding.");
                        while (capture.GetNextPacketSize() > 0)
                        {
                            IntPtr p;
                            int frames, flags;
                            long position, time;
                            if (capture.GetBuffer(out p, out frames, out flags, out position, out time) != 0) break;
                            if (mono.Length < frames) { mono = new float[frames]; both = new float[frames * 2]; }
                            if ((flags & 2) != 0) Array.Clear(mono, 0, frames);
                            else Marshal.Copy(p, mono, 0, frames);
                            capture.ReleaseBuffer(frames);
                            for (int i = 0; i < frames; i++) both[2 * i] = both[2 * i + 1] = mono[i];
                            buffer.Write(both, frames);
                            live = true;
                        }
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
