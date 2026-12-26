package org.openmic.app;

import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;

/** Packet layout shared with the PC app. See docs/PROTOCOL.md. */
final class Protocol {
    static final int PORT = 48123;
    static final int SAMPLE_RATE = 48000;
    static final int FRAME_SAMPLES = 240; // 5 ms
    static final int HEADER = 6, SESSION = 8;

    static final byte DISCOVER = 1, ANNOUNCE = 2, HELLO = 3, STATUS = 4, AUDIO = 5, BYE = 6, INFO = 7, SOUND = 8, MUTE = 9, KEY = 10, KEY_ANSWER = 11, SEALED = 12, SPEAKER = 13;
    static final byte PENDING = 0, ACCEPTED = 1, DENIED = 2, BUSY = 3;

    private Protocol() {}

    static ByteBuffer packet(byte type, int bodySize) {
        ByteBuffer b = ByteBuffer.allocate(HEADER + bodySize);
        b.put((byte) 'O').put((byte) 'M').put((byte) 'I').put((byte) 'C').put((byte) 1).put(type);
        return b;
    }

    /** Returns the packet type, or 0 if this is not an OpenMic packet. */
    static byte typeOf(byte[] p, int length) {
        if (length < HEADER || p[0] != 'O' || p[1] != 'M' || p[2] != 'I' || p[3] != 'C' || p[4] != 1) return 0;
        return p[5];
    }

    static byte[] utf8(String s) {
        return s.getBytes(StandardCharsets.UTF_8);
    }
}
