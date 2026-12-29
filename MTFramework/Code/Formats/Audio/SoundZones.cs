// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System.Collections.Generic;
using System.Linq;

namespace DeadRising.Formats.Audio;

using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>What a sound zone does while the player is in it.</summary>
public enum SoundZoneAction { Shutout = 0, PlayCue = 1, Reverb = 8, Other = -1 }

/// <summary>
/// One zone of an area's sound layout (<c>sound/se/seg100.seg</c>): a prism over four floor corners, in MT
/// coordinates (cm, Y up). See docs/formats/audio.md.
/// </summary>
public sealed record SoundZone(
    Vector3 Center, IReadOnlyList<Vector3> Corners, float Height, SoundZoneAction Action, int Condition,
    int Cue, int Generator, int ShutoutVolume);

public static class SoundZones
{
    /// <summary>The bit of a zone's check that makes it wait on its <c>CHECK CONDITIONAL NO</c>.</summary>
    const uint ConditionBit = 0x8;

    /// <summary>
    /// The hour the mount shows the mall at: noon on the first day, when the game's first scheduled event starts
    /// (<c>tool/eventtimeschedule</c>), as the stage's day lightmaps show it.
    /// </summary>
    public const int StartHour = 12;

    /// <summary>
    /// Whether a zone's condition holds at an hour of the game's clock. The game tests its conditions in code, not
    /// data: condition 1 is the hour lying from 10 to 21, the mall's opening hours (the escalator and machine hums of
    /// 100, 300 and 400 run then). No zone waits on any other. See docs/formats/audio.md.
    /// </summary>
    public static bool Holds(int condition, int hour) => condition switch
    {
        0 => true,
        1 => hour is >= 10 and <= 21,
        _ => false,
    };

    public static IReadOnlyList<SoundZone> Parse(byte[] data) =>
        Xfs.Read(data).Get<object[]>("mpLayoutInfoList").Cast<XfsObject>().Select(z => new SoundZone(
            Xyz(z.Get<Vector4>("p->mSetPosC")),
            new[] { "0", "1", "2", "3" }.Select(c => Xyz(z.Get<Vector4>("p->mSetPos" + c))).ToList(),
            z.Get<float>("p->mHeight"),
            z.Get<uint>("SUCCESS") switch { 0 => SoundZoneAction.Shutout, 1 => SoundZoneAction.PlayCue, 8 => SoundZoneAction.Reverb, _ => SoundZoneAction.Other },
            (z.Get<uint>("CHECK") & ConditionBit) != 0 ? (int)z.Get<uint>("CHECK CONDITIONAL NO") : 0,
            (int)z.Get<uint>("SUCCESS SE REQUEST NO"),
            (int)z.Get<uint>("SUCCESS GENERATOR NO"),
            (int)z.Get<uint>("SUCCESS SHUTOUT VOLUME"))).ToList();

    /// <summary>The zones that play a sound when the player is near, at an hour of the game's clock.</summary>
    public static IEnumerable<SoundZone> Plays(IEnumerable<SoundZone> zones, int hour) =>
        zones.Where(z => z.Action == SoundZoneAction.PlayCue && Holds(z.Condition, hour));

    /// <summary>
    /// The bank an area's zones play from: its own. A zone's <c>SND FILE NO</c> is the area's place in the game's area
    /// list (None, 100, 135, 136, 200, ... 601 is 16, 700 is 17, 900 is 20), which always names the zone's own area.
    /// </summary>
    public static string Bank(string area) => $"area{area}.sreq";

    /// <summary>
    /// The cue a zone plays from its bank, or null where the game plays nothing: the cue's slot is blank (area 700's
    /// five zones) or it names a clip the bank doesn't hold (area 300's cue 8, clip 25 of 0 to 24).
    /// </summary>
    public static SndlRequest? Cue(SoundZone z, IReadOnlyList<SndlRequest?> requests, IReadOnlyCollection<int> clips) =>
        z.Cue >= 0 && z.Cue < requests.Count && requests[z.Cue] is { } r && clips.Contains(r.Clip) ? r : null;

    static Vector3 Xyz(Vector4 v) => new(v.X, v.Y, v.Z);
}
