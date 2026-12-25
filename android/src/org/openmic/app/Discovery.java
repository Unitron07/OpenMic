package org.openmic.app;

import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.Collections;
import java.util.LinkedHashSet;
import java.util.Set;

/** Broadcasts on the local network and reports every PC running OpenMic. */
final class Discovery {
    interface Listener { void onFound(String name, String address); }

    private final Listener listener;
    private volatile DatagramSocket socket;
    private volatile boolean stopped;

    Discovery(Listener listener) {
        this.listener = listener;
        new Thread(this::run, "discovery").start();
    }

    private void run() {
        try (DatagramSocket s = new DatagramSocket()) {
            socket = s;
            s.setBroadcast(true);
            s.setSoTimeout(1500);
            byte[] buffer = new byte[512];
            while (!stopped) {
                ask(s);
                long until = System.currentTimeMillis() + 1500;
                while (!stopped && System.currentTimeMillis() < until) {
                    DatagramPacket p = new DatagramPacket(buffer, buffer.length);
                    try {
                        s.receive(p);
                    } catch (SocketTimeoutException e) {
                        break;
                    }
                    if (Protocol.typeOf(buffer, p.getLength()) != Protocol.ANNOUNCE) continue;
                    String name = new String(buffer, Protocol.HEADER, p.getLength() - Protocol.HEADER, StandardCharsets.UTF_8);
                    if (!stopped) listener.onFound(name, p.getAddress().getHostAddress());
                }
            }
        } catch (java.io.IOException e) {
            // Closed by stop(), or there is no network. onResume starts a new search.
        }
    }

    private static void ask(DatagramSocket s) {
        byte[] p = Protocol.packet(Protocol.DISCOVER, 0).array();
        for (InetAddress to : targets()) {
            try {
                s.send(new DatagramPacket(p, p.length, to, Protocol.PORT));
            } catch (java.io.IOException e) {
                // This interface cannot broadcast; try the others.
            }
        }
    }

    private static Set<InetAddress> targets() {
        Set<InetAddress> out = new LinkedHashSet<>();
        try {
            out.add(InetAddress.getByName("255.255.255.255"));
            for (NetworkInterface n : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!n.isUp() || n.isLoopback()) continue;
                for (InterfaceAddress a : n.getInterfaceAddresses()) if (a.getBroadcast() != null) out.add(a.getBroadcast());
            }
        } catch (java.io.IOException e) {
            // Use whatever was collected.
        }
        return out;
    }

    void stop() {
        stopped = true;
        DatagramSocket s = socket;
        if (s != null) s.close();
    }
}
