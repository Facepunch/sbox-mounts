namespace DungeonKeeper2;

/// <summary>
/// Mounts Dungeon Keeper 2: the models and animations of Meshes.WAD, the engine texture cache,
/// the sound banks and the levels.
/// </summary>
public sealed class GameMount : BaseGameMount
{
	public override string Ident => "dk2";
	public override string Title => "Dungeon Keeper 2";
	public override long? SteamAppId => AppId;

	const long AppId = 2616460;

	const string MeshArchive = "Data/Meshes.WAD";
	const string TextureDirectory = "DK2TextureCache/EngineTextures.dir";
	const string TextureData = "DK2TextureCache/EngineTextures.dat";
	const string EditorFolder = "Data/editor";
	const string MapFolder = "Data/editor/maps";
	const string SoundFolder = "Data/Sound/Sfx";
	const string MapFileSuffix = "Map.kld";
	const string ThingsFileSuffix = "Things.kld";

	/// <summary>
	/// World units to a map tile. Creatures are around three quarters of a tile tall, which this makes
	/// the height of a person.
	/// </summary>
	internal const float TileSize = 96f;

	/// <summary>The material flags that change how a surface is drawn.</summary>
	const KmfMaterialFlags DrawFlags = KmfMaterialFlags.DoubleSided | KmfMaterialFlags.Additive | KmfMaterialFlags.Translucent | KmfMaterialFlags.Bright;

	BaseFileSystem _fileSystem;
	WadFile _meshes;
	TextureCache _textures;
	Catalog _catalog;

