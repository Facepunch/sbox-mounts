// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeadRising.Formats.Export;

namespace DeadRising.Formats.Models;

using Vector3 = System.Numerics.Vector3;

/// <summary>
/// Picks somewhere to stand in an area, in s&box space. An area mixes the walkable stage with a huge,
/// sparse backdrop (town, sea), so the bounding box centre is usually over nothing. Instead: take the
/// model with the most collision triangles per unit of ground area, and stand on the upward-facing
/// triangle nearest the middle of its floor.
/// </summary>
public static class StageSpawn
{
    const float MinFloorArea = 256f;       // sq in: skip slivers a player can't stand on
    const float MinUpness = 0.7f;          // cos of the steepest walkable slope (~45 degrees)
    public const float Clearance = 16f;    // in above the floor
    public const float Headroom = 80f;     // in clear above a spawn: a person stands about 72 in tall
    public const float Stride = 48f;       // in: the ground this far around a spawn must be level with it
    const float Level = 12f;               // in up or down that still counts as level
    const float OnFloor = 24f;             // in: how far a spawn space's middle may sit off the floor under it

    /// <summary>The roof area, where the game opens: Frank steps off the helicopter onto its helipad.</summary>
    public const string HelipadArea = "s135";

    /// <summary>Centre of the helipad deck (s135_04, the square under the s135_bm-02 marking), in s&box space.</summary>
    public static readonly Vector3 Helipad = new( 8601.57f, 5492.22f, 607.08f + Clearance );

    /// <summary>Where a scene starts the player, as the game does: on the helipad whenever the roof is loaded, else null.</summary>
    public static Vector3? Start( IEnumerable<string> areaIds )
    {
        var ids = areaIds.ToHashSet(StringComparer.Ordinal);
        if (ids.Contains(HelipadArea)) return Helipad;
        // Stage 8 has the same pad with an upper surface 30 cm higher (s803_05).
        // The densest geometry here is a small room underneath the roof.
        if (ids.Contains("s803")) return Helipad with { Z = 618.893f + Clearance };
        return null;
    }

    /// <summary>
    /// Where to stand in an area the game puts zombies in: the middle of its spawn space nearest the middle of them
    /// all (weighted by how many zombies each takes), settled on the floor the way its zombies are, passing over
    /// any with too little headroom or whose middle hangs off the floor (a space zombies drop into from above). Geometry alone finds floors nobody stands on (treetops, ledges over shops).
    /// </summary>
    public static Vector3? FromLayout(EnemyLayout layout, FloorIndex floors, IReadOnlyList<StageGeometry> models)
    {
        var spaces = layout.Spaces.Where(s => s.Ratio > 0).ToList();
        if (spaces.Count == 0) spaces = layout.Spaces.ToList();
        if (spaces.Count == 0) return null;
        float weight = spaces.Sum(s => (float)Math.Max(1, s.Ratio));
        float mx = spaces.Sum(s => EnemyLayouts.Middle(s).X * Math.Max(1, s.Ratio)) / weight;
        float mz = spaces.Sum(s => EnemyLayouts.Middle(s).Z * Math.Max(1, s.Ratio)) / weight;
        var near = new Surfaces(models);
        Vector3? first = null;
        foreach (var s in spaces.OrderBy(s => { var m = EnemyLayouts.Middle(s); return (m.X - mx) * (m.X - mx) + (m.Z - mz) * (m.Z - mz); }))
        {
            var m = EnemyLayouts.Middle(s);
            float? fix = s.HeightFix is { } y ? CoordinateSystem.MtToSbox(m with { Y = y }).Z : null;
            var at = floors.Settle(CoordinateSystem.MtToSbox(m), fix) + new Vector3(0, 0, Clearance);
            first ??= at;
            bool laidOnFloor = MathF.Abs(at.Z - Clearance - CoordinateSystem.MtToSbox(m).Z) <= OnFloor;   // not a space zombies drop into
            if (laidOnFloor && HasHeadroom(at, near)) return at;
        }
        return first;
    }

    /// <summary>Where to stand with no game data to go by: a floor of the densest model, near its middle.</summary>
    public static Vector3? Pick(IEnumerable<StageGeometry> models)
    {
        var all = models.ToList();
        var floors = all
            .Select(m => (Floors: Floors(m), Density: Density(m)))
            .Where(m => m.Floors.Count > 0)
            .OrderByDescending(m => m.Density)
            .Select(m => m.Floors)
            .FirstOrDefault();
        if (floors is null) return null;

        var total = floors.Sum(f => f.Area);
        var mx = floors.Sum(f => f.Centre.X * f.Area) / total;
        var my = floors.Sum(f => f.Centre.Y * f.Area) / total;
        // Nearest the middle first, but only where a person fits: the middle can lie under a low ceiling, or on
        // top of something that falls away on every side (a tree crown's collision reads as a floor).
        var byMiddle = floors.OrderBy(f => (f.Centre.X - mx) * (f.Centre.X - mx) + (f.Centre.Y - my) * (f.Centre.Y - my)).ToList();
        var near = new Surfaces(all);
        var best = byMiddle.FirstOrDefault(f => HasHeadroom(f.Centre, near) && OnLevelGround(f.Centre, near), byMiddle[0]);
        return best.Centre + new Vector3(0, 0, Clearance);
    }

