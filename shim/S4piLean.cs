// Minimal stand-in for the parts of s4pi that SimRipper uses: package index, resource reading, resource base class.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace s4pi.Settings
{
    public static class Settings { public static bool Checking => true; public static bool AsBytesWorkaround => true; public static bool IsTS4 => true; }
}

namespace s4pi.Interfaces
{
    public interface IResourceKey { uint ResourceType { get; set; } uint ResourceGroup { get; set; } ulong Instance { get; set; } }
    public interface IResourceIndexEntry : IResourceKey { }

    public class TGIBlock : IResourceKey
    {
        public uint ResourceType { get; set; }
        public uint ResourceGroup { get; set; }
        public ulong Instance { get; set; }
        public TGIBlock(int api, EventHandler handler, uint type, uint group, ulong instance) { ResourceType = type; ResourceGroup = group; Instance = instance; }
    }

    public abstract class AResource
    {
        protected int requestedApiVersion;
        protected Stream stream;
        protected AResource(int api, Stream s) { requestedApiVersion = api; stream = s; }
        public virtual int RecommendedApiVersion => 1;
        public virtual List<string> ContentFields => new List<string>();
        protected static List<string> GetContentFields(int api, Type t) => new List<string>();
        protected abstract Stream UnParse();
        protected virtual void OnResourceChanged(object sender, EventArgs e) { }
        public virtual Stream Stream { get { stream = UnParse(); stream.Position = 0; return stream; } }
        public virtual byte[] AsBytes { get { using var m = new MemoryStream(); Stream.CopyTo(m); return m.ToArray(); } }
    }

    public abstract class AResourceHandler : Dictionary<Type, List<string>> { }
}

namespace s4pi.Package
{
    using s4pi.Interfaces;

    public sealed class ResourceIndexEntry : IResourceIndexEntry
    {
        public uint ResourceType { get; set; }
        public uint ResourceGroup { get; set; }
        public ulong Instance { get; set; }
        internal uint Offset, FileSize, MemSize;
        internal ushort Compression;
    }

    /// <summary>Read-only DBPF v2 package. The file is opened per read, so thousands of mods do not hold handles.</summary>
    public sealed class Package
    {
        readonly string path;
        readonly List<IResourceIndexEntry> entries = new List<IResourceIndexEntry>();
        Package(string path) { this.path = path; }

        /// <summary>Upstream collects troubleshooting packages in memory; the CLI does not export them, so they stay empty.</summary>
        public static Package NewPackage(int api) => new Package(null);
        public IResourceIndexEntry AddResource(IResourceKey key, Stream s, bool rejectDups) => null;
        public void SaveAs(Stream s) => throw new NotSupportedException("Writing packages is not supported.");

        public static Package OpenPackage(int api, string path, bool readwrite)
        {
            if (readwrite) throw new NotSupportedException("Packages are opened read-only.");
            var p = new Package(path);
            using var f = Open(path);
            Span<byte> h = stackalloc byte[96];
            f.ReadExactly(h);
            if (h[0] != 'D' || h[1] != 'B' || h[2] != 'P' || h[3] != 'F') throw new InvalidDataException("Not a DBPF package");
            uint major = U32(h, 4);
            if (major != 2) throw new InvalidDataException("Unsupported DBPF version " + major);
            int count = (int)U32(h, 36);
            uint size = U32(h, 44);
            long pos = U32(h, 64);
            if (pos == 0) pos = U32(h, 40);
            if (count == 0 || pos == 0) return p;
            if (pos + size > f.Length) throw new InvalidDataException("Index lies outside the file");

            byte[] ix = new byte[size];
            f.Position = pos;
            f.ReadExactly(ix);
            int o = 0;
            uint Next() { uint v = U32(ix, o); o += 4; return v; }
            uint flags = Next();
            uint cT = (flags & 1) != 0 ? Next() : 0, cG = (flags & 2) != 0 ? Next() : 0, cH = (flags & 4) != 0 ? Next() : 0;
            p.entries.Capacity = count;
            for (int i = 0; i < count; i++)
            {
                uint t = (flags & 1) != 0 ? cT : Next(), g = (flags & 2) != 0 ? cG : Next(), hi = (flags & 4) != 0 ? cH : Next(), lo = Next();
                var e = new ResourceIndexEntry { ResourceType = t, ResourceGroup = g, Instance = ((ulong)hi << 32) | lo, Offset = Next() };
                uint fs = Next();
                e.FileSize = fs & 0x7FFFFFFF;
                e.MemSize = Next();
                if ((fs & 0x80000000) != 0) e.Compression = (ushort)Next();
                if (e.Compression != 0xFFE0) p.entries.Add(e);   // 0xFFE0 marks a deleted record
            }
            return p;
        }

        public IResourceIndexEntry Find(Predicate<IResourceIndexEntry> pred) => entries.Find(pred);
        public List<IResourceIndexEntry> FindAll(Predicate<IResourceIndexEntry> pred) => entries.FindAll(pred);
        public List<IResourceIndexEntry> GetResourceList => entries;

        public Stream GetResource(IResourceIndexEntry entry)
        {
            if (!(entry is ResourceIndexEntry e)) return null;
            byte[] raw = new byte[e.FileSize];
            using (var f = Open(path)) { f.Position = e.Offset; f.ReadExactly(raw); }
            byte[] data = e.Compression == 0 ? raw : Decompress(raw, (int)e.MemSize);
            var ms = new MemoryStream(data.Length);
            ms.Write(data, 0, data.Length);
            ms.Position = 0;
            return ms;
        }

        static FileStream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(o, 4));

        static byte[] Decompress(byte[] src, int size)
        {
            if (size < 2) return new byte[0];
            if (src[0] == 0x78)
            {
                byte[] r = new byte[size];
                using var z = new ZLibStream(new MemoryStream(src), CompressionMode.Decompress);
                z.ReadExactly(r);
                return r;
            }
            if (src[1] == 0xFB) return RefPack(src, size);
            throw new InvalidDataException($"Unrecognized compression header {src[0]:X2}{src[1]:X2}");
        }

        static byte[] RefPack(byte[] s, int size)
        {
            int p = 2 + ((s[0] & 0x80) != 0 ? 4 : 3);
            byte[] d = new byte[size];
            int w = 0;
            while (w < size)
            {
                int b0 = s[p++], lit, len = 0, off = 0;
                if (b0 < 0x80) { int b1 = s[p++]; lit = b0 & 3; len = ((b0 & 0x1C) >> 2) + 3; off = ((b0 & 0x60) << 3) + b1 + 1; }
                else if (b0 < 0xC0) { int b1 = s[p++], b2 = s[p++]; lit = b1 >> 6; len = (b0 & 0x3F) + 4; off = ((b1 & 0x3F) << 8) + b2 + 1; }
                else if (b0 < 0xE0) { int b1 = s[p++], b2 = s[p++], b3 = s[p++]; lit = b0 & 3; len = ((b0 & 0x0C) << 6) + b3 + 5; off = ((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1; }
                else if (b0 < 0xFC) lit = ((b0 & 0x1F) << 2) + 4;
                else lit = b0 & 3;
                while (lit-- > 0 && w < size) d[w++] = s[p++];
                while (len-- > 0 && w < size) { d[w] = d[w - off]; w++; }
            }
            return d;
        }
    }
}
