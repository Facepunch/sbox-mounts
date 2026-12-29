// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Audio;

/// <summary>
/// ASTL music stream: u32 data offset at 0x10, u32 data size at 0x20, WAVEFORMATEX at 0x30, raw PCM at the data offset.
/// See docs/formats/audio.md.
/// </summary>
public static class AstlFile
{
    public static PcmClip Decode(byte[] b, string name)
    {
        if (b.Length < 0x40 || Encoding.ASCII.GetString(b, 0, 4) != "ASTL")
            throw new InvalidDataException($"{name}: not an ASTL file");
        Pcm.CheckFormat(b, 0x30, name);
        var dataOffset = BitConverter.ToInt32(b, 0x10);
        var dataSize = BitConverter.ToInt32(b, 0x20);
        return new PcmClip(name, BitConverter.ToInt32(b, 0x34), BitConverter.ToUInt16(b, 0x32),
            Pcm.Samples(b, dataOffset, dataSize), null, null);
    }
}
