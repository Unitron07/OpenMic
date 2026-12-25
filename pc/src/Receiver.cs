using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OpenMic
{
    /// <summary>What the phone last reported about itself. Null means unknown.</summary>
    public sealed class PhoneInfo
    {
        public float? PingMs;
        public int? SignalDbm, BatteryPercent;
        public bool CanPlay; // understands Sound packets
    }

    /// <summary>Network side: answers discovery, pairs phones and feeds audio to the jitter buffer. See docs/PROTOCOL.md.</summary>
    public sealed class Receiver : IDisposable
    {
        public const int DefaultPort = 48123;
        const int Header = 6, TokenSize = 16, SessionSize = 8;
        const int FrameBytes = JitterBuffer.FrameSamples * 2;
        const int AudioPacketSize = Header + SessionSize + 4 + FrameBytes;
        const int OldAudioPacketSize = AudioPacketSize + FrameBytes; // version 1.0 sent two frames at a time
        const int TimeoutMs = 3000;

        const byte Discover = 1, Announce = 2, Hello = 3, Status = 4, Audio = 5, Bye = 6, Info = 7, Sound = 8, Mute = 9;
        const byte Pending = 0, Accepted = 1, Denied = 2, Busy = 3;

        /// <summary>Where packets come from and answers go: a UDP address, or a TCP connection over USB.</summary>
        sealed class Peer
        {
            public IPEndPoint Address;
            public TcpClient Usb;
            public bool Same(Peer other) { return other != null && Usb == other.Usb && Address.Equals(other.Address); }
        }

        readonly Socket socket;
        TcpListener usbListener;
        int usbClients;
        readonly Thread thread;
        readonly object gate = new object();
        readonly Dictionary<string, string> trusted;
        volatile bool closing;

        string activeToken, activeName;
        Peer activeEnd;
        PhoneInfo info = new PhoneInfo();
        long packets;
        byte[] session;
        int lastHeard;

        string pendingToken, pendingName;
        int pendingHeard;
        string deniedToken;
        int deniedAt;

        public readonly JitterBuffer Jitter = new JitterBuffer();

        public Receiver(int port, Dictionary<string, string> trustedPhones)
        {
            trusted = trustedPhones;
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            KeepPrivate(socket);
            socket.ReceiveBufferSize = 1 << 18;
            // Without this, a phone that vanishes makes the next receive fail (WSAECONNRESET).
            socket.IOControl(unchecked((int)0x9800000C), new byte[4], null);
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "Network";
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();

            // Only reachable from this PC. UsbLink connects it to the phone.
            usbListener = new TcpListener(IPAddress.Loopback, port);
            KeepPrivate(usbListener.Server);
            try { usbListener.Start(); }
            catch (SocketException) { usbListener = null; StartSound(); return; }
            StartSound();
            Thread usb = new Thread(AcceptUsb);
            usb.IsBackground = true;
            usb.Name = "USB connections";
            usb.Start();
        }

        /// <summary>
        /// Programs started from here would otherwise get a copy of the socket. adb keeps running after OpenMic
        /// closes, so the port would stay taken and OpenMic could not start again.
        /// </summary>
        static void KeepPrivate(Socket s) { SetHandleInformation(s.Handle, 1, 0); }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool SetHandleInformation(IntPtr handle, int mask, int flags);

        public string ConnectedPhone
        {
            get { lock (gate) return Active() ? activeName : null; }
        }

        public bool OverUsb
        {
            get { lock (gate) return Active() && activeEnd.Usb != null; }
        }

        // Both sides number their changes, and the higher number wins. See docs/PROTOCOL.md.
        volatile bool muted;
        int muteRevision;
        bool phoneMutes;

        /// <summary>Whether the microphone is muted, here or on the phone.</summary>
        public bool Muted
        {
            get { return muted; }
            set
            {
                Peer to;
                byte[] body;
                lock (gate)
                {
                    if (value == muted) return;
                    muted = value;
                    muteRevision++;
                    if (!Active() || !phoneMutes) return;
                    to = activeEnd;
                    body = MuteBody();
                }
                ThreadPool.QueueUserWorkItem(delegate { Send(to, Mute, body); }); // USB can block
            }
        }

        byte[] MuteBody()
        {
            byte[] b = new byte[SessionSize + 5];
            Array.Copy(session, b, SessionSize);
            for (int i = 0; i < 4; i++) b[SessionSize + i] = (byte)(muteRevision >> (24 - 8 * i));
            b[SessionSize + 4] = (byte)(muted ? 1 : 0);
            return b;
        }

        void HandleMute(byte[] p, Peer from)
        {
            byte[] answer = null;
            lock (gate)
            {
                if (!IsCurrent(p, from)) return;
                phoneMutes = true;
                int o = Header + SessionSize, revision = p[o] << 24 | p[o + 1] << 16 | p[o + 2] << 8 | p[o + 3];
                bool value = p[o + 4] != 0;
                if (revision > muteRevision) { muteRevision = revision; muted = value; }
                else if (revision < muteRevision || value != muted) answer = MuteBody();
            }
            if (answer != null) Send(from, Mute, answer);
        }

        public PhoneInfo Phone { get { lock (gate) return info; } }

        /// <summary>Audio packets received in this session.</summary>
        public long Packets { get { lock (gate) return packets; } }

        /// <summary>Name of an unknown phone that is asking to connect, or null.</summary>
        public string PendingPhone
        {
            get { lock (gate) return pendingToken != null && Elapsed(pendingHeard) < TimeoutMs ? pendingName : null; }
        }

        public void AnswerPending(bool allow)
        {
            lock (gate)
            {
                if (pendingToken == null) return;
                if (allow) trusted[pendingToken] = pendingName;
                else { deniedToken = pendingToken; deniedAt = Environment.TickCount; }
                pendingToken = null;
            }
        }

        public void ForgetAll()
        {
            lock (gate) { trusted.Clear(); EndSession(); }
        }

        public Dictionary<string, string> TrustedCopy()
        {
            lock (gate) return new Dictionary<string, string>(trusted);
        }

        static int Elapsed(int since) { return unchecked(Environment.TickCount - since); }
        bool Active() { return session != null && Elapsed(lastHeard) < TimeoutMs; }
        void EndSession() { session = null; activeToken = null; activeEnd = null; info = new PhoneInfo(); packets = 0; phoneMutes = false; Jitter.Reset(); }

        void Run()
        {
            byte[] data = new byte[2048];
            while (!closing)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                try
                {
                    int n = socket.ReceiveFrom(data, ref from);
                    Peer peer = new Peer();
                    peer.Address = (IPEndPoint)from;
                    Handle(data, n, peer);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (!closing) Thread.Sleep(5); }
            }
        }

        void AcceptUsb()
        {
            while (!closing)
            {
                TcpClient client;
                try { client = usbListener.AcceptTcpClient(); KeepPrivate(client.Client); }
                catch (SocketException) { if (closing) return; Thread.Sleep(50); continue; }
                catch (InvalidOperationException) { return; }
                if (Interlocked.Increment(ref usbClients) > 8) { Interlocked.Decrement(ref usbClients); client.Close(); continue; }
                Thread t = new Thread(ReadUsb);
                t.IsBackground = true;
                t.Name = "USB phone";
                t.Priority = ThreadPriority.AboveNormal;
                t.Start(client);
            }
        }

        /// <summary>TCP has no packet borders, so each packet is preceded by its length in two bytes.</summary>
        void ReadUsb(object state)
        {
            TcpClient client = (TcpClient)state;
            Peer peer = new Peer();
            try
            {
                peer.Usb = client;
                peer.Address = (IPEndPoint)client.Client.RemoteEndPoint;
                client.NoDelay = true;
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 1000;
                Stream stream = client.GetStream();
                byte[] data = new byte[2048];
                while (!closing)
                {
                    if (!ReadFully(stream, data, 2)) break;
                    int n = data[0] << 8 | data[1];
                    if (n > data.Length || !ReadFully(stream, data, n)) break;
                    Handle(data, n, peer);
                }
            }
            catch (IOException) { } // unplugged
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                lock (gate) if (activeEnd != null && activeEnd.Usb == client) EndSession();
                client.Close();
                Interlocked.Decrement(ref usbClients);
            }
        }

        static bool ReadFully(Stream s, byte[] data, int count)
        {
            for (int have = 0; have < count;)
            {
                int n = s.Read(data, have, count - have);
                if (n <= 0) return false;
                have += n;
            }
            return true;
        }

        void Handle(byte[] p, int n, Peer from)
        {
            if (n < Header || p[0] != 'O' || p[1] != 'M' || p[2] != 'I' || p[3] != 'C' || p[4] != 1) return;
            switch (p[5])
            {
                case Discover:
                    Send(from, Announce, Encoding.UTF8.GetBytes(Environment.MachineName));
                    break;
                case Hello:
                    if (n > Header + TokenSize) HandleHello(p, n, from);
                    break;
                case Audio:
                    if (n != AudioPacketSize && n != OldAudioPacketSize) return;
                    lock (gate)
                    {
                        if (!IsCurrent(p, from)) return;
                        lastHeard = Environment.TickCount;
                        int o = Header + SessionSize;
                        uint seq = (uint)(p[o] << 24 | p[o + 1] << 16 | p[o + 2] << 8 | p[o + 3]);
                        if (n == AudioPacketSize) { packets++; Jitter.Put(seq, p, o + 4); }
                        else
                        {
                            packets += 2;
                            Jitter.Put(seq * 2, p, o + 4);
                            Jitter.Put(seq * 2 + 1, p, o + 4 + FrameBytes);
                        }
                    }
                    break;
                case Info:
                    if (n < Header + SessionSize + 4) return;
                    lock (gate)
                    {
                        if (!IsCurrent(p, from)) return;
                        int o = Header + SessionSize, ping = p[o + 2] << 8 | p[o + 3];
                        PhoneInfo next = new PhoneInfo();
                        if (p[o] <= 100) next.BatteryPercent = p[o];
                        if ((sbyte)p[o + 1] < 0) next.SignalDbm = (sbyte)p[o + 1];
                        if (ping != 0xFFFF) next.PingMs = ping / 10f;
                        next.CanPlay = n > o + 4 && (p[o + 4] & 1) != 0; // missing before version 1.4
                        info = next;
                    }
                    break;
                case Mute:
                    if (n >= Header + SessionSize + 5) HandleMute(p, from);
                    break;
                case Bye:
                    lock (gate) if (n >= Header + SessionSize && IsCurrent(p, from)) EndSession();
                    break;
            }
        }

        bool IsCurrent(byte[] p, Peer from)
        {
            if (session == null || !from.Same(activeEnd)) return false;
            for (int i = 0; i < SessionSize; i++) if (p[Header + i] != session[i]) return false;
            return true;
        }

        void HandleHello(byte[] p, int n, Peer from)
        {
            byte[] reply = new byte[1 + SessionSize + 1];
            reply[1 + SessionSize] = 1; // tells the phone that 5 ms packets are understood
            lock (gate)
            {
                string token = BitConverter.ToString(p, Header, TokenSize).Replace("-", "");
                string name = CleanName(Encoding.UTF8.GetString(p, Header + TokenSize, n - Header - TokenSize));

                if (!trusted.ContainsKey(token))
                {
                    if (token == deniedToken && Elapsed(deniedAt) < 5000) reply[0] = Denied;
                    else if (pendingToken != null && pendingToken != token && Elapsed(pendingHeard) < TimeoutMs) reply[0] = Busy;
                    else
                    {
                        pendingToken = token;
                        pendingName = name;
                        pendingHeard = Environment.TickCount;
                        reply[0] = Pending;
                    }
                }
                else if (Active() && activeToken != token) reply[0] = Busy;
                else
                {
                    if (session == null || activeToken != token || !from.Same(activeEnd))
                    {
                        EndSession();
                        session = new byte[SessionSize];
                        using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(session);
                        activeToken = token;
                        activeEnd = from;
                        muteRevision = muted ? 1 : 0; // the phone does the same, so if either is muted, both are
                    }
                    activeName = name;
                    lastHeard = Environment.TickCount;
                    reply[0] = Accepted;
                    Array.Copy(session, 0, reply, 1, SessionSize);
                }
            }
            Send(from, Status, reply);
        }

        static string CleanName(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s) if (!char.IsControl(c) && b.Length < 40) b.Append(c);
            return b.Length == 0 ? "Phone" : b.ToString();
        }

        void Send(Peer to, byte type, byte[] body)
        {
            byte[] p = new byte[Header + body.Length];
            p[0] = (byte)'O'; p[1] = (byte)'M'; p[2] = (byte)'I'; p[3] = (byte)'C'; p[4] = 1; p[5] = type;
            Array.Copy(body, 0, p, Header, body.Length);
            try
            {
                if (to.Usb == null) { socket.SendTo(p, to.Address); return; }
                byte[] framed = new byte[p.Length + 2];
                framed[0] = (byte)(p.Length >> 8);
                framed[1] = (byte)p.Length;
                Array.Copy(p, 0, framed, 2, p.Length);
                lock (to.Usb) to.Usb.GetStream().Write(framed, 0, framed.Length); // answers and sound come from different threads
            }
            catch (SocketException) { }
            catch (IOException) { }
            catch (InvalidOperationException) { }
        }

        // ---- PC sound for the phone --------------------------------------

        // Has its own thread, so that a slow connection cannot hold up the PC's other outputs.
        readonly Queue<byte[]> soundQueue = new Queue<byte[]>();
        uint soundSequence;

        /// <summary>Sends 5 ms of 16-bit stereo to the connected phone. Returns at once; drops it if the connection is stuck.</summary>
        public void SendSound(byte[] frame)
        {
            lock (soundQueue)
            {
                if (soundQueue.Count >= 40) soundQueue.Clear();
                soundQueue.Enqueue(frame);
                Monitor.Pulse(soundQueue);
            }
        }

        void StartSound()
        {
            Thread t = new Thread(RunSound);
            t.IsBackground = true;
            t.Name = "Sound to phone";
            t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        void RunSound()
        {
            while (true)
            {
                byte[] frame;
                lock (soundQueue)
                {
                    while (soundQueue.Count == 0 && !closing) Monitor.Wait(soundQueue);
                    if (closing) return;
                    frame = soundQueue.Dequeue();
                }
                byte[] body = new byte[SessionSize + 4 + frame.Length];
                Peer to;
                lock (gate)
                {
                    if (!Active() || !info.CanPlay) continue;
                    to = activeEnd;
                    Array.Copy(session, body, SessionSize);
                }
                uint seq = soundSequence++;
                for (int i = 0; i < 4; i++) body[SessionSize + i] = (byte)(seq >> (24 - 8 * i));
                Array.Copy(frame, 0, body, SessionSize + 4, frame.Length);
                Send(to, Sound, body);
            }
        }

        public void Dispose()
        {
            closing = true;
            lock (soundQueue) Monitor.PulseAll(soundQueue);
            socket.Close();
            if (usbListener != null) usbListener.Stop();
            thread.Join(1000);
        }
    }
}
