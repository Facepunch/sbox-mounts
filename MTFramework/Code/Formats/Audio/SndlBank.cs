// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Audio;

/// <summary>
/// SNDL sound bank. The "CSB " chunk holds: magic, chunk size, clip count, table offset (0x20), then
/// {u32 ?, u32 total data size, ...} and one 0x40-byte entry per clip:
/// {u32 size, u32 offset into data, u32 kind, u32 -1, 16 bytes pad, WAVEFORMATEX (16), 16 bytes pad}.
/// The data block occupies the end of the file. See docs/formats/audio.md.
/// </summary>
public static partial class SndlBank
{
    const int EntryStride = 0x40;

    public static bool IsSndl(ReadOnlySpan<byte> head) => head.Length >= 4 && head[..4].SequenceEqual("SNDL"u8);

    /// <summary>Enough of a bank's start to hold its clip table (the audio data follows it).</summary>
    public const int HeaderBytes = 64 * 1024;

    /// <summary>Table numbers of the clips that hold audio, read from the bank's header alone.</summary>
    public static IReadOnlyList<int> ClipNumbers(ReadOnlySpan<byte> b)
    {
        var list = new List<int>();
        if (!IsSndl(b)) return list;
        var csb = b.IndexOf("CSB "u8);
        if (csb < 0 || csb + 0x18 > b.Length) return list;
        var count = BitConverter.ToInt32(b[(csb + 8)..]);
        var tableOffset = BitConverter.ToInt32(b[(csb + 12)..]);
        var totalData = BitConverter.ToInt32(b[(csb + 0x14)..]);
        if (count <= 0 || totalData <= 0 || tableOffset < 0) return list;
        for (int i = 0; i < count; i++)
        {
            var e = csb + tableOffset + i * EntryStride;
            if (e + EntryStride > b.Length) break;
            var size = BitConverter.ToInt32(b[e..]);
            var offset = BitConverter.ToInt32(b[(e + 4)..]);
            if (size > 0 && offset >= 0 && offset < totalData) list.Add(i);
        }
        return list;
    }

    public static IReadOnlyList<PcmClip> Decode(byte[] b, string bankName)
    {
        if (b.Length < 0x20 || !IsSndl(b))
            throw new InvalidDataException($"{bankName}: not an SNDL bank");
        var csb = IndexOf(b, "CSB "u8);
        if (csb < 0) return [];
        var tableOffset = BitConverter.ToInt32(b, csb + 12);
        var dataStart = b.Length - BitConverter.ToInt32(b, csb + 0x14);
        if (dataStart < csb) return [];

        var numbers = ClipNumbers(b);
        var clips = new List<PcmClip>(numbers.Count);
        foreach (var i in numbers)
        {
            var e = csb + tableOffset + i * EntryStride;
            var size = BitConverter.ToInt32(b, e);
            var offset = BitConverter.ToInt32(b, e + 4);
            var fmt = e + 0x20;
            Pcm.CheckFormat(b, fmt, $"{bankName}#{i}");
            clips.Add(new PcmClip($"{bankName}_{i:D3}", BitConverter.ToInt32(b, fmt + 4), BitConverter.ToUInt16(b, fmt + 2),
                Pcm.Samples(b, dataStart + offset, size), null, null));
        }
        return clips;
    }

    static int IndexOf(byte[] b, ReadOnlySpan<byte> tag) => b.AsSpan().IndexOf(tag);
}

/// <summary>
/// One cue of a bank's request table (the "CSR " chunk): what the game asks for by number. It names one clip, a
/// category and a volume out of 100. See docs/formats/audio.md.
/// </summary>
public sealed record SndlRequest(int Number, int Category, int Clip, int Volume);

public static partial class SndlBank
{
    const int RequestStride = 0x20;

    /// <summary>The bank's cues by number, null where a number is unused; empty if the bank has no request table.</summary>
    public static IReadOnlyList<SndlRequest?> Requests(ReadOnlySpan<byte> b)
    {
        var list = new List<SndlRequest?>();
        if (!IsSndl(b)) return list;
        var csr = b.IndexOf("CSR "u8);
        if (csr < 0 || csr + 0x20 > b.Length) return list;
        var count = BitConverter.ToInt32(b[(csr + 8)..]);
        var first = csr + BitConverter.ToInt32(b[(csr + 16)..]);
        for (int i = 0; i < count && first + (i + 1) * RequestStride <= b.Length; i++)
        {
            var e = b.Slice(first + i * RequestStride, RequestStride);
            list.Add(e[0] == 0xff ? null : new SndlRequest(i, e[2], e[4], e[7]));
        }
        return list;
    }
}
