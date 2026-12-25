using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OpenMic
{
    /// <summary>Network side: answers discovery, pairs phones and feeds audio to the jitter buffer. See docs/PROTOCOL.md.</summary>
    public sealed class Receiver : IDisposable
    {
        public const int DefaultPort = 48123;
        const int Header = 6, TokenSize = 16, SessionSize = 8;
        const int AudioPacketSize = Header + SessionSize + 4 + JitterBuffer.FrameSamples * 2;
        const int TimeoutMs = 3000;

        const byte Discover = 1, Announce = 2, Hello = 3, Status = 4, Audio = 5, Bye = 6;
        const byte Pending = 0, Accepted = 1, Denied = 2, Busy = 3;

        readonly Socket socket;
        readonly Thread thread;
        readonly object gate = new object();
        readonly Dictionary<string, string> trusted;
        volatile bool closing;

        string activeToken, activeName;
        IPEndPoint activeEnd;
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
            socket.ReceiveBufferSize = 1 << 18;
            // Without this, a phone that vanishes makes the next receive fail (WSAECONNRESET).
            socket.IOControl(unchecked((int)0x9800000C), new byte[4], null);
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "Network";
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        public string ConnectedPhone
        {
            get { lock (gate) return Active() ? activeName : null; }
        }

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
        void EndSession() { session = null; activeToken = null; activeEnd = null; Jitter.Reset(); }

        void Run()
        {
            byte[] data = new byte[2048];
            while (!closing)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                try
                {
                    int n = socket.ReceiveFrom(data, ref from);
                    Handle(data, n, (IPEndPoint)from);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (!closing) Thread.Sleep(5); }
            }
        }

        void Handle(byte[] p, int n, IPEndPoint from)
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
                    if (n != AudioPacketSize) return;
                    lock (gate)
                    {
                        if (!IsCurrent(p, from)) return;
                        lastHeard = Environment.TickCount;
                        int o = Header + SessionSize;
                        uint seq = (uint)(p[o] << 24 | p[o + 1] << 16 | p[o + 2] << 8 | p[o + 3]);
                        Jitter.Put(seq, p, o + 4);
                    }
                    break;
                case Bye:
                    lock (gate) if (n >= Header + SessionSize && IsCurrent(p, from)) EndSession();
                    break;
            }
        }

        bool IsCurrent(byte[] p, IPEndPoint from)
        {
            if (session == null || !from.Equals(activeEnd)) return false;
            for (int i = 0; i < SessionSize; i++) if (p[Header + i] != session[i]) return false;
            return true;
        }

        void HandleHello(byte[] p, int n, IPEndPoint from)
        {
            byte[] reply = new byte[1 + SessionSize];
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
                    if (session == null || activeToken != token || !from.Equals(activeEnd))
                    {
                        Jitter.Reset();
                        session = new byte[SessionSize];
                        using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(session);
                        activeToken = token;
                        activeEnd = from;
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

        void Send(IPEndPoint to, byte type, byte[] body)
        {
            byte[] p = new byte[Header + body.Length];
            p[0] = (byte)'O'; p[1] = (byte)'M'; p[2] = (byte)'I'; p[3] = (byte)'C'; p[4] = 1; p[5] = type;
            Array.Copy(body, 0, p, Header, body.Length);
            try { socket.SendTo(p, to); } catch (SocketException) { }
        }

        public void Dispose()
        {
            closing = true;
            socket.Close();
            thread.Join(1000);
        }
    }
}
