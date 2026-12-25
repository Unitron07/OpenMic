using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace OpenMic
{
    /// <summary>Writes app.ico in every size Windows asks for. Only needed after changing the logo; see docs/DEVELOPMENT.md.</summary>
    static class MakeIcon
    {
        static void Main(string[] args)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            byte[][] images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
                using (Bitmap b = new Bitmap(sizes[i], sizes[i], PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(b)) Theme.Logo(g, sizes[i]);
                    images[i] = sizes[i] == 256 ? Png(b) : Dib(b);
                }

            using (BinaryWriter w = new BinaryWriter(File.Create(args[0])))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); // 256 is stored as 0
                    w.Write((short)0); w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] image in images) w.Write(image);
            }
        }

        static byte[] Png(Bitmap b)
        {
            using (MemoryStream m = new MemoryStream()) { b.Save(m, ImageFormat.Png); return m.ToArray(); }
        }

        static byte[] Dib(Bitmap b)
        {
            int n = b.Width;
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(m))
            {
                w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32);
                w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                BitmapData d = b.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] row = new byte[n * 4];
                for (int y = n - 1; y >= 0; y--) { Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + y * d.Stride), row, 0, row.Length); w.Write(row); }
                b.UnlockBits(d);
                w.Write(new byte[(n + 31) / 32 * 4 * n]); // unused mask
                return m.ToArray();
            }
        }
    }
}
