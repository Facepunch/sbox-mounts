// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Arc;

/// <param name="Size">Decompressed size (low 29 bits of the size field).</param>
/// <param name="Flags">High 3 bits of the size field.</param>
public sealed record ArcEntry(string Path, uint TypeHash, uint CompressedSize, uint Size, uint Offset, uint Flags);
