namespace Unity;

/// <summary>The player's loose files and the files inside its bundles share one reference table.</summary>
internal sealed class UnityData( BaseFileSystem root ) : IDisposable
{
	readonly Dictionary<string, SerializedFile> files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Stream> streams = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (AssetBundle Bundle, AssetBundle.Entry Entry)> packed = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> sources = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<string>> bundleFiles = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Layers that collide with any of the named layers in the player's physics settings.</summary>
	public uint CollisionMask( params string[] layers )
	{
		var managers = File( "globalgamemanagers" );
		var tags = managers.All( ClassId.TagManager ).First().Open();
		tags.SkipStrings();
		var names = tags.Array( tags.String );
		var physics = managers.All( ClassId.PhysicsManager ).First().Open();
		physics.Skip( 60 ); // gravity, default material, solver and simulation settings
		var masks = physics.Array( physics.UInt32 );
		if ( names.Length != 32 || masks.Length != names.Length ) throw new InvalidDataException( "Invalid Unity collision matrix." );

		uint result = 0;
		for ( int i = 0; i < names.Length; i++ )
			if ( layers.Contains( names[i] ) ) result |= masks[i];
		return result;
	}

	public IEnumerable<string> AddBundle( BaseFileSystem storage, string path )
	{
		var bundle = new AssetBundle( () => storage.OpenRead( path ) );
		var serialized = new List<string>();
		foreach ( var entry in bundle.Files )
		{
			packed.TryAdd( entry.Name, (bundle, entry) );
			sources.TryAdd( entry.Name, path );
			if ( entry.Serialized ) serialized.Add( entry.Name );
		}
		bundleFiles[path] = serialized;
		return serialized;
	}

	/// <summary>The bundle file a serialized file came from, or null for the game's loose files.</summary>
	public string SourceOf( string file ) => sources.GetValueOrDefault( file );

	/// <summary>The serialized files a bundle that was added contains.</summary>
	public IReadOnlyList<string> FilesInBundle( string path ) => bundleFiles.GetValueOrDefault( path ) ?? (IReadOnlyList<string>)Array.Empty<string>();

	public SerializedFile File( string path )
	{
		if ( path.StartsWith( "archive:/", StringComparison.OrdinalIgnoreCase ) ) path = Path.GetFileName( path );
		if ( path.StartsWith( "Library/", StringComparison.OrdinalIgnoreCase ) ) path = $"Resources/{path[8..]}";
		lock ( files )
		{
			if ( files.TryGetValue( path, out var file ) ) return file;
			return files[path] = packed.ContainsKey( path ) || root.FileExists( path ) ? new( this, path ) : null;
		}
	}

	Stream Open( string path )
	{
		lock ( streams )
		{
			if ( !streams.TryGetValue( path, out var stream ) )
				streams.Add( path, stream = root.OpenRead( path ) );
			return stream;
		}
	}

	public long Length( string path ) => packed.TryGetValue( path, out var file ) ? file.Entry.Size : Open( path ).Length;

	public byte[] Read( string resource, long offset, int size ) => ReadFile( Path.GetFileName( resource ), offset, size );

	public byte[] ReadFile( string path, long offset, int size )
	{
		if ( offset < 0 || size < 0 || offset > Length( path ) - size )
			throw new InvalidDataException( $"Invalid range in {path}." );

		var data = new byte[size];
		if ( packed.TryGetValue( path, out var file ) )
			file.Bundle.Read( file.Entry.Offset + offset, data );
		else
		{
			var stream = Open( path );
			lock ( stream )
			{
				stream.Position = offset;
				stream.ReadExactly( data );
			}
		}
		return data;
	}

	public void Dispose()
	{
		foreach ( var stream in streams.Values ) stream.Dispose();
	}
}
