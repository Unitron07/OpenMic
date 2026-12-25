package org.openmic.app;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.media.audiofx.AcousticEchoCanceler;
import android.net.wifi.WifiManager;
import android.os.BatteryManager;
import android.os.Build;
import android.os.IBinder;
import android.os.PowerManager;
import android.os.Process;
import android.util.Base64;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.Arrays;

/** Streams the microphone to one PC and plays that PC's sound, also while the screen is off. */
public final class MicService extends Service {
    static final String ACTION_STOP = "org.openmic.app.STOP";
    static final String EXTRA_ADDRESS = "address", EXTRA_NAME = "name";

    enum State { IDLE, CONNECTING, WAITING_FOR_APPROVAL, STREAMING, BLOCKED, BUSY, PC_CHANGED, MIC_ERROR }

    // Read by the activity, which lives in the same process.
    static volatile State state = State.IDLE;
    static volatile String pcName = "";
    static volatile boolean muted;
    static volatile float peak;
    static volatile boolean overUsb;
    /** False when the phone is only used as a speaker. */
    static volatile boolean useMic = true;
    static volatile boolean playing;
    /** Can be changed at any time. */
    static volatile boolean cancelEcho = true;
    /** True while the microphone could hear the PC's sound from the loudspeaker. */
    static volatile boolean echoPossible;
    /** Round trip to the PC in milliseconds, or a negative number while unknown. */
    static volatile float ping = -1;

    private static final String CHANNEL = "streaming";
    private static final int NOTIFICATION = 1;

    private Stream stream;
    private PowerManager.WakeLock wakeLock;
    private WifiManager.WifiLock wifiLock, fastWifiLock;

