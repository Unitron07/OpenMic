package org.openmic.app;

import android.content.Context;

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

/** Broadcasts on the local network, tries the USB cable, and reports every PC running OpenMic. */
final class Discovery {
    interface Listener { void onFound(String name, String address); }

    private final Listener listener;
    private volatile DatagramSocket socket;
    private volatile boolean stopped;

    private final Context context;

    Discovery(Context context, Listener listener) {
        this.context = context.getApplicationContext();
        this.listener = listener;
        new Thread(this::askKnown, "known discovery").start();
        new Thread(this::run, "discovery").start();
        new Thread(this::tryCable, "cable discovery").start();
    }

    /** Asks remembered PCs directly, for networks that do not pass broadcasts on. */
    private void askKnown() {
        byte[] ask = Protocol.packet(Protocol.DISCOVER, 0).array(), buffer = new byte[512];
        while (!stopped) {
            for (String address : KnownPcs.all(context).keySet()) {
                if (stopped) return;
                try (Link link = Link.open(address, 400)) {
                    link.send(ask, ask.length);
                    report(buffer, link.receive(buffer), address);
                } catch (java.io.IOException e) {
                    // Not reachable at the moment.
                }
            }
            try {
                Thread.sleep(1500);
            } catch (InterruptedException e) {
                return;
            }
        }
    }

    private void tryCable() {
        byte[] ask = Protocol.packet(Protocol.DISCOVER, 0).array(), buffer = new byte[512];
        while (!stopped) {
            try (Link link = Link.open(Link.USB, 1000)) {
                link.send(ask, ask.length);
                report(buffer, link.receive(buffer), Link.USB);
            } catch (java.io.IOException e) {
                // No cable, or USB is off in the PC app.
            }
            try {
                Thread.sleep(1500);
            } catch (InterruptedException e) {
                return;
            }
        }
    }

    private void report(byte[] packet, int length, String address) {
        if (stopped || Protocol.typeOf(packet, length) != Protocol.ANNOUNCE) return;
        listener.onFound(new String(packet, Protocol.HEADER, length - Protocol.HEADER, StandardCharsets.UTF_8), address);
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
                    report(buffer, p.getLength(), p.getAddress().getHostAddress());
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
