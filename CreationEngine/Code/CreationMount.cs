using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Shared implementation for Creation Engine games, whose content lives in BSA archives and plugins.
/// </summary>
public abstract class CreationMount : BaseGameMount
{
	protected abstract long AppId { get; }

	/// <summary>Archives inside Data, in load order: later archives override earlier ones. Missing ones are skipped.</summary>
	protected abstract string[] Archives { get; }

	/// <summary>Plugins inside Data, in load order. Missing ones are skipped.</summary>
	protected abstract string[] Plugins { get; }

	/// <summary>Whether a normalized path shouldn't be mounted.</summary>
	protected virtual bool IsExcluded( string path ) => false;

	/// <summary>Whether an interior cell shouldn't be mounted.</summary>
	protected virtual bool IsExcludedCell( string editorId ) => false;

	public override long? SteamAppId => AppId;

	// Enough to hold a NIF's block type names, which come straight after its header.
	const int HeaderBytes = 8192;

	BaseFileSystem fileSystem;
	readonly List<BsaArchive> archives = [];
	readonly Dictionary<string, BsaEntry> files = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> models = new( StringComparer.OrdinalIgnoreCase );
	LoadOrder plugins;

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

		plugins = new LoadOrder( Plugins.Where( x => fileSystem.FileExists( $"Data/{x}" ) ).Select( x => (x, fileSystem.OpenRead( $"Data/{x}" )) ) );
		var staticModels = plugins.Statics.Values.Where( x => !x.IsMarker ).Select( x => x.Model ).ToHashSet();

		// Only meshes whose geometry never moves are supported so far, which only the NIF itself says,
		// and the ones that the game's statics use, which are left as they are before they move.
		var meshes = files.Values.Where( x => x.Path.EndsWith( ".nif" ) ).OrderBy( x => x.Offset ).ToArray();
		var contents = new NifContents[meshes.Length];
		Sandbox.Utility.Parallel.For( 0, meshes.Length, i => contents[i] = ReadContents( meshes[i] ) );

		for ( int i = 0; i < meshes.Length; i++ )
		{
			if ( !contents[i].HasGeometry || contents[i].Moves && !staticModels.Contains( meshes[i].Path ) )
				continue;

			var flags = ResourceFlags.NeverRagdoll;
			if ( !contents[i].HasCollision ) flags |= ResourceFlags.Effect;
			context.Add( ResourceType.Model, meshes[i].Path, new ModelLoader( meshes[i] ) { Flags = flags } );
			models.Add( meshes[i].Path );
		}

		foreach ( var cell in plugins.Cells.Where( x => !IsExcludedCell( x.EditorId ) ) )
			context.Add( ResourceType.Scene, $"cells/{cell.EditorId}", new CellLoader( plugins, cell ) );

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

	/// <summary>
	/// The mounted model for a normalized NIF path, or null if there isn't one.
	/// </summary>
	internal Model LoadModel( string path )
	{
		if ( !models.Contains( path ) )
			return null;

		var model = Model.Load( $"mount://{Ident}/{path}.vmdl" );
		return model.IsValid() && !model.IsError ? model : null;
	}

	protected override void Shutdown()
	{
		plugins?.Dispose();
		plugins = null;

		foreach ( var archive in archives )
			archive.Dispose();

		archives.Clear();
		files.Clear();
		models.Clear();
	}
}
