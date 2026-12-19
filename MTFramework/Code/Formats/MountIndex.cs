// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeadRising.Formats.Arc;

namespace DeadRising.Formats;

/// <summary>An archive entry the mount serves, keyed by its normalized path plus type extension.</summary>
public sealed record IndexedEntry(string Path, string Archive, ArcEntry Entry);

/// <summary>Builds the mount's resource index from archive file tables (no entry data is read).</summary>
public static class MountIndex
{
    public static bool IsPlatformVariant(string archivePath)
    {
        var n = System.IO.Path.GetFileNameWithoutExtension(archivePath).ToLowerInvariant();
        return n.EndsWith("_ps4") || n.EndsWith("_xb1");
    }

    public static string EntryPath(ArcEntry e) =>
        AssetPath.Normalize(e.Path) + "." + (TypeRegistry.ExtensionFor(e.TypeHash) ?? $"{e.TypeHash:x8}.bin");

    /// <summary>Archives are taken in ordinal name order; when two hold the same path, the later one wins.</summary>
    public static Dictionary<string, IndexedEntry> Build(IEnumerable<(string Archive, IReadOnlyList<ArcEntry> Entries)> archives)
    {
        var index = new Dictionary<string, IndexedEntry>(StringComparer.Ordinal);
        foreach (var (archive, entries) in archives.Where(a => !IsPlatformVariant(a.Archive)).OrderBy(a => a.Archive, StringComparer.Ordinal))
            foreach (var e in entries)
            {
                var path = EntryPath(e);
                index[path] = new IndexedEntry(path, archive, e);
            }
        return index;
    }
}
