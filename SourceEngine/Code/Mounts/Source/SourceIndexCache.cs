using System;
using System.Security.Cryptography;
using System.Text.Json;

namespace Source1;

/// <summary>Only discovery metadata is persisted. File precedence and loaders are rebuilt from the current installation.</summary>
internal sealed class SourceIndexCache
{
	private readonly string cacheKey;
	private readonly Dictionary<string, string[]> previous;
	private readonly Dictionary<string, string[]> current = new();
	private bool changed;

	public SourceIndexCache( string ident )
	{
		cacheKey = $"source1:{ident}:index:v1";
		try
		{
			if ( FileSystem.Cache.TryGet( cacheKey, out var bytes ) )
				previous = JsonSerializer.Deserialize<Dictionary<string, string[]>>( bytes );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or JsonException )
		{
			Log.Trace( $"Could not read {cacheKey}: {e.Message}" );
		}
		previous ??= [];
	}

	public static string Hash( byte[] data ) => Convert.ToHexString( SHA256.HashData( data ) );

	public string[] GetOrAdd( string key, Func<string[]> read )
	{
		if ( current.TryGetValue( key, out var names ) )
			return names;

		if ( !previous.TryGetValue( key, out names ) || names is null || names.Contains( null ) )
		{
			names = read();
			changed = true;
		}
		return current[key] = names;
	}

	public void Save()
	{
		if ( !changed && current.Count == previous.Count ) return;

		try
		{
			FileSystem.Cache.Set( cacheKey, JsonSerializer.SerializeToUtf8Bytes( current ) );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"Could not save {cacheKey}: {e.Message}" );
		}
	}
}
