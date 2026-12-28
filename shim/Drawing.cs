// Managed stand-in for the System.Drawing (GDI+) calls used by SimRipper. Pixels are BGRA, 8 bits per channel.
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace System.Drawing.Imaging
{
    public enum PixelFormat { Format32bppArgb, Format32bppPArgb }
    public enum ImageLockMode { ReadOnly = 1, WriteOnly = 2, ReadWrite = 3 }
    public enum ColorMatrixFlag { Default }
    public enum ColorAdjustType { Default, Bitmap }
    public sealed class ImageFormat { public static readonly ImageFormat Png = new ImageFormat(); }

    public sealed class BitmapData
    {
        public int Width, Height, Stride;
        public IntPtr Scan0;
        public PixelFormat PixelFormat;
        internal byte[] Temp;       // set when the caller asked for another format than the bitmap's own
        internal Rectangle Rect;
        internal ImageLockMode Mode;
    }

    public sealed class ColorMatrix
    {
        internal readonly float[] M = new float[25];
        public ColorMatrix(float[][] m) { for (int r = 0; r < 5; r++) for (int c = 0; c < 5; c++) M[r * 5 + c] = m[r][c]; }
        public float Matrix33 { get => M[18]; set => M[18] = value; }
    }

    public sealed class ImageAttributes : IDisposable
    {
        internal float[] Matrix;
        public void SetColorMatrix(ColorMatrix m) => Matrix = (float[])m.M.Clone();
        public void SetColorMatrix(ColorMatrix m, ColorMatrixFlag f, ColorAdjustType t) => SetColorMatrix(m);
        public void Dispose() { }
    }
}

namespace System.Drawing.Drawing2D
{
    public enum InterpolationMode { Default, Low, High, Bilinear, Bicubic, NearestNeighbor, HighQualityBilinear, HighQualityBicubic }
    public enum CompositingMode { SourceOver, SourceCopy }
    public enum CompositingQuality { Default, HighSpeed, HighQuality }
    public enum SmoothingMode { Default, HighQuality }
    public enum PixelOffsetMode { Default, HighSpeed, HighQuality }
}

namespace System.Drawing
{
    public enum GraphicsUnit { Pixel }
    public sealed class FontFamily { public FontFamily(string name) { } }
    public sealed class Font { public Font(FontFamily f, float size) { } }
    public abstract class Brush : IDisposable { public void Dispose() { } }
    public sealed class SolidBrush : Brush { internal readonly Color Color; public SolidBrush(Color c) { Color = c; } }

    public abstract class Image : IDisposable
    {
        internal byte[] Data;       // pinned, so LockBits can hand out pointers
        public int Width { get; protected set; }
        public int Height { get; protected set; }
        public Size Size => new Size(Width, Height);
        public PixelFormat PixelFormat { get; protected set; }
        internal bool Premultiplied => PixelFormat == PixelFormat.Format32bppPArgb;
        public void Dispose() { }   // memory is left to the GC: upstream sometimes reads images after disposing them
        public static Image FromStream(Stream s) => new Bitmap(s);
        public void Save(string path) { using var f = File.Create(path); Png.Write(f, (Bitmap)this); }
        public void Save(Stream s, ImageFormat f) => Png.Write(s, (Bitmap)this);
    }

    public sealed class Bitmap : Image
    {
        public Bitmap(int w, int h) : this(w, h, PixelFormat.Format32bppArgb) { }
        public Bitmap(int w, int h, PixelFormat f)
        {
            if (w <= 0 || h <= 0) throw new ArgumentException("Bitmap size must be positive");
            Width = w; Height = h; PixelFormat = f;
            Data = GC.AllocateArray<byte>(w * h * 4, true);
        }
        public Bitmap(Image src) : this(src, src.Width, src.Height) { }
        public Bitmap(Image src, Size s) : this(src, s.Width, s.Height) { }
        public Bitmap(Image src, int w, int h) : this(w, h)
        {
            using var g = Graphics.FromImage(this);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(src, new Rectangle(0, 0, w, h));
        }
        public Bitmap(Stream s)
        {
            Png.Read(s, out int w, out int h, out byte[] d);
            Width = w; Height = h; Data = d; PixelFormat = PixelFormat.Format32bppArgb;
        }

