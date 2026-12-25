using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OpenMic
{
    /// <summary>A P-256 key pair. Public keys are exchanged as 64 bytes, X then Y.</summary>
    public sealed class KeyPair
    {
        public const int PublicSize = 64;
        static readonly byte[] PublicStart = { (byte)'E', (byte)'C', (byte)'K', (byte)'1', 32, 0, 0, 0 };

        readonly CngKey key;
        public readonly byte[] Public;

        KeyPair(CngKey key)
        {
            this.key = key;
            Public = new byte[PublicSize];
            Array.Copy(key.Export(CngKeyBlobFormat.EccPublicBlob), PublicStart.Length, Public, 0, PublicSize);
        }

        public static KeyPair Create()
        {
            CngKeyCreationParameters p = new CngKeyCreationParameters();
            p.ExportPolicy = CngExportPolicies.AllowPlaintextExport;
            return new KeyPair(CngKey.Create(CngAlgorithm.ECDiffieHellmanP256, null, p));
        }

        /// <summary>Encrypted by Windows for this user account.</summary>
        public string Save()
        {
            return Convert.ToBase64String(ProtectedData.Protect(key.Export(CngKeyBlobFormat.EccPrivateBlob), null, DataProtectionScope.CurrentUser));
        }

        /// <summary>Null if there is none yet, or it cannot be read.</summary>
        public static KeyPair Load(string saved)
        {
            try
            {
                if (saved != "") return new KeyPair(CngKey.Import(ProtectedData.Unprotect(Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser), CngKeyBlobFormat.EccPrivateBlob));
            }
            catch (FormatException) { }
            catch (CryptographicException) { }
            return null;
        }

        /// <summary>SHA-256 of the shared secret. Throws CryptographicException if the other key is not a valid one.</summary>
        public byte[] Agree(byte[] otherPublic)
        {
            byte[] blob = new byte[PublicStart.Length + PublicSize];
            PublicStart.CopyTo(blob, 0);
            Array.Copy(otherPublic, 0, blob, PublicStart.Length, PublicSize);
            using (CngKey other = CngKey.Import(blob, CngKeyBlobFormat.EccPublicBlob))
            using (ECDiffieHellmanCng agreement = new ECDiffieHellmanCng(key)) return agreement.DeriveKeyMaterial(other);
        }
    }

    /// <summary>Encrypts and checks the packets between this PC and one phone, with AES-256-GCM. See docs/PROTOCOL.md.</summary>
    public sealed class SecureChannel : IDisposable
    {
        public const int CounterSize = 8, TagSize = 16, Overhead = CounterSize + TagSize;

        readonly object sending = new object(), receiving = new object();
        readonly AesGcm seal, open;
        public readonly byte[] PeerKey;
        long sent;
        long newest = -1;
        ulong seen; // which of the last 64 counters arrived; bit 0 is the newest

        /// <param name="isPhone">True on the phone's side. Only the tests use that here.</param>
        public SecureChannel(KeyPair myOnce, KeyPair mine, byte[] theirOnce, byte[] theirs, bool isPhone)
        {
            PeerKey = theirs;
            byte[] all = Join(Encoding.ASCII.GetBytes("OpenMic 1"), myOnce.Agree(theirOnce), mine.Agree(theirs),
                isPhone ? myOnce.Public : theirOnce, isPhone ? mine.Public : theirs, isPhone ? theirOnce : myOnce.Public, isPhone ? theirs : mine.Public);
            byte[] key, fromPhone, fromPc;
            using (SHA256 sha = SHA256.Create()) key = sha.ComputeHash(all);
            using (HMACSHA256 h = new HMACSHA256(key))
            {
                fromPhone = h.ComputeHash(Encoding.ASCII.GetBytes("phone"));
                fromPc = h.ComputeHash(Encoding.ASCII.GetBytes("pc"));
            }
            seal = new AesGcm(isPhone ? fromPhone : fromPc);
            open = new AesGcm(isPhone ? fromPc : fromPhone);
        }

        static byte[] Join(params byte[][] parts)
        {
            int n = 0;
            foreach (byte[] p in parts) n += p.Length;
            byte[] all = new byte[n];
            n = 0;
            foreach (byte[] p in parts) { p.CopyTo(all, n); n += p.Length; }
            return all;
        }

        /// <summary>Writes counter, encrypted packet and tag at the given place.</summary>
        public void Seal(byte[] plain, byte[] to, int at)
        {
            lock (sending)
            {
                long n = sent++;
                for (int i = 0; i < CounterSize; i++) to[at + i] = (byte)(n >> (56 - 8 * i));
                seal.Encrypt(to, at, plain, plain.Length, to, at + CounterSize, at + CounterSize + plain.Length);
            }
        }

        /// <summary>The packet inside, or null if it was changed, repeated or made with another key.</summary>
        public byte[] Open(byte[] from, int at, int length)
        {
            if (length < Overhead) return null;
            long n = 0;
            for (int i = 0; i < CounterSize; i++) n = n << 8 | from[at + i];
            byte[] plain = new byte[length - Overhead];
            lock (receiving)
            {
                if (n < 0 || n <= newest - 64 || n <= newest && (seen >> (int)(newest - n) & 1) != 0) return null;
                if (!open.Decrypt(from, at, from, at + CounterSize, plain.Length, at + length - TagSize, plain)) return null;
                if (n > newest)
                {
                    seen = n - newest >= 64 ? 1 : seen << (int)(n - newest) | 1;
                    newest = n;
                }
                else seen |= 1UL << (int)(newest - n);
            }
            return plain;
        }

        public void Dispose() { lock (sending) seal.Dispose(); lock (receiving) open.Dispose(); }

        /// <summary>.NET Framework has no AES-GCM of its own, but Windows does.</summary>
        sealed class AesGcm : IDisposable
        {
            static readonly IntPtr Algorithm = OpenAlgorithm();
            IntPtr key;
            readonly byte[] nonce = new byte[12];

            static IntPtr OpenAlgorithm()
            {
                IntPtr h;
                Check(BCryptOpenAlgorithmProvider(out h, "AES", null, 0));
                byte[] mode = Encoding.Unicode.GetBytes("ChainingModeGCM\0");
                Check(BCryptSetProperty(h, "ChainingMode", mode, mode.Length, 0));
                return h;
            }

            public AesGcm(byte[] secret) { Check(BCryptGenerateSymmetricKey(Algorithm, out key, IntPtr.Zero, 0, secret, secret.Length, 0)); }

            static void Check(int status) { if (status != 0) throw new CryptographicException(status); }

            public void Encrypt(byte[] counter, int counterAt, byte[] plain, int length, byte[] to, int at, int tagAt)
            {
                Check(Run(true, counter, counterAt, plain, 0, length, to, at, to, tagAt));
            }

            public bool Decrypt(byte[] counter, int counterAt, byte[] from, int at, int length, int tagAt, byte[] plain)
            {
                return Run(false, counter, counterAt, from, at, length, plain, 0, from, tagAt) == 0;
            }

            int Run(bool encrypt, byte[] counter, int counterAt, byte[] from, int fromAt, int length, byte[] to, int toAt, byte[] tag, int tagAt)
            {
                if (key == IntPtr.Zero) return -1;
                Array.Copy(counter, counterAt, nonce, 4, CounterSize);
                GCHandle n = GCHandle.Alloc(nonce, GCHandleType.Pinned), f = GCHandle.Alloc(from, GCHandleType.Pinned),
                    t = GCHandle.Alloc(to, GCHandleType.Pinned), g = GCHandle.Alloc(tag, GCHandleType.Pinned);
                try
                {
                    AuthInfo a = new AuthInfo();
                    a.Size = Marshal.SizeOf(typeof(AuthInfo));
                    a.Version = 1;
                    a.Nonce = n.AddrOfPinnedObject();
                    a.NonceSize = nonce.Length;
                    a.Tag = g.AddrOfPinnedObject() + tagAt;
                    a.TagSize = TagSize;
                    int done;
                    IntPtr source = f.AddrOfPinnedObject() + fromAt, target = t.AddrOfPinnedObject() + toAt;
                    return encrypt ? BCryptEncrypt(key, source, length, ref a, IntPtr.Zero, 0, target, length, out done, 0)
                        : BCryptDecrypt(key, source, length, ref a, IntPtr.Zero, 0, target, length, out done, 0);
                }
                finally { n.Free(); f.Free(); t.Free(); g.Free(); }
            }

            public void Dispose()
            {
                if (key != IntPtr.Zero) BCryptDestroyKey(key);
                key = IntPtr.Zero;
                GC.SuppressFinalize(this);
            }

            ~AesGcm() { Dispose(); }

            [StructLayout(LayoutKind.Sequential)]
            struct AuthInfo
            {
                public int Size, Version;
                public IntPtr Nonce;
                public int NonceSize;
                public IntPtr Data;
                public int DataSize;
                public IntPtr Tag;
                public int TagSize;
                public IntPtr Mac;
                public int MacSize, DataDone;
                public long Done;
                public int Flags;
            }

            [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string id, string provider, int flags);
            [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptSetProperty(IntPtr o, string name, byte[] value, int size, int flags);
            [DllImport("bcrypt.dll")] static extern int BCryptGenerateSymmetricKey(IntPtr algorithm, out IntPtr key, IntPtr buffer, int size, byte[] secret, int secretSize, int flags);
            [DllImport("bcrypt.dll")] static extern int BCryptEncrypt(IntPtr key, IntPtr from, int size, ref AuthInfo info, IntPtr iv, int ivSize, IntPtr to, int toSize, out int done, int flags);
            [DllImport("bcrypt.dll")] static extern int BCryptDecrypt(IntPtr key, IntPtr from, int size, ref AuthInfo info, IntPtr iv, int ivSize, IntPtr to, int toSize, out int done, int flags);
            [DllImport("bcrypt.dll")] static extern int BCryptDestroyKey(IntPtr key);
        }
    }
}
