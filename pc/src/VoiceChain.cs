using System;

namespace OpenMic
{
    /// <summary>
    /// Voice processing in the usual order: low cut, noise gate, gain, compressor, limiter.
    /// Settings may change at any time from another thread.
    /// </summary>
    public sealed class VoiceChain
    {
        public const int GateOff = -70;
        const float Rate = 48000f;

        public volatile int GainDb;
        public volatile int GateDb = GateOff;
        public volatile bool LowCut, EvenOut;

        /// <summary>Loudest input since last read, before gain, so it can be compared with the gate setting.</summary>
        public volatile float InputPeak;

        // Butterworth high-pass, 90 Hz
        readonly float b0, b1, b2, a1, a2;
        float x1, x2, y1, y2;

        float gateEnvelope, gateGain = 1f, level, limiter = 1f, gain = 1f;
        int hold;

        static readonly float FastRelease = Smooth(0.02f), GateOpen = Smooth(0.002f), GateClose = Smooth(0.08f);
        static readonly float CompressAttack = Smooth(0.005f), CompressRelease = Smooth(0.15f);
        static readonly float LimitRelease = Smooth(0.08f), GainGlide = Smooth(0.01f);
        static readonly float Ceiling = Linear(-1f);

        public VoiceChain()
        {
            double w = 2 * Math.PI * 90 / Rate, cos = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha;
            b0 = b2 = (float)((1 + cos) / 2 / a0);
            b1 = (float)(-(1 + cos) / a0);
            a1 = (float)(-2 * cos / a0);
            a2 = (float)((1 - alpha) / a0);
        }

        static float Smooth(float seconds) { return 1f - (float)Math.Exp(-1 / (seconds * Rate)); }
        public static float Linear(float db) { return (float)Math.Pow(10, db / 20); }
        public static float Decibels(float linear) { return linear <= 0.00001f ? -100f : (float)(20 * Math.Log10(linear)); }

        public void Process(float[] x, int count)
        {
            bool lowCut = LowCut, evenOut = EvenOut, gated = GateDb > GateOff;
            float open = Linear(GateDb), close = Linear(GateDb - 5), wantedGain = Linear(GainDb), peak = InputPeak;

            for (int i = 0; i < count; i++)
            {
                float v = x[i];

                // The filter always runs, so switching it on does not click.
                float y = b0 * v + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                if (Math.Abs(y) < 1e-15f) y = 0; // avoids very slow denormal numbers in silence
                x2 = x1; x1 = v; y2 = y1; y1 = y;
                if (lowCut) v = y;

                float size = Math.Abs(v);
                if (size > peak) peak = size;

                gateEnvelope = size > gateEnvelope ? size : gateEnvelope + (size - gateEnvelope) * FastRelease;
                if (!gated || gateEnvelope >= open) hold = (int)(Rate * 0.2f);
                else if (gateEnvelope >= close && hold > 0) { } // between the two levels: stay as it is
                else if (hold > 0) hold--;
                gateGain += hold > 0 ? (1f - gateGain) * GateOpen : -gateGain * GateClose;

                gain += (wantedGain - gain) * GainGlide;
                v *= gateGain * gain;

                size = Math.Abs(v);
                level += (size - level) * (size > level ? CompressAttack : CompressRelease);
                if (evenOut)
                {
                    // 3:1 above -26 dB, then 8 dB of make-up gain
                    float over = Decibels(level) + 26f;
                    v *= Linear((over > 0 ? -over * 2f / 3f : 0f) + 8f);
                }

                // Always on: catches peaks instantly so that gain can never cause harsh clipping.
                size = Math.Abs(v);
                float allowed = size > Ceiling ? Ceiling / size : 1f;
                limiter = allowed < limiter ? allowed : limiter + (allowed - limiter) * LimitRelease;
                x[i] = v * limiter;
            }
            InputPeak = peak;
        }
    }
}