        public Color GetPixel(int x, int y) { int o = (y * Width + x) * 4; var p = Pixel.Straight(Data, o, Premultiplied); return Color.FromArgb(p.a, p.r, p.g, p.b); }
        public void SetPixel(int x, int y, Color c)
        {
            int o = (y * Width + x) * 4;
            Data[o] = c.B; Data[o + 1] = c.G; Data[o + 2] = c.R; Data[o + 3] = c.A;
            if (Premultiplied) Pixel.Multiply(Data, o);
        }

        public unsafe BitmapData LockBits(Rectangle r, ImageLockMode mode, PixelFormat f)
        {
            if (r.X < 0 || r.Y < 0 || r.Right > Width || r.Bottom > Height) throw new ArgumentException("Lock rectangle is outside the bitmap");
            var d = new BitmapData { Width = r.Width, Height = r.Height, PixelFormat = f, Rect = r, Mode = mode };
            if (f == PixelFormat)
            {
                d.Stride = Width * 4;
                d.Scan0 = Marshal.UnsafeAddrOfPinnedArrayElement(Data, (r.Y * Width + r.X) * 4);
                return d;
            }
            d.Stride = r.Width * 4;
            d.Temp = GC.AllocateArray<byte>(r.Width * r.Height * 4, true);
            for (int y = 0; y < r.Height; y++) Buffer.BlockCopy(Data, ((y + r.Y) * Width + r.X) * 4, d.Temp, y * d.Stride, d.Stride);
            Pixel.Convert(d.Temp, Premultiplied, f == PixelFormat.Format32bppPArgb);
            d.Scan0 = Marshal.UnsafeAddrOfPinnedArrayElement(d.Temp, 0);
            return d;
        }

        public void UnlockBits(BitmapData d)
        {
            if (d.Temp == null || d.Mode == ImageLockMode.ReadOnly) return;
            Pixel.Convert(d.Temp, d.PixelFormat == PixelFormat.Format32bppPArgb, Premultiplied);
            for (int y = 0; y < d.Height; y++) Buffer.BlockCopy(d.Temp, y * d.Stride, Data, ((y + d.Rect.Y) * Width + d.Rect.X) * 4, d.Stride);
        }
    }

    internal static class Pixel
    {
        internal static byte Clamp(float v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + .5f);
        internal static (byte b, byte g, byte r, byte a) Straight(byte[] d, int o, bool pre)
        {
            int a = d[o + 3];
            if (!pre || a == 255) return (d[o], d[o + 1], d[o + 2], (byte)a);
            if (a == 0) return (0, 0, 0, 0);
            return ((byte)Math.Min(255, (d[o] * 255 + a / 2) / a), (byte)Math.Min(255, (d[o + 1] * 255 + a / 2) / a), (byte)Math.Min(255, (d[o + 2] * 255 + a / 2) / a), (byte)a);
        }
        internal static void Multiply(byte[] d, int o) { int a = d[o + 3]; for (int i = 0; i < 3; i++) d[o + i] = (byte)((d[o + i] * a + 127) / 255); }
        internal static void Convert(byte[] d, bool from, bool to)
        {
            if (from == to) return;
            for (int o = 0; o < d.Length; o += 4)
                if (to) Multiply(d, o); else { var p = Straight(d, o, true); d[o] = p.b; d[o + 1] = p.g; d[o + 2] = p.r; }
        }
    }

