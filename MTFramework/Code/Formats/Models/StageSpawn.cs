// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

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

    /// <summary>The roof area, where the game opens: Frank steps off the helicopter onto its helipad.</summary>
    public const string HelipadArea = "s135";

    /// <summary>Centre of the helipad deck (s135_04, the square under the s135_bm-02 marking), in s&box space.</summary>
    public static readonly Vector3 Helipad = new( 8601.57f, 5492.22f, 607.08f + Clearance );

    /// <summary>Where a scene starts the player, as the game does: on the helipad whenever the roof is loaded, else null.</summary>
    public static Vector3? Start( IEnumerable<string> areaIds ) =>
        areaIds.Contains( HelipadArea, StringComparer.Ordinal ) ? Helipad : null;

    public static Vector3? Pick(IEnumerable<StageGeometry> models)
    {
        var floors = models
            .Select(m => (Floors: Floors(m), Density: Density(m)))
            .Where(m => m.Floors.Count > 0)
            .OrderByDescending(m => m.Density)
            .Select(m => m.Floors)
            .FirstOrDefault();
        if (floors is null) return null;

        var total = floors.Sum(f => f.Area);
        var mx = floors.Sum(f => f.Centre.X * f.Area) / total;
        var my = floors.Sum(f => f.Centre.Y * f.Area) / total;
        var best = floors.MinBy(f => (f.Centre.X - mx) * (f.Centre.X - mx) + (f.Centre.Y - my) * (f.Centre.Y - my));
        return best.Centre + new Vector3(0, 0, Clearance);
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
