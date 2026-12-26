package org.openmic.app;

import android.content.Context;
import android.media.AudioAttributes;
import android.media.AudioDeviceInfo;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;
import android.os.Build;
import android.os.Process;

/**
 * Plays the PC's sound. With the microphone on and no headphones, it plays as if in a call, because phones only cancel
 * the echo of their own loudspeaker reliably in that mode. That can be switched off for better sound.
 */
final class Speaker {
    private final AudioManager audio;
    private final JitterBuffer jitter = new JitterBuffer();
    private final Thread thread;
    private volatile boolean stopped, echo, audible;
    private volatile long heardAt = -10000;
    private boolean inCall;
    volatile boolean muted;
    volatile float peak;

    Speaker(Context c) {
        audio = c.getSystemService(AudioManager.class);
        thread = new Thread(this::run, "speaker");
        thread.start();
    }

    /** True while the loudspeaker could be heard by the microphone. */
    boolean audibleToMicrophone() { return audible; }

    /** True while that echo has to be removed. */
    boolean needsEchoCancelling() { return echo; }

    private boolean wantsCall() {
        audible = MicService.useMic && !headphones();
        return audible && MicService.cancelEcho;
    }

    boolean playing() { return MicService.useSpeaker && now() - heardAt < 1000; }

    void put(int sequence, byte[] packet, int offset) {
        jitter.put(sequence, packet, offset);
        heardAt = now();
    }

    void stop() {
        stopped = true;
        thread.interrupt();
        try {
            thread.join(1000);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    private static long now() { return android.os.SystemClock.elapsedRealtime(); }

    private void run() {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO);
        while (!stopped) {
            if (!playing()) {
                echo = audible = false;
                try {
                    Thread.sleep(50);
                } catch (InterruptedException e) {
                    return;
                }
                continue;
            }
            boolean call = wantsCall();
            echo = call;
            try {
                play(call);
            } catch (IllegalStateException | IllegalArgumentException | UnsupportedOperationException e) {
                android.util.Log.w("OpenMic", "Cannot play", e);
                try { Thread.sleep(1000); } catch (InterruptedException i) { return; }
            } finally {
                if (inCall) callMode(false);
            }
        }
    }

    /** Plays until the sound stops, headphones are plugged in or out, or the microphone or echo cancellation is switched. */
    private void play(boolean call) {
        boolean mic = MicService.useMic;
        if (call) callMode(true);
        int burst = burst(), minimum = AudioTrack.getMinBufferSize(Protocol.SAMPLE_RATE, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_16BIT);
        AudioTrack track = new AudioTrack.Builder()
                .setAudioAttributes(new AudioAttributes.Builder()
                        .setUsage(call ? AudioAttributes.USAGE_VOICE_COMMUNICATION : AudioAttributes.USAGE_MEDIA)
                        .setContentType(call ? AudioAttributes.CONTENT_TYPE_SPEECH : AudioAttributes.CONTENT_TYPE_MUSIC).build())
                .setAudioFormat(new AudioFormat.Builder().setSampleRate(Protocol.SAMPLE_RATE)
                        .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                .setBufferSizeInBytes(Math.max(minimum, burst * 4 * 4))
                .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
                .build();
        try {
            // Start with a short buffer and lengthen it only if this phone cannot keep up.
            int size = track.setBufferSizeInFrames(Math.max(burst * 2, JitterBuffer.FRAME * 2)), underruns = 0;
            jitter.reset();
            track.play();
            short[] samples = new short[JitterBuffer.FRAME * 2];
            long checkedAt = now();
            while (!stopped && playing()) {
                jitter.read(samples);
                int max = 0;
                for (int i = 0; i < samples.length; i++) {
                    if (muted) samples[i] = 0;
                    max = Math.max(max, Math.abs(samples[i]));
                }
                peak = Math.max(peak, max / 32768f);
                if (track.write(samples, 0, samples.length) < 0) return; // the output went away; open it again
                if (MicService.useMic != mic) return;
                if (now() - checkedAt < 500) continue;
                checkedAt = now();
                int missed = track.getUnderrunCount();
                if (missed > underruns) size = track.setBufferSizeInFrames(size + burst);
                underruns = missed;
                if (wantsCall() != call) return;
            }
        } finally {
            track.release();
        }
    }

    private int burst() {
        try {
            return Math.max(48, Integer.parseInt(audio.getProperty(AudioManager.PROPERTY_OUTPUT_FRAMES_PER_BUFFER)));
        } catch (NumberFormatException e) {
            return 240;
        }
    }

    private boolean headphones() {
        for (AudioDeviceInfo d : audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS))
            switch (d.getType()) {
                case AudioDeviceInfo.TYPE_WIRED_HEADPHONES:
                case AudioDeviceInfo.TYPE_WIRED_HEADSET:
                case AudioDeviceInfo.TYPE_USB_HEADSET:
                case AudioDeviceInfo.TYPE_BLUETOOTH_A2DP:
                case AudioDeviceInfo.TYPE_BLE_HEADSET:
                case AudioDeviceInfo.TYPE_HEARING_AID:
                    return true;
                default:
            }
        return false;
    }

    @SuppressWarnings("deprecation") // the only way before Android 12
    private void callMode(boolean on) {
        inCall = on;
        audio.setMode(on ? AudioManager.MODE_IN_COMMUNICATION : AudioManager.MODE_NORMAL);
        if (Build.VERSION.SDK_INT < 31) {
            audio.setSpeakerphoneOn(on);
            return;
        }
        audio.clearCommunicationDevice();
        if (!on) return;
        for (AudioDeviceInfo d : audio.getAvailableCommunicationDevices()) // otherwise it plays on the earpiece
            if (d.getType() == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER) audio.setCommunicationDevice(d);
    }
}