    public sealed class Graphics : IDisposable
    {
        readonly Image dst;
        Graphics(Image d) { dst = d; }
        public static Graphics FromImage(Image i) => new Graphics(i);
        public InterpolationMode InterpolationMode { get; set; }
        public CompositingMode CompositingMode { get; set; }
        public CompositingQuality CompositingQuality { get; set; }
        public SmoothingMode SmoothingMode { get; set; }
        public PixelOffsetMode PixelOffsetMode { get; set; }
        public void Dispose() { }
        public object Save() => null;

        public void Clear(Color c) => Fill(c, 0, 0, dst.Width, dst.Height, true);
        public void FillRectangle(Brush b, int x, int y, int w, int h) => Fill(((SolidBrush)b).Color, x, y, w, h, CompositingMode == CompositingMode.SourceCopy);
        void Fill(Color c, int x, int y, int w, int h, bool copy)
        {
            for (int j = Math.Max(0, y); j < Math.Min(dst.Height, y + h); j++)
                for (int i = Math.Max(0, x); i < Math.Min(dst.Width, x + w); i++) Put((j * dst.Width + i) * 4, c.B, c.G, c.R, c.A, copy);
        }

        public void DrawImage(Image src, Point p) => Draw(src, p.X, p.Y, src.Width, src.Height, 0, 0, src.Width, src.Height, null);
        public void DrawImage(Image src, Rectangle d) => Draw(src, d.X, d.Y, d.Width, d.Height, 0, 0, src.Width, src.Height, null);
        public void DrawImage(Image src, int x, int y, int w, int h) => Draw(src, x, y, w, h, 0, 0, src.Width, src.Height, null);
        public void DrawImage(Image src, Rectangle d, int sx, int sy, int sw, int sh, GraphicsUnit u) => Draw(src, d.X, d.Y, d.Width, d.Height, sx, sy, sw, sh, null);
        public void DrawImage(Image src, Rectangle d, int sx, int sy, int sw, int sh, GraphicsUnit u, ImageAttributes a) => Draw(src, d.X, d.Y, d.Width, d.Height, sx, sy, sw, sh, a?.Matrix);

        void Draw(Image src, int dx, int dy, int dw, int dh, int sx, int sy, int sw, int sh, float[] m)
        {
            if (dw <= 0 || dh <= 0 || sw <= 0 || sh <= 0) return;
            byte[] s = src.Data;
            int stride = src.Width, sHeight = src.Height;
            bool pre = src.Premultiplied;
            if (dw != sw || dh != sh)
            {
                s = Resample(src, sx, sy, sw, sh, dw, dh);
                stride = dw; sHeight = dh; sx = sy = 0; pre = true;
            }
            else if (ReferenceEquals(src, dst)) s = (byte[])s.Clone();
            bool copy = CompositingMode == CompositingMode.SourceCopy;
            Parallel.For(Math.Max(0, dy), Math.Max(Math.Max(0, dy), Math.Min(dst.Height, dy + dh)), y =>
            {
                int v = y - dy + sy;
                if (v < 0 || v >= sHeight) return;
                for (int x = Math.Max(0, dx); x < Math.Min(dst.Width, dx + dw); x++)
                {
                    int u = x - dx + sx;
                    if (u < 0 || u >= stride) continue;
                    var p = Pixel.Straight(s, (v * stride + u) * 4, pre);
                    if (m != null)
                    {
                        float r = p.r, g = p.g, b = p.b, a = p.a;
                        p = (Pixel.Clamp(r * m[2] + g * m[7] + b * m[12] + a * m[17] + 255 * m[22]),
                             Pixel.Clamp(r * m[1] + g * m[6] + b * m[11] + a * m[16] + 255 * m[21]),
                             Pixel.Clamp(r * m[0] + g * m[5] + b * m[10] + a * m[15] + 255 * m[20]),
                             Pixel.Clamp(r * m[3] + g * m[8] + b * m[13] + a * m[18] + 255 * m[23]));
                    }
                    Put((y * dst.Width + x) * 4, p.b, p.g, p.r, p.a, copy);
                }
            });
        }

