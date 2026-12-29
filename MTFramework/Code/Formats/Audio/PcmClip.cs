// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Audio;

/// <summary>Interleaved 16-bit PCM. Loop points are in sample frames.</summary>
public sealed record PcmClip(string Name, int SampleRate, int Channels, short[] Samples, int? LoopStart, int? LoopEnd);

static class Pcm
{
    public static void CheckFormat(byte[] b, int fmtOffset, string what)
    {
        var tag = BitConverter.ToUInt16(b, fmtOffset);
        var bits = BitConverter.ToUInt16(b, fmtOffset + 14);
        if (tag != 1 || bits != 16)
            throw new NotSupportedException($"{what}: audio format tag {tag}, {bits} bits (only 16-bit PCM is supported)");
    }

    public static short[] Samples(byte[] b, int offset, int length)
    {
        length = Math.Min(length, b.Length - offset) & ~1;
        var s = new short[length / 2];
        Buffer.BlockCopy(b, offset, s, 0, length);
        return s;
    }
}
