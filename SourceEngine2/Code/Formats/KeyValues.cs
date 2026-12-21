using System.Collections.Generic;

namespace SourceEngine2.Formats;

static class KeyValues
{
	internal static object[] Items( this Dictionary<string, object> data, string key ) => data?.GetValueOrDefault( key ) as object[] ?? [];
}
