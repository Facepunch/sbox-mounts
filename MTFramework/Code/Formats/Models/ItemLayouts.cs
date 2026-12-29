// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DeadRising.Formats.Models;

// Inside the namespace so these win over s&box's global Vector types.
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

/// <summary>
/// One object the game places in an area: a bench, a plant, a shelf of goods (most of them can be picked up).
/// Position and Angle are the game's (MT centimetres; radians about MT X, Y and Z).
/// </summary>
public sealed record PlacedItem(string ClassName, Vector3 Position, Vector3 Angle, int ItemNo, string? Resource = null);

/// <summary>
/// The objects in each area, from its item layout (<c>tool/itemlayout/itemlayoutNNN.itemlay</c>, XML, an
/// <c>rItemLayout</c>). The plain file is the area at the start of the game; files with a suffix are later
/// story states and other modes.
/// </summary>
public static class ItemLayouts
{
    public static string FileFor(string area) => $"tool/itemlayout/itemlayout{area[1..]}.itemlay";

    static readonly Regex EntryRx = new(@"<classref type=""rItemLayout::LayoutInfo""[^>]*>(.*?)</classref>", RegexOptions.Singleline);

    public static IReadOnlyList<PlacedItem> Parse(string xml)
    {
        var items = new List<PlacedItem>();
        foreach (Match m in EntryRx.Matches(xml))
        {
            var e = m.Groups[1].Value;
            var cls = Str(e, "p-&gt;className");
            if (cls is null) continue;
            items.Add(new PlacedItem(cls, Vec(e, "p-&gt;mCursorWorldPos"), Vec(e, "p-&gt;mModelAngle"), (int)U32(e, "ITEM NO"), Str(e, "p-&gt;resourceName")));
        }
        // A layout can omit a repeated class, e.g. item 55 in s130.
        // Resolve only unambiguous siblings in this same area and story state.
        // An item number is not itself a model number.
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.ClassName.Length != 0 || item.ItemNo <= 0 || item.Resource is not (null or "" or "NULL")) continue;
            string? candidate = null;
            foreach (var other in items)
            {
                if (other.ItemNo != item.ItemNo || other.ClassName.Length == 0) continue;
                if ((candidate != null && other.ClassName != candidate) || other.Resource is not (null or "" or "NULL"))
                {
                    candidate = null;
                    break;
                }
                candidate = other.ClassName;
            }
            if (candidate != null && candidate.StartsWith("uOm", StringComparison.Ordinal))
                items[i] = item with { ClassName = candidate };
        }
        return items;
    }

    // Event items share a class. Their layout gives the individual resource without its extension.
    public static string? ModelFor(PlacedItem item, Func<string, bool> exists)
    {
        if (item.Resource is { Length: > 0 } name)
        {
            var key = name.Replace('\\', '/').ToLowerInvariant();
            if (key.StartsWith("model/", StringComparison.Ordinal) && !key.Contains(".."))
            {
                if (!key.EndsWith(".mod", StringComparison.Ordinal)) key += ".mod";
                if (exists(key)) return key;
            }
        }
        return ModelFor(item.ClassName, exists);
    }

    /// <summary>
    /// The object model a class draws: uOm52 is model/om/om0052. A variant adds a digit (uOm2140 is a kind of
    /// om0214) or a suffix (uOma9_1). Null for classes without a model of their own, such as story items.
    /// </summary>
    public static string? ModelFor(string className, Func<string, bool> exists)
    {
        const string vehicle = "uVehicle";   // vehicles (uVehicleOm9d) draw the same object models
        if (className.StartsWith(vehicle, StringComparison.Ordinal)) className = className[vehicle.Length..].Insert(0, "u");
        if (!className.StartsWith("uOm", StringComparison.Ordinal)) return null;
        var id = className[3..].ToLowerInvariant();
        var cut = id.IndexOf('_');
        if (cut >= 0) id = id[..cut];
        foreach (var candidate in new[] { id, id.Length > 1 ? id[..^1] : "" })
        {
            if (candidate.Length is 0 or > 4) continue;
            var path = $"model/om/om{candidate.PadLeft(4, '0')}/om{candidate.PadLeft(4, '0')}.mod";
            if (exists(path)) return path;
        }
        return null;
    }

    /// <summary>
    /// The object's turn in s&box space. The game tips it about its own Z, then X, then turns it about up (Y);
    /// MT X, Y and Z are s&box Y, Z and X, and both are right-handed, so each turn keeps its angle.
    /// </summary>
    public static Quaternion Rotation(Vector3 angle) =>
        Quaternion.Concatenate(
            Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle.Z), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle.X)),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle.Y));

    static string? Str(string e, string name) =>
        Regex.Match(e, $@"<string name=""{Regex.Escape(name)}"" value=""([^""]*)""") is { Success: true } m ? m.Groups[1].Value : null;

    static uint U32(string e, string name) =>
        Regex.Match(e, $@"<u32 name=""{Regex.Escape(name)}"" value=""(\d+)""") is { Success: true } m ? uint.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

    static Vector3 Vec(string e, string name)
    {
        var m = Regex.Match(e, $@"<vector3 name=""{Regex.Escape(name)}"" x=""([^""]+)"" y=""([^""]+)"" z=""([^""]+)""");
        return m.Success ? new Vector3(F(m.Groups[1].Value), F(m.Groups[2].Value), F(m.Groups[3].Value)) : Vector3.Zero;
    }

    static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
}
