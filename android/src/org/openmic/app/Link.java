package org.openmic.app;

import java.io.Closeable;
import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.SocketTimeoutException;

/** A way to exchange packets with one PC: UDP over the network, or TCP through the USB cable. */
abstract class Link implements Closeable {
    /** Used in place of an address. The PC app makes itself reachable on the phone's own loopback address. */
    static final String USB = "usb";

    abstract void send(byte[] data, int length) throws IOException;

    /** Returns the packet length, or 0 if nothing arrived in time. */
    abstract int receive(byte[] buffer) throws IOException;

    static Link open(String address, int timeoutMs) throws IOException {
        return address.equals(USB) ? new Usb(timeoutMs) : new Network(address, timeoutMs);
    }

    private static final class Network extends Link {
        private final DatagramSocket socket = new DatagramSocket();
        private final InetAddress host;
        private final int port;

        /** Accepts "host" and "host:port". */
        Network(String address, int timeoutMs) throws IOException {
            int colon = address.indexOf(':'), wanted = Protocol.PORT;
            if (colon > 0 && colon == address.lastIndexOf(':')) {
                try {
                    wanted = Integer.parseInt(address.substring(colon + 1));
                } catch (NumberFormatException e) {
                    // Keep the normal port.
                }
                address = address.substring(0, colon);
            }
            try {
                host = InetAddress.getByName(address);
                socket.setSoTimeout(timeoutMs);
                socket.setTrafficClass(0xB8); // "expedited": Wi-Fi sends these ahead of ordinary traffic
            } catch (IOException e) {
                socket.close();
                throw e;
            }
            port = wanted > 0 && wanted < 65536 ? wanted : Protocol.PORT;
        }

        @Override void send(byte[] data, int length) throws IOException {
            socket.send(new DatagramPacket(data, length, host, port));
        }

        @Override int receive(byte[] buffer) throws IOException {
            DatagramPacket p = new DatagramPacket(buffer, buffer.length);
            try {
                socket.receive(p);
            } catch (SocketTimeoutException e) {
                return 0;
            }
            return p.getAddress().equals(host) ? p.getLength() : 0;
        }

        @Override public void close() { socket.close(); }
    }

    /** TCP has no packet borders, so each packet is preceded by its length in two bytes. */
    private static final class Usb extends Link {
        private final Socket socket = new Socket();
        private final byte[] out = new byte[2 + 2048], in = new byte[2 + 2048];
        private int have;

        Usb(int timeoutMs) throws IOException {
            try {
                socket.connect(new InetSocketAddress(InetAddress.getByAddress(new byte[] {127, 0, 0, 1}), Protocol.PORT), 1000);
                socket.setTcpNoDelay(true);
                socket.setSoTimeout(timeoutMs);
            } catch (IOException e) {
                socket.close();
                throw e;
            }
        }

        @Override synchronized void send(byte[] data, int length) throws IOException {
            out[0] = (byte) (length >> 8);
            out[1] = (byte) length;
            System.arraycopy(data, 0, out, 2, length);
            socket.getOutputStream().write(out, 0, length + 2);
        }

        @Override int receive(byte[] buffer) throws IOException {
            InputStream s = socket.getInputStream();
            while (true) {
                int length = have < 2 ? 0 : (in[0] & 255) << 8 | in[1] & 255;
                if (length > buffer.length) throw new IOException("Not OpenMic");
                int need = 2 + length - have;
                if (have >= 2 && need == 0) {
                    System.arraycopy(in, 2, buffer, 0, length);
                    have = 0;
                    return length;
                }
                try {
                    int n = s.read(in, have, need);
                    if (n < 0) throw new EOFException();
                    have += n; // a half-received packet is continued next time
                } catch (SocketTimeoutException e) {
                    return 0;
                }
            }
        }

        @Override public void close() throws IOException { socket.close(); }
    }
}
