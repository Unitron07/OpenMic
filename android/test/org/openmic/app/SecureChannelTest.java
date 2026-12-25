package org.openmic.app;

import java.security.KeyPair;
import java.util.Arrays;

/** Run by build.ps1 -Test. */
public final class SecureChannelTest {
    private static void check(boolean ok, String what) {
        System.out.println((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) System.exit(1);
    }

    public static void main(String[] args) throws Exception {
        byte[] plain = new byte[498], packet = new byte[600], out = new byte[600];
        for (int i = 0; i < plain.length; i++) plain[i] = (byte) (i * 7);
        KeyPair once = SecureChannel.createKeys(), phone = SecureChannel.createKeys(), pcOnce = SecureChannel.createKeys(), pc = SecureChannel.createKeys();
        SecureChannel a = new SecureChannel(once, phone, SecureChannel.publicKey(pcOnce), SecureChannel.publicKey(pc), true);
        SecureChannel b = new SecureChannel(pcOnce, pc, SecureChannel.publicKey(once), SecureChannel.publicKey(phone), false);
        int n = a.seal(plain, plain.length, packet, 6);
        check(n == plain.length + SecureChannel.OVERHEAD && b.open(packet, 6, n, out) == plain.length
                && Arrays.equals(plain, Arrays.copyOf(out, plain.length)), "encryption: arrives unchanged");
        check(b.open(packet, 6, n, out) == 0, "encryption: a repeated packet is dropped");
        check(a.open(packet, 6, n, out) == 0, "encryption: a packet sent back is dropped");
        n = a.seal(plain, plain.length, packet, 6);
        packet[100] ^= 1;
        check(b.open(packet, 6, n, out) == 0, "encryption: a changed packet is dropped");
        packet[100] ^= 1;
        byte[] later = packet.clone();
        for (int i = 0; i < 10; i++) n = a.seal(plain, plain.length, packet, 6);
        check(b.open(packet, 6, n, out) > 0 && b.open(later, 6, n, out) > 0 && b.open(later, 6, n, out) == 0, "encryption: late packets count once");
        for (int i = 0; i < 100; i++) n = a.seal(plain, plain.length, packet, 6);
        check(b.open(packet, 6, n, out) > 0, "encryption: continues after a gap");
        try {
            new SecureChannel(once, phone, new byte[64], SecureChannel.publicKey(pc), true);
            check(false, "encryption: an invalid key is refused");
        } catch (java.security.GeneralSecurityException | RuntimeException e) {
            check(true, "encryption: an invalid key is refused");
        }
    }
}