	readonly Dictionary<(string Texture, KmfMaterialFlags Flags, float Opacity), Material> _materials = [];

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		_fileSystem = context.GetFileSystem( AppId );
		IsInstalled = _fileSystem is not null && _fileSystem.FileExists( MeshArchive );
	}

	protected override Task Mount( MountContext context )
	{
		_meshes = new WadFile( _fileSystem.OpenRead( MeshArchive ) );

		// The game builds this cache the first time it runs, the Steam release comes with it built
		if ( _fileSystem.FileExists( TextureDirectory ) && _fileSystem.FileExists( TextureData ) )
			_textures = new TextureCache( _fileSystem.ReadAllBytes( TextureDirectory ).ToArray(), _fileSystem.OpenRead( TextureData ) );
		else
			Log.Warning( "Dungeon Keeper 2 has no texture cache, its models will be untextured" );

		RegisterTextures( context );
		RegisterModels( context );
		RegisterSounds( context );
		RegisterMaps( context );

		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		lock ( _materials )
			_materials.Clear();

		_catalog = null;
		_meshes?.Dispose();
		_meshes = null;
		_textures?.Dispose();
		_textures = null;
	}

	void RegisterTextures( MountContext context )
	{
		if ( _textures is null )
			return;

		foreach ( var name in _textures.Names )
		{
			var path = ResourcePath( name );
			context.Add( ResourceType.Texture, $"textures/{path}", new TextureLoader( name ) );

			// Interface art is not something to put on a surface
			if ( !path.StartsWith( "gui/" ) )
				context.Add( ResourceType.Material, $"materials/{path}", new MaterialLoader( name ) );
		}
	}

	void RegisterModels( MountContext context )
	{
		foreach ( var entry in _meshes.Entries )
		{
			if ( !entry.Name.EndsWith( ".kmf", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var name = entry.Name[..^4];
			context.Add( ResourceType.Model, $"models/{ResourcePath( name )}", new ModelLoader( name ) );
		}
	}

	void RegisterSounds( MountContext context )
	{
		if ( !_fileSystem.DirectoryExists( SoundFolder ) )
			return;

		foreach ( var file in _fileSystem.FindFile( SoundFolder, "*.sdt", true ) )
		{
			var bankPath = $"{SoundFolder}/{file.Replace( '\\', '/' )}";
			List<SdtFile.Entry> entries;

			try
			{
				using var stream = _fileSystem.OpenRead( bankPath );
				entries = SdtFile.ReadEntries( stream );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Couldn't read sound bank {bankPath}" );
				continue;
			}

			var folder = ResourcePath( Path.ChangeExtension( file, null ) );
			var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

			foreach ( var entry in entries )
			{
				// Names are cut to fit their field and are not always unique within a bank
				var name = ResourcePath( SoundName( entry.Name ) );
				var unique = name;
				for ( int copy = 2; !used.Add( unique ); copy++ )
					unique = $"{name}_{copy}";

				context.Add( ResourceType.Sound, $"sounds/{folder}/{unique}", new SoundLoader( bankPath, entry ) );
			}
		}
	}

	void RegisterMaps( MountContext context )
	{
		if ( !_fileSystem.DirectoryExists( MapFolder ) )
			return;

		foreach ( var file in _fileSystem.FindFile( MapFolder, $"*{MapFileSuffix}" ) )
		{
			var name = file[..^MapFileSuffix.Length];
			if ( name.Length > 0 )
				context.Add( ResourceType.Scene, $"maps/{ResourcePath( name )}", new MapLoader( name ) );
		}
	}

	/// <summary>A sound's name without what is left of its file extension.</summary>
	static string SoundName( string name )
	{
		int dot = name.LastIndexOf( '.' );
		if ( dot <= 0 )
			return name;

		var extension = name[(dot + 1)..];
		bool isExtension = "mp2".StartsWith( extension, StringComparison.OrdinalIgnoreCase ) || "wav".StartsWith( extension, StringComparison.OrdinalIgnoreCase );
		return isExtension ? name[..dot] : name;
	}

	/// <summary>A name from the game's files as part of a resource path.</summary>
	internal static string ResourcePath( string name ) => name.Replace( '\\', '/' ).Replace( '#', '_' ).Trim().ToLowerInvariant();

	internal string ModelPath( string name ) => $"mount://{Ident}/models/{ResourcePath( name )}.vmdl";

	internal bool HasModel( string name ) => _meshes is not null && _meshes.Contains( $"{name}.kmf" );

	/// <summary>Read a model from the mesh archive, or return null when it has none of that name.</summary>
	internal KmfFile ReadModel( string name )
	{
		var data = _meshes?.ReadEntry( $"{name}.kmf" );
		return data is null ? null : KmfFile.Read( data );
	}

	internal TextureCache.Image? DecodeTexture( string name ) => _textures?.Decode( name );

	internal byte[] ReadFile( string path, int offset, int size )
	{
		using var stream = _fileSystem.OpenRead( path );
		var buffer = new byte[size];
		stream.Seek( offset, SeekOrigin.Begin );
		stream.ReadExactly( buffer );
		return buffer;
	}

	/// <summary>The rules shared by every level, read when the first level needs them.</summary>
	internal Catalog Catalog => _catalog ??= new Catalog( file => _fileSystem.ReadAllBytes( $"{EditorFolder}/{file}" ).ToArray() );

	internal LevelFile ReadLevel( string name )
	{
		var things = $"{MapFolder}/{name}{ThingsFileSuffix}";

		return new LevelFile(
			_fileSystem.ReadAllBytes( $"{MapFolder}/{name}{MapFileSuffix}" ).ToArray(),
			_fileSystem.FileExists( things ) ? _fileSystem.ReadAllBytes( things ).ToArray() : null );
	}

	/// <summary>The material that draws a model's surface with one of its textures.</summary>
	internal Material GetMaterial( KmfMaterial source, int variation = 0 )
	{
		var texture = source.Textures.Length > 0 ? source.Textures[Math.Abs( variation ) % source.Textures.Length] : null;
		return GetMaterial( texture, source.Flags );
	}

	/// <summary>Materials are shared by everything that draws a texture the same way.</summary>
	/// <param name="texture">Name of a texture in the cache.</param>
	/// <param name="flags">How the surface is drawn.</param>
	/// <param name="opacity">How much a translucent surface hides, on top of its texture's alpha.</param>
	internal Material GetMaterial( string texture, KmfMaterialFlags flags, float opacity = 1f )
	{
		texture = texture?.ToLowerInvariant() ?? "";
		flags &= DrawFlags;

		// Textures also say how they blend in their names
		if ( texture.StartsWith( "#add#" ) )
		{
			flags |= KmfMaterialFlags.Additive;
		}
		else if ( texture.StartsWith( "#trans" ) )
		{
			flags |= KmfMaterialFlags.Translucent;
			if ( int.TryParse( texture.AsSpan( 6, Math.Max( 0, texture.IndexOf( '#', 1 ) - 6 ) ), out var percent ) )
				opacity = Math.Clamp( percent / 100f, 0f, 1f );
		}

		lock ( _materials )
		{
			if ( _materials.TryGetValue( (texture, flags, opacity), out var material ) && material.IsValid() )
				return material;

			material = Material.Create( $"dk2/{ResourcePath( texture )}_{(int)flags}_{(int)(opacity * 100f)}", "shaders/dk2.shader" );
			if ( material is null )
				return null;

			material.Set( "Color", LoadTexture( texture ) );
			material.Set( "Opacity", opacity );
			material.SetFeature( "F_ADDITIVE", flags.HasFlag( KmfMaterialFlags.Additive ) ? 1 : 0 );
			material.SetFeature( "F_BLEND", flags.HasFlag( KmfMaterialFlags.Translucent ) ? 1 : 0 );
			material.SetFeature( "F_FULLBRIGHT", flags.HasFlag( KmfMaterialFlags.Bright ) ? 1 : 0 );
			material.SetFeature( "F_RENDER_BACKFACES", flags.HasFlag( KmfMaterialFlags.DoubleSided ) ? 1 : 0 );

			_materials[(texture, flags, opacity)] = material;
			return material;
		}
	}

	Texture LoadTexture( string name )
	{
		if ( _textures is null || !_textures.Contains( name ) )
			return Texture.White;

		return Texture.Load( $"mount://{Ident}/textures/{ResourcePath( name )}.vtex", false ) ?? Texture.White;
	}
}