    /// <summary>Whether no collision triangle of any model lies over the point within <see cref="Headroom"/>.</summary>
    static bool HasHeadroom(Vector3 p, Surfaces near) => !near.Between(p.X, p.Y, p.Z + 1, p.Z + Headroom);

    /// <summary>Whether, a <see cref="Stride"/> away in each of 8 directions, some surface lies level with the point.</summary>
    static bool OnLevelGround(Vector3 p, Surfaces near)
    {
        for (int k = 0; k < 8; k++)
        {
            var a = k * MathF.PI / 4;
            if (!near.Between(p.X + Stride * MathF.Cos(a), p.Y + Stride * MathF.Sin(a), p.Z - Level, p.Z + Level)) return false;
        }
        return true;
    }

    /// <summary>The models' collision triangles, bucketed by where they lie from above, to ask what passes over a point.</summary>
    sealed class Surfaces
    {
        const float Cell = 256f;          // in
        const int MaxCells = 256;         // a triangle wider than this goes in the list every query checks
        readonly List<(Vector3 A, Vector3 B, Vector3 C)> _tris = new();
        readonly Dictionary<(int, int), List<int>> _grid = new();
        readonly List<int> _wide = new();

        public Surfaces(IEnumerable<StageGeometry> models)
        {
            foreach (var g in models)
            {
                var pos = g.CollisionPositions;
                var idx = g.CollisionIndices;
                for (int i = 0; i + 2 < idx.Length; i += 3)
                {
                    Vector3 a = pos[idx[i]], b = pos[idx[i + 1]], c = pos[idx[i + 2]];
                    int n = _tris.Count;
                    _tris.Add((a, b, c));
                    int x0 = Key(Math.Min(a.X, Math.Min(b.X, c.X))), x1 = Key(Math.Max(a.X, Math.Max(b.X, c.X)));
                    int y0 = Key(Math.Min(a.Y, Math.Min(b.Y, c.Y))), y1 = Key(Math.Max(a.Y, Math.Max(b.Y, c.Y)));
                    if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > MaxCells) { _wide.Add(n); continue; }
                    for (int x = x0; x <= x1; x++)
                        for (int y = y0; y <= y1; y++)
                        {
                            if (!_grid.TryGetValue((x, y), out var list)) _grid[(x, y)] = list = new List<int>();
                            list.Add(n);
                        }
                }
            }
        }

        static int Key(float v) => (int)MathF.Floor(v / Cell);

        /// <summary>Whether a triangle passes over or under (x, y) at a height strictly between the two.</summary>
        public bool Between(float x, float y, float low, float high)
        {
            if (_grid.TryGetValue((Key(x), Key(y)), out var list) && list.Any(n => Crosses(_tris[n], x, y, low, high))) return true;
            return _wide.Any(n => Crosses(_tris[n], x, y, low, high));
        }

        static bool Crosses((Vector3 A, Vector3 B, Vector3 C) t, float x, float y, float low, float high)
        {
            var (a, b, c) = t;
            if (Math.Max(a.Z, Math.Max(b.Z, c.Z)) <= low || Math.Min(a.Z, Math.Min(b.Z, c.Z)) >= high) return false;
            float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (MathF.Abs(d) < 1e-6f) return false;
            float u = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / d;
            float v = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / d;
            if (u < 0 || v < 0 || u + v > 1) return false;
            float z = u * a.Z + v * b.Z + (1 - u - v) * c.Z;
            return z > low && z < high;
        }
    }

    static List<(Vector3 Centre, float Area)> Floors(StageGeometry g)
    {
        var list = new List<(Vector3, float)>();
        var p = g.CollisionPositions;
        var idx = g.CollisionIndices;
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            Vector3 a = p[idx[i]], b = p[idx[i + 1]], c = p[idx[i + 2]];
            var n = Vector3.Cross(b - a, c - a);
            var len = n.Length();
            var area = len / 2;
            if (area < MinFloorArea || n.Z / len < MinUpness) continue;
            list.Add(((a + b + c) / 3, area));
        }
        return list;
    }

    static double Density(StageGeometry g)
    {
        if (g.CollisionPositions.Length == 0) return 0;
        var min = g.CollisionPositions.Aggregate(Vector3.Min);
        var max = g.CollisionPositions.Aggregate(Vector3.Max);
        var ground = Math.Max(1.0, (double)(max.X - min.X) * (max.Y - min.Y));
        return g.CollisionIndices.Length / 3 / ground;
    }
}
