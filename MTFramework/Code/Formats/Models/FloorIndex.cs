// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;

namespace DeadRising.Formats.Models;

using Vector3 = System.Numerics.Vector3;

/// <summary>
/// The walkable floors of stage models (their upward-facing collision triangles, in s&amp;box space), bucketed on a
/// grid so a point can find the floor under it. Holds only those triangles, so a section's floors stay small
/// after its models are released.
/// </summary>
public sealed class FloorIndex
{
    const float Cell = 512f;          // in
    const float MinUpness = 0.7f;     // cos of the steepest walkable slope (~45 degrees), as StageSpawn
    const float Reach = 150f;         // in: how far up or down a spawn height may be from its floor

    readonly List<Vector3> _tris = new();
    readonly Dictionary<long, List<int>> _grid = new();

    public void Add(StageGeometry g)
    {
        var p = g.CollisionPositions;
        var idx = g.CollisionIndices;
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            Vector3 a = p[idx[i]], b = p[idx[i + 1]], c = p[idx[i + 2]];
            var n = Vector3.Cross(b - a, c - a);
            var len = n.Length();
            if (len < 1e-6f || n.Z / len < MinUpness) continue;   // facing up: a ceiling is no floor
            int t = _tris.Count / 3;
            _tris.Add(a); _tris.Add(b); _tris.Add(c);
            int x0 = CellOf(MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = CellOf(MathF.Max(a.X, MathF.Max(b.X, c.X)));
            int y0 = CellOf(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), y1 = CellOf(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    if (!_grid.TryGetValue(Key(x, y), out var list)) _grid[Key(x, y)] = list = new List<int>();
                    list.Add(t);
                }
        }
    }

    /// <summary>
    /// How far above a floor another surface may lie and still be what one stands on: a mat, a rug or a raised tile
    /// laid on it (under one of the survivors, 3.7 cm). Kept below a stair's rise (about 7 in).
    /// </summary>
    const float Step = 2f;            // in

    /// <summary>
    /// The height of the floor under the point closest to its height, within <paramref name="reach"/>; null if none.
    /// Where a surface lies within <see cref="Step"/> on top of that floor, its height instead.
    /// </summary>
    public float? Nearest(Vector3 p, float reach)
    {
        if (!_grid.TryGetValue(Key(CellOf(p.X), CellOf(p.Y)), out var list)) return null;
        var heights = new List<float>();
        float? best = null;
        foreach (var t in list)
        {
            Vector3 a = _tris[t * 3], b = _tris[t * 3 + 1], c = _tris[t * 3 + 2];
            float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (MathF.Abs(d) < 1e-6f) continue;
            float u = ((b.Y - c.Y) * (p.X - c.X) + (c.X - b.X) * (p.Y - c.Y)) / d;
            float v = ((c.Y - a.Y) * (p.X - c.X) + (a.X - c.X) * (p.Y - c.Y)) / d;
            const float e = -1e-4f;
            if (u < e || v < e || u + v > 1 - e) continue;
            float z = u * a.Z + v * b.Z + (1 - u - v) * c.Z;
            if (MathF.Abs(z - p.Z) > reach) continue;
            heights.Add(z);
            if (best is null || MathF.Abs(z - p.Z) < MathF.Abs(best.Value - p.Z)) best = z;
        }
        if (best is not { } floor) return null;
        var top = floor;
        foreach (var z in heights)
            if (z > top && z <= floor + Step) top = z;
        return top;
    }

    /// <summary>
    /// Stands a point on the floor nearest its own height or, when the spawn space gives one, its second height,
    /// whichever floor is closer to the height it came from. Unchanged when neither has a floor near.
    /// </summary>
    public Vector3 Settle(Vector3 p, float? otherZ)
    {
        var at = Nearest(p, Reach);
        var gap = at is { } f ? MathF.Abs(f - p.Z) : float.MaxValue;
        if (otherZ is { } oz && Nearest(p with { Z = oz }, Reach) is { } g && MathF.Abs(g - oz) < gap) at = g;
        return at is { } z ? p with { Z = z } : p;
    }

    static int CellOf(float v) => (int)MathF.Floor(v / Cell);
    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
}
