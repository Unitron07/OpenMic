using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenMic
{
    /// <summary>Hands on everything Windows plays on its normal output, as 48 kHz stereo.</summary>
    public sealed class SystemSound : IDisposable
    {
        public delegate void Heard(float[] stereo, int frames);

        readonly Heard heard;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        volatile string mainId;

        /// <summary>The device being listened to. Playing a copy on it would feed back.</summary>
        public string MainId { get { return mainId; } }

        public SystemSound(Heard heard)
        {
            this.heard = heard;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "System sound";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        void Run()
        {
            int index = 0;
            Wasapi.AvSetMmThreadCharacteristics("Pro Audio", ref index);
            do
            {
                try { Listen(); }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); } // unplugged or restarting; try again
            } while (!stop.WaitOne(300));
        }

        void Listen()
        {
            AudioDevice main = Wasapi.MainOutput();
            mainId = main == null ? null : main.Id;
            if (main == null || main.IsCable) return; // the phone would get its own microphone back
            // Windows delivers nothing while nothing plays. Playing silence keeps the stream, and the timing, going.
            using (new AudioOutput(main.Id, delegate(float[] b, int n) { Array.Clear(b, 0, n); }))
            using (AutoResetEvent ready = new AutoResetEvent(false))
            {
                IAudioClient client = Wasapi.Open(main.Id);
                try
                {
                    WaveFormat format = WaveFormat.Float(48000, 2);
                    client.Initialize(0, Wasapi.Loopback | Wasapi.EventCallback | Wasapi.AutoConvert | Wasapi.GoodResampler, 2000000, 0, ref format, IntPtr.Zero);
                    client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
                    Guid iid = typeof(IAudioCaptureClient).GUID;
                    IAudioCaptureClient capture = (IAudioCaptureClient)client.GetService(ref iid);
                    float[] data = new float[960];
                    WaitHandle[] waits = new WaitHandle[] { stop, ready };
                    client.Start();
                    int checkedAt = Environment.TickCount;
                    while (WaitHandle.WaitAny(waits, 20) != 0)
                    {
                        while (capture.GetNextPacketSize() > 0)
                        {
                            IntPtr p;
                            int frames, flags;
                            long position, time;
                            if (capture.GetBuffer(out p, out frames, out flags, out position, out time) != 0) break;
                            if (data.Length < frames * 2) data = new float[frames * 2];
                            if ((flags & 2) != 0) Array.Clear(data, 0, frames * 2);
                            else Marshal.Copy(p, data, 0, frames * 2);
                            capture.ReleaseBuffer(frames);
                            heard(data, frames);
                        }
                        if (unchecked(Environment.TickCount - checkedAt) < 500) continue;
                        checkedAt = Environment.TickCount;
                        AudioDevice now = Wasapi.MainOutput();
                        if (now == null || now.Id != main.Id) break; // another output was chosen in Windows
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

    /// <summary>
    /// Stereo sound between two devices whose clocks differ slightly. Plays very slightly faster or slower to stay in step.
    /// Unlike JitterBuffer nothing gets lost or reordered here.
    /// </summary>
    public sealed class CopyBuffer
    {
        const int Size = 1 << 16, Mask = Size - 1; // 1.3 s
        const int MinBase = 600, MaxBase = 3840;   // 12.5 to 80 ms

        readonly object gate = new object();
        readonly float[] ring = new float[Size * 2];
        long written;
        double at, smooth;
        int baseFrames = MinBase, delayFrames, fade;
        bool playing, jumped;
        float lastLeft, lastRight;

        public int Underruns { get; private set; }

        /// <summary>Sound waiting to be played, in milliseconds.</summary>
        public int DepthMs { get { lock (gate) return playing ? (int)(smooth / 48) : 0; } }

        /// <summary>Extra delay in milliseconds, to line this output up with a slower one.</summary>
        public int DelayMs { set { lock (gate) delayFrames = Math.Max(0, Math.Min(1000, value)) * 48; } }

        public void Write(float[] stereo, int frames)
        {
            lock (gate)
                for (int i = 0; i < frames; i++, written++)
                {
                    int o = (int)(written & Mask) * 2;
                    ring[o] = stereo[2 * i];
                    ring[o + 1] = stereo[2 * i + 1];
                }
        }

        public void Read(float[] stereo, int frames)
        {
            lock (gate)
            {
                int target = baseFrames + delayFrames;
                double depth = written - at;
                if (!playing)
                {
                    if (written < target) { FadeOut(stereo, 0, frames); return; }
                    if (depth < target && at > 0) { FadeOut(stereo, 0, frames); return; }
                    Jump(target);
                    playing = true;
                }
                else if (Math.Abs(smooth - target) > 1440) Jump(target); // 30 ms off: the delay was changed, or a stall
                else smooth += (depth - smooth) * 0.01;

                // At most 0.2 % faster or slower: a thirtieth of a semitone.
                double ratio = 1 + Math.Max(-0.002, Math.Min(0.002, (smooth - target) * 0.00001));
                for (int i = 0; i < frames; i++)
                {
                    long n = (long)at;
                    if (n + 3 > written)
                    {
                        Underruns++;
                        playing = false;
                        baseFrames = Math.Min(MaxBase, baseFrames + 240);
                        FadeOut(stereo, i, frames);
                        return;
                    }
                    float t = (float)(at - n), left = Point(n, t, 0), right = Point(n, t, 1);
                    if (jumped) { stepLeft = lastLeft - left; stepRight = lastRight - right; fade = 240; jumped = false; }
                    if (fade > 0) { float k = fade-- / 240f; left += stepLeft * k; right += stepRight * k; }
                    stereo[2 * i] = lastLeft = left;
                    stereo[2 * i + 1] = lastRight = right;
                    at += ratio;
                }
            }
        }

        float stepLeft, stepRight;

        void Jump(int target)
        {
            at = Math.Max(1, written - target);
            smooth = target;
            jumped = true; // smooths the join
        }

        void FadeOut(float[] stereo, int from, int frames)
        {
            for (int i = from; i < frames; i++)
            {
                stereo[2 * i] = lastLeft *= 0.98f;
                stereo[2 * i + 1] = lastRight *= 0.98f;
            }
        }

        float Point(long n, float t, int channel)
        {
            float a = ring[(int)((n - 1) & Mask) * 2 + channel], b = ring[(int)(n & Mask) * 2 + channel];
            float c = ring[(int)((n + 1) & Mask) * 2 + channel], d = ring[(int)((n + 2) & Mask) * 2 + channel];
            float c1 = 0.5f * (c - a), c2 = a - 2.5f * b + 2f * c - 0.5f * d, c3 = 0.5f * (d - a) + 1.5f * (b - c);
            return ((c3 * t + c2) * t + c1) * t + b;
        }
    }

    /// <summary>What the user chose for one extra output.</summary>
    public sealed class CopyChoice
    {
        public bool On;
        public int Volume = 100, DelayMs;

        /// <summary>Hearing is not linear, so half the slider should sound about half as loud.</summary>
        public float Level { get { return Volume * Volume / 10000f; } }

        public override string ToString() { return (On ? 1 : 0) + "," + Volume + "," + DelayMs; }

        public static CopyChoice Parse(string s)
        {
            CopyChoice c = new CopyChoice();
            string[] p = s.Split(',');
            int volume, delay;
            if (p.Length != 3 || !int.TryParse(p[1], out volume) || !int.TryParse(p[2], out delay)) return c;
            c.On = p[0] == "1";
            c.Volume = Math.Max(0, Math.Min(100, volume));
            c.DelayMs = Math.Max(0, Math.Min(MaxDelay, delay));
            return c;
        }

        public const int MaxDelay = 500;
    }

    /// <summary>Copies the PC's sound to more headphones and speakers, and to the phone.</summary>
    public sealed class SoundSharer : IDisposable
    {
        public const string Phone = "phone";
        public delegate void SendToPhone(byte[] frame);

        sealed class Copy
        {
            public string Id;
            public CopyChoice Choice;
            public readonly CopyBuffer Buffer = new CopyBuffer();
            public AudioOutput Output;
        }

        readonly SendToPhone sendToPhone;
        readonly Dictionary<string, CopyChoice> choices;
        volatile Copy[] copies = new Copy[0];
        SystemSound source;

        // To the phone: delayed in a ring, then cut into 5 ms frames.
        readonly float[] line = new float[48000 * 2];
        int lineAt, frameAt;
        byte[] frame = new byte[JitterBuffer.FrameSamples * 4];
        /// <summary>Silences every copy. The Windows output is muted separately.</summary>
        public volatile bool Muted;
        volatile CopyChoice phone; // null while nothing goes to the phone

        public SoundSharer(Dictionary<string, CopyChoice> choices, SendToPhone sendToPhone)
        {
            this.choices = choices;
            this.sendToPhone = sendToPhone;
        }

        /// <summary>Opens and closes outputs to match the choices. Called often; does nothing if all is as it should be.</summary>
        public void Apply(List<AudioDevice> present, bool phoneReady)
        {
            AudioDevice main = Wasapi.MainOutput();
            string mainId = main == null ? null : main.Id;
            List<Copy> keep = new List<Copy>();
            foreach (AudioDevice d in present)
            {
                CopyChoice choice;
                if (d.Id == mainId || !choices.TryGetValue(d.Id, out choice) || !choice.On) continue;
                Copy copy = Array.Find(copies, delegate(Copy c) { return c.Id == d.Id; });
                if (copy == null) { copy = new Copy(); copy.Id = d.Id; copy.Choice = choice; }
                copy.Buffer.DelayMs = choice.DelayMs;
                keep.Add(copy);
            }
            Copy[] old = copies;
            copies = keep.ToArray();
            foreach (Copy c in old) if (!keep.Contains(c)) c.Output.Dispose();
            foreach (Copy c in keep) if (c.Output == null) Open(c);

            CopyChoice wanted;
            phone = phoneReady && choices.TryGetValue(Phone, out wanted) && wanted.On ? wanted : null;
            bool needed = phone != null || keep.Count > 0;
            if (needed && source == null) source = new SystemSound(Distribute);
            else if (!needed && source != null) { source.Dispose(); source = null; }
        }

        void Open(Copy c)
        {
            c.Output = new AudioOutput(c.Id, delegate(float[] b, int frames)
            {
                c.Buffer.Read(b, frames);
                SystemSound s = source;
                // Just became the Windows output: silent until Apply closes it, or it would hear itself.
                float level = Muted || s == null || s.MainId == c.Id ? 0 : c.Choice.Level;
                for (int i = 0; i < frames * 2; i++) b[i] *= level;
            }, 2);
        }

        public string Error(string id)
        {
            Copy c = Array.Find(copies, delegate(Copy x) { return x.Id == id; });
            return c == null || c.Output == null ? null : c.Output.Error;
        }

        /// <summary>Buffer figures of one output, for tests.</summary>
        public string Describe(string id)
        {
            Copy c = Array.Find(copies, delegate(Copy x) { return x.Id == id; });
            return c == null ? "not open" : c.Buffer.DepthMs + " ms waiting, " + c.Buffer.Underruns + " dropouts";
        }

        /// <summary>Runs on the capture thread.</summary>
        void Distribute(float[] stereo, int frames)
        {
            foreach (Copy c in copies) c.Buffer.Write(stereo, frames);
            CopyChoice choice = phone;
            if (choice == null) return;
            float level = Muted ? 0 : choice.Level * 32767f;
            int delay = choice.DelayMs * 48;
            for (int i = 0; i < frames; i++)
            {
                line[2 * lineAt] = stereo[2 * i];
                line[2 * lineAt + 1] = stereo[2 * i + 1];
                int from = (lineAt - delay + 48000) % 48000;
                lineAt = (lineAt + 1) % 48000;
                for (int channel = 0; channel < 2; channel++)
                {
                    short v = (short)(Math.Max(-1f, Math.Min(1f, line[2 * from + channel])) * level);
                    frame[frameAt++] = (byte)v;
                    frame[frameAt++] = (byte)(v >> 8);
                }
                if (frameAt < frame.Length) continue;
                sendToPhone(frame);
                frame = new byte[frame.Length]; // the old one is waiting to be sent
                frameAt = 0;
            }
        }

        public void Dispose()
        {
            if (source != null) source.Dispose();
            source = null;
            foreach (Copy c in copies) c.Output.Dispose();
            copies = new Copy[0];
        }
    }
}
