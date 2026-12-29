// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats;

/// <summary>
/// Decodes each key once. Callers that ask for the same key at the same time wait for the one decode
/// in flight, and a failure is remembered (as null) and reported once instead of being retried per caller.
/// </summary>
public sealed class OnceCache<T> where T : class
{
    readonly Dictionary<string, Lazy<T?>> _entries = new(StringComparer.Ordinal);

    public T? Get(string key, Func<T?> make, Action<string, Exception>? onError = null)
    {
        Lazy<T?> entry;
        lock (_entries)
        {
            if (!_entries.TryGetValue(key, out entry!))
            {
                entry = new Lazy<T?>(() =>
                {
                    try { return make(); }
                    catch (Exception e) { onError?.Invoke(key, e); return null; }
                });   // the default mode runs the factory once (ExecutionAndPublication); s&box bans naming the enum
                _entries[key] = entry;
            }
        }
        return entry.Value;
    }

    /// <summary>Forgets one key, so its decoded value can be collected; the next Get decodes it again.</summary>
    public void Remove(string key)
    {
        lock (_entries) _entries.Remove(key);
    }

    public void Clear()
    {
        lock (_entries) _entries.Clear();
    }
}
