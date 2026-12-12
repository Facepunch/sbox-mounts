using System;
using System.Text;

namespace SithEngine.Sith;

/// <summary>Parses LucasArts .UNI string tables (e.g. misc/cogstrings.uni) for localized map titles.</summary>
public sealed class UniStrings
{
	private readonly Dictionary<string, string> _entries = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyDictionary<string, string> Entries => _entries;

	public void ParseAndMerge( byte[] data )
	{
		if ( data is null || data.Length == 0 )
			return;

		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );
		while ( reader.ReadLine() is { } raw )
		{
			var line = StripCommentOutsideQuotes( raw ).Trim();
			if ( line.Length == 0 || line.StartsWith( "MSGS", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( !TryReadQuoted( line, 0, out var key, out int afterKey ) )
				continue;

			int firstQuote = line.IndexOf( '"', afterKey );
			if ( firstQuote < 0 || !TryReadQuoted( line, firstQuote, out var value, out _ ) )
				continue;

			if ( !string.IsNullOrWhiteSpace( key ) && !string.IsNullOrWhiteSpace( value ) )
				_entries[key.Trim()] = value.Trim();
		}
	}

	public string Get( string key )
	{
		if ( string.IsNullOrWhiteSpace( key ) )
			return null;

		return _entries.GetValueOrDefault( key.Trim() );
	}

	private static string StripCommentOutsideQuotes( string line )
	{
		bool inQuotes = false;
		for ( int i = 0; i < line.Length; i++ )
		{
			char c = line[i];
			if ( c == '"' )
				inQuotes = !inQuotes;
			else if ( c == '#' && !inQuotes )
				return line[..i];
		}
		return line;
	}

	private static bool TryReadQuoted( string line, int startIndex, out string value, out int nextIndex )
	{
		int open = line.IndexOf( '"', startIndex );
		if ( open < 0 )
		{
			value = null;
			nextIndex = line.Length;
			return false;
		}

		int close = line.IndexOf( '"', open + 1 );
		if ( close < 0 )
		{
			value = null;
			nextIndex = line.Length;
			return false;
		}

		value = line[(open + 1)..close];
		nextIndex = close + 1;
		return true;
	}
}
