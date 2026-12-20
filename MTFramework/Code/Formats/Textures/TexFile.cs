// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Textures;

/// <summary>MT Framework TEX (Dead Rising PC). See docs/formats/tex.md.</summary>
public static class TexFile
{
    public static TexImage Read(byte[] b, string name)
    {
        if (b.Length < 0x18 || Encoding.ASCII.GetString(b, 0, 4) != "TEX\0")
            throw new InvalidDataException($"{name}: not a TEX file");
        int type = b[5];
        int flags = b[6];
        int mips = Math.Max(1, (int)b[7]);
        int w = BitConverter.ToInt32(b, 8), h = BitConverter.ToInt32(b, 12);
        var fcc = Encoding.ASCII.GetString(b, 0x14, 4);
        var d3d = BitConverter.ToInt32(b, 0x14);
        var format = fcc switch
        {
            "DXT1" => TexFormat.BC1,
            "DXT2" or "DXT3" => TexFormat.BC2,
            "DXT4" or "DXT5" => TexFormat.BC3,
            _ => d3d switch
            {
                0x3c => TexFormat.V8U8,
                0x15 => TexFormat.A8R8G8B8,
                _ => throw new NotSupportedException($"{name}: texture format 0x{d3d:x}")
            }
        };
        if (type is not (1 or 2 or 3)) throw new NotSupportedException($"{name}: texture type {type}");
        // Flag bit 0x04 adds a 16-byte float block; cube maps (type 3) carry 108 bytes of extra data.
        int header = 0x18 + ((flags & 4) != 0 ? 16 : 0) + (type == 3 ? 108 : 0);

        var levels = new byte[mips][];
        int offset = header;
        for (int i = 0; i < mips; i++)
        {
            int mw = Math.Max(1, w >> i), mh = Math.Max(1, h >> i);
            int size = LevelSize(format, mw, mh);
            if (offset + size > b.Length)
                throw new InvalidDataException($"{name}: truncated texture data at mip {i}");
            levels[i] = b.AsSpan(offset, size).ToArray();
            offset += size;
        }
        var kind = type == 3 ? TexKind.Cube : KindFromName(name);
        return new TexImage(name, w, h, levels.Length, format, kind, levels);
    }

    public static int LevelSize(TexFormat f, int w, int h) => f switch
    {
        TexFormat.BC1 => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 8,
        TexFormat.BC2 or TexFormat.BC3 => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16,
        TexFormat.V8U8 => w * h * 2,
        TexFormat.A8R8G8B8 => w * h * 4,
        _ => throw new ArgumentOutOfRangeException(nameof(f))
    };

    public static TexKind KindFromName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("_lm")) return TexKind.Lightmap;
        if (n.Contains("_nm")) return TexKind.Normal;
        if (n.Contains("_mm")) return TexKind.Mask;
        if (n.Contains("_bm") || n.Contains("_im")) return TexKind.Color;
        return TexKind.Other;
    }

    /// <summary>The mean of a texture's red, green and blue (0–255), from a small mip so it stays cheap.</summary>
    public static double MeanBrightness(TexImage img)
    {
        var px = ToRgba(img, Math.Max(0, Math.Min(2, img.MipCount - 1)));
        if (px.Length == 0) return 0;
        double sum = 0;
        foreach (var c in px) sum += c.R + c.G + c.B;
        return sum / (3.0 * px.Length);
    }

    public static Rgba[] ToRgba(TexImage img, int mip = 0)
    {
        int w = Math.Max(1, img.Width >> mip), h = Math.Max(1, img.Height >> mip);
        var src = img.Mips[mip];
        var px = new Rgba[w * h];
        switch (img.Format)
        {
            case TexFormat.BC1: Bc.Decode(src, w, h, px, Bc.Kind.Bc1); break;
            case TexFormat.BC2: Bc.Decode(src, w, h, px, Bc.Kind.Bc2); break;
            case TexFormat.BC3: Bc.Decode(src, w, h, px, Bc.Kind.Bc3); break;
            case TexFormat.A8R8G8B8:
                for (int i = 0; i < px.Length; i++)
                    px[i] = new Rgba(src[i * 4 + 2], src[i * 4 + 1], src[i * 4], src[i * 4 + 3]);
                break;
            case TexFormat.V8U8:
                for (int i = 0; i < px.Length; i++)
                {
                    float x = (sbyte)src[i * 2] / 127f, y = (sbyte)src[i * 2 + 1] / 127f;
                    float z = MathF.Sqrt(MathF.Max(0, 1 - x * x - y * y));
                    px[i] = new Rgba(ToUnorm(x), ToUnorm(y), ToUnorm(z), 255);
                }
                break;
        }
        return px;
    }

    static byte ToUnorm(float v) => (byte)Math.Clamp(MathF.Round((v * 0.5f + 0.5f) * 255f), 0, 255);
}
