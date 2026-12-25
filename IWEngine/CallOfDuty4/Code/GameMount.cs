using ModernWarfare.Formats;

namespace ModernWarfare;

/// <summary>Mounts the models, sounds, guns and multiplayer maps of an installed Steam copy of Call of Duty 4: Modern Warfare (2007).</summary>
public sealed class GameMount : BaseGameMount
{
	internal const long AppId = 7940;
	const string ZoneRoot = "zone", ArchiveFolder = "main", Shared = "common_mp", Spoken = "localized_common_mp", Screens = "code_post_gfx_mp", MapStart = "mp_";
	/// <summary>Missions of the campaign, which have launchers that nobody gets in multiplayer.</summary>
	static string[] Guests => ["airlift", "bog_a", "hunted"];
	/// <summary>Unpacked zones to keep. They run to more than a hundred megabytes each.</summary>
	const int KeptZones = 2;
	/// <summary>How many to unpack at once while looking through all of them.</summary>
	const int Together = 4;

	public const string Id = "cod4";
	public override string Ident => Id;
	public override string Title => "Call of Duty 4: Modern Warfare";
	public override long? SteamAppId => AppId;

	BaseFileSystem _files;
	/// <summary>The folder of the installed language, which holds everything.</summary>
	string _zoneFolder;
	readonly Dictionary<string, GameArchive> _archives = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneMaterial> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneImage> _images = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _modelPaths = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneEffect> _effects = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, GunKind> _guns = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The colours of every map, by the files' names.</summary>
	readonly Dictionary<string, string> _visions = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Zone> _zones = [];
	readonly object _zoneLock = new();

	internal MaterialCache Materials { get; private set; }
	internal SoundLibrary Sounds { get; private set; }
	internal EffectPictures Pictures { get; private set; }
	internal IEnumerable<GunKind> Guns => _guns.Values;
	/// <summary>What happens where something hits, see <see cref="Ground"/>.</summary>
	internal string[][] Impacts { get; private set; } = [];

