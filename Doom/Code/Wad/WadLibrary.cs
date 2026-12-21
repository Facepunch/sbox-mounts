using System;
using System.Text.Json;

namespace Doom.Wad;

internal static class WadLibrary
{
	private sealed record GameConfig( string Iwad, string[] PwadFiles );

	private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

	private static GameConfig ReadConfig( WadFile wad )
	{
		if ( wad.FindLump( "GAMECONF" ) is not { } lump ) return null;
		using var doc = JsonDocument.Parse( lump.ReadAllBytes().AsMemory().TrimEnd( (byte)0 ) );
		if ( doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty( "data", out var data ) || data.ValueKind != JsonValueKind.Object )
			throw new InvalidDataException( "GAMECONF has no data object." );
		return data.Deserialize<GameConfig>( JsonOptions );
	}

	internal static Dictionary<string, WadFile[]> Open( BaseFileSystem files, List<string> errors )
	{
		var archives = new Dictionary<string, WadFile>( StringComparer.OrdinalIgnoreCase );
		var stacks = new Dictionary<string, WadFile[]>( StringComparer.OrdinalIgnoreCase );
		var failed = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var visiting = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		// The rerelease keeps the original WADs in base/ too, older installs only have those
		var folder = files.DirectoryExists( "rerelease" ) ? "rerelease" : "/";
		foreach ( var found in files.FindFile( folder, "*.wad", recursive: folder == "/" ).Order( StringComparer.OrdinalIgnoreCase ) )
		{
			var path = Path.GetFileName( found ).ToLowerInvariant();
			if ( archives.ContainsKey( path ) ) continue;
			try
			{
				archives.Add( path, new WadFile( path[..^4], files.OpenRead( folder == "/" ? found : $"{folder}/{found}" ) ) );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or ArgumentException )
			{
				errors.Add( $"{found}: {e.Message}" );
			}
		}

		foreach ( var path in archives.Keys )
		{
			try { Resolve( path ); }
			catch ( Exception e ) when ( e is IOException or InvalidDataException or JsonException or ArgumentException )
			{
				errors.Add( $"{path}: {e.Message}" );
			}
		}

		foreach ( var (path, wad) in archives )
			if ( !stacks.ContainsKey( path ) ) wad.Dispose();
		return stacks;

		WadFile[] Resolve( string path )
		{
			if ( stacks.TryGetValue( path, out var loaded ) ) return loaded;
			if ( failed.Contains( path ) ) throw new InvalidDataException( $"Cannot use invalid WAD {path}." );
			if ( !visiting.Add( path ) ) throw new InvalidDataException( $"Circular WAD dependency at {path}." );
			try
			{
				var wad = archives[path];
				var layers = new List<WadFile> { wad };
				if ( wad.Type == WadType.PWAD )
				{
					var config = ReadConfig( wad );
					foreach ( var dependency in (config?.PwadFiles ?? []).Reverse() )
						layers.AddRange( Resolve( Locate( path, dependency ) ).Where( w => w.Type == WadType.PWAD ) );

					var iwad = Locate( path, config?.Iwad ?? DefaultIwad( wad ) );
					if ( archives[iwad].Type != WadType.IWAD ) throw new InvalidDataException( $"{iwad} is not an IWAD." );
					layers.AddRange( Resolve( iwad ) );
				}

				var stack = layers.Distinct().ToArray();
				wad.Classify( stack.Skip( 1 ).FirstOrDefault( w => w.PatchNames.Count > 0 ) );
				return stacks[path] = stack;
			}
			catch
			{
				failed.Add( path );
				throw;
			}
			finally { visiting.Remove( path ); }
		}

		string Locate( string owner, string dependency )
		{
			if ( string.IsNullOrWhiteSpace( dependency ) ) throw new InvalidDataException( $"{owner} has an empty WAD dependency." );
			var path = Path.GetFileName( dependency.Replace( '\\', '/' ) );
			return archives.ContainsKey( path ) ? path : throw new InvalidDataException( $"{owner} requires missing {dependency}." );
		}
	}

	private static string DefaultIwad( WadFile wad ) =>
		wad.Lumps.Any( l => l.Name is ['E', >= '1' and <= '9', 'M', >= '1' and <= '9'] ) ? "doom.wad" : "doom2.wad";
}
