// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace DeadRising.Formats.Models;

/// <summary>
/// An area's background schedule (<c>event/scr_sdl/s136bg.dof</c>, an rSchedulerXml timeline): what the area's stage
/// models show when it's played normally. Its <c>PartsDisp</c> tracks switch numbered parts (the models' mesh groups,
/// numbered across all of an area's models) on and off. The security room's base schedule hides its door leaves and
/// their sills, so its doorway stands open. Story events have schedules of their own beside it; the mount keeps to
/// the base one.
/// </summary>
public static class StageSchedule
{
    public static string FileFor(string area) => $"event/scr_sdl/{area}bg.dof";

    static readonly Regex PartsKey = new(
        @"<u32 name=""mFrame"" value=""(\d+)""/>\s*<u32 name=""mMode"" value=""\d+""/>\s*<bool name=""mValue"" value=""(true|false)""/>\s*</classref>\s*</array>\s*<string name=""mPropName"" value=""PartsDisp""/>\s*<string name=""mPropType"" value=""bool""/>\s*<u32 name=""mPropIndex"" value=""(\d+)""",
        RegexOptions.Compiled);

    /// <summary>The parts the schedule switches off at its first frame; a later switch at that frame wins.</summary>
    public static IReadOnlySet<int> HiddenParts(string xml)
    {
        var hidden = new HashSet<int>();
        foreach (Match m in PartsKey.Matches(xml))
        {
            if (m.Groups[1].Value != "0") continue;
            int part = int.Parse(m.Groups[3].Value);
            if (m.Groups[2].Value == "false") hidden.Add(part); else hidden.Remove(part);
        }
        return hidden;
    }
}
