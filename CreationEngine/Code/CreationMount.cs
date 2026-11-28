using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Shared implementation for Creation Engine games, whose content lives in BSA archives.
/// </summary>
public abstract class CreationMount : BaseGameMount
{
	protected abstract long AppId { get; }

	/// <summary>Archives inside Data, in load order: later archives override earlier ones. Missing ones are skipped.</summary>
	protected abstract string[] Archives { get; }

	/// <summary>Whether a normalized path shouldn't be mounted.</summary>
	protected virtual bool IsExcluded( string path ) => false;

	public override long? SteamAppId => AppId;

	// Enough to hold a NIF's block type names, which come straight after its header.
	const int HeaderBytes = 8192;

	BaseFileSystem fileSystem;
	readonly List<BsaArchive> archives = [];
	readonly Dictionary<string, BsaEntry> files = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		fileSystem = context.GetFileSystem( AppId );
		IsInstalled = fileSystem is not null && Archives.Any( x => fileSystem.FileExists( $"Data/{x}" ) );
	}

	protected override Task Mount( MountContext context )
	{
		if ( fileSystem is null )
			return Task.CompletedTask;

		foreach ( var name in Archives )
		{
			var path = $"Data/{name}";
			if ( !fileSystem.FileExists( path ) )
				continue;

			var archive = new BsaArchive( fileSystem.OpenRead( path ) );
			archives.Add( archive );

			foreach ( var entry in archive.Entries )
			{
				if ( !IsExcluded( entry.Path ) )
					files[entry.Path] = entry;
			}
		}

		foreach ( var entry in files.Values.Where( x => x.Path.EndsWith( ".dds" ) ) )
			context.Add( ResourceType.Texture, entry.Path, new TextureLoader( entry ) );

		// Only meshes whose geometry never moves are supported so far. Nothing but the NIF itself says which those are.
		var meshes = files.Values.Where( x => x.Path.EndsWith( ".nif" ) ).OrderBy( x => x.Offset ).ToArray();
		var contents = new NifContents[meshes.Length];
		Sandbox.Utility.Parallel.For( 0, meshes.Length, i => contents[i] = ReadContents( meshes[i] ) );

		for ( int i = 0; i < meshes.Length; i++ )
		{
			if ( !contents[i].IsStaticMesh )
				continue;

			var flags = ResourceFlags.NeverRagdoll;
			if ( !contents[i].HasCollision ) flags |= ResourceFlags.Effect;
			context.Add( ResourceType.Model, meshes[i].Path, new ModelLoader( meshes[i] ) { Flags = flags } );
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	NifContents ReadContents( BsaEntry entry )
	{
		try
		{
			return NifFile.ReadContents( entry.ReadStart( HeaderBytes ) ) ?? NifFile.ReadContents( entry.Read() ) ?? default;
		}
		catch ( InvalidDataException ex )
		{
			Log.Trace( $"Skipping {entry.Path}: {ex.Message}" );
			return default;
		}
	}

	/// <summary>
	/// The mounted texture a NIF refers to, or null if the game doesn't have it.
	/// </summary>
	internal Texture LoadTexture( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;

		path = path.Trim().Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
		// Some were left with the path they had on an artist's machine.
		int root = path.LastIndexOf( "data/textures/" );
		if ( root >= 0 ) path = path[(root + 5)..];
		if ( !path.StartsWith( "textures/" ) ) path = $"textures/{path}";
		if ( !files.ContainsKey( path ) )
			return null;

		return Texture.Load( $"mount://{Ident}/{path}.vtex", false );
	}

	protected override void Shutdown()
	{
		foreach ( var archive in archives )
			archive.Dispose();

		archives.Clear();
		files.Clear();
	}
}
