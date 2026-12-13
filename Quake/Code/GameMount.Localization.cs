using System;
using System.Collections.Concurrent;

namespace Quake;

partial class GameMount
{
	private readonly ConcurrentDictionary<GameFiles.Entry, Dictionary<string, string>> textTables = new();

	internal string CampaignText( string game, string key )
	{
		const string english = "localization/loc_english.txt";
		if ( content.Resolve( game, "localization/loc_english_mod.txt", out var mod ) is not null && Table( mod ).TryGetValue( key, out var text ) )
			return text;
		if ( content.Resolve( game, english, out var entry ) is null && content.Resolve( "rerelease/id1", english, out entry ) is null )
			return null;
		return Table( entry ).GetValueOrDefault( key );
	}

	private Dictionary<string, string> Table( GameFiles.Entry entry ) =>
		textTables.GetOrAdd( entry, static (file, fs) =>
		{
			using var reader = new StreamReader( file.OpenRead( fs ) );
			var table = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			while ( reader.ReadLine() is { } line )
			{
				int split = line.IndexOf( '=' );
				if ( split < 1 ) continue;
				var name = line[..split].Trim();
				if ( name.StartsWith( "//", StringComparison.Ordinal ) ) continue;
				var value = line[(split + 1)..].Trim();
				int end = value.LastIndexOf( '"' );
				if ( end > 0 && value[0] == '"' ) table[name] = value[1..end].Replace( "\\n", "\n" );
			}
			return table;
		}, _fileSystem );
}
