// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DeadRising.Formats.Models;

// Inside the namespace so this wins over s&box's global Vector3.
using Vector3 = System.Numerics.Vector3;

/// <summary>One named point of a marker layout (<c>MKL\0</c>), in MT coordinates (cm, Y up).</summary>
public readonly record struct Marker(string Class, string Name, Vector3 Position);

/// <summary>
/// The mall's survivors: the people (<c>model/npc/npcNN</c>) on the crowd's own 23-bone skeleton, stood where the
/// game meets them. Its marker layouts (<c>tool/markerlayout/marker_a0100_npc08.marker</c>) hold
/// its <c>NpcNNEncount00</c> point, where it waits. They stand in <see cref="Motions"/>' upright idle: a full-body standing loop
/// with both feet down, both hands at the sides and the head at about 1.6 m, straighter than the crowd's (slot 17
/// beside it holds one hand at the chest).
/// </summary>
public static class Survivors
{
    public const string Motions = "motion/em/em00/em0001/em0001.lmt";
    public const int IdleMotion = 19;

    /// <summary>How high a standing person's ankle joints are (cm): the crowd's and most survivors' in their idles.</summary>
    public const float AnkleHeight = 8.9f;

    /// <summary>Ankle bones of the shared skeleton.</summary>
    const int LeftAnkle = 3, RightAnkle = 6;

    /// <summary>
    /// How far (cm) a survivor's lower ankle is above <see cref="AnkleHeight"/> in its idle's first frame: the idle
    /// sets everyone's hips at one height, so a survivor with shorter legs would float by this much.
    /// </summary>
    public static float Lift(ModFile person, LmtMotion idle)
    {
        var world = Pose.World(person.Bones, Pose.Local(idle, person.Bones, 0));
        return MathF.Min(world[LeftAnkle].Translation.Y, world[RightAnkle].Translation.Y) - AnkleHeight;
    }
    public const string MarkerFolder = "tool/markerlayout/";

    static readonly Regex MarkerPath = new(@"marker_a0([0-9a-f]{3})_(npc[0-9a-f]{2}g?)\.marker$", RegexOptions.Compiled);

    /// <summary>The area (<c>s100</c>) and survivor (<c>npc08</c>) a survivor's own marker layout is for.</summary>
    public static bool TryParseMarkerPath(string path, out string area, out string npc)
    {
        var m = MarkerPath.Match(path);
        area = m.Success ? "s" + m.Groups[1].Value : "";
        npc = m.Success ? m.Groups[2].Value : "";
        return m.Success;
    }

    public static string ModelFor(string npc) => $"model/npc/{npc}/{npc}.mod";

    /// <summary>
    /// Whether a person's skeleton starts with the crowd's (the same bones in the same tree), so it can stand in the
    /// crowd's motions. Some add bones past those, such as npc54's three-bone fingers, which then keep their rest pose.
    /// </summary>
    public static bool Fits(ModFile person, ModFile crowd) =>
        person.Bones.Count >= crowd.Bones.Count && person.Bones.Take(crowd.Bones.Count).Select(b => (b.Id, b.Parent)).SequenceEqual(crowd.Bones.Select(b => (b.Id, b.Parent)));

    /// <summary>
    /// A marker layout's points: "MKL\0", u32 version, u32 count, then a u64 offset per point. Each point is its class
    /// and its name (each zero-ended, padded to 4 bytes), then its position as three floats.
    /// </summary>
    public static IReadOnlyList<Marker> Markers(byte[] d)
    {
        if (d.Length < 12 || Encoding.ASCII.GetString(d, 0, 4) != "MKL\0") throw new InvalidDataException("not a marker layout");
        int count = BitConverter.ToInt32(d, 8);
        var list = new List<Marker>(count);
        for (int i = 0; i < count; i++)
        {
            int at = (int)BitConverter.ToInt64(d, 12 + 8 * i);
            var cls = Text(d, ref at);
            var name = Text(d, ref at);
            list.Add(new Marker(cls, name, new Vector3(BitConverter.ToSingle(d, at), BitConverter.ToSingle(d, at + 4), BitConverter.ToSingle(d, at + 8))));
        }
        return list;
    }

    static readonly Regex Encounter = new(@"^Npc([0-9a-f]{2}g?)Encount00$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The people a layout places, each where it waits: its <c>NpcNNEncount00</c> point. A layout named for one
    /// survivor can hold another's (marker_a0400_npc1a has 1b's too), and the goal and indicator layouts of an escort
    /// (npc2a, npc2c, npc2d) hold no one.
    /// </summary>
    public static IEnumerable<(string Npc, Vector3 Position)> Encounters(IReadOnlyList<Marker> markers)
    {
        foreach (var m in markers)
            if (Encounter.Match(m.Name) is { Success: true } e) yield return ("npc" + e.Groups[1].Value.ToLowerInvariant(), m.Position);
    }

    static string Text(byte[] d, ref int at)
    {
        int end = Array.IndexOf(d, (byte)0, at);
        var s = Encoding.ASCII.GetString(d, at, end - at);
        at = (end + 4) & ~3;   // past the zero, to the next 4-byte boundary
        return s;
    }
}
