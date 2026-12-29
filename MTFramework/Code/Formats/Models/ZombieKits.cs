// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeadRising.Formats.Models;

/// <summary>A swappable part of a character kit: its mesh group, the body slot it fills, and which of that slot's variants use it (bit n = variant n).</summary>
public readonly record struct KitPart(int Group, int Slot, uint Mask);

/// <summary>A character kit: its parts, and the looks (one byte per slot: the variant that slot wears) the game picks from.</summary>
public sealed record ZombieKit(IReadOnlyList<KitPart> Parts, IReadOnlyList<byte[]> Looks);

/// <summary>
/// Zombie kits. Each zombie model (<c>model/em/em00/em00.mod</c>) holds every head, torso, arm and leg its
/// zombies can wear, as mesh groups; the parameter file beside it (<c>em00.emparam3</c>, <c>MTG\0</c>) says
/// which go together. Layout: magic, u32 version (1), u32 part count, u32 look count, u64 offset of the parts
/// (8 bytes each: u16 group, u16 slot, u32 variant mask), u64 offset of the looks (16 bytes each, byte n being
/// the variant slot n wears).
/// </summary>
public static class ZombieKits
{
    // Other enemies (em43, em4dg) also have costume tables, but do not use crowd voices and motions.
    public static bool IsCrowdKit(string mod) =>
        Path.GetFileNameWithoutExtension(mod) is "em00" or "em01" or "em04" or "em08";

    public const string ParamExtension = ".emparam3";

    /// <summary>The motion slot of the crowd's standing idle, the same in the shared list and em08's own.</summary>
    public const int IdleMotion = 16;

    /// <summary>
    /// The motion slot of the kit's forward shamble: em00's list has it at 80 (90 cm in 100 frames, a foot planted
    /// almost throughout); em08's own slot 80 drags its feet, so em08 uses its slow walk at 103 (88 cm in 120 frames).
    /// </summary>
    public static int WalkMotion(string mod) => Path.GetFileNameWithoutExtension(mod) == "em08" ? 103 : 80;

    /// <summary>
    /// The motion list a kit moves with: em08 has its own; the other crowd kits share em00's (em01's two extra bones
    /// have no tracks and hold their bind pose).
    /// </summary>
    public static string MotionsFor(string mod)
    {
        var kit = Path.GetFileNameWithoutExtension(mod);
        var set = kit == "em08" ? "em08" : "em00";
        return $"motion/em/{set}/{set}00/{set}00.lmt";
    }
    const string LookTag = "_look";

    public static ZombieKit Parse(byte[] d)
    {
        if (d.Length < 0x20 || d[0] != 'M' || d[1] != 'T' || d[2] != 'G' || d[3] != 0) throw new InvalidDataException("not an MTG kit file");
        int partCount = BitConverter.ToInt32(d, 8), lookCount = BitConverter.ToInt32(d, 12);
        int parts = (int)BitConverter.ToInt64(d, 0x10), looks = (int)BitConverter.ToInt64(d, 0x18);
        if (parts + partCount * 8 > d.Length || looks + lookCount * 16 > d.Length) throw new InvalidDataException("MTG kit tables run past the file");
        var partList = Enumerable.Range(0, partCount)
            .Select(i => new KitPart(BitConverter.ToUInt16(d, parts + i * 8), BitConverter.ToUInt16(d, parts + i * 8 + 2), BitConverter.ToUInt32(d, parts + i * 8 + 4)))
            .ToList();
        var lookList = Enumerable.Range(0, lookCount).Select(i => d[(looks + i * 16)..(looks + i * 16 + 16)]).ToList();
        return new ZombieKit(partList, lookList);
    }

    /// <summary>Whether a look wears a mesh group. Groups the kit doesn't list are worn by every look.</summary>
    public static bool Draws(ZombieKit kit, int look, int group)
    {
        var listed = false;
        var wears = kit.Looks[look];
        foreach (var p in kit.Parts)
        {
            if (p.Group != group) continue;
            listed = true;
            int variant = p.Slot < wears.Length ? wears[p.Slot] : 0;
            if (variant < 32 && (p.Mask >> variant & 1) != 0) return true;
        }
        return !listed;
    }

    public readonly record struct SkinBatch(int[] Parts, int VertexCount, int[] Indices);

    /// <summary>Combine the selected costume pieces by material. Each piece keeps its
    /// source bone stream, and each index now addresses the combined vertex buffer.</summary>
    public static IEnumerable<SkinBatch> SkinBatches(IReadOnlyList<StagePart> parts, ZombieKit? kit, int look)
    {
        var worn = Enumerable.Range(0, parts.Count).Where(i => parts[i].Indices.Length != 0 &&
            (kit is null || Draws(kit, look, parts[i].Group)));
        foreach (var group in worn.GroupBy(i => (parts[i].MaterialIndex, parts[i].HasUv2)))
        {
            var indices = new int[group.Sum(i => parts[i].Indices.Length)];
            int vertices = 0, next = 0;
            foreach (var i in group)
            {
                foreach (int index in parts[i].Indices) indices[next++] = vertices + index;
                vertices += parts[i].Vertices.Length;
            }
            yield return new SkinBatch(group.ToArray(), vertices, indices);
        }
    }

    public static string ParamFor(string modPath) => modPath[..^".mod".Length] + ParamExtension;

    /// <summary>The path a look is served at, beside its kit's model: em00.mod's look 7 is em00_look07.mod.</summary>
    public static string LookPath(string modPath, int look) => $"{modPath[..^".mod".Length]}{LookTag}{look:D2}.mod";

    public static bool TryParseLookPath(string path, out string modPath, out int look)
    {
        modPath = "";
        look = -1;
        if (!path.EndsWith(".mod", StringComparison.Ordinal)) return false;
        var cut = path.LastIndexOf(LookTag, StringComparison.Ordinal);
        if (cut < 0 || !int.TryParse(path.AsSpan(cut + LookTag.Length, path.Length - ".mod".Length - cut - LookTag.Length), out look)) return false;
        modPath = path[..cut] + ".mod";
        return true;
    }
}