    static SharedPreferences preferences(Context c) {
        return c.getSharedPreferences("openmic", MODE_PRIVATE);
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null || ACTION_STOP.equals(intent.getAction())) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (stream != null) stream.stop();
        pcName = intent.getStringExtra(EXTRA_NAME);
        muted = false;
        overUsb = Link.USB.equals(intent.getStringExtra(EXTRA_ADDRESS));
        ping = -1;
        useMic = preferences(this).getBoolean("mic", true);
        cancelEcho = preferences(this).getBoolean("echo", true);
        state = State.CONNECTING;
        startForeground(NOTIFICATION, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK
                | (useMic ? ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE : 0));
        holdLocks();
        stream = new Stream(intent.getStringExtra(EXTRA_ADDRESS));
        return START_NOT_STICKY;
    }

    @Override public void onDestroy() {
        if (stream != null) stream.stop();
        if (wakeLock != null) wakeLock.release();
        if (wifiLock != null) wifiLock.release();
        if (fastWifiLock != null) fastWifiLock.release();
        state = State.IDLE;
        peak = 0;
        playing = echoPossible = false;
        super.onDestroy();
    }

    private void holdLocks() {
        if (wakeLock != null) return;
        wakeLock = getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "openmic:stream");
        wakeLock.acquire();
        wifiLock = getSystemService(WifiManager.class).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "openmic:stream");
        wifiLock.acquire();
        // Stops Wi-Fi power saving completely, but Android only honours it while the app is on screen.
        fastWifiLock = getSystemService(WifiManager.class).createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "openmic:fast");
        fastWifiLock.acquire();
    }

    private Notification notification() {
        NotificationManager m = getSystemService(NotificationManager.class);
        m.createNotificationChannel(new NotificationChannel(CHANNEL, "Connected to a PC", NotificationManager.IMPORTANCE_LOW));
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 1,
                new Intent(this, MicService.class).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE);
        return new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.mic)
                .setContentTitle("OpenMic is on")
                .setContentText((useMic ? "Microphone for " : "Speaker for ") + pcName)
                .setContentIntent(open)
                .setOngoing(true)
                .addAction(new Notification.Action.Builder(null, "Stop", stop).build())
                .build();
    }

    /** Random identity created on first use, so the PC can remember this phone. */
    private byte[] token() {
        SharedPreferences p = preferences(this);
        String saved = p.getString("token", null);
        if (saved != null) return Base64.decode(saved, Base64.NO_WRAP);
        byte[] t = new byte[16];
        new SecureRandom().nextBytes(t);
        p.edit().putString("token", Base64.encodeToString(t, Base64.NO_WRAP)).apply();
        return t;
    }

    private final class Stream {
        private final String address, wanted = pcName;
        private final byte[] hello;
        private final boolean processed = preferences(MicService.this).getBoolean("noise", true);
        private volatile boolean stopped;
        private volatile byte[] session;
        /** 1, or 2 for version 1.0 of the PC app, which only takes 10 ms packets. */
        private volatile int framesPerPacket = 1;
        private volatile Link link;
        private final boolean mic = useMic;
        private Speaker speaker;
        private long helloAt;
        private int answers;
        private final MuteSync mute = new MuteSync();
        private byte[] muteSession;

        Stream(String address) {
            this.address = address;
            byte[] name = Protocol.utf8(Build.MODEL);
            hello = Protocol.packet(Protocol.HELLO, 16 + name.length).put(token()).put(name).array();
            new Thread(this::control, "control").start();
        }

        void stop() {
            stopped = true;
        }

        private void set(State s) {
            if (!stopped) state = s;
        }

        /** Keeps a link to the PC open, opening a new one whenever it breaks, until stopped. */
        private void control() {
            Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO);
            speaker = new Speaker(MicService.this, mic);
            Thread capture = new Thread(this::capture, "capture");
            if (mic) capture.start();
            while (!stopped) {
                try (Link l = Link.open(address, 500)) {
                    // The cable needs no encryption: nobody else can listen in on it.
                    Link safe = overUsb ? l : SecureLink.open(MicService.this, l, () -> stopped, wanted, KnownPcs.all(MicService.this).get(address));
                    if (safe == null) break;
                    link = safe;
                    talk(safe);
                } catch (SecureLink.PcChanged e) {
                    session = null;
                    set(State.PC_CHANGED);
                    stopped = true;
                } catch (IOException e) {
                    session = null;
                    if (state != State.MIC_ERROR) set(State.CONNECTING);
                    pause(500);
                }
                link = null;
            }
            speaker.stop();
            try {
                capture.join(1000);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
        }

        /** Says hello every half second, which also keeps the session alive, and follows the PC's answers. */
        private void talk(Link l) throws IOException {
            boolean remembered = false;
            l.send(Protocol.packet(Protocol.DISCOVER, 0).array(), Protocol.HEADER); // learns the name behind a typed address
            byte[] buffer = new byte[2048];
            long lastAnswer = System.currentTimeMillis(), nextHello = 0;
            while (!stopped) {
                long now = System.currentTimeMillis();
                if (now >= nextHello) {
                    helloAt = System.nanoTime();
                    try {
                        l.send(hello, hello.length);
                    } catch (IOException e) {
                        if (overUsb) throw e; // the cable is out; Wi-Fi often comes back by itself
                    }
                    nextHello = now + 500;
                }
                if (now - lastAnswer > 3000 && !overUsb) throw new IOException("No answer"); // agrees on a new key, too
                if (now - lastAnswer > 3000 && state != State.MIC_ERROR) {
                    session = null;
                    set(State.CONNECTING);
                }
                int length = l.receive(buffer);
                if (Protocol.typeOf(buffer, length) == Protocol.MUTE) {
                    if (mic && isCurrent(buffer, length, Protocol.HEADER + Protocol.SESSION + 5)) {
                        int o = Protocol.HEADER + Protocol.SESSION;
                        synchronized (mute) {
                            boolean behind = mute.receive(ByteBuffer.wrap(buffer).getInt(o), buffer[o + 4] != 0, muted);
                            muted = mute.muted;
                            sendMute(l, behind);
                        }
                    }
                    continue;
                }
                if (Protocol.typeOf(buffer, length) == Protocol.SOUND) {
                    sound(buffer, length);
                    continue;
                }
                playing = speaker.playing();
                echoPossible = speaker.audibleToMicrophone();
                if (Protocol.typeOf(buffer, length) == Protocol.ANNOUNCE) {
                    pcName = new String(buffer, Protocol.HEADER, length - Protocol.HEADER, StandardCharsets.UTF_8);
                    remembered = false;
                    continue;
                }
                if (length < Protocol.HEADER + 1 + Protocol.SESSION || Protocol.typeOf(buffer, length) != Protocol.STATUS) continue;
                lastAnswer = System.currentTimeMillis();
                if (helloAt != 0) {
                    float ms = (System.nanoTime() - helloAt) / 1e6f;
                    ping = ping < 0 ? ms : ping + (ms - ping) * 0.3f;
                    helloAt = 0;
                }
                framesPerPacket = length > Protocol.HEADER + 1 + Protocol.SESSION ? 1 : 2;
                boolean accepted = buffer[Protocol.HEADER] == Protocol.ACCEPTED;
                if (accepted && !overUsb && !remembered) SecureLink.check(MicService.this, pcName, l instanceof SecureLink ? ((SecureLink) l).pcKey : null);
                handle(buffer);
                byte[] id = session;
                if (id != null && !remembered) {
                    KnownPcs.remember(MicService.this, address, pcName);
                    if (l instanceof SecureLink) SecureLink.pin(MicService.this, pcName, ((SecureLink) l).pcKey);
                    preferences(MicService.this).edit().putString("last", pcName).apply();
                    remembered = true;
                }
                if (id != null && mic) sendMute(l, true); // repeated in case one gets lost
                if (id != null && answers++ % 2 == 0) l.send(info(id), Protocol.HEADER + Protocol.SESSION + 5);
            }
            byte[] last = session;
            session = null;
            if (last != null) l.send(Protocol.packet(Protocol.BYE, Protocol.SESSION).put(last).array(), Protocol.HEADER + Protocol.SESSION);
        }

        /** Tells the PC about a change here, or in any case if forced. */
        private void sendMute(Link l, boolean force) {
            byte[] id = session;
            if (id == null || l == null) return;
            byte[] packet;
            synchronized (mute) {
                if (!Arrays.equals(id, muteSession)) {
                    muteSession = id;
                    mute.start(muted);
                    force = true;
                }
                if (!mute.changed(muted) && !force) return;
                packet = Protocol.packet(Protocol.MUTE, Protocol.SESSION + 5).put(id)
                        .putInt(mute.revision).put((byte) (mute.muted ? 1 : 0)).array();
            }
            try {
                l.send(packet, packet.length);
            } catch (IOException e) {
                // Sent again within half a second.
            }
        }

        private boolean isCurrent(byte[] p, int length, int expected) {
            byte[] id = session;
            if (id == null || length < expected) return false;
            for (int i = 0; i < id.length; i++) if (p[Protocol.HEADER + i] != id[i]) return false;
            return true;
        }

        /** Figures for the PC's connection display. */
        @SuppressWarnings("deprecation") // the replacement needs a callback and gives the same number
        private byte[] info(byte[] id) {
            int battery = getSystemService(BatteryManager.class).getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY);
            int signal = getSystemService(WifiManager.class).getConnectionInfo().getRssi();
            int tenths = ping < 0 ? 0xFFFF : Math.min(0xFFFE, Math.round(ping * 10));
            return Protocol.packet(Protocol.INFO, Protocol.SESSION + 5).put(id)
                    .put((byte) (battery >= 0 && battery <= 100 ? battery : 255))
                    .put((byte) (signal > -127 && signal < 0 ? signal : 0))
                    .putShort((short) tenths)
                    .put((byte) 1) // can play sound
                    .array();
        }

        private void sound(byte[] p, int length) {
            int o = Protocol.HEADER + Protocol.SESSION;
            int expected = o + 4 + JitterBuffer.FRAME * 4;
            if (length != expected || !isCurrent(p, length, expected)) return;
            speaker.put(ByteBuffer.wrap(p).getInt(o), p, o + 4);
            if (mic) return;
            speaker.muted = muted;
            peak = Math.max(peak, speaker.peak);
            speaker.peak = 0;
        }

        private void handle(byte[] p) {
            byte code = p[Protocol.HEADER];
            if (code != Protocol.ACCEPTED) session = null;
            if (state == State.MIC_ERROR) return;
            switch (code) {
                case Protocol.ACCEPTED:
                    byte[] id = new byte[Protocol.SESSION];
                    System.arraycopy(p, Protocol.HEADER + 1, id, 0, id.length);
                    if (!Arrays.equals(id, session)) session = id;
                    set(State.STREAMING);
                    break;
                case Protocol.PENDING: set(State.WAITING_FOR_APPROVAL); break;
                case Protocol.BUSY: set(State.BUSY); break;
                case Protocol.DENIED:
                    set(State.BLOCKED);
                    stopped = true; // do not keep asking someone who said no
                    break;
                default: break;
            }
        }

        private void capture() {
            Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO);
            try {
                // Opened again whenever the loudspeaker starts or stops being audible to it.
                while (!stopped && record(speaker.needsEchoCancelling())) { }
            } catch (SecurityException | IllegalArgumentException | IllegalStateException e) {
                set(State.MIC_ERROR);
            }
        }

        private int sequence;

        /** Returns true to be called again with another setting. */
        private boolean record(boolean echo) {
            int minimum = AudioRecord.getMinBufferSize(Protocol.SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
            // VOICE_COMMUNICATION turns on the phone's own noise and echo reduction.
            // VOICE_PERFORMANCE is the raw microphone with the least delay.
            AudioRecord record = new AudioRecord(
                    processed || echo ? MediaRecorder.AudioSource.VOICE_COMMUNICATION : MediaRecorder.AudioSource.VOICE_PERFORMANCE,
                    Protocol.SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT,
                    Math.max(minimum, Protocol.FRAME_SAMPLES * 2 * 8));
            AcousticEchoCanceler canceler = null;
            try {
                if (echo && AcousticEchoCanceler.isAvailable()) { // usually on already with this source
                    canceler = AcousticEchoCanceler.create(record.getAudioSessionId());
                    if (canceler != null) canceler.setEnabled(true);
                }
                record.startRecording();
                if (record.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING) {
                    set(State.MIC_ERROR);
                    return false;
                }
                short[] samples = new short[Protocol.FRAME_SAMPLES];
                ByteBuffer packet = Protocol.packet(Protocol.AUDIO, Protocol.SESSION + 4 + samples.length * 2 * 2);
                int frames = 0;
                while (!stopped) {
                    if (speaker.needsEchoCancelling() != echo) return true;
                    int have = 0;
                    while (have < samples.length) {
                        int n = record.read(samples, have, samples.length - have);
                        if (n <= 0) {
                            set(State.MIC_ERROR);
                            return false;
                        }
                        have += n;
                    }
                    boolean silent = muted;
                    sendMute(link, false);
                    int max = 0;
                    for (int i = 0; i < samples.length; i++) {
                        if (silent) samples[i] = 0;
                        max = Math.max(max, Math.abs(samples[i]));
                    }
                    peak = Math.max(peak, max / 32768f);

                    byte[] id = session;
                    if (id == null) {
                        frames = 0;
                        continue;
                    }
                    if (frames == 0) {
                        packet.position(Protocol.HEADER);
                        packet.order(ByteOrder.BIG_ENDIAN).put(id).putInt(sequence++);
                        packet.order(ByteOrder.LITTLE_ENDIAN);
                    }
                    for (short v : samples) packet.putShort(v);
                    if (++frames < framesPerPacket) continue;
                    send(packet.array(), packet.position());
                    frames = 0;
                }
                return false;
            } finally {
                if (canceler != null) canceler.release();
                record.release();
            }
        }

        private void send(byte[] data, int length) {
            Link l = link;
            if (l == null) return;
            try {
                l.send(data, length);
            } catch (IOException e) {
                // Dropped for a moment. The control loop notices if it lasts.
            }
        }

        private void pause(long ms) {
            try { Thread.sleep(ms); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
        }
    }
}
