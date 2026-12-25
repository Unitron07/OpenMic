package org.openmic.app;

/**
 * Turns stereo packets that arrive unevenly, out of order or not at all into a steady stream, and absorbs the small
 * speed difference between the PC's clock and the phone's. Works like JitterBuffer.cs in the PC app.
 */
final class JitterBuffer {
    static final int FRAME = Protocol.FRAME_SAMPLES;
    private static final int SLOTS = 256, MIN_TARGET = 3, START_TARGET = 5, MAX_TARGET = 40;
    private static final int DECLICK = 96, SHRINK_WINDOW = 1600; // 8 s

    private final byte[][] slots = new byte[SLOTS][FRAME * 4];
    private final long[] numbers = new long[SLOTS];
    private final float[] frame = new float[FRAME * 2];
    private final float[] h = new float[8]; // the last four samples of both channels
    private final float[] last = new float[2];
    private boolean started, playing;
    private long next, highest;
    private int target, misses, good, late, spare, position;
    private double phase, depth;
    int lost, underruns;

    JitterBuffer() { reset(); }

    synchronized void reset() {
        started = playing = false;
        target = START_TARGET;
        depth = target;
        misses = good = late = lost = underruns = 0;
        spare = Integer.MAX_VALUE;
        position = FRAME;
        java.util.Arrays.fill(numbers, -1);
    }

    synchronized int depthMs() { return (int) (depth * 5); }

    synchronized void put(int sequence, byte[] packet, int offset) {
        long n = sequence & 0xFFFFFFFFL;
        if (!started || Math.abs(n - highest) >= SLOTS) {
            java.util.Arrays.fill(numbers, -1);
            started = true;
            playing = false;
            next = highest = n;
        } else if (n < next) {
            if (playing) return; // too late to be useful
            next = n;
        }
        int s = (int) (n % SLOTS);
        System.arraycopy(packet, offset, slots[s], 0, FRAME * 4);
        numbers[s] = n;
        highest = Math.max(highest, n);
    }

    /** Fills the array with interleaved stereo samples. */
    synchronized void read(short[] out) {
        double now = started ? Math.max(0, highest - next + 1) + (FRAME - position) / (double) FRAME : 0;
        if (playing) depth += (now - depth) * 0.02;
        double error = playing ? depth - target : 0;
        double ratio = 1 + Math.max(-0.003, Math.min(0.003, error * 0.001));
        for (int i = 0; i < out.length; i += 2) {
            phase += ratio;
            while (phase >= 1) {
                phase -= 1;
                if (position >= FRAME) load();
                System.arraycopy(h, 2, h, 0, 6);
                h[6] = last[0] = frame[2 * position];
                h[7] = last[1] = frame[2 * position + 1];
                position++;
            }
            out[i] = point((float) phase, 0);
            out[i + 1] = point((float) phase, 1);
        }
    }

    private short point(float t, int c) {
        float a = h[c], b = h[c + 2], d = h[c + 4], e = h[c + 6];
        float c1 = 0.5f * (d - a), c2 = a - 2.5f * b + 2 * d - 0.5f * e, c3 = 0.5f * (e - a) + 1.5f * (b - d);
        return (short) Math.max(-32768, Math.min(32767, Math.round(((c3 * t + c2) * t + c1) * t + b)));
    }

    private void load() {
        position = 0;
        if (!playing) {
            if (!started || highest - next + 1 < target) {
                java.util.Arrays.fill(frame, 0);
                declick();
                return;
            }
            playing = true;
            next = highest - target + 1; // whatever piled up before this would only be delay
            depth = target;
            late = 0;
            misses = 1; // smooth the join from silence
        }
        // After a stall everything arrives at once. What stays above the target for long is skipped.
        late = highest - next + 1 > target + 2 ? late + 1 : 0;
        if (late > 40 || highest - next + 1 > target + 20) {
            next = highest - target + 1;
            depth = target;
            misses = Math.max(misses, 1);
            late = 0;
        }
        int s = (int) (next % SLOTS);
        if (numbers[s] == next) {
            byte[] d = slots[s];
            for (int i = 0; i < frame.length; i++) frame[i] = (short) (d[2 * i] & 255 | d[2 * i + 1] << 8);
            if (misses > 0) declick();
            misses = 0;
            next++;
            spare = (int) Math.min(spare, highest - next + 1);
            if (++good >= SHRINK_WINDOW) {
                if (spare >= 1 && target > MIN_TARGET) target--;
                good = 0;
                spare = Integer.MAX_VALUE;
            }
            return;
        }
        if (next <= highest) {
            lost++;
            next++;
        } else if (misses == 0) {
            underruns++;
            good = 0;
            spare = Integer.MAX_VALUE;
            target = Math.min(MAX_TARGET, target + 2);
        }
        // Fill the gap with the previous frame, mirrored and fading out.
        misses++;
        float level = misses > 1 ? 0.5f : 1;
        for (int i = 0; i < FRAME / 2; i++)
            for (int c = 0; c < 2; c++) {
                int a = 2 * i + c, b = 2 * (FRAME - 1 - i) + c;
                float x = frame[a];
                frame[a] = frame[b];
                frame[b] = x;
            }
        for (int i = 0; i < frame.length; i++) frame[i] *= level * (1 - 0.5f * i / frame.length);
        declick();
        if (misses > 12) playing = false;
    }

    /** Bridges a jump between the last sample played and the new frame. */
    private void declick() {
        for (int c = 0; c < 2; c++) {
            float jump = last[c] - frame[c];
            for (int i = 0; i < DECLICK; i++) frame[2 * i + c] += jump * (1 - i / (float) DECLICK);
        }
    }
}
