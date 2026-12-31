using System.Buffers.Binary;

namespace UnrealEngine5;

/// <summary>Only Pak index locations. Package contents are opened by the resource loaders.</summary>
internal readonly record struct Package( int Header, int Export, int? Bulk );

internal sealed class PakDirectory
{
	public Dictionary<string, int> Files { get; } = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Package> packages;

	public PakDirectory( UnrealReader paths, int fileCount, int indexSize, string project )
	{
		// Index the parts of each package together, keyed by the registry's logical
		// path. The alternate lookup only allocates a string for the first part.
		packages = new( fileCount / 2, StringComparer.OrdinalIgnoreCase );
		var lookup = packages.GetAlternateLookup<ReadOnlySpan<char>>();
		var root = project + "/Content/";
		var buffer = new char[256];
		int folders = paths.Int32();
		for ( int i = 0; i < folders; i++ )
		{
			var folder = paths.String();
			int files = paths.Int32();
			if ( files == 0 ) continue;
			bool local = folder.StartsWith( root, StringComparison.OrdinalIgnoreCase );
			var prefix = local ? string.Concat( "/Game/", folder.AsSpan( root.Length ) ) : folder;
			if ( prefix.Length > buffer.Length ) buffer = new char[prefix.Length * 2];
			prefix.CopyTo( buffer );
			for ( int j = 0; j < files; j++ )
			{
				var path = paths.AppendString( ref buffer, prefix.Length );
				int location = paths.Int32();
				if ( (uint)location >= indexSize ) continue;

				var extension = Path.GetExtension( path );
				bool header = extension.Equals( ".uasset", StringComparison.OrdinalIgnoreCase );
				bool export = extension.Equals( ".uexp", StringComparison.OrdinalIgnoreCase );
				if ( !header && !export && !extension.Equals( ".ubulk", StringComparison.OrdinalIgnoreCase ) )
				{
					Files.Add( string.Concat( folder, path[prefix.Length..] ), location );
					continue;
				}

				var key = path[..^extension.Length];
				if ( !lookup.TryGetValue( key, out var package ) ) package = new( -1, -1, null );
				lookup[key] = header ? package with { Header = location }
					: export ? package with { Export = location }
					: package with { Bulk = location };
			}
		}
	}

	public bool TryFind( string path, out Package package ) =>
		packages.TryGetValue( path, out package ) && package.Header >= 0 && package.Export >= 0;
}

/// <summary>Cooked UE 5.1 object tables. Object indices start at 1 for exports and -1 for imports.</summary>
internal sealed class PackageData
{
	readonly byte[] header, exports;
	readonly int nameCount, namesOffset, importCount, importsOffset, exportsOffset;
	string[] names;

	public int HeaderSize => header.Length;
	public int ExportCount { get; }
	public int Root { get; }

	public PackageData( PakFile pak, Package package, string asset = null )
	{
		header = pak.Read( package.Header );
		var summary = new UnrealReader( header );
		if ( (uint)summary.Int32() != 0x9E2A83C1 || summary.Int32() != -8 )
			throw new NotSupportedException( "Expected a UE5 package." );
		summary.Take( 16 ); // File versions
		if ( summary.Int32() != 0 || summary.Int32() != header.Length )
			throw new NotSupportedException( "Expected an unversioned package." );
		summary.String();
		summary.Int32(); // Package flags
		nameCount = summary.Count();
		namesOffset = summary.Int32();
		summary.Take( 16 ); // Soft object paths and gatherable text
		ExportCount = summary.Count( 96 );
		exportsOffset = summary.Int32();
		importCount = summary.Count( 32 );
		importsOffset = summary.Int32();

		exports = pak.Read( package.Export );
		if ( BinaryPrimitives.ReadUInt32LittleEndian( exports.AsSpan( exports.Length - 4 ) ) != 0x9E2A83C1 )
			throw new InvalidDataException( "Invalid export footer." );

		for ( int i = 1; i <= ExportCount; i++ )
		{
			if ( Outer( i ) != 0 ) continue;
			if ( asset is not null && !string.Equals( ObjectName( i ), asset, StringComparison.OrdinalIgnoreCase ) ) continue;
			Root = i;
			return;
		}
		throw new InvalidDataException( "Missing root export." );
	}

	int Field( int index, int offset )
	{
		if ( index == 0 || index > ExportCount || index < -importCount ) throw new InvalidDataException( "Invalid object reference." );
		int start = index > 0 ? exportsOffset + (index - 1) * 96 : importsOffset + (-index - 1) * 32;
		return BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( checked(start + offset) ) );
	}

	public string ObjectName( int index ) => Name( Field( index, 16 ), Field( index, 20 ) );
	public int Outer( int index ) => Field( index, index > 0 ? 12 : 16 );
	public string Class( int index ) => Name( Field( Field( index, 0 ), 20 ) );

	public IEnumerable<string> TextureReferences()
	{
		for ( int i = -1; i >= -importCount; i-- )
			if ( Name( Field( i, 8 ) ) == "Texture2D" ) yield return Reference( i );
	}

	public string Reference( int index )
	{
		if ( index >= 0 ) return null;
		int outer = Outer( index );
		if ( outer != 0 ) index = outer;
		return Name( Field( index, 20 ), Field( index, 24 ) );
	}

	string Name( int index, int number = 0 )
	{
		if ( names is null )
		{
			var table = new UnrealReader( header, namesOffset );
			names = new string[nameCount];
			for ( int i = 0; i < nameCount; i++ )
			{
				names[i] = table.String();
				table.Take( 4 ); // Case-sensitive and insensitive hashes
			}
		}
		var name = names[index];
		return number == 0 ? name : $"{name}_{number - 1}";
	}

	public string Name( UnrealReader reader ) => Name( reader.Int32(), reader.Int32() );

	public UnrealReader Open( int index )
	{
		if ( index <= 0 || index > ExportCount ) throw new InvalidDataException( "Invalid export index." );
		var entry = new UnrealReader( header, checked(exportsOffset + (index - 1) * 96 + 28) );
		int size = checked((int)entry.Int64());
		int start = checked((int)(entry.Int64() - header.Length));
		if ( start < 0 || size <= 0 || start > exports.Length - 4 - size ) throw new InvalidDataException( "Invalid export range." );
		return new UnrealReader( exports, start, size );
	}
}
