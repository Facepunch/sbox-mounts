// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeadRising.Formats.Models;

namespace DeadRising.Formats.Audio;

/// <summary>
/// What a zombie moans, from its kit's voice bank (<c>sound/se/emv00.sreq</c> for em00). Every crowd kit's bank has
/// the same cue layout: category 6 (cues 15 to 17) and category 8 (cues 80 to 84) are long, quiet moans, the rest
/// short grunts and cries at full volume. Which of the two moan sets the game uses when is not in the files; the
/// mount moans from the first at rest and the second while it follows someone.
/// </summary>
public static class ZombieVoice
{
    public const int RestCategory = 6, ChaseCategory = 8;

    /// <summary>Seconds between one zombie's moans.</summary>
    public static readonly (float Min, float Max) RestGap = (8, 20), ChaseGap = (3, 7);

    public static string Bank(string mod) => $"sound/se/emv{Path.GetFileNameWithoutExtension(mod)[2..]}.sreq";

    public static IReadOnlyList<SndlRequest> Moans(IReadOnlyList<SndlRequest?> requests, bool chasing)
    {
        int category = chasing ? ChaseCategory : RestCategory;
        return requests.Where(r => r is not null && r.Category == category).Select(r => r!).ToList();
    }

    public static float Gap(Wander stream, bool chasing) =>
        chasing ? stream.Between(ChaseGap.Min, ChaseGap.Max) : stream.Between(RestGap.Min, RestGap.Max);
}