        void Put(int o, byte b, byte g, byte r, byte a, bool copy)
        {
            byte[] d = dst.Data;
            if (!copy && a == 0) return;
            if (copy || a == 255)
            {
                d[o] = b; d[o + 1] = g; d[o + 2] = r; d[o + 3] = a;
                if (dst.Premultiplied && a != 255) Pixel.Multiply(d, o);
                return;
            }
            float sa = a / 255f, k = 1 - sa;
            if (dst.Premultiplied)
            {
                d[o] = Pixel.Clamp(b * sa + d[o] * k); d[o + 1] = Pixel.Clamp(g * sa + d[o + 1] * k);
                d[o + 2] = Pixel.Clamp(r * sa + d[o + 2] * k); d[o + 3] = Pixel.Clamp(a + d[o + 3] * k);
                return;
            }
            float da = d[o + 3] / 255f * k, oa = sa + da;
            d[o] = Pixel.Clamp((b * sa + d[o] * da) / oa); d[o + 1] = Pixel.Clamp((g * sa + d[o + 1] * da) / oa);
            d[o + 2] = Pixel.Clamp((r * sa + d[o + 2] * da) / oa); d[o + 3] = Pixel.Clamp(oa * 255);
        }

        /// <summary>Separable resize in premultiplied space. High quality modes widen the kernel when shrinking.</summary>
        byte[] Resample(Image src, int sx, int sy, int sw, int sh, int dw, int dh)
        {
            var (xi, xw, xn) = Kernel(sw, dw, sx, src.Width);
            var (yi, yw, yn) = Kernel(sh, dh, sy, src.Height);
            int y0 = Math.Clamp(sy, 0, src.Height - 1), y1 = Math.Clamp(sy + sh - 1, y0, src.Height - 1);
            float[] mid = new float[(y1 - y0 + 1) * dw * 4];
            bool pre = src.Premultiplied;
            Parallel.For(y0, y1 + 1, y =>
            {
                for (int x = 0; x < dw; x++)
                {
                    float b = 0, g = 0, r = 0, a = 0;
                    for (int k = 0; k < xn; k++)
                    {
                        float w = xw[x * xn + k];
                        if (w == 0) continue;
                        int o = (y * src.Width + xi[x * xn + k]) * 4;
                        float q = pre ? w : w * src.Data[o + 3] / 255f;
                        b += src.Data[o] * q; g += src.Data[o + 1] * q; r += src.Data[o + 2] * q; a += src.Data[o + 3] * w;
                    }
                    int t = ((y - y0) * dw + x) * 4;
                    mid[t] = b; mid[t + 1] = g; mid[t + 2] = r; mid[t + 3] = a;
                }
            });
            byte[] res = new byte[dw * dh * 4];
            Parallel.For(0, dh, y =>
            {
                for (int x = 0; x < dw; x++)
                {
                    float b = 0, g = 0, r = 0, a = 0;
                    for (int k = 0; k < yn; k++)
                    {
                        float w = yw[y * yn + k];
                        if (w == 0) continue;
                        int o = ((Math.Clamp(yi[y * yn + k], y0, y1) - y0) * dw + x) * 4;
                        b += mid[o] * w; g += mid[o + 1] * w; r += mid[o + 2] * w; a += mid[o + 3] * w;
                    }
                    int t = (y * dw + x) * 4;
                    a = Math.Clamp(a, 0, 255);
                    res[t] = Pixel.Clamp(Math.Min(b, a)); res[t + 1] = Pixel.Clamp(Math.Min(g, a)); res[t + 2] = Pixel.Clamp(Math.Min(r, a)); res[t + 3] = Pixel.Clamp(a);
                }
            });
            return res;
        }

