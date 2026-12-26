// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Arc;

/// <summary>MT Framework ARC archive (version 4, as used by Dead Rising PC).</summary>
public sealed partial class ArcArchive : IDisposable
{
    const int EntrySize = 80;
    const uint SizeMask = 0x1FFFFFFF;

    readonly Stream _stream;

    public ushort Version { get; }
    public IReadOnlyList<ArcEntry> Entries { get; }
    public string FilePath { get; }

    ArcArchive(Stream stream, string path, ushort version, IReadOnlyList<ArcEntry> entries)
    {
        _stream = stream;
        FilePath = path;
        Version = version;
        Entries = entries;
    }

    /// <summary>Reads the file table; entry data is read later by <see cref="Read"/>. Takes ownership of the stream.</summary>
    public static ArcArchive Open(Stream fs, string path)
    {
        try
        {
            var r = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true);
            if (fs.Length < 8 || Encoding.ASCII.GetString(r.ReadBytes(4)) != "ARC\0")
                throw new InvalidDataException($"{path}: not an ARC archive");
            var version = r.ReadUInt16();
            var count = r.ReadUInt16();
            if (fs.Length < 8 + (long)count * EntrySize)
                throw new InvalidDataException($"{path}: truncated file table");

            var entries = new ArcEntry[count];
            for (int i = 0; i < count; i++)
            {
                var nameBytes = r.ReadBytes(64);
                int len = Array.IndexOf(nameBytes, (byte)0);
                var name = Encoding.ASCII.GetString(nameBytes, 0, len < 0 ? 64 : len);
                var hash = r.ReadUInt32();
                var comp = r.ReadUInt32();
                var sizeField = r.ReadUInt32();
                var offset = r.ReadUInt32();
                entries[i] = new ArcEntry(name, hash, comp, sizeField & SizeMask, offset, sizeField >> 29);
            }
            return new ArcArchive(fs, path, version, entries);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    public byte[] Read(ArcEntry e)
    {
        lock (_stream)
            return ReadEntry(_stream, e);
    }

    /// <summary>
    /// The first <paramref name="max"/> bytes of an entry. Reads from <paramref name="stream"/> only as much
    /// as that takes: the entry's 2-byte header, then compressed data pulled on demand by the inflater.
    /// </summary>
    public static byte[] ReadEntryPrefix(Stream stream, ArcEntry e, int max)
    {
        var n = (int)Math.Min(max, (long)e.Size);
        var head = new byte[Math.Min(2, (int)e.CompressedSize)];
        stream.Position = e.Offset;
        stream.ReadExactly(head);
        var output = new byte[n];
        if (e.CompressedSize == e.Size && !LooksLikeZlib(head))
        {
            stream.Position = e.Offset;
            stream.ReadExactly(output);
            return output;
        }

        using var z = new DeflateStream(new Window(stream, e.Offset + 2L, e.CompressedSize - 2L), CompressionMode.Decompress);
        z.ReadExactly(output);
        return output;
    }

    /// <summary>A read-only view of [start, start + length) of another stream, read on demand.</summary>
    sealed class Window(Stream inner, long start, long length) : Stream
    {
        long _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _pos);
            if (n <= 0) return 0;
            inner.Position = start + _pos;
            n = inner.Read(buffer, offset, n);
            _pos += n;
            return n;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Reads and inflates one entry from any seekable stream over the same archive file.</summary>
    public static byte[] ReadEntry(Stream stream, ArcEntry e)
    {
        var raw = new byte[e.CompressedSize];
        stream.Position = e.Offset;
        stream.ReadExactly(raw);
        if (e.CompressedSize == e.Size && !LooksLikeZlib(raw))
            return raw;

        var output = new byte[e.Size];
        // zlib = 2-byte header + raw deflate (+ Adler-32). s&box whitelists DeflateStream but not ZLibStream.
        using var z = new DeflateStream(new MemoryStream(raw, 2, raw.Length - 2), CompressionMode.Decompress);
        z.ReadExactly(output);
        return output;
    }

    static bool LooksLikeZlib(byte[] b) => b.Length >= 2 && (b[0] & 0x0F) == 8 && ((b[0] << 8) | b[1]) % 31 == 0;

    public void Dispose() => _stream.Dispose();
}
