namespace TheSims4;

/// <summary>Sims FNV-1a 32-bit over UTF-16BE code units of the lowercased string ('.' -> '_').
/// Ported from reference Python helpers.py FNVGenerator (prime 0x01000193, offset 0x811C9DC5).</summary>
public static class Fnv
{
	public static uint Hash32( string text )
	{
		if ( string.IsNullOrEmpty( text ) ) return 0x811C9DC5u;
		uint h = 0x811C9DC5u;
		foreach ( char c in text.ToLowerInvariant().Replace( '.', '_' ) )
		{
			unchecked { h = ( h * 0x01000193u ) ^ c; }
		}
		return h;
	}
}
