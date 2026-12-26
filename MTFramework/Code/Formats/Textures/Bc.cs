// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Textures;

/// <summary>BC1–BC3 (DXT1–DXT5) block decoding.</summary>
static class Bc
{
    public enum Kind { Bc1, Bc2, Bc3 }

    public static void Decode(byte[] src, int w, int h, Rgba[] dst, Kind kind)
    {
        int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        int stride = kind == Kind.Bc1 ? 8 : 16;
        Span<Rgba> block = stackalloc Rgba[16];
        Span<byte> alpha = stackalloc byte[16];
        for (int by = 0; by < bh; by++)
        for (int bx = 0; bx < bw; bx++)
        {
            int o = (by * bw + bx) * stride;
            if (o + stride > src.Length) return;
            bool hasAlpha = kind != Kind.Bc1;
            if (kind == Kind.Bc2) ExplicitAlpha(src, o, alpha);
            if (kind == Kind.Bc3) InterpolatedAlpha(src, o, alpha);
            Color(src, o + (hasAlpha ? 8 : 0), block, fourColor: hasAlpha);
            for (int i = 0; i < 16; i++)
            {
                int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                if (x >= w || y >= h) continue;
                var c = block[i];
                dst[y * w + x] = hasAlpha ? c with { A = alpha[i] } : c;
            }
        }
    }

    static Rgba From565(ushort c) => new(
        (byte)(((c >> 11) & 31) * 255 / 31), (byte)(((c >> 5) & 63) * 255 / 63), (byte)((c & 31) * 255 / 31), 255);

    static Rgba Mix(Rgba a, Rgba b, int wa, int wb, int div) => new(
        (byte)((a.R * wa + b.R * wb + div / 2) / div), (byte)((a.G * wa + b.G * wb + div / 2) / div),
        (byte)((a.B * wa + b.B * wb + div / 2) / div), 255);

    static void Color(byte[] s, int o, Span<Rgba> outp, bool fourColor)
    {
        ushort c0 = BitConverter.ToUInt16(s, o), c1 = BitConverter.ToUInt16(s, o + 2);
        Span<Rgba> pal = stackalloc Rgba[4];
        pal[0] = From565(c0);
        pal[1] = From565(c1);
        if (fourColor || c0 > c1)
        {
            pal[2] = Mix(pal[0], pal[1], 2, 1, 3);
            pal[3] = Mix(pal[0], pal[1], 1, 2, 3);
        }
        else
        {
            pal[2] = Mix(pal[0], pal[1], 1, 1, 2);
            pal[3] = new Rgba(0, 0, 0, 0);
        }
        uint idx = BitConverter.ToUInt32(s, o + 4);
        for (int i = 0; i < 16; i++) outp[i] = pal[(int)((idx >> (i * 2)) & 3)];
    }

    static void ExplicitAlpha(byte[] s, int o, Span<byte> a)
    {
        ulong bits = BitConverter.ToUInt64(s, o);
        for (int i = 0; i < 16; i++) a[i] = (byte)(((bits >> (i * 4)) & 15) * 17);
    }

    static void InterpolatedAlpha(byte[] s, int o, Span<byte> a)
    {
        int a0 = s[o], a1 = s[o + 1];
        Span<byte> pal = stackalloc byte[8];
        pal[0] = (byte)a0; pal[1] = (byte)a1;
        if (a0 > a1) for (int i = 1; i < 7; i++) pal[i + 1] = (byte)(((7 - i) * a0 + i * a1 + 3) / 7);
        else
        {
            for (int i = 1; i < 5; i++) pal[i + 1] = (byte)(((5 - i) * a0 + i * a1 + 2) / 5);
            pal[6] = 0; pal[7] = 255;
        }
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)s[o + 2 + i] << (8 * i);
        for (int i = 0; i < 16; i++) a[i] = pal[(int)((bits >> (i * 3)) & 7)];
    }
}
