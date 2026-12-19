// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats;

public static class AssetPath
{
    /// <summary>Archive paths are Windows-style and mixed case; map them to one lowercase, forward-slash form.</summary>
    public static string Normalize(string arcPath) => arcPath.Trim().Replace('\\', '/').ToLowerInvariant();
}