        (int[] index, float[] weight, int taps) Kernel(int s, int d, int offset, int limit)
        {
            float scale = (float)s / d;
            bool nearest = InterpolationMode == InterpolationMode.NearestNeighbor;
            bool cubic = InterpolationMode == InterpolationMode.High || InterpolationMode == InterpolationMode.Bicubic || InterpolationMode == InterpolationMode.HighQualityBicubic;
            bool hq = InterpolationMode == InterpolationMode.High || InterpolationMode == InterpolationMode.HighQualityBicubic || InterpolationMode == InterpolationMode.HighQualityBilinear;
            float f = hq ? Math.Max(1, scale) : 1, radius = (cubic ? 2 : 1) * f;
            int n = nearest ? 1 : (int)Math.Ceiling(radius) * 2 + 1;
            var ix = new int[d * n];
            var wt = new float[d * n];
            for (int i = 0; i < d; i++)
            {
                float c = (i + .5f) * scale - .5f, sum = 0;
                int first = nearest ? (int)((i + .5f) * scale) : (int)Math.Floor(c) - n / 2;
                for (int k = 0; k < n; k++)
                {
                    float t = Math.Abs(first + k - c) / f;
                    float w = nearest ? 1 : cubic ? (t < 1 ? (1.5f * t - 2.5f) * t * t + 1 : t < 2 ? ((-.5f * t + 2.5f) * t - 4) * t + 2 : 0) : Math.Max(0, 1 - t);
                    ix[i * n + k] = Math.Clamp(offset + Math.Clamp(first + k, 0, s - 1), 0, limit - 1);
                    wt[i * n + k] = w; sum += w;
                }
                for (int k = 0; k < n; k++) wt[i * n + k] /= sum;
            }
            return (ix, wt, n);
        }
    }

    internal static class Png
    {
        static readonly byte[] Sig = { 137, 80, 78, 71, 13, 10, 26, 10 };

        internal static void Read(Stream s, out int w, out int h, out byte[] bgra)
        {
            using var ms = new MemoryStream();
            if (s.CanSeek) s.Position = 0;
            s.CopyTo(ms);
            byte[] f = ms.ToArray();
            if (!TryRead(f, out w, out h, out bgra) && !TryRead(ViaSips(f), out w, out h, out bgra)) throw new InvalidDataException("Unsupported image data");
        }

