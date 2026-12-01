using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// One of a game's archives.
/// </summary>
/// <param name="Name">Its file name inside Data.</param>
/// <param name="Filter">Which normalized paths to take from it, or null to take them all.</param>
public sealed record ArchiveSource( string Name, Func<string, bool> Filter = null );

/// <summary>
/// Shared implementation for Creation Engine games, whose content lives in archives and plugins. What each of them has
/// its own version of is put together by its mount, out of the types that it gives here.
/// </summary>
public abstract class CreationMount : BaseGameMount, IGameFiles
{
	protected abstract long AppId { get; }

	/// <summary>In load order: later archives override earlier ones. Missing ones are skipped.</summary>
	protected abstract IReadOnlyList<ArchiveSource> Archives { get; }

	/// <summary>Plugins inside Data, in load order. Missing ones are skipped.</summary>
	protected abstract IReadOnlyList<string> Plugins { get; }

	/// <summary>The game's units, and those of its models.</summary>
	public virtual Units Units => Units.Yards;

	/// <summary>Whether a normalized path shouldn't be mounted.</summary>
	protected virtual bool IsExcluded( string path ) => false;

	/// <summary>Normalized path of the English text of a plugin.</summary>
	/// <param name="plugin">The plugin's name in lower case, without its extension.</param>
	protected virtual string StringsPath( string plugin ) => $"strings/{plugin}_en.strings";

	/// <summary>What reads the game's NIFs. It's made once the archives are open.</summary>
	protected abstract NifFormat CreateNifFormat();

	/// <summary>Open the game's plugins.</summary>
	protected abstract LoadOrder OpenPlugins( IEnumerable<(string Name, Stream Stream)> files );

	/// <summary>Describe the material for a surface that came from the game's <see cref="NifFormat"/>.</summary>
	private protected abstract MaterialDescription DescribeMaterial( SurfaceMaterial surface );

	/// <summary>How bodies use a kind of weapon, for bodies that aren't from this game, or null if that's not known. It's read on another thread.</summary>
	protected internal virtual BodySource ReadBody( string style ) => null;

	/// <summary>Add what only this game has.</summary>
	protected virtual void AddContent( MountContext context ) { }

	/// <summary>The name of the surface for a collision material.</summary>
	protected internal virtual string SurfaceFor( uint material ) => "default";

	public override long? SteamAppId => AppId;

	// Enough to hold a NIF's block type names, which come straight after its header.
	const int HeaderBytes = 8192;

	BaseFileSystem fileSystem;
	readonly List<Archive> archives = [];
	readonly Dictionary<string, ArchiveEntry> files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ModelLoader> models = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, TextureLoader> textures = new( StringComparer.OrdinalIgnoreCase );
	MaterialCache materials;
	LoadOrder loadOrder;
	NifFormat nifFormat;

	/// <summary>The game's plugins, or null if it's not mounted.</summary>
	internal LoadOrder LoadOrder => loadOrder;

