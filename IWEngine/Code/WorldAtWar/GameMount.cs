using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>Mounts the models, animations, sounds, zombies, guns and maps of the Zombies mode of an installed Steam copy of Call of Duty: World at War.</summary>
public sealed class GameMount : IWMount
{
	internal const long AppId = 10090;
	const string ZoneRoot = "zone", ArchiveFolder = "main", Shared = "common", Extra = "patch", Screens = "code_post_gfx", MapStart = "nazi_zombie_", Spoken = "localized_";
	/// <summary>Unpacked zones to keep. They run to more than a hundred megabytes each.</summary>
	const int KeptZones = 2;

	public const string Id = "wawzm";
	public override string Ident => Id;
	public override string Title => "Call of Duty: World at War - Zombies";
	public override long? SteamAppId => AppId;

	/// <summary>The folder of the installed language, which holds everything.</summary>
	string _zoneFolder;
	readonly Dictionary<string, ZoneMaterial> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneImage> _images = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _modelPaths = new( StringComparer.OrdinalIgnoreCase ), _modelZones = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneEffect> _effects = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, GunKind> _guns = new( StringComparer.OrdinalIgnoreCase ), _gear = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Zone> _zones = [];
	readonly object _zoneLock = new();
	AnimationRig[] _rigs = [];

	internal MaterialCache Materials { get; private set; }
	internal SoundLibrary Sounds => Speaker as SoundLibrary;
	internal IEnumerable<GunKind> Guns => _guns.Values;
	/// <summary>Knives, grenades and mines.</summary>
	internal IEnumerable<GunKind> Gear => _gear.Values;
	internal MonkeyRig Monkey { get; private set; }
	/// <summary>The characters that this installation has, and their animations.</summary>
	internal HashSet<Survivor> Survivors { get; private set; } = [];
	internal GunKind GetGun( string name ) => name is null ? null : _guns.GetValueOrDefault( name ) ?? _gear.GetValueOrDefault( name );
	internal ZoneEffect FindEffect( string name ) => name is null ? null : _effects.GetValueOrDefault( name );

