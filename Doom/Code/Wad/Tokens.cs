using System;

namespace Doom.Wad;

internal ref struct Tokens( string text )
{
	private int index;

	private void Skip()
	{
		while ( index < text.Length )
		{
			if ( char.IsWhiteSpace( text[index] ) ) { index++; continue; }
			if ( text.AsSpan( index ).StartsWith( "//" ) )
			{
				while ( index < text.Length && text[index] is not ('\r' or '\n') ) index++;
				continue;
			}
			if ( text.AsSpan( index ).StartsWith( "/*" ) )
			{
				int end = text.IndexOf( "*/", index + 2, StringComparison.Ordinal );
				index = end < 0 ? text.Length : end + 2;
				continue;
			}
			break;
		}
	}

	public bool TryComma()
	{
		Skip();
		if ( index >= text.Length || text[index] != ',' ) return false;
		index++;
		return true;
	}

	public string Next()
	{
		Skip();
		if ( index >= text.Length ) return null;
		int start = index;
		char first = text[index++];
		if ( first == '"' )
		{
			while ( index < text.Length && text[index] != '"' )
			{
				if ( text[index] == '\\' && index + 1 < text.Length ) index++;
				index++;
			}
			var value = text[(start + 1)..index];
			if ( index < text.Length ) index++;
			return value.Replace( "\\\"", "\"" );
		}
		if ( first is '{' or '}' or '=' or ',' or ';' ) return first.ToString();
		while ( index < text.Length && !char.IsWhiteSpace( text[index] ) && text[index] is not ('{' or '}' or '=' or ',' or ';' or '"' or '/') ) index++;
		return text[start..index];
	}
}
