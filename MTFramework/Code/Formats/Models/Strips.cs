// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Models;

public static class Strips
{
    /// <summary>Triangle strip → triangle list. Drops degenerate triangles; 0xFFFF restarts the strip.</summary>
    public static int[] ToList(ReadOnlySpan<ushort> strip, int baseIndex = 0)
    {
        var list = new List<int>(strip.Length * 3);
        int run = 0;
        for (int i = 0; i < strip.Length; i++)
        {
            if (strip[i] == 0xFFFF) { run = 0; continue; }
            run++;
            if (run < 3) continue;
            int a = strip[i - 2], b = strip[i - 1], c = strip[i];
            if (a == b || b == c || a == c) continue;
            if ((run & 1) == 1) list.AddRange([a - baseIndex, b - baseIndex, c - baseIndex]);
            else list.AddRange([b - baseIndex, a - baseIndex, c - baseIndex]);
        }
        return [.. list];
    }
}
