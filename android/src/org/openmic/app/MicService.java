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
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.IBinder;
import android.os.PowerManager;
import android.os.Process;
import android.util.Base64;

import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.SocketTimeoutException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.security.SecureRandom;

/** Records the microphone and streams it to one PC, also while the screen is off. */
public final class MicService extends Service {
    static final String ACTION_STOP = "org.openmic.app.STOP";
    static final String EXTRA_ADDRESS = "address", EXTRA_NAME = "name";

    enum State { IDLE, CONNECTING, WAITING_FOR_APPROVAL, STREAMING, BLOCKED, BUSY, MIC_ERROR }

    // Read by the activity, which lives in the same process.
    static volatile State state = State.IDLE;
    static volatile String pcName = "";
    static volatile boolean muted;
    static volatile float peak;

    private static final String CHANNEL = "streaming";
    private static final int NOTIFICATION = 1;

    private Stream stream;
    private PowerManager.WakeLock wakeLock;
    private WifiManager.WifiLock wifiLock;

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
        state = State.CONNECTING;
        startForeground(NOTIFICATION, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE);
        holdLocks();
        stream = new Stream(intent.getStringExtra(EXTRA_ADDRESS));
        return START_NOT_STICKY;
    }

    @Override public void onDestroy() {
        if (stream != null) stream.stop();
        if (wakeLock != null) wakeLock.release();
        if (wifiLock != null) wifiLock.release();
        state = State.IDLE;
        peak = 0;
        super.onDestroy();
    }

    private void holdLocks() {
        if (wakeLock != null) return;
        wakeLock = getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "openmic:stream");
        wakeLock.acquire();
        wifiLock = getSystemService(WifiManager.class).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "openmic:stream");
        wifiLock.acquire();
    }

    private Notification notification() {
        NotificationManager m = getSystemService(NotificationManager.class);
        m.createNotificationChannel(new NotificationChannel(CHANNEL, "Microphone in use", NotificationManager.IMPORTANCE_LOW));
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 1,
                new Intent(this, MicService.class).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE);
        return new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.mic)
                .setContentTitle("OpenMic is on")
                .setContentText("Sending this phone's microphone to " + pcName)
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
        private final String address;
        private final byte[] hello;
        private final boolean processed = preferences(MicService.this).getBoolean("noise", true);
        private volatile boolean stopped;
        private volatile byte[] session;
        private volatile DatagramSocket socket;
        private volatile InetAddress pc;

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

        /** Says hello every half second, which also keeps the session alive, and follows the PC's answers. */
        private void control() {
            Thread capture = null;
            try (DatagramSocket s = new DatagramSocket()) {
                socket = s;
                pc = InetAddress.getByName(address);
                s.setSoTimeout(500);
                capture = new Thread(this::capture, "capture");
                capture.start();

                byte[] buffer = new byte[512];
                long lastAnswer = System.currentTimeMillis(), nextHello = 0;
                while (!stopped) {
                    long now = System.currentTimeMillis();
                    if (now >= nextHello) {
                        send(hello, hello.length);
                        nextHello = now + 500;
                    }
                    if (now - lastAnswer > 3000 && state != State.MIC_ERROR) {
                        session = null;
                        set(State.CONNECTING);
                    }
                    DatagramPacket p = new DatagramPacket(buffer, buffer.length);
                    try {
                        s.receive(p);
                    } catch (SocketTimeoutException e) {
                        continue;
                    } catch (IOException e) {
                        pause(200); // for example "port unreachable" while the PC app is closed
                        continue;
                    }
                    if (!p.getAddress().equals(pc) || p.getLength() < Protocol.HEADER + 1 + Protocol.SESSION
                            || Protocol.typeOf(buffer, p.getLength()) != Protocol.STATUS) continue;
                    lastAnswer = System.currentTimeMillis();
                    handle(buffer);
                }
                byte[] last = session;
                session = null;
                if (last != null) send(Protocol.packet(Protocol.BYE, Protocol.SESSION).put(last).array(), Protocol.HEADER + Protocol.SESSION);
                capture.join(1000);
            } catch (IOException e) {
                set(State.CONNECTING);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
        }

        private void handle(byte[] p) {
            byte code = p[Protocol.HEADER];
            if (code != Protocol.ACCEPTED) session = null;
            if (state == State.MIC_ERROR) return;
            switch (code) {
                case Protocol.ACCEPTED:
                    byte[] id = new byte[Protocol.SESSION];
                    System.arraycopy(p, Protocol.HEADER + 1, id, 0, id.length);
                    session = id;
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
            AudioRecord record = null;
            try {
                int minimum = AudioRecord.getMinBufferSize(Protocol.SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
                // VOICE_COMMUNICATION turns on the phone's own noise and echo reduction.
                record = new AudioRecord(
                        processed ? MediaRecorder.AudioSource.VOICE_COMMUNICATION : MediaRecorder.AudioSource.VOICE_RECOGNITION,
                        Protocol.SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT,
                        Math.max(minimum, Protocol.FRAME_SAMPLES * 2 * 4));
                record.startRecording();
                if (record.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING) {
                    set(State.MIC_ERROR);
                    return;
                }
                short[] samples = new short[Protocol.FRAME_SAMPLES];
                ByteBuffer packet = Protocol.packet(Protocol.AUDIO, Protocol.SESSION + 4 + samples.length * 2);
                int sequence = 0;
                while (!stopped) {
                    int have = 0;
                    while (have < samples.length) {
                        int n = record.read(samples, have, samples.length - have);
                        if (n <= 0) {
                            set(State.MIC_ERROR);
                            return;
                        }
                        have += n;
                    }
                    boolean silent = muted;
                    int max = 0;
                    for (int i = 0; i < samples.length; i++) {
                        if (silent) samples[i] = 0;
                        max = Math.max(max, Math.abs(samples[i]));
                    }
                    peak = Math.max(peak, max / 32768f);

                    byte[] id = session;
                    if (id == null) continue;
                    packet.position(Protocol.HEADER);
                    packet.order(ByteOrder.BIG_ENDIAN).put(id).putInt(sequence++);
                    packet.order(ByteOrder.LITTLE_ENDIAN);
                    for (short v : samples) packet.putShort(v);
                    send(packet.array(), packet.capacity());
                }
            } catch (SecurityException | IllegalArgumentException | IllegalStateException e) {
                set(State.MIC_ERROR);
            } finally {
                if (record != null) record.release();
            }
        }

        private void send(byte[] data, int length) {
            try {
                socket.send(new DatagramPacket(data, length, pc, Protocol.PORT));
            } catch (IOException e) {
                // Wi-Fi dropped for a moment. The control loop notices if it lasts.
            }
        }

        private void pause(long ms) {
            try { Thread.sleep(ms); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
        }
    }
}
