using System;

namespace OpenMic
{
    /// <summary>
    /// Voice processing in the usual order: low cut, noise gate, gain, equalizer, compressor, de-esser, limiter.
    /// Settings may change at any time from another thread.
    /// </summary>
    public sealed class VoiceChain
    {
        /// <summary>Equalizer presets. The settings file stores the position in this list.</summary>
        public static readonly string[] EqNames = { "Off", "Natural", "Warm", "Clear" };

        static readonly Biquad[][] Presets =
        {
            new Biquad[0],
            // Natural: less boxiness from the room, a little air
            new Biquad[] { Biquad.Peak(350, -2.5, 1.0), Biquad.HighShelf(8000, 2) },
            // Warm: fuller, softer top
            new Biquad[] { Biquad.LowShelf(200, 3.5), Biquad.Peak(3500, -1.5, 0.8), Biquad.HighShelf(9000, -2) },
            // Clear: less mud, more of the range that makes words easy to understand
            new Biquad[] { Biquad.LowShelf(180, -3), Biquad.Peak(350, -2.5, 1.0), Biquad.Peak(3500, 3.5, 0.8), Biquad.HighShelf(9000, 2.5) },
        };

        public const int GateOff = -70;
        const float Rate = 48000f;

        public volatile int GainDb;
        public volatile int GateDb = GateOff;
        public volatile bool LowCut, EvenOut, SoftenS;
        public volatile int Eq;

        /// <summary>Loudest input since last read, before gain, so it can be compared with the gate setting.</summary>
        public volatile float InputPeak;

        Biquad rumble = Biquad.HighPass(90), sibilance = Biquad.HighPass(5500);
        Biquad[] eq = new Biquad[0];
        int eqInUse;
        float harsh, whole, soften = 1f, below;

        float gateEnvelope, gateGain = 1f, level, limiter = 1f, gain = 1f;
        int hold;

        static readonly float FastRelease = Smooth(0.02f), GateOpen = Smooth(0.002f), GateClose = Smooth(0.08f);
        static readonly float CompressAttack = Smooth(0.005f), CompressRelease = Smooth(0.15f);
        static readonly float LimitRelease = Smooth(0.08f), GainGlide = Smooth(0.01f);
        static readonly float EssAttack = Smooth(0.001f), EssRelease = Smooth(0.03f);
        static readonly float SplitAt3500 = Smooth((float)(1 / (2 * Math.PI * 3500)));
        static readonly float Ceiling = Linear(-1f);

        static float Smooth(float seconds) { return 1f - (float)Math.Exp(-1 / (seconds * Rate)); }
        public static float Linear(float db) { return (float)Math.Pow(10, db / 20); }
        public static float Decibels(float linear) { return linear <= 0.00001f ? -100f : (float)(20 * Math.Log10(linear)); }

        public void Process(float[] x, int count)
        {
            bool lowCut = LowCut, evenOut = EvenOut, softenS = SoftenS, gated = GateDb > GateOff;
            if (Eq != eqInUse)
            {
                eqInUse = Eq;
                eq = (Biquad[])Presets[Math.Max(0, Math.Min(Presets.Length - 1, eqInUse))].Clone();
            }
            float open = Linear(GateDb), close = Linear(GateDb - 5), wantedGain = Linear(GainDb), peak = InputPeak;

            for (int i = 0; i < count; i++)
            {
                float v = x[i];

                // The filter always runs, so switching it on does not click.
                float y = rumble.Next(v);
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
                for (int b = 0; b < eq.Length; b++) v = eq[b].Next(v);

                size = Math.Abs(v);
                level += (size - level) * (size > level ? CompressAttack : CompressRelease);
                if (evenOut)
                {
                    // 3:1 above -26 dB, then 8 dB of make-up gain
                    float over = Decibels(level) + 26f;
                    v *= Linear((over > 0 ? -over * 2f / 3f : 0f) + 8f);
                }

                // Turns down the top end only while it makes up most of the sound, as it does in "s" and "sh".
                // Comparing the two makes it work the same for quiet and loud speech.
                float top = sibilance.Next(v);
                size = Math.Abs(top);
                harsh += (size - harsh) * (size > harsh ? EssAttack : EssRelease);
                size = Math.Abs(v);
                whole += (size - whole) * (size > whole ? EssAttack : EssRelease);
                float wantedSoften = !softenS || harsh <= 0.35f * whole ? 1f : Math.Max(0.3f, 0.35f * whole / harsh);
                soften += (wantedSoften - soften) * EssAttack;
                below += (v - below) * SplitAt3500; // what is left above this is in step with v, so it subtracts cleanly
                v -= (v - below) * (1f - soften);

                // Always on: catches peaks instantly so that gain can never cause harsh clipping.
                size = Math.Abs(v);
                float allowed = size > Ceiling ? Ceiling / size : 1f;
                limiter = allowed < limiter ? allowed : limiter + (allowed - limiter) * LimitRelease;
                x[i] = v * limiter;
            }
            InputPeak = peak;
        }
    }

    /// <summary>One second-order filter (Audio EQ Cookbook, Robert Bristow-Johnson).</summary>
    struct Biquad
    {
        float b0, b1, b2, a1, a2, x1, x2, y1, y2;

        public float Next(float x)
        {
            float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            if (Math.Abs(y) < 1e-15f) y = 0; // avoids very slow denormal numbers in silence
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            return y;
        }

        static Biquad Make(double b0, double b1, double b2, double a0, double a1, double a2)
        {
            Biquad f = new Biquad();
            f.b0 = (float)(b0 / a0); f.b1 = (float)(b1 / a0); f.b2 = (float)(b2 / a0);
            f.a1 = (float)(a1 / a0); f.a2 = (float)(a2 / a0);
            return f;
        }

        public static Biquad HighPass(double hz)
        {
            double w = 2 * Math.PI * hz / 48000, c = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2);
            return Make((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + alpha, -2 * c, 1 - alpha);
        }

        public static Biquad Peak(double hz, double db, double q)
        {
            double a = Math.Pow(10, db / 40), w = 2 * Math.PI * hz / 48000, c = Math.Cos(w), alpha = Math.Sin(w) / (2 * q);
            return Make(1 + alpha * a, -2 * c, 1 - alpha * a, 1 + alpha / a, -2 * c, 1 - alpha / a);
        }

        public static Biquad LowShelf(double hz, double db) { return Shelf(hz, db, 1); }
        public static Biquad HighShelf(double hz, double db) { return Shelf(hz, db, -1); }

        static Biquad Shelf(double hz, double db, int side)
        {
            double a = Math.Pow(10, db / 40), w = 2 * Math.PI * hz / 48000, c = side * Math.Cos(w);
            double r = Math.Sqrt(2 * a) * Math.Sin(w); // slope 1
            return Make(a * (a + 1 - (a - 1) * c + r), side * 2 * a * (a - 1 - (a + 1) * c), a * (a + 1 - (a - 1) * c - r),
                a + 1 + (a - 1) * c + r, side * -2 * (a - 1 + (a + 1) * c), a + 1 + (a - 1) * c - r);
        }
    }
}
