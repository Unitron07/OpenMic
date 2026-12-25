package org.openmic.app;

import java.util.Map;
import java.util.Random;
import java.util.TreeMap;

/** Runs on the PC: build.ps1 -Test. */
final class JitterBufferTest {
    private static final int FRAME = JitterBuffer.FRAME;
    private static int failures;

    private static void check(boolean ok, String what) {
        System.out.println((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) failures++;
    }

    private static byte[] tone(long n) {
        byte[] b = new byte[FRAME * 4];
        for (int i = 0; i < FRAME; i++) {
            double t = 2 * Math.PI * (n * FRAME + i) / 48000;
            short l = (short) (16000 * Math.sin(t * 1000)), r = (short) (8000 * Math.sin(t * 500));
            b[4 * i] = (byte) l; b[4 * i + 1] = (byte) (l >> 8);
            b[4 * i + 2] = (byte) r; b[4 * i + 3] = (byte) (r >> 8);
        }
        return b;
    }

    /** Packets up to lateMs late and one in lossEvery lost, for two minutes. Returns the largest click in the last minute. */
    private static int run(JitterBuffer j, double speed, double lateMs, int lossEvery) {
        Random random = new Random(1);
        TreeMap<Double, Long> arrivals = new TreeMap<>();
        for (long n = 0; n < 24000; n++)
            if (lossEvery == 0 || random.nextInt(lossEvery) != 0)
                arrivals.put(n * 5 / speed + lateMs * Math.pow(random.nextDouble(), 3) + n * 1e-9, n);
        short[] out = new short[FRAME * 2];
        int step = 0, worst = 0, a = 0, b = 0;
        for (Map.Entry<Double, Long> e : arrivals.entrySet()) {
            for (; step * 5 < e.getKey(); step++) {
                j.read(out);
                for (int i = 0; i < out.length; i += 2) {
                    if (step > 12000) worst = Math.max(worst, Math.abs(out[i] - 2 * a + b));
                    b = a;
                    a = out[i];
                }
            }
            j.put((int) (long) e.getValue(), tone(e.getValue()), 0);
        }
        return worst;
    }

    public static void main(String[] args) {
        for (double speed : new double[] {1, 1.0003, 0.9997}) {
            JitterBuffer j = new JitterBuffer();
            int click = run(j, speed, 1, 0); // a clean tone gives about 275
            check(click < 320 && j.lost == 0 && j.underruns <= 2 && j.depthMs() <= 30,
                    "steady, clock x" + speed + ": " + j.depthMs() + " ms, " + j.underruns + " dropouts, roughness " + click);
        }
        JitterBuffer late = new JitterBuffer();
        run(late, 1, 25, 0);
        check(late.underruns <= 12 && late.depthMs() < 70, "up to 25 ms late: " + late.depthMs() + " ms, " + late.underruns + " dropouts in 2 minutes");
        JitterBuffer lossy = new JitterBuffer();
        int click = run(lossy, 1, 2, 50);
        check(lossy.lost > 300 && click < 4700, "2 % lost: gaps are smoothed (" + click + "), " + lossy.depthMs() + " ms");
        if (failures > 0) System.exit(1);
    }
}