        static bool TryRead(byte[] f, out int w, out int h, out byte[] o)
        {
            w = h = 0; o = null;
            if (f == null || f.Length < 33 || !f.AsSpan(0, 8).SequenceEqual(Sig)) return false;
            w = I32(f, 16); h = I32(f, 20);
            int type = f[25];
            if (f[24] != 8 || f[28] != 0) return false;
            int ch = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
            if (ch == 0) return false;
            byte[] pal = null, trns = null;
            using var idat = new MemoryStream();
            for (int p = 8; p + 12 <= f.Length;)
            {
                int n = I32(f, p);
                string id = System.Text.Encoding.ASCII.GetString(f, p + 4, 4);
                if (id == "PLTE") pal = f.AsSpan(p + 8, n).ToArray();
                else if (id == "tRNS") trns = f.AsSpan(p + 8, n).ToArray();
                else if (id == "IDAT") idat.Write(f, p + 8, n);
                else if (id == "IEND") break;
                p += n + 12;
            }
            if (trns != null && type != 3) return false;
            idat.Position = 0;
            int stride = w * ch;
            byte[] raw = new byte[(stride + 1) * h], cur = new byte[stride], prev = new byte[stride];
            using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.ReadExactly(raw);
            o = GC.AllocateArray<byte>(w * h * 4, true);
            for (int y = 0; y < h; y++)
            {
                int r0 = y * (stride + 1), filter = raw[r0];
                for (int x = 0; x < stride; x++)
                {
                    int a = x >= ch ? cur[x - ch] : 0, b = prev[x], c = x >= ch ? prev[x - ch] : 0, add = 0;
                    if (filter == 1) add = a;
                    else if (filter == 2) add = b;
                    else if (filter == 3) add = (a + b) / 2;
                    else if (filter == 4) { int q = a + b - c, pa = Math.Abs(q - a), pb = Math.Abs(q - b), pc = Math.Abs(q - c); add = pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
                    cur[x] = (byte)(raw[r0 + 1 + x] + add);
                }
                for (int x = 0; x < w; x++)
                {
                    int i = x * ch, d = (y * w + x) * 4;
                    byte r, g, bl, al = 255;
                    if (type == 3) { int k = cur[i]; r = pal[k * 3]; g = pal[k * 3 + 1]; bl = pal[k * 3 + 2]; if (trns != null && k < trns.Length) al = trns[k]; }
                    else if (ch <= 2) { r = g = bl = cur[i]; if (ch == 2) al = cur[i + 1]; }
                    else { r = cur[i]; g = cur[i + 1]; bl = cur[i + 2]; if (ch == 4) al = cur[i + 3]; }
                    o[d] = bl; o[d + 1] = g; o[d + 2] = r; o[d + 3] = al;
                }
                (cur, prev) = (prev, cur);
            }
            return true;
        }

        /// <summary>JPEG and unusual PNG variants go through the sips tool that ships with macOS.</summary>
        static byte[] ViaSips(byte[] f)
        {
            string a = Path.GetTempFileName(), b = a + ".png";
            try
            {
                File.WriteAllBytes(a, f);
                var si = new ProcessStartInfo("/usr/bin/sips") { RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (string x in new[] { "-s", "format", "png", a, "--out", b }) si.ArgumentList.Add(x);
                using var p = Process.Start(si);
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return File.Exists(b) ? File.ReadAllBytes(b) : null;
            }
            finally { File.Delete(a); File.Delete(b); }
        }

        internal static void Write(Stream s, Bitmap img)
        {
            int w = img.Width, h = img.Height;
            byte[] raw = new byte[(w * 4 + 1) * h];
            bool pre = img.Premultiplied;
            Parallel.For(0, h, y =>
            {
                int o = y * (w * 4 + 1);
                raw[o++] = 1;       // "Sub" filter
                (byte b, byte g, byte r, byte a) q = default;
                for (int x = 0; x < w; x++, o += 4)
                {
                    var p = Pixel.Straight(img.Data, (y * w + x) * 4, pre);
                    raw[o] = (byte)(p.r - q.r); raw[o + 1] = (byte)(p.g - q.g); raw[o + 2] = (byte)(p.b - q.b); raw[o + 3] = (byte)(p.a - q.a);
                    q = p;
                }
            });
            using var z = new MemoryStream();
            using (var c = new ZLibStream(z, CompressionLevel.Fastest, true)) c.Write(raw);
            byte[] hdr = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(hdr, w); BinaryPrimitives.WriteInt32BigEndian(hdr.AsSpan(4), h);
            hdr[8] = 8; hdr[9] = 6;
            s.Write(Sig);
            Chunk(s, "IHDR", hdr); Chunk(s, "IDAT", z.ToArray()); Chunk(s, "IEND", new byte[0]);
        }

        static void Chunk(Stream s, string id, byte[] d)
        {
            byte[] b = new byte[d.Length + 12];
            BinaryPrimitives.WriteInt32BigEndian(b, d.Length);
            System.Text.Encoding.ASCII.GetBytes(id, 0, 4, b, 4);
            d.CopyTo(b, 8);
            uint c = 0xFFFFFFFF;
            for (int i = 4; i < d.Length + 8; i++) c = Table[(c ^ b[i]) & 255] ^ c >> 8;
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(d.Length + 8), ~c);
            s.Write(b);
        }

        static readonly uint[] Table = MakeTable();
        static uint[] MakeTable() { var t = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; t[n] = c; } return t; }
        static int I32(byte[] b, int o) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(o, 4));
    }
}
