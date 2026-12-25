package org.openmic.app;

import java.math.BigInteger;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyFactory;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.MessageDigest;
import java.security.PublicKey;
import java.security.interfaces.ECPublicKey;
import java.security.spec.ECGenParameterSpec;
import java.security.spec.ECPoint;
import java.security.spec.ECPublicKeySpec;

import javax.crypto.Cipher;
import javax.crypto.KeyAgreement;
import javax.crypto.Mac;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** Encrypts and checks the packets between this phone and one PC, with AES-256-GCM. See docs/PROTOCOL.md. */
final class SecureChannel {
    static final int KEY = 64, COUNTER = 8, TAG = 16, OVERHEAD = COUNTER + TAG;

    private final Cipher seal, open;
    private final SecretKeySpec sealKey, openKey;
    private long sent, newest = -1;
    private long seen; // which of the last 64 counters arrived; bit 0 is the newest

    /** @param isPhone false on the PC's side, which only the tests use here. */
    SecureChannel(KeyPair myOnce, KeyPair mine, byte[] theirOnce, byte[] theirs, boolean isPhone) throws GeneralSecurityException {
        byte[] a = publicKey(myOnce), b = publicKey(mine);
        MessageDigest sha = MessageDigest.getInstance("SHA-256");
        byte[] once = agree(myOnce, theirOnce), lasting = agree(mine, theirs);
        sha.update("OpenMic 1".getBytes(StandardCharsets.US_ASCII));
        for (byte[] part : new byte[][] {once, lasting, isPhone ? a : theirOnce, isPhone ? b : theirs, isPhone ? theirOnce : a, isPhone ? theirs : b}) sha.update(part);
        Mac mac = Mac.getInstance("HmacSHA256");
        mac.init(new SecretKeySpec(sha.digest(), "HmacSHA256"));
        SecretKeySpec fromPhone = new SecretKeySpec(mac.doFinal("phone".getBytes(StandardCharsets.US_ASCII)), "AES");
        SecretKeySpec fromPc = new SecretKeySpec(mac.doFinal("pc".getBytes(StandardCharsets.US_ASCII)), "AES");
        sealKey = isPhone ? fromPhone : fromPc;
        openKey = isPhone ? fromPc : fromPhone;
        seal = Cipher.getInstance("AES/GCM/NoPadding");
        open = Cipher.getInstance("AES/GCM/NoPadding");
    }

    static KeyPair createKeys() throws GeneralSecurityException {
        KeyPairGenerator g = KeyPairGenerator.getInstance("EC");
        g.initialize(new ECGenParameterSpec("secp256r1"));
        return g.generateKeyPair();
    }

    /** X then Y, 32 bytes each. */
    static byte[] publicKey(KeyPair k) {
        ECPoint w = ((ECPublicKey) k.getPublic()).getW();
        byte[] out = new byte[KEY];
        put(w.getAffineX(), out, 0);
        put(w.getAffineY(), out, 32);
        return out;
    }

    private static void put(BigInteger v, byte[] out, int at) {
        byte[] b = v.toByteArray(); // may have a leading zero, or be short
        int n = Math.min(32, b.length);
        System.arraycopy(b, b.length - n, out, at + 32 - n, n);
    }

    /** SHA-256 of the shared secret. Fails if the other key is not a valid one. */
    private static byte[] agree(KeyPair mine, byte[] other) throws GeneralSecurityException {
        ECPoint w = new ECPoint(new BigInteger(1, java.util.Arrays.copyOfRange(other, 0, 32)), new BigInteger(1, java.util.Arrays.copyOfRange(other, 32, 64)));
        PublicKey key = KeyFactory.getInstance("EC").generatePublic(new ECPublicKeySpec(w, ((ECPublicKey) mine.getPublic()).getParams()));
        KeyAgreement k = KeyAgreement.getInstance("ECDH");
        k.init(mine.getPrivate());
        k.doPhase(key, true);
        return MessageDigest.getInstance("SHA-256").digest(k.generateSecret());
    }

    private static GCMParameterSpec nonce(long counter) {
        return new GCMParameterSpec(TAG * 8, ByteBuffer.allocate(12).putInt(0).putLong(counter).array());
    }

    /** Writes counter, encrypted packet and tag at the given place, and returns their length. */
    int seal(byte[] plain, int length, byte[] to, int at) throws GeneralSecurityException {
        synchronized (seal) {
            long n = sent++;
            ByteBuffer.wrap(to).putLong(at, n);
            seal.init(Cipher.ENCRYPT_MODE, sealKey, nonce(n));
            return COUNTER + seal.doFinal(plain, 0, length, to, at + COUNTER);
        }
    }

    /** Returns the length of the packet inside, or 0 if it was changed, repeated or made with another key. */
    int open(byte[] from, int at, int length, byte[] to) {
        if (length < OVERHEAD) return 0;
        long n = ByteBuffer.wrap(from).getLong(at);
        synchronized (open) {
            if (n < 0 || n <= newest - 64 || n <= newest && (seen >>> (newest - n) & 1) != 0) return 0;
            int size;
            try {
                open.init(Cipher.DECRYPT_MODE, openKey, nonce(n));
                size = open.doFinal(from, at + COUNTER, length - COUNTER, to, 0);
            } catch (GeneralSecurityException e) {
                return 0;
            }
            if (n > newest) {
                seen = n - newest >= 64 ? 1 : seen << (n - newest) | 1;
                newest = n;
            } else seen |= 1L << (newest - n);
            return size;
        }
    }
}
