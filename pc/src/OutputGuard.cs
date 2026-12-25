using System;
using System.Collections.Generic;

namespace OpenMic
{
    /// <summary>
    /// When headphones disconnect, Windows can move on to the virtual cable, and everything the PC plays ends up in the
    /// microphone. This picks a real output instead, and goes back when the headphones return.
    /// </summary>
    public static class OutputGuard
    {
        /// <param name="now">What Windows uses at the moment.</param>
        /// <param name="main">The real output used last, kept between runs.</param>
        /// <param name="standIn">The output chosen here in its place, or empty.</param>
        /// <returns>The output to switch to, or null.</returns>
        public static AudioDevice Decide(AudioDevice now, List<AudioDevice> real, ref string main, ref string standIn)
        {
            if (now == null) return null;
            string wanted = main;
            AudioDevice back = real.Find(delegate(AudioDevice d) { return d.Id == wanted; });
            if (now.IsCable)
            {
                // With the real output still there, someone chose the cable on purpose.
                if (main == "" || back != null || real.Count == 0) return null;
                AudioDevice best = real[0];
                foreach (AudioDevice d in real) if (Rank(d) < Rank(best)) best = d;
                standIn = best.Id;
                return best;
            }
            if (!now.Real) return null;
            if (now.Id == standIn)
            {
                if (back == null) return null;
                standIn = "";
                return back;
            }
            standIn = "";
            main = now.Id;
            return null;
        }

        static int Rank(AudioDevice d)
        {
            return d.Shape == 3 || d.Shape == 5 ? 0 : d.Shape == 1 ? 1 : d.Shape == 9 ? 2 : 3; // headphones, speakers, monitor, others
        }
    }
}
