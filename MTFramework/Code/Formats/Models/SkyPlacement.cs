// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadRising.Formats.Models;

// Inside the namespace so it wins over s&box's global Vector3.
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// Keeps an area's sky dome around the camera. Domes are about 110,000 units in radius, far past the camera's
/// far plane, and not all are centred on their origin (s802's sits 141,820 units out), so the dome is scaled to
/// just inside the far plane and moved so its own centre is on the camera.
/// </summary>
public static class SkyPlacement
{
    /// <summary>Fraction of the far plane the dome's radius is scaled to.</summary>
    public const float FarFraction = 0.9f;
    /// <summary>The area whose sky a scene with several areas uses: the roof, where the game opens.</summary>
    public const string PreferredArea = StageSpawn.HelipadArea;

    /// <returns>The dome's world origin and uniform scale.</returns>
    public static (Vector3 Origin, float Scale) Place(Vector3 boundsMin, Vector3 boundsMax, Vector3 camera, float zFar)
    {
        var radius = Math.Max(1f, Math.Max(boundsMax.X - boundsMin.X, boundsMax.Y - boundsMin.Y) / 2);
        var scale = FarFraction * zFar / radius;
        var centre = (boundsMin + boundsMax) / 2;
        var ground = new Vector3(centre.X, centre.Y, 0);   // the dome's rim stays at its own base height
        return (camera - ground * scale, scale);
    }

    /// <summary>One dome per scene: the roof's when loaded, else the lowest area id. Null when none.</summary>
    public static string? Choose(IEnumerable<string> areasWithSky)
    {
        var list = areasWithSky.ToList();
        return list.Contains(PreferredArea, StringComparer.Ordinal) ? PreferredArea : list.OrderBy(a => a, StringComparer.Ordinal).FirstOrDefault();
    }
}