	internal GunKind GetGun( string name ) => name is null ? null : _guns.GetValueOrDefault( name );
	internal ZoneEffect FindEffect( string name ) => name is null ? null : _effects.GetValueOrDefault( name );
	internal string VisionOf( string name ) => _visions.GetValueOrDefault( $"vision/{name}.vision" );
	internal void LogWarning( string message ) => Log.Warning( message );
	internal void LogInfo( string message ) => Log.Info( message );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		_files = context.GetFileSystem( AppId );
		if ( _files is null || !_files.DirectoryExists( ZoneRoot ) ) return;
		_zoneFolder = _files.FindDirectory( ZoneRoot ).Select( x => $"{ZoneRoot}/{Path.GetFileName( x )}" ).FirstOrDefault( x => _files.FileExists( $"{x}/{Shared}.ff" ) );
		IsInstalled = _zoneFolder is not null;
	}

	// s&box already calls this on a worker thread
	protected override Task Mount( MountContext context )
	{
		Materials = new MaterialCache( this );
		Sounds = new SoundLibrary( this );
		Pictures = new EffectPictures( this );
		OpenArchives();
		foreach ( var (path, model) in Index() ) context.Add( ResourceType.Model, path, model );
		Sounds.Register( context );
		Ground.Register( context );
		foreach ( var gun in _guns.Values ) gun.Register( context );
		foreach ( var map in MapKind.All.Where( x => HasZone( x.Zone ) ) ) context.Add( ResourceType.Scene, map.Path, new GameMap( map ) );
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		lock ( _zoneLock ) _zones.Clear();
		_archives.Clear();
		_materials.Clear();
		_images.Clear();
		_modelPaths.Clear();
		_effects.Clear();
		_guns.Clear();
		_visions.Clear();
		Impacts = [];
		Materials = null;
		Sounds = null;
		Pictures = null;
	}

	/// <summary>Later archives replace files of earlier ones.</summary>
	void OpenArchives()
	{
		foreach ( var file in _files.FindFile( ArchiveFolder, "*.iwd" ).Select( Path.GetFileName ).Order( StringComparer.OrdinalIgnoreCase ) )
			try
			{
				var archive = new GameArchive( () => _files.OpenRead( $"{ArchiveFolder}/{file}" ) );
				foreach ( var path in archive.Files ) _archives[path] = archive;
			}
			catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {file}: {e.Message}" ); }
	}

	/// <summary>Walk every zone once to find out what the installation has.</summary>
	Dictionary<string, ModelLoader> Index()
	{
		var found = new Dictionary<string, ModelLoader>( StringComparer.OrdinalIgnoreCase );
		var parts = new GunParts();
		// The shared zones first, so what's in them is listed once under the shared folder
		string[] names = [Shared, Spoken, Screens, .. MapKind.All.Select( x => x.Zone ), .. Guests];
		foreach ( var batch in names.Where( HasZone ).Chunk( Together ) )
		{
			var zones = new Zone[batch.Length];
			Sandbox.Utility.Parallel.For( 0, batch.Length, i =>
			{
				try { zones[i] = ReadZone( batch[i] ); }
				catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {batch[i]}: {e.Message}" ); }
			} );
			for ( int i = 0; i < batch.Length; i++ ) if ( zones[i] is { } zone ) Collect( batch[i], zone, found, parts );
		}
		foreach ( var gun in GunKind.All( this, parts ) ) _guns.TryAdd( gun.Id, gun );
		return found;
	}

	void Collect( string file, Zone zone, Dictionary<string, ModelLoader> found, GunParts parts )
	{
		var assets = zone.Assets;
		bool guest = Guests.Contains( file );
		foreach ( var (name, material) in assets.Materials ) _materials.TryAdd( name, material );
		foreach ( var (name, image) in assets.Images )
		{
			if ( image.Embedded is not null ) image.EmbeddedZone = file;
			image.Embedded = null;
			_images.TryAdd( name, image );
		}
		foreach ( var (name, effect) in assets.Effects ) _effects.TryAdd( name, effect );
		foreach ( var name in assets.Files.Where( x => x.StartsWith( "vision/", StringComparison.OrdinalIgnoreCase ) ) ) _visions.TryAdd( name, assets.ReadFile( name ) );
		if ( file == Shared ) Impacts = assets.Impacts;
		parts.Add( file, zone, guest );
		// A mission has the voices of everyone in it, but only its launchers matter
		Sounds.Add( file, assets, guest || file == Spoken, guest ? parts.SoundsOf( file ) : null );
		foreach ( var (name, model) in assets.Models )
		{
			if ( guest && !parts.IsUsed( name ) || _modelPaths.ContainsKey( name ) || !model.Surfaces.Any( x => x.TriangleCount > 0 ) ) continue;
			var path = $"models/{MapKind.All.FirstOrDefault( x => x.Zone == file )?.Id ?? "common"}/{name}".ToLowerInvariant();
			found[path] = new ModelLoader( file, name );
			_modelPaths[name] = $"mount://{Id}/{path}.vmdl";
		}
	}

	/// <summary>Where a model is mounted, by the game's name for it, or null.</summary>
	internal string FindModel( string name ) => name is null ? null : _modelPaths.GetValueOrDefault( name );

	/// <summary>What a model of a map is made of, which can be in the shared zone.</summary>
	internal ModelPiece[] ReadShape( Zone zone, string name )
	{
		if ( zone.Assets.Models.TryGetValue( name, out var own ) ) return ModelPiece.Read( zone, own );
		return FindModel( name ) is { } path && GetByPath( path ) is ModelLoader loader ? loader.Read()?.Pieces : null;
	}

	/// <summary>A material by the game's name for it, or null.</summary>
	internal ZoneMaterial FindMaterial( string name ) => _materials.GetValueOrDefault( name );

	internal bool HasZone( string name ) => _files?.FileExists( $"{_zoneFolder}/{name}.ff" ) == true;

	Zone ReadZone( string name )
	{
		var path = $"{_zoneFolder}/{name}.ff";
		return Zone.Load( path, _files.ReadAllBytes( path ).ToArray() );
	}

	/// <summary>An unpacked zone, from memory when it was used recently.</summary>
	internal Zone GetZone( string name )
	{
		lock ( _zoneLock )
		{
			var zone = _zones.Find( x => x.Name == name );
			if ( zone is not null ) _zones.Remove( zone );
			else zone = ReadZone( name );
			_zones.Insert( 0, zone );
			if ( _zones.Count > KeptZones ) _zones.RemoveAt( _zones.Count - 1 );
			return zone;
		}
	}

	/// <summary>Follow a reference to a material that lives in another zone.</summary>
	internal ZoneMaterial Resolve( ZoneMaterial material ) =>
		material?.Name is [',', ..] name ? _materials.GetValueOrDefault( name[1..] ) : material;

	/// <summary>A file of the archives, or null.</summary>
	internal byte[] ReadFile( string path ) => _archives.TryGetValue( path, out var archive ) ? archive.Read( path ) : null;
	internal bool HasFile( string path ) => _archives.ContainsKey( path );

	/// <summary>The six sides of a sky, or null.</summary>
	internal Pixels[] ReadSky( ZoneImage image )
	{
		if ( image is null ) return null;
		try
		{
			return ReadFile( $"images/{image.Name.TrimStart( ',' )}.iwi" ) is { } file ? Iwi.ReadCube( file ) : null;
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read sky {image.Name}: {e.Message}" ); }
		return null;
	}

	/// <summary>Read an image, or null when the installation doesn't have it.</summary>
	internal Pixels? ReadImage( ZoneImage image )
	{
		if ( image is null ) return null;
		if ( image.Name is [',', ..] name )
		{
			// Not every zone is read, but the pictures of the others are in the archives as well
			if ( !_images.TryGetValue( name[1..], out image ) ) return ReadFile( $"images/{name[1..]}.iwi" ) is { } other ? Iwi.Read( other ) : null;
		}
		if ( image.Embedded is null && image.EmbeddedZone is { } zone && GetZone( zone ).Assets.Images.GetValueOrDefault( image.Name ) is { } full ) image = full;
		if ( image.Embedded is not null ) return Iwi.FromZone( image );
		return ReadFile( $"images/{image.Name}.iwi" ) is { } file ? Iwi.Read( file ) : null;
	}
}
