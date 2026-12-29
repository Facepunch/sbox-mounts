// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadRising.Formats.Models;

using Vector3 = System.Numerics.Vector3;

/// <summary>
/// Where one stage model's vertices are, coarsely: vertex counts per 10 cm cell (MT units are centimetres), and
/// its bounds. Small enough to keep for every model of the whole mall at once, unlike the decoded models.
/// </summary>
public sealed class Footprint
{
    public const float Cell = 10f;

    public string Path { get; }
    public string Area { get; }
    public Vector3 Min { get; }
    public Vector3 Max { get; }
    internal Dictionary<long, int> Counts { get; }

    Footprint(string path, string area, Vector3 min, Vector3 max, Dictionary<long, int> counts)
    {
        Path = path; Area = area; Min = min; Max = max; Counts = counts;
    }

    public static Footprint Of(string path, string area, IEnumerable<Vector3> positions)
    {
        var counts = new Dictionary<long, int>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in positions)
        {
            var key = Key(Floor(p.X), Floor(p.Y), Floor(p.Z));
            counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return new Footprint(path, area, min, max, counts);
    }

    internal static int Floor(float v) => (int)MathF.Floor(v / Cell);

    // 21 bits a coordinate: cells of 10 cm reach ±104 km, past the game's outermost terrain (about ±6 km).
    internal static long Key(int x, int y, int z) =>
        ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

    internal static (int X, int Y, int Z) Unkey(long key)
    {
        static int Sign(long v) => (int)(v << 43 >> 43);
        return (Sign(key >> 42), Sign(key >> 21), Sign(key));
    }

    internal bool Overlaps(Footprint o) =>
        Min.X <= o.Max.X + Cell && o.Min.X <= Max.X + Cell &&
        Min.Y <= o.Max.Y + Cell && o.Min.Y <= Max.Y + Cell &&
        Min.Z <= o.Max.Z + Cell && o.Min.Z <= Max.Z + Cell;

    // Vertices in a cell and its neighbours: points within about one cell count as the same surface.
    internal int Near(int x, int y, int z)
    {
        var n = 0;
        for (var a = -1; a <= 1; a++)
            for (var b = -1; b <= 1; b++)
                for (var c = -1; c <= 1; c++)
                    if (Counts.TryGetValue(Key(x + a, y + b, z + c), out var k)) n += k;
        return n;
    }
}

/// <summary>
/// Stand-ins: models one area carries to show another area it can see. The plaza's s100_02, for one, is a coarse
/// copy of every shop around it, and each section repeats its neighbours and the outdoors. When the area a
/// stand-in copies is in the same scene, both draw on the same surfaces, so the stand-in is left out.
/// </summary>
public static class StandIns
{
    /// <summary>Share of a model's surface another area must also cover for the model to count as a copy.</summary>
    public const double Covered = 0.9;
    const int Samples = 4096;

    /// <summary>
    /// The models to leave out: those whose surface is at least <see cref="Covered"/> drawn by other areas' models,
    /// with at least as many vertices there (the copy is the coarser one). Models are judged in path order against
    /// the models still kept, so of two identical copies one stays; and every model left out stays covered by kept ones.
    /// </summary>
    public static IReadOnlyList<string> Find(IReadOnlyList<Footprint> models)
    {
        var ordered = models.OrderBy(m => m.Path, StringComparer.Ordinal).ToList();
        var dropped = new HashSet<Footprint>();
        foreach (var model in ordered)
        {
            if (model.Counts.Count == 0) continue;
            var others = ordered.Where(o => o != model && o.Area != model.Area && !dropped.Contains(o) && model.Overlaps(o)).ToList();
            if (others.Count == 0) continue;
            var (covered, own, theirs) = Measure(model, others);
            if (covered >= Covered && theirs >= own)
                dropped.Add(model);
        }

        // A model dropped as a copy of one that was dropped later may have nothing left drawing its surface. Bring
        // such models back, one at a time in path order, until every dropped model is covered by what's kept.
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var model in ordered.Where(dropped.Contains).ToList())
            {
                var kept = ordered.Where(o => o.Area != model.Area && !dropped.Contains(o) && model.Overlaps(o)).ToList();
                var (covered, own, theirs) = Measure(model, kept);
                if (covered >= Covered && theirs >= own) continue;
                dropped.Remove(model);
                changed = true;
            }
        }
        return ordered.Where(dropped.Contains).Select(m => m.Path).ToList();
    }

    /// <summary>
    /// How much of <paramref name="model"/>'s surface <paramref name="others"/> draw too (0..1), and the vertex counts
    /// of the model and of the others over that shared surface.
    /// </summary>
    public static (double Covered, long Own, long Theirs) Measure(Footprint model, IReadOnlyList<Footprint> others)
    {
        int sampled = 0, covered = 0;
        long own = 0, theirs = 0;
        foreach (var key in Sample(model))
        {
            sampled++;
            var (x, y, z) = Footprint.Unkey(key);
            var there = 0;
            foreach (var o in others) there += o.Near(x, y, z);
            if (there == 0) continue;
            covered++;
            own += model.Near(x, y, z);
            theirs += there;
        }
        return (sampled == 0 ? 0 : (double)covered / sampled, own, theirs);
    }

    // An even spread of the model's cells, in a fixed order, so results don't vary between runs.
    static IEnumerable<long> Sample(Footprint model)
    {
        var keys = model.Counts.Keys.ToArray();
        Array.Sort(keys);
        var step = Math.Max(1, keys.Length / Samples);
        for (var i = 0; i < keys.Length; i += step)
            yield return keys[i];
    }
}
