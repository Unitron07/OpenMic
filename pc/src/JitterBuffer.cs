using System;

namespace OpenMic
{
    /// <summary>
    /// Turns packets that arrive unevenly, out of order or not at all into a steady stream.
    /// It also absorbs the small speed difference between the phone's clock and the PC's
    /// by playing very slightly faster or slower.
    /// </summary>
    public sealed class JitterBuffer
    {
        public const int FrameSamples = 240; // 5 ms at 48 kHz
        const int Slots = 256;
        const int MinTarget = 2, StartTarget = 4, MaxTarget = 40;
        const int DeclickSamples = 96;
        const int ShrinkWindow = 1600; // 8 s

        readonly object gate = new object();
        readonly short[][] slotData = new short[Slots][];
        readonly long[] slotSeq = new long[Slots];

        bool started, playing;
        long next, highest;
        int target = StartTarget, misses, goodFrames, late, spare = int.MaxValue;

        readonly float[] frame = new float[FrameSamples];
        int framePos = FrameSamples;
        float lastSample;
        float h0, h1, h2, h3;
        double phase, smoothDepth = StartTarget;

        public long Lost { get; private set; }
        public long Underruns { get; private set; }

        public JitterBuffer()
        {
            for (int i = 0; i < Slots; i++) { slotData[i] = new short[FrameSamples]; slotSeq[i] = -1; }
        }

        /// <summary>Audio currently waiting to be played, in milliseconds.</summary>
        public int DepthMs { get { lock (gate) return (int)(smoothDepth * FrameSamples / 48); } }

        public void Reset()
        {
            lock (gate)
            {
                started = playing = false;
                target = StartTarget;
                misses = goodFrames = late = 0;
                spare = int.MaxValue;
                Lost = Underruns = 0;
                smoothDepth = StartTarget;
                for (int i = 0; i < Slots; i++) slotSeq[i] = -1;
            }
        }

        public void Put(uint sequence, byte[] packet, int offset)
        {
            lock (gate)
            {
                long seq = sequence;
                if (!started || Math.Abs(seq - highest) >= Slots)
                {
                    for (int i = 0; i < Slots; i++) slotSeq[i] = -1;
                    started = true;
                    playing = false;
                    next = highest = seq;
                }
                else if (seq < next)
                {
                    if (playing) return; // too late to be useful
                    next = seq;
                }
                int s = (int)(seq % Slots);
                Buffer.BlockCopy(packet, offset, slotData[s], 0, FrameSamples * 2);
                slotSeq[s] = seq;
                if (seq > highest) highest = seq;
            }
        }

        public void Read(float[] output, int count)
        {
            lock (gate)
            {
                double depth = Depth();
                if (playing) smoothDepth += (depth - smoothDepth) * 0.02;
                // At most 0.5 % faster or slower, which is not audible on speech.
                double error = playing ? smoothDepth - target : 0;
                double ratio = 1.0 + Math.Max(-0.005, Math.Min(0.005, error * 0.002));

                for (int i = 0; i < count; i++)
                {
                    phase += ratio;
                    while (phase >= 1.0)
                    {
                        phase -= 1.0;
                        h0 = h1; h1 = h2; h2 = h3; h3 = NextSample();
                    }
                    output[i] = Hermite((float)phase);
                }
            }
        }

        double Depth()
        {
            if (!started) return 0;
            return Math.Max(0, highest - next + 1) + (FrameSamples - framePos) / (double)FrameSamples;
        }

        float Hermite(float t)
        {
            float c1 = 0.5f * (h2 - h0);
            float c2 = h0 - 2.5f * h1 + 2f * h2 - 0.5f * h3;
            float c3 = 0.5f * (h3 - h0) + 1.5f * (h1 - h2);
            return ((c3 * t + c2) * t + c1) * t + h1;
        }

        float NextSample()
        {
            if (framePos >= FrameSamples) LoadFrame();
            lastSample = frame[framePos++];
            return lastSample;
        }

        void LoadFrame()
        {
            framePos = 0;

            if (!playing)
            {
                if (!started || highest - next + 1 < target)
                {
                    Array.Clear(frame, 0, FrameSamples);
                    Declick();
                    return;
                }
                playing = true;
                next = highest - target + 1; // whatever piled up before this would only be delay
                smoothDepth = target;
                late = 0;
                misses = 1; // smooth the join from silence
            }

            // After a stall everything arrives at once. Small excess is worked off by playing slightly
            // faster, but anything that stays above 10 ms for a fifth of a second is skipped.
            late = highest - next + 1 > target + 2 ? late + 1 : 0;
            if (late > 40 || highest - next + 1 > target + 20)
            {
                next = highest - target + 1;
                smoothDepth = target;
                misses = Math.Max(misses, 1);
                late = 0;
            }

            int s = (int)(next % Slots);
            if (slotSeq[s] == next)
            {
                short[] d = slotData[s];
                for (int i = 0; i < FrameSamples; i++) frame[i] = d[i] / 32768f;
                if (misses > 0) Declick();
                misses = 0;
                next++;
                // Shrink only if there was always at least one frame to spare, so a steady network
                // gets a short delay and an unsteady one is not made to drop out again and again.
                spare = (int)Math.Min(spare, highest - next + 1);
                if (++goodFrames >= ShrinkWindow)
                {
                    if (spare >= 1 && target > MinTarget) target--;
                    goodFrames = 0;
                    spare = int.MaxValue;
                }
                return;
            }

            if (next <= highest) { Lost++; next++; }
            else if (misses == 0)
            {
                Underruns++;
                goodFrames = 0;
                spare = int.MaxValue;
                target = Math.Min(MaxTarget, target + 2);
            }

            // Fill the gap with the previous frame mirrored and fading out. Mirroring keeps the join smooth.
            misses++;
            Array.Reverse(frame);
            float level = misses > 1 ? 0.5f : 1f;
            for (int i = 0; i < FrameSamples; i++) frame[i] *= level * (1f - 0.5f * i / FrameSamples);
            Declick();
            if (misses > 12) playing = false;
        }

        /// <summary>Bridges a jump between the last sample played and the new frame.</summary>
        void Declick()
        {
            float jump = lastSample - frame[0];
            for (int i = 0; i < DeclickSamples; i++) frame[i] += jump * (1f - i / (float)DeclickSamples);
        }
    }
}