	/// <summary>Mount the game and read its files, or null without the game. s&amp;box calls it mounted before it has read anything.</summary>
	internal static Task<GameMount> ReadyAsync() => ReadyAsync<GameMount>( Id );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		Files = context.GetFileSystem( AppId );
		if ( Files is null || !Files.DirectoryExists( ZoneRoot ) ) return;
		_zoneFolder = Files.FindDirectory( ZoneRoot ).Select( x => $"{ZoneRoot}/{Path.GetFileName( x )}" ).FirstOrDefault( x => Files.FileExists( $"{x}/{Shared}.ff" ) );
		IsInstalled = _zoneFolder is not null;
	}

	// s&box already calls this on a worker thread
	protected override Task Mount( MountContext context )
	{
		Materials = new MaterialCache( this );
		Speaker = new SoundLibrary( this );
		Pictures = new PictureReader( this );
		OpenArchives( ArchiveFolder );
		var models = Index();
		foreach ( var (path, model) in models ) context.Add( ResourceType.Model, path, model );
		foreach ( var rig in _rigs ) rig.Register( context );
		Sounds.Register( context );
		foreach ( var gun in _guns.Values.Concat( _gear.Values ) ) gun.Register( context );
		Monkey?.Register( context, this );
		Survivors = SurvivorKind.Register( context, this, x => _modelZones.GetValueOrDefault( x ) );
		if ( _rigs.FirstOrDefault( x => x.Name == AnimationRig.People ) is { } people ) Moves = SoldierClips.Register( context, this, SurvivorNames.All, people );
		foreach ( var kind in ZombieKind.All )
			if ( _rigs.FirstOrDefault( x => x.Name == kind.Rig ) is not { } rig || !ZombiePrefab.Register( context, this, kind, rig, models.Keys.ToArray() ) ) Log.Warning( $"{kind.Title} isn't in this installation" );
		foreach ( var map in MapKind.All.Where( x => HasZone( x.Zone ) ) ) context.Add( ResourceType.Scene, map.Path, new GameMap( map ) );
		AddPrefab( context, "entities/spawn_point.prefab", new StartPoint.Prefab( "Player Spawn Point", false, false ), "item" );
		AddPrefab( context, "entities/zombie_spawn_point.prefab", new StartPoint.Prefab( "Zombie Spawn Point", false, true ), "item" );
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		lock ( _zoneLock ) _zones.Clear();
		_materials.Clear();
		_images.Clear();
		_modelPaths.Clear();
		_gibs.Clear();
		_effects.Clear();
		_guns.Clear();
		_gear.Clear();
		Monkey = null;
		Survivors = [];
		_modelZones.Clear();
		_rigs = [];
		Materials = null;
	}

	/// <summary>Walk every zone of the mode once to find out what the installation has.</summary>
	Dictionary<string, ModelLoader> Index()
	{
		var found = new Dictionary<string, ModelLoader>( StringComparer.OrdinalIgnoreCase );
		var skeletons = new Dictionary<string, ZoneBone[]>( StringComparer.OrdinalIgnoreCase );
		var animations = new Dictionary<string, (string Zone, ZoneAnimation Animation)>( StringComparer.OrdinalIgnoreCase );
		var models = new Dictionary<string, (string Zone, ZoneModel Model)>( StringComparer.OrdinalIgnoreCase );
		var weapons = new List<(string Zone, ZoneWeapon Weapon)>();
		var thrown = new Dictionary<string, ZoneWeapon>( StringComparer.OrdinalIgnoreCase );
		var held = new Dictionary<string, ModelPiece[]>( StringComparer.OrdinalIgnoreCase );
		var texts = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		// The shared zone first, so its models are listed once under the shared folder
		var names = Files.FindFile( _zoneFolder, $"{MapStart}*.ff" ).Select( Path.GetFileNameWithoutExtension ).Where( x => !x.EndsWith( "_load" ) ).Order( StringComparer.OrdinalIgnoreCase ).Prepend( Shared );
		foreach ( var file in names )
		{
			Zone zone;
			try { zone = ReadZone( file ); }
			catch ( InvalidDataException e )
			{
				Log.Warning( $"Couldn't read {file}: {e.Message}" );
				continue;
			}

			Sounds.Add( file, zone );
			foreach ( var (name, material) in zone.Assets.Materials ) _materials.TryAdd( name, material );
			foreach ( var (name, image) in zone.Assets.Images )
			{
				if ( image.Embedded is not null ) image.EmbeddedZone = file;
				image.Embedded = null;
				_images.TryAdd( name, image );
			}
			foreach ( var (name, effect) in zone.Assets.Effects ) _effects.TryAdd( name, effect );
			foreach ( var (name, text) in zone.Assets.Texts ) texts.TryAdd( name, text );
			weapons.AddRange( zone.Assets.Weapons.Values.Where( GunKind.IsGun ).Select( x => (file, x) ) );
			foreach ( var weapon in zone.Assets.Weapons.Values.Where( x => GunKind.IsThrown( x ) || GunKind.IsDrink( x ) ) ) thrown.TryAdd( weapon.Name, weapon );
			foreach ( var name in zone.Assets.Weapons.Values.Where( x => GunKind.IsGun( x ) || GunKind.IsThrown( x ) ).Select( x => x.WorldModel ).Concat( GunKind.BladeModels ).Distinct() )
				if ( !held.ContainsKey( name ?? "" ) && name is not null && zone.Assets.Models.TryGetValue( name, out var outside ) && ModelPiece.Read( zone, outside ) is { Length: > 0 } pieces ) held[name] = pieces;
			foreach ( var (name, model) in zone.Assets.Models )
			{
				if ( model.Surfaces.Any( x => x.TriangleCount > 0 ) ) models.TryAdd( name, (file, model) );
				if ( model.Bones.Length > 1 ) skeletons.TryAdd( name, model.Bones );
				if ( _modelPaths.ContainsKey( name ) || !model.Surfaces.Any( x => x.TriangleCount > 0 ) ) continue;
				var path = $"models/{FolderOf( file )}/{name}";
				found[path] = new ModelLoader( file, name );
				_modelZones[name] = file;
				_modelPaths[name] = $"mount://{Id}/{path}.vmdl";
			}
			foreach ( var (name, animation) in zone.Assets.Animations ) animations.TryAdd( name, (file, animation) );
		}

		ReadExtras( texts, animations );
		ReadScreens( texts );
		foreach ( var (name, text) in texts ) Texts.TryAdd( name, text );
		if ( FlameStream.Build( FindMaterial ) is { } flames ) _effects[flames.Name] = flames;
		foreach ( var gun in GunKind.All( this, weapons, models, held, animations, texts ) ) _guns.TryAdd( gun.Id, gun );
		foreach ( var gear in GunKind.AllGear( this, thrown, models, held, animations ) ) _gear.TryAdd( gear.Id, gear );
		Monkey = MonkeyRig.Find( skeletons, animations );
		_rigs = AnimationRig.All( this ).Where( x => x.SetBones( skeletons ) ).ToArray();
		foreach ( var (zone, animation) in animations.Values ) _ = _rigs.Any( x => x.TryAdd( zone, animation ) );
		return found;
	}

	/// <summary>The names of upgraded guns and how the Bowie knife is used came with a patch, and some sounds are with the voices.</summary>
	void ReadExtras( Dictionary<string, string> texts, Dictionary<string, (string Zone, ZoneAnimation Animation)> animations )
	{
		foreach ( var file in Files.FindFile( _zoneFolder, $"{Spoken}{MapStart}*.ff" ).Select( Path.GetFileNameWithoutExtension ).Order( StringComparer.OrdinalIgnoreCase ).Append( Extra ).Where( HasZone ).ToArray() )
			try
			{
				var zone = ReadZone( file );
				Sounds.Add( file, zone );
				foreach ( var (name, text) in zone.Assets.Texts ) texts.TryAdd( name, text );
				foreach ( var (name, animation) in zone.Assets.Animations.Where( x => x.Key.StartsWith( "viewmodel_" ) ) ) animations.TryAdd( name, (file, animation) );
			}
			catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {file}: {e.Message}" ); }
	}

	readonly Dictionary<string, Task<GibSet>> _gibs = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The parts that a body falls apart into. They are read once.</summary>
	internal Task<GibSet> GetGibs( string body )
	{
		if ( !_gibs.TryGetValue( body, out var set ) ) _gibs[body] = set = GibSet.LoadAsync( this, body );
		return set;
	}

	/// <summary>The typefaces and the sounds of the menus.</summary>
	void ReadScreens( Dictionary<string, string> texts )
	{
		if ( !HasZone( Screens ) ) return;
		try
		{
			var zone = ReadZone( Screens );
			Sounds.Add( Screens, zone );
			foreach ( var (name, material) in zone.Assets.Materials ) _materials.TryAdd( name, material );
			foreach ( var (name, text) in zone.Assets.Texts ) texts.TryAdd( name, text );
			// The largest one also looks fine when it's drawn smaller
			if ( zone.Assets.Fonts.Values.Where( x => x.Name.EndsWith( "/extraBigFont", StringComparison.OrdinalIgnoreCase ) && x.Picture is not null && x.Letters.Count > 0 ).MaxBy( x => x.Height ) is { } font ) Font = new( this, [font], 1 );
		}
		catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {Screens}: {e.Message}" ); }
	}

	/// <summary>Maps by the names people know, with their patches.</summary>
	static string FolderOf( string zone ) => MapKind.All.FirstOrDefault( x => zone.StartsWith( x.Zone, StringComparison.OrdinalIgnoreCase ) )?.Id ?? Shared;

	/// <summary>Where a model is mounted, by the game's name for it, or null.</summary>
	internal override string FindModel( string name ) => name is null ? null : _modelPaths.GetValueOrDefault( name );

	/// <summary>A model from whichever map has it.</summary>
	internal (Zone Zone, ZoneModel Model)? FindShape( string name ) => _modelZones.GetValueOrDefault( name ) is { } file && GetZone( file ) is { } zone && zone.Assets.Models.TryGetValue( name, out var model ) ? (zone, model) : null;

	/// <summary>A material by the game's name for it, or null.</summary>
	internal ZoneMaterial FindMaterial( string name ) => _materials.GetValueOrDefault( name );

	/// <summary>The bones of a head, where the animations expect them.</summary>
	internal ZoneBone[] AlignFace( ZoneBone[] head ) => _rigs.Select( x => x.AlignFace( head ) ).FirstOrDefault( x => x is not null ) ?? head;

	/// <summary>The animations a model can play, or null.</summary>
	internal AnimationRig RigFor( string model, ZoneBone[] bones ) => _rigs.FirstOrDefault( x => x.Fits( model, bones ) );

	internal bool HasZone( string name ) => Files?.FileExists( $"{_zoneFolder}/{name}.ff" ) == true;

	Zone ReadZone( string name )
	{
		var path = $"{_zoneFolder}/{name}.ff";
		return Zone.Load( path, Files.ReadAllBytes( path ).ToArray() );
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

	/// <summary>Whether the archives have a recording that can be read.</summary>
	internal bool HasRecording( string path ) => ReadStart( path, WaveFile.HeadSize ) is { } head && SoundLibrary.CanRead( head );

	byte[] PictureFile( string name ) => ReadFile( $"images/{name}.iwi" );

	/// <summary>The six sides of a sky, or null.</summary>
	internal Pixels[] ReadSky( ZoneImage image )
	{
		if ( image is null ) return null;
		try
		{
			return PictureFile( image.Name.TrimStart( ',' ) ) is { } file ? Iwi.ReadCube( file ) : null;
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read sky {image.Name}: {e.Message}" ); }
		return null;
	}

	/// <summary>Some pictures of the menus belong to zones that aren't read, but they are files of their own as well.</summary>
	ZoneMaterial MaterialOf( string name ) => FindMaterial( name ) ?? (HasFile( $"images/{name}.iwi" ) ? new() { Name = name, Textures = [new( 0, 0, new ZoneImage { Name = $",{name}" } )] } : null);

	/// <summary>The picture of a material, or null.</summary>
	internal override Pixels? ReadPicture( string material ) => Resolve( MaterialOf( material ) )?.Textures.Select( x => x.Image ).FirstOrDefault( x => x is not null ) is { } image ? ReadImage( image ) : null;

	internal override Texture LoadPicture( string name, string known ) => MaterialOf( name ) is { } material ? Materials.LoadImage( material, known ) : null;

	/// <summary>Read an image, or null when the installation doesn't have it.</summary>
	internal Pixels? ReadImage( ZoneImage image )
	{
		if ( image is null ) return null;
		if ( image.Name is [',', ..] name )
		{
			// Not every zone is read, but the pictures of the others are in the archives as well
			if ( !_images.TryGetValue( name[1..], out image ) ) return PictureFile( name[1..] ) is { } other ? Iwi.Read( other ) : null;
		}
		if ( image.Embedded is null && image.EmbeddedZone is { } zone && GetZone( zone ).Assets.Images.GetValueOrDefault( image.Name ) is { } full ) image = full;
		if ( image.Embedded is not null ) return ZonePicture.Read( image );
		return PictureFile( image.Name ) is { } file ? Iwi.Read( file ) : null;
	}

	internal override bool HasEffect( string name ) => FindEffect( name ) is not null;
	internal override LiveEffect StartEffect( EffectSystem system, string name, in EffectStart start ) => new FileEffect( this, system, FindEffect( name ), start );
	/// <summary>The stain that hits leave on bodies, or null while it isn't there yet.</summary>
	internal EffectPicture Blood => (Pictures as PictureReader)?.Blood;

	internal override bool DiesByClip => false;
	internal override ISoldier SoldierFor( PlayerController player ) => SurvivorSystem.Of( player );
	internal override string UsualHands => SurvivorKind.UsualArms;
	internal override string GroundOf( GameObject thing, Surface surface ) => Grenade.GroundOf( surface );
	internal override IMatch Match => null;
}
