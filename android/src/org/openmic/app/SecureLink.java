package org.openmic.app;

import android.content.Context;
import android.content.SharedPreferences;
import android.util.Base64;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.security.GeneralSecurityException;
import java.security.KeyFactory;
import java.security.KeyPair;
import java.security.spec.PKCS8EncodedKeySpec;
import java.security.spec.X509EncodedKeySpec;
import java.util.Arrays;
import java.util.function.BooleanSupplier;

/** Encrypts everything that goes through another link. */
final class SecureLink extends Link {
    /** The PC is not the one this phone was paired with, or no longer encrypts. */
    static final class PcChanged extends IOException { }

    /** Identifies the PC. */
    final byte[] pcKey;
    private final Link inner;
    private final SecureChannel channel;
    private final byte[] out = Protocol.packet(Protocol.SEALED, 2048).array(), in = new byte[2048];

    private SecureLink(Link inner, SecureChannel channel, byte[] pcKey) {
        this.inner = inner;
        this.channel = channel;
        this.pcKey = pcKey;
    }

    /**
     * Agrees on a key with the PC. Returns the link itself if the PC runs a version before 1.4, or null when stopped.
     * @param names what the PC is expected to be called
     */
    static Link open(Context c, Link link, BooleanSupplier stopped, String... names) throws IOException {
        try {
            KeyPair mine = identity(c), once = SecureChannel.createKeys();
            byte[] onceKey = SecureChannel.publicKey(once);
            byte[] ask = Protocol.packet(Protocol.KEY, SecureChannel.KEY * 2).put(onceKey).put(SecureChannel.publicKey(mine)).array();
            byte[] discover = Protocol.packet(Protocol.DISCOVER, 0).array(), buffer = new byte[2048];
            boolean old = false, paired = false;
            for (String name : names) paired |= name != null && pinned(c, name) != null;
            long start = System.currentTimeMillis(), next = 0;
            while (!stopped.getAsBoolean()) {
                long now = System.currentTimeMillis();
                if (now - start > (paired ? 5000 : 1600) && old) {
                    if (paired) throw new PcChanged();
                    return link;
                }
                if (now - start > 6000) throw new IOException("No answer");
                if (now >= next) {
                    link.send(ask, ask.length);
                    link.send(discover, discover.length); // answered by every version
                    next = now + 400;
                }
                int length = link.receive(buffer);
                byte type = Protocol.typeOf(buffer, length);
                if (type == Protocol.ANNOUNCE) old = true;
                if (type != Protocol.KEY_ANSWER || length != Protocol.HEADER + 8 + SecureChannel.KEY * 2) continue;
                int o = Protocol.HEADER + 8;
                if (!Arrays.equals(Arrays.copyOfRange(buffer, Protocol.HEADER, o), Arrays.copyOf(onceKey, 8))) continue; // to an earlier question
                byte[] pcOnce = Arrays.copyOfRange(buffer, o, o + SecureChannel.KEY), pcKey = Arrays.copyOfRange(buffer, o + SecureChannel.KEY, length);
                for (String name : names) if (name != null) check(c, name, pcKey);
                return new SecureLink(link, new SecureChannel(once, mine, pcOnce, pcKey, true), pcKey);
            }
            return null;
        } catch (GeneralSecurityException e) {
            throw new IOException(e);
        }
    }

    /** Fails if this name belongs to a PC with another key. The key is null for a PC that does not encrypt. */
    static void check(Context c, String name, byte[] key) throws PcChanged {
        String known = pinned(c, name);
        if (known != null && (key == null || !known.equals(Base64.encodeToString(key, Base64.NO_WRAP)))) throw new PcChanged();
    }

    static synchronized void pin(Context c, String name, byte[] key) {
        try {
            save(c, pins(c).put(name, Base64.encodeToString(key, Base64.NO_WRAP)));
        } catch (JSONException e) {
            throw new IllegalArgumentException(e);
        }
    }

    static synchronized void forget(Context c, String name) {
        JSONObject o = pins(c);
        o.remove(name);
        save(c, o);
    }

    private static String pinned(Context c, String name) { return pins(c).optString(name, null); }

    private static JSONObject pins(Context c) {
        try {
            return new JSONObject(MicService.preferences(c).getString("keys", "{}"));
        } catch (JSONException e) {
            return new JSONObject();
        }
    }

    private static void save(Context c, JSONObject o) { MicService.preferences(c).edit().putString("keys", o.toString()).apply(); }

    /** This phone's lasting key, made on first use. */
    private static synchronized KeyPair identity(Context c) throws GeneralSecurityException {
        SharedPreferences p = MicService.preferences(c);
        String secret = p.getString("private", null), shared = p.getString("public", null);
        if (secret != null && shared != null) {
            KeyFactory f = KeyFactory.getInstance("EC");
            return new KeyPair(f.generatePublic(new X509EncodedKeySpec(Base64.decode(shared, Base64.NO_WRAP))),
                    f.generatePrivate(new PKCS8EncodedKeySpec(Base64.decode(secret, Base64.NO_WRAP))));
        }
        KeyPair k = SecureChannel.createKeys();
        p.edit().putString("private", Base64.encodeToString(k.getPrivate().getEncoded(), Base64.NO_WRAP))
                .putString("public", Base64.encodeToString(k.getPublic().getEncoded(), Base64.NO_WRAP)).apply();
        return k;
    }

    @Override synchronized void send(byte[] data, int length) throws IOException {
        try {
            inner.send(out, Protocol.HEADER + channel.seal(data, length, out, Protocol.HEADER));
        } catch (GeneralSecurityException e) {
            throw new IOException(e);
        }
    }

    @Override int receive(byte[] buffer) throws IOException {
        int length = inner.receive(in);
        return Protocol.typeOf(in, length) == Protocol.SEALED ? channel.open(in, Protocol.HEADER, length - Protocol.HEADER, buffer) : 0;
    }

    @Override public void close() throws IOException { inner.close(); }
}
