// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeadRising.Formats;

/// <summary>A mall area: the stage models in one <c>scroll/stageN/sNNN/</c> folder.</summary>
public sealed record MallArea(string Id, string Stage, IReadOnlyList<string> Models);

/// <summary>
/// A section of the mall: the areas of one <c>scroll/stageN/</c> folder (its main hall and the shops and floors
/// inside it). All areas share one world: the sections sit side by side around the park, and the game loads one
/// at a time. Each section's main models also carry coarse stand-ins for its shops and neighbours, which
/// <see cref="Models.StandIns"/> leaves out when the real thing is in the same scene.
/// </summary>
public sealed record MallSection(string Stage, IReadOnlyList<MallArea> Areas);

public static class MallAreas
{
    public static IReadOnlyList<MallArea> Group(IEnumerable<string> paths) =>
        paths.Select(p => p.Split('/'))
            .Where(s => s.Length == 4 && s[0] == "scroll" && s[3].EndsWith(".mod", StringComparison.Ordinal))
            .GroupBy(s => (Stage: s[1], Id: s[2]))
            .OrderBy(g => g.Key.Id, StringComparer.Ordinal)
            .Select(g => new MallArea(g.Key.Id, g.Key.Stage, g.Select(s => string.Join("/", s)).OrderBy(x => x, StringComparer.Ordinal).ToList()))
            .ToList();

    public static IReadOnlyList<MallSection> Sections(IEnumerable<MallArea> areas) =>
        areas.GroupBy(a => a.Stage)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new MallSection(g.Key, g.OrderBy(a => a.Id, StringComparer.Ordinal).ToList()))
            .ToList();
}
