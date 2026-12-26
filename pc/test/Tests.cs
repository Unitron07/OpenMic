using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace OpenMic
{
    /// <summary>
    /// Tests.exe             checks the jitter buffer and the network protocol; no sound devices needed.
    /// Tests.exe cable NAME  also plays a tone into the virtual cable whose devices contain NAME and records it back.
    /// Tests.exe share FROM TO  plays a tone on output FROM and checks that a copy comes out of output TO.
    /// Tests.exe listen NAME SECONDS  prints the level and main frequency heard on a microphone.
    /// Tests.exe listen-output NAME SECONDS  does the same for whatever an output device is playing.
    /// </summary>
    static class Tests
    {
        const double Tone = 1000;
        const int Frame = JitterBuffer.FrameSamples;
        static int failures;

        static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "listen") { Listen(Find(Wasapi.Capture, args[1]), double.Parse(args[2]), false); return 0; }
            if (args.Length == 3 && args[0] == "listen-output") { Listen(Find(Wasapi.Render, args[1]), double.Parse(args[2]), true); return 0; }
            if (args.Length == 3 && args[0] == "share") { Share(args[1], args[2]); return failures; }
            CleanStream();
            DriftIsAbsorbed(1.0003);
            DriftIsAbsorbed(0.9997);
            LossAndReordering();
            StallRecovers();
            AdaptsToJitter();
            Protocol();
            UsbProtocol();
            SoundToPhone();
            MuteBothWays();
            SpeakerBothWays();
            Outputs();
            Encryption();
            Copies();
            Voice();
            Noise();
            if (args.Length == 2 && args[0] == "cable") Cable(args[1]);
            Console.WriteLine(failures == 0 ? "All tests passed." : failures + " check(s) FAILED.");
            return failures;
        }

        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
            if (!ok) failures++;
        }

        static byte[] ToneFrame(long seq)
        {
            short[] s = new short[Frame];
            for (int i = 0; i < Frame; i++) s[i] = (short)(16000 * Math.Sin(2 * Math.PI * Tone * (seq * Frame + i) / 48000));
            byte[] b = new byte[Frame * 2];
            Buffer.BlockCopy(s, 0, b, 0, Frame * 2);
            return b;
        }

        /// <summary>Largest second difference: near 0.0086 for a clean 1 kHz tone at this level, far more for a click.</summary>
        static double Roughness(List<float> x, int from)
        {
            double worst = 0;
            for (int i = from + 2; i < x.Count; i++) worst = Math.Max(worst, Math.Abs(x[i] - 2 * x[i - 1] + x[i - 2]));
            return worst;
        }

        static double Power(IList<float> x, int from, int count, double hz)
        {
            double re = 0, im = 0;
            for (int i = 0; i < count; i++)
            {
                double a = 2 * Math.PI * hz * i / 48000;
                re += x[from + i] * Math.Cos(a);
                im += x[from + i] * Math.Sin(a);
            }
            return 2 * Math.Sqrt(re * re + im * im) / count; // amplitude
        }

        static void CleanStream()
        {
            JitterBuffer j = new JitterBuffer();
            List<float> heard = new List<float>();
            float[] o = new float[Frame];
            for (long s = 0; s < 1000; s++) { j.Put((uint)s, ToneFrame(s), 0); j.Read(o, Frame); heard.AddRange(o); }
            Check(j.Lost == 0 && j.Underruns == 0, "clean stream: nothing lost");
            Check(Roughness(heard, 4800) < 0.012, "clean stream: no clicks (" + Roughness(heard, 4800).ToString("F4") + ")");
            Check(Math.Abs(Power(heard, 48000, 48000, Tone) - 0.488) < 0.02, "clean stream: level preserved");
        }

        static void DriftIsAbsorbed(double speed)
        {
            JitterBuffer j = new JitterBuffer();
            float[] o = new float[Frame];
            long sent = 0;
            int maxDepth = 0;
            for (int t = 0; t < 60000; t++) // five minutes
            {
                while (sent <= t * speed) { j.Put((uint)sent, ToneFrame(sent), 0); sent++; }
                j.Read(o, Frame);
                if (t > 1000) maxDepth = Math.Max(maxDepth, j.DepthMs);
            }
            Check(j.Underruns <= 2 && maxDepth < 80, "clock drift x" + speed + ": " + j.Underruns + " dropouts, buffer at most " + maxDepth + " ms");
        }

        static void LossAndReordering()
        {
            JitterBuffer j = new JitterBuffer();
            Random r = new Random(1);
            List<float> heard = new List<float>();
            float[] o = new float[Frame];
            int dropped = 0;
            for (long s = 0; s < 3000; s += 2)
            {
                bool swap = r.Next(10) == 0;
                for (int k = 0; k < 2; k++)
                {
                    long q = swap ? s + 1 - k : s + k;
                    if (s > 100 && r.Next(50) == 0) dropped++; else j.Put((uint)q, ToneFrame(q), 0);
                    j.Read(o, Frame);
                    heard.AddRange(o);
                }
            }
            Check(Math.Abs(j.Lost - dropped) <= 5, "loss: " + dropped + " dropped, " + j.Lost + " concealed");
            // Mirroring a frame can double the tone's slope change (0.128 here); an unsmoothed gap jumps by about 0.5.
            Check(Roughness(heard, 4800) < 0.14, "loss: gaps are smoothed (" + Roughness(heard, 4800).ToString("F4") + ")");
        }

        static void StallRecovers()
        {
            JitterBuffer j = new JitterBuffer();
            float[] o = new float[Frame];
            long s = 0;
            for (; s < 200; s++) { j.Put((uint)s, ToneFrame(s), 0); j.Read(o, Frame); }
            for (int i = 0; i < 50; i++) j.Read(o, Frame); // half a second of silence from the network
            for (int i = 0; i < 50; i++, s++) j.Put((uint)s, ToneFrame(s), 0); // then all of it at once
            for (int i = 0; i < 300; i++, s++) { j.Put((uint)s, ToneFrame(s), 0); j.Read(o, Frame); }
            Check(j.DepthMs < 100, "stall: delay returns to normal (" + j.DepthMs + " ms)");
        }

        static void AdaptsToJitter()
        {
            // Steady network: should settle at a short delay without dropouts.
            JitterBuffer j = new JitterBuffer();
            float[] o = new float[Frame * 2];
            long s = 0;
            for (int t = 0; t < 12000; t++) { j.Put((uint)s, ToneFrame(s), 0); s++; j.Put((uint)s, ToneFrame(s), 0); s++; j.Read(o, Frame * 2); }
            Check(j.DepthMs <= 20 && j.Underruns == 0, "steady network: buffer " + j.DepthMs + " ms, " + j.Underruns + " dropouts");

            // Unsteady: packets up to 25 ms late, now and then 45 ms. Two minutes, Windows reading 10 ms at a time.
            j = new JitterBuffer();
            Random r = new Random(2);
            SortedDictionary<double, long> arrivals = new SortedDictionary<double, long>();
            for (long q = 0; q < 24000; q++) arrivals[q * 5 + (r.Next(400) == 0 ? 45 : 25 * Math.Pow(r.NextDouble(), 3)) + q * 1e-9] = q;
            long early = 0;
            int step = 0;
            foreach (KeyValuePair<double, long> a in arrivals)
            {
                while (step * 10 < a.Key) { j.Read(o, Frame * 2); step++; if (step == 3000) early = j.Underruns; }
                j.Put((uint)a.Value, ToneFrame(a.Value), 0);
            }
            Check(j.Underruns - early <= 6 && j.DepthMs < 70, "unsteady network: buffer " + j.DepthMs + " ms, " + j.Underruns + " dropouts in 2 minutes");
        }

        // ---- Protocol ----------------------------------------------------

        static byte[] Packet(byte type, params byte[][] parts)
        {
            List<byte> b = new List<byte>(Encoding.ASCII.GetBytes("OMIC"));
            b.Add(1);
            b.Add(type);
            foreach (byte[] p in parts) b.AddRange(p);
            return b.ToArray();
        }

        static byte[] BigEndian(uint v) { return new byte[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }; }

        static byte[] Ask(UdpClient c, byte[] p)
        {
            c.Send(p, p.Length);
            IPEndPoint from = null;
            try { return c.Receive(ref from); } catch (SocketException) { return new byte[7]; }
        }

        static UdpClient Phone(int port)
        {
            UdpClient c = new UdpClient();
            c.Client.ReceiveTimeout = 1000;
            c.Connect(IPAddress.Loopback, port);
            return c;
        }

        static void Protocol()
        {
            const int port = 48999;
            using (Receiver r = new Receiver(port, new Dictionary<string, string>()))
            using (UdpClient a = Phone(port))
            using (UdpClient b = Phone(port))
            {
                byte[] tokenA = new byte[16], tokenB = new byte[16];
                tokenA[0] = 1; tokenB[0] = 2;
                byte[] helloA = Packet(3, tokenA, Encoding.UTF8.GetBytes("Phone A")), helloB = Packet(3, tokenB, Encoding.UTF8.GetBytes("Phone B"));

                byte[] found = Ask(a, Packet(1));
                Check(found[5] == 2 && Encoding.UTF8.GetString(found, 6, found.Length - 6) == Environment.MachineName, "discovery returns the PC name");
                Check(Ask(a, helloA)[6] == 0 && r.PendingPhone == "Phone A", "unknown phone has to be allowed first");
                a.Send(Packet(5, new byte[8], BigEndian(1), new byte[Frame * 2]), 18 + Frame * 2);
                Check(r.ConnectedPhone == null, "audio is ignored before pairing");
                r.AnswerPending(true);
                byte[] ok = Ask(a, helloA);
                Check(ok[6] == 1 && r.ConnectedPhone == "Phone A", "allowed phone connects");
                byte[] session = new byte[8];
                Array.Copy(ok, 7, session, 0, 8);

                Ask(b, helloB);
                r.AnswerPending(false);
                Check(Ask(b, helloB)[6] == 2, "blocked phone is refused");
                b.Send(Packet(6, session), 14);
                Thread.Sleep(100);
                Check(r.ConnectedPhone == "Phone A", "another device cannot end the session");

                a.Send(Packet(5, session, BigEndian(1), new byte[Frame * 4]), 18 + Frame * 4);
                Thread.Sleep(50);
                Check(r.Packets == 2, "10 ms packets from version 1.0 still work");
                a.Send(new byte[] { 1, 2, 3 }, 3);
                a.Send(Packet(5, session, new byte[3]), 17);
                Check(Ask(a, helloA)[6] == 1, "malformed packets are ignored");
                a.Send(Packet(6, session), 14);
                Thread.Sleep(100);
                Check(r.ConnectedPhone == null, "goodbye ends the session");
            }
        }

        static byte[] AskUsb(NetworkStream s, byte[] p)
        {
            s.WriteByte((byte)(p.Length >> 8));
            s.WriteByte((byte)p.Length);
            s.Write(p, 0, p.Length);
            return p[5] >= 5 ? null : ReadUsb(s); // audio, goodbye and info get no answer
        }

        static byte[] ReadUsb(NetworkStream s)
        {
            int n = s.ReadByte() << 8 | s.ReadByte();
            byte[] answer = new byte[n];
            for (int have = 0; have < n;) have += s.Read(answer, have, n - have);
            return answer;
        }

        static void UsbProtocol()
        {
            const int port = 48998;
            byte[] token = new byte[16];
            Dictionary<string, string> trusted = new Dictionary<string, string>();
            trusted[new string('0', 32)] = "Phone";
            using (Receiver r = new Receiver(port, trusted))
            {
                TcpClient c = new TcpClient("127.0.0.1", port);
                NetworkStream s = c.GetStream();
                s.ReadTimeout = 2000;
                Check(AskUsb(s, Packet(1))[5] == 2, "usb: discovery answers");
                byte[] ok = AskUsb(s, Packet(3, token, Encoding.UTF8.GetBytes("Phone"))), session = new byte[8];
                Check(ok[6] == 1 && r.OverUsb, "usb: phone connects");
                Array.Copy(ok, 7, session, 0, 8);
                for (uint i = 0; i < 5; i++) AskUsb(s, Packet(5, session, BigEndian(i), new byte[Frame * 2]));
                AskUsb(s, Packet(7, session, new byte[] { 80, unchecked((byte)-60), 0, 25 }));
                Thread.Sleep(100);
                PhoneInfo info = r.Phone;
                Check(r.Packets == 5 && info.BatteryPercent == 80 && info.SignalDbm == -60 && info.PingMs == 2.5f, "usb: audio and phone figures arrive");
                c.Close();
                Thread.Sleep(200);
                Check(r.ConnectedPhone == null, "usb: unplugging ends the session at once");
            }
        }

        // ---- PC sound ----------------------------------------------------

        /// <summary>The phone's side of an encrypted connection.</summary>
        sealed class SecurePhone : IDisposable
        {
            readonly UdpClient c;
            SecureChannel channel;
            public byte[] PcKey, LastSent;

            public SecurePhone(int port, KeyPair identity)
            {
                c = Phone(port);
                KeyPair once = KeyPair.Create();
                byte[] a = null;
                for (int i = 0; i < 5 && (a == null || a.Length != 142); i++) { Thread.Sleep(60); a = Ask(c, Packet(10, once.Public, identity.Public)); }
                byte[] pcOnce = new byte[64];
                PcKey = new byte[64];
                Array.Copy(a, 14, pcOnce, 0, 64);
                Array.Copy(a, 78, PcKey, 0, 64);
                channel = new SecureChannel(once, identity, pcOnce, PcKey, true);
            }

            public void Send(byte[] p)
            {
                LastSent = Packet(12, new byte[p.Length + SecureChannel.Overhead]);
                channel.Seal(p, LastSent, 6);
                Raw(LastSent);
            }

            public void Raw(byte[] p) { c.Send(p, p.Length); }

            public byte[] Receive()
            {
                IPEndPoint from = null;
                byte[] p = c.Receive(ref from);
                return p[5] == 12 ? channel.Open(p, 6, p.Length - 6) : new byte[7];
            }

            public byte[] Ask2(byte[] p) { Send(p); return Receive(); }
            public void Dispose() { c.Close(); }
        }

        static void Encryption()
        {
            const int port = 48994;
            byte[] token = new byte[16];
            token[3] = 7;
            byte[] hello = Packet(3, token, Encoding.UTF8.GetBytes("Phone")), session = new byte[8];
            string hex = BitConverter.ToString(token).Replace("-", "");
            Dictionary<string, string> trusted = new Dictionary<string, string>(), keys = new Dictionary<string, string>();
            KeyPair pc = KeyPair.Create(), phone = KeyPair.Create();
            KeyPair again = KeyPair.Load(pc.Save());
            Check(again != null && Convert.ToBase64String(again.Public) == Convert.ToBase64String(pc.Public) && KeyPair.Load("x") == null, "encryption: the PC's key survives a restart");
            using (Receiver r = new Receiver(port, trusted, keys, again))
            using (SecurePhone p = new SecurePhone(port, phone))
            {
                Check(p.Ask2(hello)[6] == 0 && r.PendingPhone == "Phone", "encryption: a new phone has to be allowed");
                r.AnswerPending(true);
                byte[] ok = p.Ask2(hello);
                Check(ok[6] == 1 && keys.ContainsKey(hex), "encryption: connects and remembers the phone's key");
                Array.Copy(ok, 7, session, 0, 8);
                p.Send(Packet(5, session, BigEndian(1), new byte[Frame * 2]));
                Thread.Sleep(50);
                Check(r.Packets == 1, "encryption: sound arrives");
                p.Raw(p.LastSent);
                Thread.Sleep(50);
                Check(r.Packets == 1, "encryption: a repeated packet is dropped");
                byte[] bad = (byte[])p.LastSent.Clone();
                p.Send(Packet(1)); p.Receive();
                bad[13]++; bad[40] ^= 1;
                p.Raw(bad);
                p.Raw(Packet(5, session, BigEndian(2), new byte[Frame * 2]));
                p.Raw(Packet(12, new byte[3]));
                p.Raw(Packet(10, new byte[128])); // not a point on the curve
                Thread.Sleep(80);
                Check(r.Packets == 1, "encryption: changed, unencrypted and broken packets are dropped");
                using (UdpClient copy = Phone(port)) Check(Ask(copy, hello)[6] == 0, "encryption: a copied token does not connect without encryption");
                r.AnswerPending(false);
                Check(p.Ask2(hello)[6] == 1, "encryption: the real phone stays connected");
            }
            using (Receiver r = new Receiver(port, trusted, keys, pc))
            {
                using (SecurePhone thief = new SecurePhone(port, KeyPair.Create())) Check(thief.Ask2(hello)[6] == 0, "encryption: a copied token does not connect with another key");
            }
            using (Receiver r = new Receiver(port, trusted, keys, pc))
            using (SecurePhone p = new SecurePhone(port, phone))
            {
                Check(p.Ask2(hello)[6] == 1, "encryption: connects again after a restart");
                p.Send(Packet(7, new byte[8]));
            }
            keys.Clear();
            using (Receiver r = new Receiver(port, trusted, keys, pc))
            {
                using (UdpClient old = Phone(port)) Check(Ask(old, hello)[6] == 1, "encryption: a phone with an older version still connects");
                Thread.Sleep(3100); // that one counts as gone
                using (SecurePhone p = new SecurePhone(port, phone)) Check(p.Ask2(hello)[6] == 1 && r.NewKey && keys.ContainsKey(hex), "encryption: takes over an already allowed phone after its update");
            }
        }

        static AudioDevice Output(string id, int shape)
        {
            AudioDevice d = new AudioDevice();
            d.Id = id;
            d.Shape = shape;
            d.Real = id != "cable";
            d.Name = id == "cable" ? "CABLE Input (VB-Audio Virtual Cable)" : id;
            return d;
        }

        static void Outputs()
        {
            AudioDevice head = Output("head", 3), lg = Output("lg", 9), digital = Output("digital", 8), cable = Output("cable", 1);
            List<AudioDevice> all = new List<AudioDevice>(new AudioDevice[] { digital, lg, head }), without = new List<AudioDevice>(new AudioDevice[] { digital, lg });
            string main = "", stand = "";
            Check(CableName.Decide("CABLE Input (VB-Audio Virtual Cable)", "CABLE Output (VB-Audio Virtual Cable)") == "OpenMic Output", "cable name: replaces the original one");
            Check(CableName.Decide("CABLE-B Input (VB-Audio Cable B)", "CABLE-B Output (VB-Audio Cable B)") == "OpenMic Output B", "cable name: extra cables stay apart");
            Check(CableName.Decide("CABLE Input (VB-Audio Virtual Cable)", "CABLE-B Output (VB-Audio Cable B)") == null
                && CableName.Decide("CABLE Input (VB-Audio Virtual Cable)", "Microphone (USB)") == null, "cable name: leaves other devices alone");
            Check(CableName.Decide("CABLE Input (VB-Audio Virtual Cable)", "My Mic (VB-Audio Virtual Cable)") == null
                && CableName.Decide("CABLE Input (VB-Audio Virtual Cable)", "OpenMic Output (VB-Audio Virtual Cable)") == null, "cable name: keeps one that was already changed");
            Check(OutputGuard.Decide(cable, all, ref main, ref stand) == null, "outputs: a cable chosen before the first start is left alone");
            Check(OutputGuard.Decide(head, all, ref main, ref stand) == null && main == "head", "outputs: remembers the headphones");
            Check(OutputGuard.Decide(cable, all, ref main, ref stand) == null, "outputs: a cable chosen on purpose is left alone");
            Check(OutputGuard.Decide(cable, without, ref main, ref stand) == lg && stand == "lg", "outputs: headphones gone, uses the monitor and not the cable");
            Check(OutputGuard.Decide(lg, without, ref main, ref stand) == null && main == "head", "outputs: waits for the headphones");
            Check(OutputGuard.Decide(lg, all, ref main, ref stand) == head && stand == "", "outputs: goes back to the headphones");
            OutputGuard.Decide(cable, without, ref main, ref stand);
            OutputGuard.Decide(digital, without, ref main, ref stand);
            Check(OutputGuard.Decide(digital, all, ref main, ref stand) == null && main == "digital", "outputs: does not undo your own choice");
        }

        static byte[] MutePacket(byte[] session, uint revision, bool muted)
        {
            return Packet(9, session, BigEndian(revision), new byte[] { (byte)(muted ? 1 : 0) });
        }

        static void MuteBothWays()
        {
            const int port = 48996;
            Dictionary<string, string> trusted = new Dictionary<string, string>();
            trusted[new string('0', 32)] = "Phone";
            using (Receiver r = new Receiver(port, trusted))
            using (UdpClient a = Phone(port))
            {
                byte[] hello = Packet(3, new byte[16], Encoding.UTF8.GetBytes("Phone")), session = new byte[8];
                Array.Copy(Ask(a, hello), 7, session, 0, 8);
                a.Client.ReceiveTimeout = 300;
                r.Muted = true;
                Thread.Sleep(50);
                Check(a.Available == 0, "mute: not sent to a phone app that does not know it");
                byte[] answer = Ask(a, MutePacket(session, 0, false));
                Check(answer.Length == 19 && answer[5] == 9 && answer[17] == 1 && answer[18] == 1 && r.Muted, "mute: a phone that is behind is told");
                byte[] p = MutePacket(session, 2, false);
                a.Send(p, p.Length);
                Thread.Sleep(50);
                Check(!r.Muted && a.Available == 0, "mute: the phone can unmute");
                p = MutePacket(new byte[8], 9, true);
                a.Send(p, p.Length);
                Thread.Sleep(50);
                Check(!r.Muted, "mute: other sessions are ignored");
                r.Muted = true;
                IPEndPoint any = new IPEndPoint(IPAddress.Any, 0);
                answer = a.Receive(ref any);
                Check(answer[5] == 9 && answer[17] == 3 && answer[18] == 1, "mute: a change on the PC is sent at once");
                Check(Ask(a, MutePacket(session, 3, false))[18] == 1 && r.Muted, "mute: the PC wins a tie");
                a.Send(Packet(6, session), 14);
                Thread.Sleep(50);
                Array.Copy(Ask(a, hello), 7, session, 0, 8);
                Check(Ask(a, MutePacket(session, 0, false))[18] == 1 && r.Muted, "mute: stays muted for the next connection");
            }
        }

        static void SpeakerBothWays()
        {
            const int port = 48995;
            Dictionary<string, string> trusted = new Dictionary<string, string>();
            trusted[new string('0', 32)] = "Phone";
            using (Receiver r = new Receiver(port, trusted))
            using (UdpClient a = Phone(port))
            {
                Func<uint, bool, byte[]> packet = delegate(uint revision, bool on) { byte[] p = MutePacket(sessionNow, revision, on); p[5] = 13; return p; };
                byte[] hello = Packet(3, new byte[16], Encoding.UTF8.GetBytes("Phone"));
                r.PhoneSpeaker = true;
                sessionNow = new byte[8];
                Array.Copy(Ask(a, hello), 7, sessionNow, 0, 8);
                a.Client.ReceiveTimeout = 300;
                byte[] answer = Ask(a, packet(0, false));
                Check(answer.Length == 19 && answer[5] == 13 && answer[17] == 0 && answer[18] == 1 && r.PhoneSpeaker, "speaker: the PC's choice counts until one is made on the phone");
                byte[] sent = packet(1, false);
                a.Send(sent, sent.Length);
                Thread.Sleep(50);
                Check(!r.PhoneSpeaker && !r.Muted && a.Available == 0, "speaker: the phone switches it, and not the mute");
                r.PhoneSpeaker = true;
                IPEndPoint any = new IPEndPoint(IPAddress.Any, 0);
                answer = a.Receive(ref any);
                Check(answer[5] == 13 && answer[17] == 2 && answer[18] == 1, "speaker: a change on the PC is sent at once");
                a.Send(Packet(6, sessionNow), 14);
                Thread.Sleep(50);
                Array.Copy(Ask(a, hello), 7, sessionNow, 0, 8);
                sent = packet(1, false);
                a.Send(sent, sent.Length);
                Thread.Sleep(50);
                Check(!r.PhoneSpeaker, "speaker: the phone's choice counts when it connects");
                byte[] info = Packet(7, sessionNow, new byte[] { 80, 0, 0, 25, 3 });
                a.Send(info, info.Length);
                Thread.Sleep(50);
                Check(r.Phone.CanPlay && r.Phone.SpeakerOnly, "speaker: the PC knows when the microphone is off");
            }
        }

        static byte[] sessionNow;

        static void SoundToPhone()
        {
            const int port = 48997;
            Dictionary<string, string> trusted = new Dictionary<string, string>();
            trusted[new string('0', 32)] = "Phone";
            byte[] pcm = new byte[Frame * 4];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = (byte)i;
            using (Receiver r = new Receiver(port, trusted))
            using (UdpClient a = Phone(port))
            {
                byte[] session = new byte[8];
                Array.Copy(Ask(a, Packet(3, new byte[16], Encoding.UTF8.GetBytes("Phone"))), 7, session, 0, 8);
                a.Client.ReceiveTimeout = 300;
                byte[] info = Packet(7, session, new byte[] { 80, 0, 0, 25 });
                a.Send(info, info.Length);
                Thread.Sleep(50);
                r.SendSound(pcm);
                Check(a.Available == 0 && !r.Phone.CanPlay && Ask(a, info)[5] == 0, "sound: not sent to a phone app that cannot play it");
                info = Packet(7, session, new byte[] { 80, 0, 0, 25, 1 });
                a.Send(info, info.Length);
                Thread.Sleep(50);
                r.SendSound(pcm);
                IPEndPoint from = null;
                byte[] got = a.Receive(ref from);
                bool same = got.Length == 18 + pcm.Length && got[5] == 8;
                for (int i = 0; same && i < pcm.Length; i++) same = got[18 + i] == pcm[i];
                for (int i = 0; same && i < 8; i++) same = got[6 + i] == session[i];
                Check(same, "sound: arrives at the phone unchanged");
            }
            using (Receiver r = new Receiver(port, trusted))
            {
                // Sound and answers share the USB connection and must not get mixed up.
                TcpClient c = new TcpClient("127.0.0.1", port);
                NetworkStream s = c.GetStream();
                s.ReadTimeout = 2000;
                byte[] hello = Packet(3, new byte[16], Encoding.UTF8.GetBytes("Phone")), session = new byte[8];
                Array.Copy(AskUsb(s, hello), 7, session, 0, 8);
                AskUsb(s, Packet(7, session, new byte[] { 80, 0, 0, 25, 1 }));
                Thread.Sleep(50);
                Thread sender = new Thread(delegate() { for (int i = 0; i < 300; i++) { r.SendSound(pcm); Thread.Sleep(1); } });
                sender.Start();
                int sounds = 0, answers = 0;
                for (int i = 0; i < 100; i++)
                {
                    byte[] p = AskUsb(s, hello);
                    while (p[5] == 8) { sounds++; if (p.Length != 18 + pcm.Length) break; p = ReadUsb(s); }
                    if (p[5] == 4 && p[6] == 1) answers++;
                    Thread.Sleep(2);
                }
                sender.Join();
                Check(answers == 100 && sounds > 50, "sound: shares the USB connection with the answers (" + sounds + " and " + answers + ")");
                c.Close();
            }
        }

        static void Stereo(float[] b, int frames, ref long at)
        {
            for (int i = 0; i < frames; i++, at++)
            {
                b[2 * i] = (float)(0.5 * Math.Sin(2 * Math.PI * Tone * at / 48000));
                b[2 * i + 1] = (float)(0.25 * Math.Sin(2 * Math.PI * 500 * at / 48000));
            }
        }

        static void Copies()
        {
            foreach (double speed in new double[] { 1.0003, 0.9997 })
            {
                CopyBuffer c = new CopyBuffer();
                List<float> left = new List<float>(), right = new List<float>();
                float[] b = new float[2048];
                long at = 0;
                int deepest = 0;
                double owed = 0;
                for (int t = 0; t < 18000; t++) // three minutes, both sides 10 ms at a time
                {
                    owed += 480 * speed;
                    int n = (int)owed;
                    owed -= n;
                    Stereo(b, n, ref at);
                    c.Write(b, n);
                    c.Read(b, 480);
                    if (t > 1000) deepest = Math.Max(deepest, c.DepthMs);
                    if (t > 17500) for (int i = 0; i < 480; i++) { left.Add(b[2 * i]); right.Add(b[2 * i + 1]); }
                }
                double l = Power(left, 0, 4800, Tone), r = Power(right, 0, 4800, 500), rough = Roughness(left, 0);
                Check(c.Underruns <= 1 && deepest <= 40, "copy, clock x" + speed + ": " + c.Underruns + " dropouts, at most " + deepest + " ms waiting");
                Check(rough < 0.0125 && l > 0.45 && r > 0.23, "copy, clock x" + speed + ": clean, left and right kept apart (" + rough.ToString("F4") + ", " + l.ToString("F2") + ", " + r.ToString("F2") + ")");
            }

            CopyBuffer d = new CopyBuffer();
            float[] x = new float[960];
            long pos = 0;
            List<float> heard = new List<float>();
            for (int t = 0; t < 600; t++)
            {
                if (t == 200) d.DelayMs = 250;
                if (t == 400) d.DelayMs = 0;
                Stereo(x, 480, ref pos);
                d.Write(x, 480);
                d.Read(x, 480);
                if (t == 399) Check(d.DepthMs >= 255 && d.DepthMs <= 300, "copy: delay is applied (" + d.DepthMs + " ms)");
                if (t > 100) for (int i = 0; i < 480; i++) heard.Add(x[2 * i]);
            }
            Check(d.DepthMs < 40, "copy: delay is removed again (" + d.DepthMs + " ms)");
            Check(Roughness(heard, 0) < 0.14, "copy: changing the delay does not click (" + Roughness(heard, 0).ToString("F4") + ")");
        }

        static void Share(string fromName, string toName)
        {
            AudioDevice from = Find(Wasapi.Render, fromName), to = Find(Wasapi.Render, toName);
            Environment.SetEnvironmentVariable("OPENMIC_MAIN", fromName);
            long direct = 0;
            double normal; // virtual devices are not perfectly clean themselves
            using (new AudioOutput(to.Id, delegate(float[] b, int n) { Stereo(b, n, ref direct); }, 2))
            {
                Thread.Sleep(500);
                List<float> x = Record(to, 1.5, true);
                normal = Roughness(x.GetRange(24000, 24000), 0) / Power(x, 24000, 24000, Tone);
            }
            Dictionary<string, CopyChoice> choices = new Dictionary<string, CopyChoice>();
            choices[to.Id] = CopyChoice.Parse("1,100,0");
            choices[from.Id] = CopyChoice.Parse("1,100,0"); // must be ignored: it would feed back
            choices[SoundSharer.Phone] = CopyChoice.Parse("1,50,0");
            int frames = 0, loudest = 0;
            double phase = 0;
            AudioOutput.Fill tone = delegate(float[] b, int n)
            {
                for (int i = 0; i < n; i++) { b[i] = (float)(0.3 * Math.Sin(phase)); phase += 2 * Math.PI * Tone / 48000; }
            };
            using (AudioOutput player = new AudioOutput(from.Id, tone))
            using (SoundSharer s = new SoundSharer(choices, delegate(byte[] p)
            {
                frames++;
                for (int i = 0; i < p.Length; i += 2) loudest = Math.Max(loudest, Math.Abs((int)BitConverter.ToInt16(p, i)));
            }))
            {
                List<AudioDevice> present = new List<AudioDevice>();
                present.Add(from);
                present.Add(to);
                s.Apply(present, true);
                Thread.Sleep(2000);
                List<float> source = Record(from, 1.5, true), copy = Record(to, 1.5, true);
                double a = Power(source, 24000, 24000, Tone), c = Power(copy, 24000, 24000, Tone), rough = Roughness(copy.GetRange(24000, 24000), 0);
                Check(a > 0.02 && Math.Abs(c / a - 1) < 0.1, "share: \"" + to.Name + "\" plays the same sound (" + a.ToString("F3") + " and " + c.ToString("F3") + ")");
                Check(rough / c < normal * 1.3 + 0.005, "share: the copy is as clean as playing directly (" + (rough / c).ToString("F3") + " and " + normal.ToString("F3") + ")");
                Check(frames > 800 && Math.Abs(loudest / 32768.0 / a - 0.25) < 0.03, "share: the phone gets " + frames + " frames at a quarter of the level (" + (loudest / 32768.0 / a).ToString("F2") + ")");
                Console.WriteLine("      " + s.Describe(to.Id));
                Check(s.Error(from.Id) == null && s.Error(to.Id) == null, "share: no device errors");
            }
            Environment.SetEnvironmentVariable("OPENMIC_MAIN", null);
        }

        // ---- Voice processing --------------------------------------------

        /// <summary>Level in dB that a steady tone has after processing.</summary>
        static double Through(VoiceChain v, double hz, double db, out double peak)
        {
            float[] x = new float[48000];
            for (int i = 0; i < x.Length; i++) x[i] = (float)(VoiceChain.Linear((float)db) * Math.Sin(2 * Math.PI * hz * i / 48000));
            v.Process(x, x.Length);
            peak = 0;
            foreach (float f in x) peak = Math.Max(peak, Math.Abs(f));
            return VoiceChain.Decibels((float)Power(x, 24000, 24000, hz));
        }

        static void Voice()
        {
            double peak, a, b;
            VoiceChain v = new VoiceChain();
            Check(Math.Abs(Through(v, 1000, -20, out peak) + 20) < 0.1, "voice: unchanged with everything off");
            v.GainDb = 12;
            Check(Math.Abs(Through(v, 1000, -30, out peak) + 18) < 0.1, "voice: +12 dB gain is 12 dB");
            v.GainDb = 30;
            Through(v, 1000, -6, out peak);
            Check(peak <= 0.892, "voice: limiter prevents clipping (peak " + peak.ToString("F3") + ")");

            v = new VoiceChain();
            v.LowCut = true;
            a = Through(v, 40, -20, out peak); b = Through(v, 300, -20, out peak);
            Check(a < -33 && b > -20.5, "voice: low cut removes 40 Hz (" + a.ToString("F0") + " dB) and keeps 300 Hz (" + b.ToString("F1") + " dB)");

            v = new VoiceChain();
            v.GateDb = -45;
            a = Through(v, 1000, -55, out peak); b = Through(v, 1000, -30, out peak);
            Check(a < -90 && b > -30.1, "voice: gate mutes noise and passes speech");

            v = new VoiceChain();
            v.EvenOut = true;
            a = Through(v, 1000, -40, out peak); b = Through(v, 1000, -10, out peak);
            Check(b - a < 22 && b > a, "voice: 30 dB between quiet and loud becomes " + (b - a).ToString("F0") + " dB");
        }

        static void Noise()
        {
            double peak, a, b, c;
            VoiceChain v = new VoiceChain();
            v.Eq = 2; // Warm
            a = Through(v, 80, -30, out peak); b = Through(v, 1000, -30, out peak); c = Through(v, 15000, -30, out peak);
            Check(a > -27.5 && Math.Abs(b + 30) < 0.8 && c < -31.3, "voice: warm EQ lifts lows and softens highs (" + a.ToString("F1") + ", " + b.ToString("F1") + ", " + c.ToString("F1") + " dB)");
            v.Eq = 3; // Clear
            a = Through(v, 80, -30, out peak); b = Through(v, 3500, -30, out peak);
            Check(a < -32 && b > -27.5, "voice: clear EQ cuts lows and lifts speech detail (" + a.ToString("F1") + ", " + b.ToString("F1") + " dB)");
            v = new VoiceChain();
            v.SoftenS = true;
            a = Through(v, 8000, -20, out peak); b = Through(v, 500, -20, out peak);
            c = Through(v, 8000, -45, out peak);
            Check(a < -24 && c < -49 && b > -20.3, "voice: softens S sounds (" + a.ToString("F1") + " dB) and keeps vowels (" + b.ToString("F1") + " dB)");

            NoiseRemover n = new NoiseRemover();
            n.Enabled = true;
            for (int i = 0; i < 500 && n.Current == NoiseRemover.State.Loading; i++) Thread.Sleep(20);
            Check(n.Current == NoiseRemover.State.On, "noise removal: loads " + n.Error);
            Random random = new Random(1);
            float[] block = new float[128];
            double before = 0, after = 0, longest = 0;
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            for (int k = 0; k < 1500; k++) // 4 seconds in real time
            {
                while (w.Elapsed.TotalSeconds < k * 128 / 48000.0) Thread.Sleep(1);
                for (int i = 0; i < 128; i++) block[i] = (float)(random.NextDouble() - 0.5) * 0.2f;
                if (k > 750) foreach (float x in block) before += x * x;
                double started = w.Elapsed.TotalMilliseconds;
                n.Process(block, 128);
                longest = Math.Max(longest, w.Elapsed.TotalMilliseconds - started);
                if (k > 750) foreach (float x in block) after += x * x;
            }
            double db = 10 * Math.Log10((after + 1e-12) / before);
            Check(db < -20, "noise removal: hiss drops by " + (-db).ToString("F0") + " dB, longest wait " + longest.ToString("F1") + " ms");
        }

        // ---- Real devices ------------------------------------------------

        static AudioDevice Find(int flow, string name)
        {
            foreach (AudioDevice d in Wasapi.List(flow)) if (d.Name.Contains(name)) return d;
            throw new Exception("No device containing: " + name);
        }

        static List<float> Record(AudioDevice device, double seconds, bool loopback)
        {
            IAudioClient c = Wasapi.Open(device.Id);
            WaveFormat f = WaveFormat.Pcm16(48000, 1);
            c.Initialize(0, Wasapi.AutoConvert | Wasapi.GoodResampler | (loopback ? 0x00020000u : 0u), 2000000, 0, ref f, IntPtr.Zero);
            Guid iid = typeof(IAudioCaptureClient).GUID;
            IAudioCaptureClient cap = (IAudioCaptureClient)c.GetService(ref iid);
            List<float> all = new List<float>();
            c.Start();
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end)
            {
                Thread.Sleep(5);
                while (cap.GetNextPacketSize() > 0)
                {
                    IntPtr p; int n, flags; long pos, qpc;
                    if (cap.GetBuffer(out p, out n, out flags, out pos, out qpc) != 0) break;
                    short[] s = new short[n];
                    if ((flags & 2) == 0) Marshal.Copy(p, s, 0, n);
                    foreach (short v in s) all.Add(v / 32768f);
                    cap.ReleaseBuffer(n);
                }
            }
            c.Stop();
            return all;
        }

        static void Listen(AudioDevice mic, double seconds, bool loopback)
        {
            Console.WriteLine("Listening to " + mic.Name);
            List<float> x = Record(mic, seconds, loopback);
            for (int at = 0; at + 24000 <= x.Count; at += 24000)
            {
                double sum = 0, best = 0, hz = 0;
                for (int i = 0; i < 24000; i++) sum += x[at + i] * x[at + i];
                for (double h = 50; h <= 4000; h += 10) { double p = Power(x, at, 4800, h); if (p > best) { best = p; hz = h; } }
                Console.WriteLine((at / 48000.0).ToString("F1") + " s  rms " + Math.Sqrt(sum / 24000).ToString("F4") + "  strongest " + hz + " Hz at " + best.ToString("F4"));
            }
        }

        static void Cable(string name)
        {
            AudioDevice speaker = Find(Wasapi.Render, name), mic = Find(Wasapi.Capture, name);
            JitterBuffer j = new JitterBuffer();
            bool run = true;
            Thread feeder = new Thread(delegate()
            {
                System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
                for (long s = 0; run; s++)
                {
                    while (w.ElapsedMilliseconds < s * 5) Thread.Sleep(1);
                    j.Put((uint)s, ToneFrame(s), 0);
                }
            });
            feeder.Start();
            List<float> x, played;
            string error;
            using (AudioOutput o = new AudioOutput(speaker.Id, j.Read)) { Thread.Sleep(1000); played = Record(speaker, 3, true); x = Record(mic, 4, false); error = o.Error; }
            run = false;
            double sent = played.Count > 96000 ? Power(played, 48000, 48000, Tone) : 0;
            Check(sent > 0.05, "output: tone reaches \"" + speaker.Name + "\" (level " + sent.ToString("F3") + ")");
            double level = x.Count > 96000 ? Power(x, 48000, 48000, Tone) : 0;
            Check(error == null && level > 0.05, "cable: tone played into \"" + speaker.Name + "\" is heard on \"" + mic.Name + "\" (level " + level.ToString("F3") + ", " + j.Underruns + " dropouts" + (error == null ? "" : ", " + error) + ")");
        }
    }
}
