// Managed DXT1/3/5 decoder replacing the Windows-only squishinterface DLL. Integer rounding follows libsquish.
using System.Threading.Tasks;

namespace System.Drawing
{
    internal static class DdsSquish
    {
        [Flags] public enum SquishFlags { kDxt1 = 1, kDxt3 = 2, kDxt5 = 4 }

        public static byte[] CompressImage(byte[] pixels, int width, int height, SquishFlags flags, float[] metric = null)
            => throw new NotSupportedException("DXT compression is not supported.");

        public static byte[] DecompressImage(byte[] blocks, int width, int height, SquishFlags flags)
        {
            byte[] o = new byte[width * height * 4];
            bool dxt1 = (flags & SquishFlags.kDxt1) != 0, dxt3 = (flags & SquishFlags.kDxt3) != 0;
            int bs = dxt1 ? 8 : 16, bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
            Parallel.For(0, bh, by =>
            {
                Span<int> c = stackalloc int[16];
                Span<int> a = stackalloc int[8];
                for (int bx = 0; bx < bw; bx++)
                {
                    int p = (by * bw + bx) * bs, q = dxt1 ? p : p + 8;
                    if (p + bs > blocks.Length) return;
                    int c0 = blocks[q] | blocks[q + 1] << 8, c1 = blocks[q + 2] | blocks[q + 3] << 8;
                    Unpack(c0, c, 0); Unpack(c1, c, 4);
                    bool three = dxt1 && c0 <= c1;
                    for (int i = 0; i < 3; i++)
                    {
                        c[8 + i] = three ? (c[i] + c[4 + i]) / 2 : (2 * c[i] + c[4 + i]) / 3;
                        c[12 + i] = three ? 0 : (c[i] + 2 * c[4 + i]) / 3;
                    }
                    c[11] = 255; c[15] = three ? 0 : 255;
                    uint ci = BitConverter.ToUInt32(blocks, q + 4);
                    ulong ai = dxt1 ? 0 : BitConverter.ToUInt64(blocks, p);
                    if (!dxt1 && !dxt3)
                    {
                        int a0 = blocks[p], a1 = blocks[p + 1];
                        a[0] = a0; a[1] = a1;
                        if (a0 > a1) for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a0 + i * a1) / 7;
                        else { for (int i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a0 + i * a1) / 5; a[6] = 0; a[7] = 255; }
                        ai >>= 16;
                    }
                    for (int i = 0; i < 16; i++)
                    {
                        int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                        if (x >= width || y >= height) continue;
                        int k = (int)(ci >> (2 * i) & 3) * 4, d = (y * width + x) * 4;
                        o[d] = (byte)c[k]; o[d + 1] = (byte)c[k + 1]; o[d + 2] = (byte)c[k + 2];
                        o[d + 3] = dxt1 ? (byte)c[k + 3] : dxt3 ? (byte)((int)(ai >> (4 * i) & 15) * 17) : (byte)a[(int)(ai >> (3 * i) & 7)];
                    }
                }
            });
            return o;
        }

        static void Unpack(int v, Span<int> c, int o)
        {
            int r = v >> 11 & 31, g = v >> 5 & 63, b = v & 31;
            c[o] = r << 3 | r >> 2; c[o + 1] = g << 2 | g >> 4; c[o + 2] = b << 3 | b >> 2; c[o + 3] = 255;
        }
    }
}
