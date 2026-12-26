// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeadRising.Formats;

/// <summary>
/// Turns a material's texture reference into an index key. Most references name a .tex directly. Lightmaps
/// often name a switchable texture (.stex) instead, whose real textures are <c>&lt;name&gt;_&lt;variant&gt;.tex</c>
/// somewhere under the same area folder, one per time of day or on/off state.
/// </summary>
public sealed class TextureResolver
{
    /// <summary>Initial daytime first: day, lights on, then sunset, night-blue, night, lights off.</summary>
    public static readonly string[] DayVariants = { "_d", "_on", "_s", "_m", "_n", "_off" };

    readonly HashSet<string> _keys;
    readonly Dictionary<(string Area, string Stem), List<string>> _byStem = new();

    readonly Func<string, double>? _brightness;

    /// <param name="brightness">
    /// The mean brightness (0–255) of a texture, by key: given it, a day lightmap baked unlit is passed over for its
    /// night bake (see <see cref="Resolve"/>).
    /// </param>
    public TextureResolver(IEnumerable<string> indexKeys, Func<string, double>? brightness = null)
    {
        _brightness = brightness;
        _keys = new HashSet<string>(indexKeys, StringComparer.Ordinal);
        foreach (var key in _keys)
        {
            if (!key.EndsWith(".tex", StringComparison.Ordinal)) continue;
            var stem = key[(key.LastIndexOf('/') + 1)..^4];
            var k = (Area(key), stem);
            if (!_byStem.TryGetValue(k, out var list)) _byStem[k] = list = new List<string>();
            list.Add(key);
        }
    }

    /// <param name="reference">A raw texture path from a material (any case, either slash).</param>
    /// <param name="modelPath">The index key of the .mod that refers to it.</param>
    /// <returns>An index key ending .tex, or null when nothing matches.</returns>
    public string? Resolve(string reference, string modelPath)
    {
        var path = AssetPath.Normalize(reference);
        if (_keys.Contains(path + ".tex")) return path + ".tex";

        var slash = path.LastIndexOf('/');
        var name = path[(slash + 1)..];
        var ownFolder = slash >= 0 ? path[..(slash + 1)] : "";
        var modelFolder = modelPath.EndsWith(".mod", StringComparison.Ordinal) ? modelPath[..^4] + "/" : modelPath + "/";

        // Within an area: the model's own folder first, then the reference's folder, then anywhere; and only
        // then the earliest variant. A model's folder holding just _on beats a sibling model's _d.
        foreach (var area in new[] { Area(path), Area(modelPath) }.Distinct())
        {
            var found = DayVariants
                .Select((variant, order) => (order, list: _byStem.TryGetValue((area, name + variant), out var l) ? l : null))
                .Where(v => v.list is not null)
                .SelectMany(v => v.list!.Select(c => (c, v.order)))
                .OrderBy(x => Folder(x.c) == modelFolder ? 0 : Folder(x.c) == ownFolder ? 1 : 2)
                .ThenBy(x => x.order)
                .ThenBy(x => x.c.Length)
                .ThenBy(x => x.c, StringComparer.Ordinal)
                .Select(x => x.c)
                .FirstOrDefault();
            if (found is not null) return LampsOn(found);
        }
        return null;
    }

    /// <summary>Below this mean brightness a bake is unlit; above <see cref="LitBake"/> it is lit.</summary>
    public const double UnlitBake = 25, LitBake = 50;

    /// <summary>
    /// A day lightmap baked with its lamps off and no daylight reaching it (the rooftop stairwell's, 11 of the mall's
    /// 1871 day bakes) is pitch black, which is not what the game shows there on arrival. Its night bake is the same
    /// space with the lamps on: take that one instead.
    /// </summary>
    string LampsOn(string chosen)
    {
        if (_brightness is null || !chosen.EndsWith("_d.tex", StringComparison.Ordinal)) return chosen;
        var night = chosen[..^"_d.tex".Length] + "_n.tex";
        if (!_keys.Contains(night)) return chosen;
        return _brightness(chosen) < UnlitBake && _brightness(night) > LitBake ? night : chosen;
    }

    static string Folder(string key) => key[..(key.LastIndexOf('/') + 1)];

    /// <summary>The first three path segments (scroll/stageN/sNNN), or the whole folder when shorter.</summary>
    static string Area(string key)
    {
        int n = 0;
        for (int i = 0; i < key.Length; i++)
            if (key[i] == '/' && ++n == 3) return key[..i];
        var slash = key.LastIndexOf('/');
        return slash >= 0 ? key[..slash] : "";
    }
}
