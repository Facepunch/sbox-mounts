// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Audio;

public static partial class WavWriter
{
    /// <summary>A 16-bit PCM RIFF/WAVE file, with a smpl loop chunk when the clip loops.</summary>
    public static byte[] ToBytes(PcmClip clip)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
            Write(clip, w);
        return ms.ToArray();
    }

    static void Write(PcmClip clip, BinaryWriter w)
    {
        int dataBytes = clip.Samples.Length * 2;
        bool loop = clip.LoopStart is not null && clip.LoopEnd is not null;
        int smplBytes = loop ? 8 + 36 + 24 : 0;

        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(4 + (8 + 16) + (8 + dataBytes) + smplBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));

        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)clip.Channels);
        w.Write(clip.SampleRate);
        w.Write(clip.SampleRate * clip.Channels * 2);
        w.Write((short)(clip.Channels * 2));
        w.Write((short)16);

        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);
        var bytes = new byte[dataBytes];
        Buffer.BlockCopy(clip.Samples, 0, bytes, 0, dataBytes);
        w.Write(bytes);

        if (loop)
        {
            w.Write(Encoding.ASCII.GetBytes("smpl"));
            w.Write(36 + 24);
            w.Write(0); w.Write(0);                    // manufacturer, product
            w.Write(1_000_000_000 / clip.SampleRate);   // sample period (ns)
            w.Write(60); w.Write(0);                   // MIDI note, pitch fraction
            w.Write(0); w.Write(0);                    // SMPTE format, offset
            w.Write(1); w.Write(0);                    // loop count, sampler data
            w.Write(0); w.Write(0);                    // cue id, type (forward)
            w.Write(clip.LoopStart!.Value);
            w.Write(clip.LoopEnd!.Value);
            w.Write(0); w.Write(0);                    // fraction, play count (infinite)
        }
    }
}
