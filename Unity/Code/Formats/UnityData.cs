namespace Unity;

/// <summary>The serialized files and raw data files in a game's "_Data" folder.</summary>
internal sealed class UnityData( Func<string, Stream> open, Func<string, bool> exists ) : IDisposable
{
	readonly Dictionary<string, SerializedFile> files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Stream> resources = new( StringComparer.OrdinalIgnoreCase );

	public bool Exists( string name ) => exists( name );

	/// <summary>A serialized file by name, or null if the game doesn't ship it.</summary>
	public SerializedFile File( string name )
	{
		// The editor's library folder ships as Resources.
		const string library = "Library/";
		if ( name.StartsWith( library, StringComparison.OrdinalIgnoreCase ) ) name = $"Resources/{name[library.Length..]}";
		lock ( files )
		{
			if ( files.TryGetValue( name, out var file ) ) return file;
			return files[name] = exists( name ) ? new( this, name, open( name ) ) : null;
		}
	}

	/// <summary>Reads a block that an object keeps in a separate file, such as texture pixels in .resS.</summary>
	public byte[] Read( string path, long offset, int size )
	{
		path = path[(path.LastIndexOf( '/' ) + 1)..];
		Stream stream;
		lock ( resources )
		{
			if ( !resources.TryGetValue( path, out stream ) )
				resources[path] = stream = open( path );
		}

		lock ( stream )
		{
			if ( offset < 0 || size < 0 || offset + size > stream.Length )
				throw new InvalidDataException( $"{path} is too short." );
			var bytes = new byte[size];
			stream.Position = offset;
			stream.ReadExactly( bytes );
			return bytes;
		}
	}

	public void Dispose()
	{
		foreach ( var file in files.Values ) file?.Dispose();
		foreach ( var stream in resources.Values ) stream.Dispose();
		files.Clear();
		resources.Clear();
	}
}
