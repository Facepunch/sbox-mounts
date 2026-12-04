namespace Diesel;

/// <summary>Windows PAYDAY: The Heist BLB and split bundle headers. Resources stay in the installed game.</summary>
sealed class BundleDatabase
{
	public record Entry( ulong Type, ulong Path, string Bundle, long Offset, int Length, uint Language = 0 );
	public Dictionary<(ulong Type, ulong Path), Entry> Entries { get; } = [];
	readonly Func<string, Stream> open;
	UnitResources units;
	/// <summary>Shared parsed unit/object/sequence/model resources from this database.</summary>
	public UnitResources Units => units ??= new UnitResources( this );
	Dictionary<ulong, string> names;
	/// <summary>Every name in the installed <c>idstring_lookup</c>, by IdString hash (first spelling wins).</summary>
	public Dictionary<ulong, string> Names => names ??= ReadNames();

	Dictionary<ulong, string> ReadNames()
	{
		var result = new Dictionary<ulong, string>();
		if ( Find( "idstring_lookup", "idstring_lookup" ) is not { } lookup ) return result;
		foreach ( var name in System.Text.Encoding.Latin1.GetString( lookup ).Split( '\0' ) )
			result.TryAdd( IdString.Hash( name ), name );
		return result;
	}

	public BundleDatabase( Func<string, Stream> open, IEnumerable<string> headers, string language = "english" )
	{
		this.open = open;
		var db = new BinaryData( ReadFile( "assets/all.blb" ) );
		uint selectedLanguage = 0;
		int languageCount = db.Int( 4 ), languageTable = db.Int( 12 );
		db.Check( languageTable, (long)languageCount * 16 );
		for ( int i = 0; i < languageCount; i++ )
			if ( db.ULong( languageTable + i * 16 ) == IdString.Hash( language ) )
				selectedLanguage = db.UInt( languageTable + i * 16 + 8 );
		int count = db.Int( 28 ), start = db.Int( 36 );
		db.Check( start, (long)count * 32 );
		var ids = new Dictionary<uint, (ulong Type, ulong Path, uint Language)>();
		for ( int i = 0; i < count; i++ )
		{
			int p = start + i * 32;
			uint locale = db.UInt( p + 16 );
			if ( locale == 0 || locale == selectedLanguage )
				ids[db.UInt( p + 24 )] = (db.ULong( p ), db.ULong( p + 8 ), locale);
		}

		// all_N bundles have explicit sizes; prefer these canonical copies over package duplicates.
		foreach ( var path in headers.OrderBy( x => Path.GetFileName( x ).StartsWith( "all_" ) ? 0 : 1 ).ThenBy( x => x, StringComparer.Ordinal ) )
		{
			var h = new BinaryData( ReadFile( path ) );
			bool sized = h.UInt( 4 ) != h.UInt( 8 );
			int n = h.Int( sized ? 8 : 4 );
			int offset = h.Int( sized ? 16 : 12 );
			int stride = sized ? 12 : 8;
			h.Check( (long)offset + 4, (long)n * stride );
			string bundle = path.Replace( "_h.bundle", ".bundle" );
			using var stream = open( bundle );
			for ( int i = 0; i < n; i++ )
			{
				int p = offset + 4 + i * stride;
				long address = h.UInt( p + 4 );
				long size = sized ? h.UInt( p + 8 ) : (i + 1 < n ? h.UInt( p + stride + 4 ) : stream.Length) - address;
				if ( address > stream.Length || size < 0 || size > stream.Length - address || size > int.MaxValue )
					throw new InvalidDataException( $"Invalid resource extent in {path}." );
				if ( size > 0 && ids.TryGetValue( h.UInt( p ), out var resource ) )
				{
					var key = (resource.Type, resource.Path);
					// Prefer the selected language over a neutral copy, retaining canonical
					// bundle priority within each language.
					if ( !Entries.TryGetValue( key, out var existing ) || existing.Language == 0 && resource.Language != 0 )
						Entries[key] = new Entry( resource.Type, resource.Path, bundle, address, (int)size, resource.Language );
				}
			}
		}
	}

	byte[] ReadFile( string path )
	{
		using var stream = open( path );
		var bytes = new byte[checked((int)stream.Length)];
		stream.ReadExactly( bytes );
		return bytes;
	}

	public byte[] Read( Entry entry )
	{
		using var stream = open( entry.Bundle );
		stream.Position = entry.Offset;
		var bytes = new byte[entry.Length];
		stream.ReadExactly( bytes );
		return bytes;
	}

	public void ClearCache() => units?.Clear();

	public byte[] Find( string type, string path ) => Find( IdString.Hash( type ), IdString.Hash( path ) );
	public byte[] Find( ulong type, ulong path ) => Entries.TryGetValue( (type, path), out var entry ) ? Read( entry ) : null;
}
