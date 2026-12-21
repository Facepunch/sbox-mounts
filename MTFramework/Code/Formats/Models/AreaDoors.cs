// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DeadRising.Formats.Export;

namespace DeadRising.Formats.Models;

// Inside the namespace so these win over s&box's global Vector types.
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// A door or zone that takes Frank from one area to another: an <c>rAreaHitLayout</c> entry with an area jump.
/// Positions are the game's (MT centimetres); <see cref="AreaDoors"/> converts them for s&box.
/// </summary>
/// <param name="SizeX">The rectangle's full extent along MT X (zero for a round zone).</param>
/// <param name="SizeZ">The rectangle's full extent along MT Z.</param>
/// <param name="Radius">A round zone's radius, or zero for a rectangle.</param>
/// <param name="ArriveYaw">Radians about +Y, from +Z towards +X.</param>
/// <param name="ByButton">Opened with the action button, rather than walked into.</param>
public sealed record AreaDoor(string From, string To, Vector3 Centre, float SizeX, float SizeZ, float Radius, Vector3 Arrive, float ArriveYaw, bool ByButton);

/// <summary>
/// The game's doors between areas, from each area's trigger layout (<c>tool/areahitlayout/areahitsNNN.areahit</c>, XML).
/// Areas of one stage share a scene; a door to another stage is where the game shows its loading screen.
/// </summary>
public static class AreaDoors
{
    const uint ButtonCheck = 0x1000;     // CHECK bit on the doors opened with the action button

    public static string FileFor(string area) => $"tool/areahitlayout/areahits{area[1..]}.areahit";

    /// <summary>The stage folder (one s&box scene) an area belongs to: s135 → stage1, sa00 → stagea.</summary>
    public static string SectionOf(string area) => "stage" + area[1];

    /// <summary>Warehouse and roof share a storey. The doors identify which side of the
    /// fence a player occupies. A spectator or a fresh spawn can instead use the footprint
    /// of the two walkways, measured on the building's diagonal axes in inches.</summary>
    public static bool AtWarehouseRoof(Vector3 feet, bool enteredRoof = false)
    {
        float along = feet.X + feet.Y, across = feet.Y - feet.X;
        if (feet.Z < 285 || along < 9350 || along > 12110 || across < 850 || across > 5580) return false;
        // At the ladder end, the roof extends 180 inches across the
        // otherwise rectangular opening. The lower door is on the floor below.
        return enteredRoof || along < 10350 || along > 11700 || across < 3480 || across > 5200
            || along > 11520 && across < 4000;
    }

    /// <summary>Adjust transfers affected by combining several areas into one scene.</summary>
    public static AreaDoor ForSection(AreaDoor door, IReadOnlySet<string> areas)
    {
        const float In = CoordinateSystem.CentimetresPerInch;
        // The two restroom portals face the mirror in a first-person view.
        if (door.From == "s200" && door.To == "s300")
            return door with { ArriveYaw = MathF.PI * 3 / 4 };
        if (door.From == "s300" && door.To == "s200")
            return door with { ArriveYaw = MathF.PI * 5 / 8 };

        // Both catwalk descents put a full-size player partly over the
        // step below. Leave room for the hull behind the lip and clear
        // the seam that runs along the two ladder landings.
        if (door.From == "s401" && door.To == "s400")
        {
            float inward = MathF.Sign(door.Centre.Z - door.Arrive.Z);
            return door with { Arrive = door.Arrive + new Vector3(4 * In, 0, 16 * In * inward) };
        }

        // The warehouse hallway and the roof each cap their side of the
        // stair door with a wall. Both original triggers end up sealed
        // between the two caps. Move each just outside its own wall.
        if (areas.Contains("s230") && areas.Contains("s231") &&
            door.Centre.Y > 790 && door.Centre.Z < 7000)
        {
            if (door.From == "s200" && door.To == "s230")
                return door with { Centre = new Vector3(7651 * In, 800, 2556 * In),
                    Arrive = new Vector3(7795 * In, 800, 2701 * In), ArriveYaw = MathF.PI / 4 };
            if (door.From == "s230" && door.To == "s231")
                return door with { Centre = new Vector3(7782 * In, 800, 2682 * In),
                    Arrive = new Vector3(7629 * In, 800, 2534 * In), ArriveYaw = -MathF.PI * 3 / 4 };
        }

        // s502 is missing from the retail layout. Its doorway and the reverse
        // jump are both in empty space. Use the foot of the south stairs and
        // the inside of the shop doors. Keep the normal walk through s400.
        if (areas.Contains("s502")) return door;
        if (door.From == "s300" && door.To == "s502" && areas.Contains("s500"))
            return door with { To = "s500", Centre = new Vector3(-6650 * In, 0, -3650 * In),
                Arrive = new Vector3(-18250, 500, -21650), ArriveYaw = MathF.PI,
                SizeX = 0, SizeZ = 0, Radius = 138, ByButton = true };
        if (door.From == "s500" && door.To == "s300")
            return door with { Centre = new Vector3(-18250, 500, -8350 * In),
                Arrive = new Vector3(-16627.710938f, 0, -9147.465820f), ArriveYaw = 0.865443f,
                SizeX = 440, SizeZ = 180, Radius = 0, ByButton = true };
        return door;
    }

