// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Textures;

public enum TexFormat { BC1, BC2, BC3, V8U8, A8R8G8B8 }

public enum TexKind { Color, Normal, Mask, Lightmap, Cube, Other }

public readonly record struct Rgba(byte R, byte G, byte B, byte A);

/// <param name="Mips">Raw data per mip level (for cubes: face 0 only).</param>
public sealed record TexImage(string Name, int Width, int Height, int MipCount, TexFormat Format, TexKind Kind, byte[][] Mips);