	/// <summary>Normalized paths of everything that's in the archives.</summary>
	protected IEnumerable<string> FilePaths => files.Keys;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		fileSystem = context.GetFileSystem( AppId );
		IsInstalled = fileSystem is not null && Archives.Any( x => fileSystem.FileExists( $"Data/{x.Name}" ) );
	}

	protected override Task Mount( MountContext context )
	{
		if ( fileSystem is null )
			return Task.CompletedTask;

		foreach ( var source in Archives )
		{
			var path = $"Data/{source.Name}";
			if ( !fileSystem.FileExists( path ) )
				continue;

			var archive = Archive.Open( fileSystem.OpenRead( path ) );
			archives.Add( archive );

			foreach ( var entry in archive.Entries )
			{
				if ( source.Filter?.Invoke( entry.Path ) != false && !IsExcluded( entry.Path ) )
					files[entry.Path] = entry;
			}
		}

		nifFormat = CreateNifFormat();
		loadOrder = OpenPlugins( Plugins.Where( x => fileSystem.FileExists( $"Data/{x}" ) ).Select( x => (x, fileSystem.OpenRead( $"Data/{x}" )) ) );

		AddTextures( context );
		AddModels( context );
		AddContent( context );

		IsMounted = true;
		return Task.CompletedTask;
	}

	void AddTextures( MountContext context )
	{
		foreach ( var entry in files.Values.Where( x => x.Path.EndsWith( ".dds" ) ) )
		{
			var loader = new TextureLoader( entry );
			textures[entry.Path] = loader;
			context.Add( ResourceType.Texture, entry.Path, loader );
		}
	}

	protected void AddModel( MountContext context, string path, ModelLoader loader )
	{
		models[path] = loader;
		context.Add( ResourceType.Model, path, loader );
	}

	/// <summary>
	/// Read a model and its textures ahead of time, which can be done on any thread.
	/// </summary>
	/// <param name="path">The model's normalized path.</param>
	/// <param name="kept">What has to be kept for that to be of any use.</param>
	/// <param name="needsContents">Whether what the model is made out of is needed even if it's loaded.</param>
	internal void Prepare( string path, ICollection<object> kept, bool needsContents = false )
	{
		if ( !models.TryGetValue( path, out var loader ) )
			return;

		try
		{
			foreach ( var texture in loader.Prepare( kept, needsContents ).SelectMany( x => x.Textures ) )
				PrepareTexture( texture, kept );
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or EndOfStreamException )
		{
			// It's reported when it's loaded.
		}
	}

	/// <summary>
	/// Read a texture ahead of time, which can be done on any thread.
	/// </summary>
	/// <param name="path">How a NIF refers to it.</param>
	/// <param name="kept">What has to be kept for that to be of any use.</param>
	internal void PrepareTexture( string path, ICollection<object> kept )
	{
		if ( TexturePath( path ) is { } normalized )
			textures[normalized].Prepare( kept );
	}

	void AddModels( MountContext context )
	{
		var placedModels = loadOrder.Models.Values.Where( x => !x.IsMarker ).Select( x => x.Model ).ToHashSet();

		// Only meshes whose geometry never moves are supported so far, which only the NIF itself says,
		// and the ones that are placed in cells, which are left as they are before they move.
		var meshes = files.Values.Where( x => x.Path.EndsWith( ".nif" ) ).OrderBy( x => x.Offset ).ToArray();
		var contents = new NifContents[meshes.Length];
		Sandbox.Utility.Parallel.For( 0, meshes.Length, i => contents[i] = ReadContents( meshes[i] ) );

		for ( int i = 0; i < meshes.Length; i++ )
		{
			if ( !contents[i].HasGeometry || contents[i].Moves && !placedModels.Contains( meshes[i].Path ) )
				continue;

			// There's nothing to some, and only collision to others.
			bool isUnseen = contents[i].MayBeUnseen;
			if ( isUnseen && !contents[i].HasCollision )
				continue;

			var flags = ResourceFlags.NeverRagdoll;
			if ( !contents[i].HasCollision ) flags |= ResourceFlags.Effect;
			if ( isUnseen ) flags |= ResourceFlags.DeveloperOnly;
			AddModel( context, meshes[i].Path, new ModelLoader( meshes[i] ) { Flags = flags } );
		}
	}

	public bool HasFile( string path ) => files.ContainsKey( path );
	public byte[] ReadFile( string path ) => files[path].Read();
	protected ArchiveEntry EntryOf( string path ) => files[path];
	internal NifFile OpenNif( string path ) => OpenNif( files[path] );
	internal NifFile OpenNif( ArchiveEntry entry ) => new( entry.Read(), nifFormat );

	/// <summary>The text of a plugin, or null if it has none.</summary>
	protected StringTable OpenStrings( string plugin ) =>
		files.TryGetValue( StringsPath( plugin[..plugin.LastIndexOf( '.' )].ToLowerInvariant() ), out var entry ) ? new StringTable( entry.Read() ) : null;

	NifContents ReadContents( ArchiveEntry entry )
	{
		try
		{
			var contents = NifFile.ReadContents( entry.ReadStart( HeaderBytes ), nifFormat ) ?? NifFile.ReadContents( entry.Read(), nifFormat ) ?? default;
			return contents is { HasGeometry: true, MayBeUnseen: true } ? Verify( entry, contents ) : contents;
		}
		catch ( Exception ex )
		{
			// Whatever is wrong with one of them shouldn't keep the rest from being mounted.
			Log.Trace( $"Skipping {entry.Path}: {ex.Message}" );
			return default;
		}
	}

	/// <summary>
	/// Find out whether there's anything to see of a NIF, and what else there is to it.
	/// </summary>
	NifContents Verify( ArchiveEntry entry, NifContents contents )
	{
		var file = OpenNif( entry );
		var scene = new NifScene( file );
		return contents with
		{
			HasCollision = !scene.Collision.IsEmpty,
			MayBeUnseen = !scene.Shapes.Any( x => file.Format.ReadMaterial( file, x ) is { IsInvisible: false } )
		};
	}

	/// <summary>
	/// The mounted texture a NIF refers to, or null if the game doesn't have it.
	/// </summary>
	internal MaterialTexture LoadTexture( string path ) =>
		TexturePath( path ) is { } normalized && (textures[normalized].Loaded ?? Texture.Load( $"mount://{Ident}/{normalized}.vtex", false )) is { } texture ? new( normalized, () => texture ) : null;

	/// <summary>
	/// The material for a surface, which is shared by all that are the same. Whatever uses it has to
	/// <see cref="Dependencies.Keep"/> it.
	/// </summary>
	internal Material MaterialFor( SurfaceMaterial surface ) => MaterialFor( DescribeMaterial( surface ) );

	/// <summary>The material that's as described, which is shared and has to be kept as well.</summary>
	internal Material MaterialFor( MaterialDescription description ) => (materials ??= new MaterialCache( Ident )).Get( description );

	/// <summary>
	/// The normalized path of a texture that a NIF refers to, or null if the game doesn't have it.
	/// </summary>
	string TexturePath( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;

		path = path.Trim().Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
		// Some were left with the path they had on an artist's machine.
		int root = path.LastIndexOf( "data/textures/" );
		if ( root >= 0 ) path = path[(root + 5)..];
		if ( !path.StartsWith( "textures/" ) ) path = $"textures/{path}";
		return textures.ContainsKey( path ) ? path : null;
	}

	/// <summary>
	/// The mounted model for a normalized NIF path, or null if there isn't one.
	/// </summary>
	internal Model LoadModel( string path )
	{
		if ( !models.TryGetValue( path, out var loader ) )
			return null;

		var model = loader.Loaded ?? Model.Load( $"mount://{Ident}/{path}.vmdl" );
		return model.IsValid() && !model.IsError ? model : null;
	}

	/// <summary>What loads the model for a normalized NIF path, or null if there isn't one.</summary>
	internal ModelLoader FindModelLoader( string path ) => models.GetValueOrDefault( path );

	/// <summary>How many indices each of the meshes of a loaded model has.</summary>
	internal IReadOnlyList<int> IndexCounts( string path ) => models[path].IndexCounts;

	protected override void Shutdown()
	{
		BodyMoves.Forget( Ident );
		loadOrder?.Dispose();
		loadOrder = null;
		nifFormat = null;

		foreach ( var archive in archives )
			archive.Dispose();

		archives.Clear();
		files.Clear();
		models.Clear();
		textures.Clear();
		materials?.Clear();
	}
}