    static readonly Regex EntryRx = new(@"<classref type=""rAreaHitLayout::LayoutInfo""[^>]*>(.*?)</classref>", RegexOptions.Singleline);

    public static IReadOnlyList<AreaDoor> Parse(string xml, string from)
    {
        var doors = new List<AreaDoor>();
        var seen = new HashSet<(string, Vector3)>();
        foreach (Match m in EntryRx.Matches(xml))
        {
            var e = m.Groups[1].Value;
            var to = Value(e, "AREA JUMP NAME");
            if (string.IsNullOrEmpty(to)) continue;
            var centre = Vec(e, "p-&gt;mCursorWorldPos");
            if (!seen.Add((to, centre))) continue;   // the same door again, for another point in the story
            bool round = Value(e, "SHAPE") == "1";
            var radius = round ? Float(e, "p-&gt;mRadius") : 0;
            doors.Add(new AreaDoor(from, to, centre,
                round ? 0 : Float(e, "p-&gt;mRectX"), round ? 0 : Float(e, "p-&gt;mRectY"), radius,
                Vec(e, "AREA JUMP POS  "), Vec(e, "AREA JUMP ANGLE").Y,
                (UInt(e, "CHECK") & ButtonCheck) != 0 || UInt(e, "TRRIGER") != 0));
        }
        return doors;
    }

    /// <summary>The door's trigger in s&box space (inches).</summary>
    public static DoorZone Zone(AreaDoor d)
    {
        const float In = CoordinateSystem.CentimetresPerInch;
        // MT Z runs along s&box X, MT X along s&box Y.
        return new DoorZone(CoordinateSystem.MtToSbox(d.Centre), d.SizeZ / 2 / In, d.SizeX / 2 / In, d.Radius / In);
    }

    /// <summary>Whether an s&box position (inches) is inside the door's trigger.</summary>
    public static bool Contains(AreaDoor d, Vector3 p) => Zone(d).Contains(p);

    /// <summary>Where Frank lands, in s&box inches, just above the floor.</summary>
    public static Vector3 ArrivalPosition(AreaDoor d) => CoordinateSystem.MtToSbox(d.Arrive) + new Vector3(0, 0, StageSpawn.Clearance);

    /// <summary>The way Frank faces on landing, as an s&box yaw in degrees.</summary>
    public static float ArrivalYaw(AreaDoor d) => d.ArriveYaw * 180f / MathF.PI;

    static string? Value(string e, string name)
    {
        var m = Regex.Match(e, @"name=""" + Regex.Escape(name) + @"""[^>]*?value=""([^""]*)""");
        return m.Success ? m.Groups[1].Value : null;
    }

    static float Float(string e, string name) => float.Parse(Value(e, name) ?? "0", CultureInfo.InvariantCulture);

    static uint UInt(string e, string name) => uint.Parse(Value(e, name) ?? "0", CultureInfo.InvariantCulture);

    static Vector3 Vec(string e, string name)
    {
        var m = Regex.Match(e, @"name=""" + Regex.Escape(name) + @""" x=""([^""]*)"" y=""([^""]*)"" z=""([^""]*)""");
        if (!m.Success) return Vector3.Zero;
        float F(int i) => float.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        return new Vector3(F(1), F(2), F(3));
    }
}

/// <summary>A door's trigger in s&box inches: a box of half-sizes <paramref name="HalfX"/> by <paramref name="HalfY"/>, or a circle
/// when <paramref name="Radius"/> is set, reaching a little below its floor and a storey's height above. Some triggers float
/// well above the floor they're walked into from (the tunnel exits); <see cref="Floor"/>, the first floor under the centre,
/// lets the zone reach down to it.</summary>
public readonly record struct DoorZone(Vector3 Centre, float HalfX, float HalfY, float Radius)
{
    public const float Below = 24, Above = 120;

    public float? Floor { get; init; }

    // Two ladder ends can share a footprint. The floor trace extends
    // reach, but the original centre still identifies the right storey.
    public float PressDistanceSquared(Vector3 p) =>
        Contains(p) ? Vector3.DistanceSquared(p, Centre) : float.PositiveInfinity;

    public bool Contains(Vector3 p)
    {
        var bottom = MathF.Min(Centre.Z, Floor ?? Centre.Z) - Below;
        if (p.Z < bottom || p.Z > Centre.Z + Above) return false;
        float dx = p.X - Centre.X, dy = p.Y - Centre.Y;
        return Radius > 0 ? dx * dx + dy * dy <= Radius * Radius : MathF.Abs(dx) <= HalfX && MathF.Abs(dy) <= HalfY;
    }
}
