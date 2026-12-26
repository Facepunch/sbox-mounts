using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>Mounts the models, animations, sounds, enemies and guns of an installed Steam copy of Call of Duty: Black Ops II Zombies.</summary>
public sealed class GameMount : BaseGameMount
{
	internal const long AppId = 212910;
	const string ZoneFolder = "zone/all";
	/// <summary>Unpacked zones to keep. They run to a few hundred megabytes each.</summary>
	const int KeptZones = 2;
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _wanted = new();

	public const string Id = "bo2zm";
	public override string Ident => Id;
	public override string Title => "Call of Duty: Black Ops II - Zombies";
	public override long? SteamAppId => AppId;

	BaseFileSystem _files;
	readonly List<ImagePack> _packs = [];
	readonly Dictionary<string, ZoneMaterial> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneImage> _images = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Zone> _zones = [];
	AnimationRig[] _rigs = [];
	readonly Dictionary<string, GunKind> _guns = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, GunKind> _blades = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneEffect> _effects = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneFont> _fonts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _texts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _menuTexts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _modelPaths = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _modelZones = new( StringComparer.OrdinalIgnoreCase );
	GunArms _arms;
	/// <summary>The poses of the game's players.</summary>
	internal Dictionary<Hold, SoldierClips> Clips { get; private set; } = [];
	readonly object _zoneLock = new();

	internal MaterialCache Materials { get; private set; }
	internal EffectPictures Pictures { get; private set; }
	internal SoundLibrary Sounds { get; private set; }
	internal void LogWarning( string message ) => Log.Warning( message );
	internal void LogInfo( string message ) => Log.Info( message );

	/// <summary>Mount the game and read its files, or null without the game. s&amp;box calls it mounted before it has read anything.</summary>
	internal static async Task<GameMount> ReadyAsync()
	{
		await Sandbox.Mounting.Directory.Mount( Id );
		if ( Sandbox.Mounting.Directory.Get( Id ) is not GameMount { IsMounted: true } game ) return null;
		if ( !game.IsIndexed ) await game.PrepareAsync();
		return game is { IsMounted: true, IsIndexed: true } ? game : null;
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		_files = context.GetFileSystem( AppId );
		IsInstalled = _files is not null && _files.FileExists( $"{ZoneFolder}/common_zm.ff" );
	}

	// s&box already calls this on a worker thread
	protected override Task Mount( MountContext context )
	{
		Materials = new MaterialCache( this );
		Pictures = new EffectPictures( this );
		Sounds = new SoundLibrary( this );
		var models = Index();
		Sounds.Register( context, OpenBanks() );
		foreach ( var (path, model) in models ) context.Add( ResourceType.Model, path, model );
		foreach ( var rig in _rigs ) rig.Register( context );
		if ( _rigs.FirstOrDefault( x => x.Name == "player" ) is { } people ) Clips = SoldierClips.Register( context, people );
		var names = models.Keys.ToArray();
		foreach ( var kind in ZombieKind.All )
			if ( _rigs.FirstOrDefault( x => x.Name == kind.Rig ) is not { } rig || !ZombiePrefab.Register( context, this, kind, rig, names ) )
				Log.Trace( $"No {kind.Title} in this installation" );
		if ( _arms is not null )
			foreach ( var gun in _guns.Values.Concat( _blades.Values ) ) gun.Register( context, this, _arms, _texts );
		Box?.Register( context, this );
		Monkey?.Register( context, this );
		MachinePrefab.Register( context, this );
		HudPicture.Register( context, this );
		context.Add( ResourceType.Scene, TestMap.MapPath, new TestMap() );
		foreach ( var map in MapKind.All.Where( x => x.IsIn( this ) ) ) context.Add( ResourceType.Scene, map.Path, new GameMap( map ) );
		// The menu keeps its words
		foreach ( var (name, text) in _texts.Where( x => x.Key.StartsWith( "ZMUI_", StringComparison.OrdinalIgnoreCase ) ) ) _menuTexts[name] = text;
		_texts.Clear();
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		lock ( _zoneLock ) _zones.Clear();
		_packs.Clear();
		_materials.Clear();
		_images.Clear();
		_rigs = [];
		Clips = [];
		_guns.Clear();
		_blades.Clear();
		_fonts.Clear();
		_effects.Clear();
		_gibs.Clear();
		Font = null;
		Box = null;
		Monkey = null;
		_menuTexts.Clear();
		_modelPaths.Clear();
		_modelZones.Clear();
		_arms = null;
		Materials = null;
		Pictures = null;
		Sounds = null;
	}

	/// <summary>Walk every zone once to find out what the installation has.</summary>
	Dictionary<string, ModelLoader> Index()
	{
		foreach ( var file in _files.FindFile( ZoneFolder, "*.ipak" ).OrderBy( PackOrder ) )
		{
			var path = $"{ZoneFolder}/{Path.GetFileName( file )}";
			_packs.Add( new ImagePack( path, () => _files.OpenRead( path ) ) );
		}

		var found = new Dictionary<string, ModelLoader>( StringComparer.OrdinalIgnoreCase );
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var skeletons = new Dictionary<string, ZoneBone[]>( StringComparer.OrdinalIgnoreCase );
		var animations = new Dictionary<string, (string Zone, ZoneAnimation Animation)>( StringComparer.OrdinalIgnoreCase );
		var tracks = new Dictionary<string, AnimTrack[]>( StringComparer.OrdinalIgnoreCase );
		var kinds = ZombieKind.All;
		// Shared zones first, so their models are listed once under the shared folder
		foreach ( var file in _files.FindFile( ZoneFolder, "*.ff" ).Select( Path.GetFileNameWithoutExtension ).OrderBy( x => x == "common_zm" ? 0 : 1 ).ThenBy( x => x ) )
		{
			Zone zone;
			try { zone = ReadZone( file ); }
			catch ( InvalidDataException e )
			{
				// A few zones are empty placeholders
				Log.Trace( $"Skipping {file}: {e.Message}" );
				continue;
			}

			foreach ( var (name, material) in zone.Assets.Materials ) _materials.TryAdd( name, material );
			foreach ( var (name, effect) in zone.Assets.Effects ) _effects.TryAdd( name, effect );
			foreach ( var (name, image) in zone.Assets.Images )
			{
				if ( image.Embedded is not null ) image.EmbeddedZone = file;
				image.Embedded = null;
				_images.TryAdd( name, image );
			}
			foreach ( var (name, model) in zone.Assets.Models )
			{
				if ( model.Bones.Length > 1 ) skeletons.TryAdd( name, model.Bones );
				if ( !model.Surfaces.Any( x => x.TriangleCount > 0 ) || !seen.Add( name ) ) continue;
				var path = $"models/{Folder( file )}/{name}";
				found[path] = new ModelLoader( file, name );
				_modelPaths[name] = $"mount://{Id}/{path}.vmdl";
				_modelZones[name] = file;
			}
			if ( GunArms.Find( zone ) is { } arms && arms.IsBetterThan( _arms ) ) _arms = arms;
			foreach ( var weapon in zone.Assets.Weapons.Values )
				if ( !_guns.ContainsKey( weapon.Name ) && GunKind.Find( file, zone, weapon ) is { } gun ) _guns[weapon.Name] = gun;
				else if ( !_blades.ContainsKey( weapon.Name ) && GunKind.FindBlade( file, zone, weapon ) is { } blade ) _blades[weapon.Name] = blade;
			Sounds.Add( zone.Assets.Sounds.Values );
			Sounds.SetMix( zone.Assets.SoundGroups, zone.Assets.SoundCurves );
			foreach ( var (name, animation) in zone.Assets.Animations )
				if ( animations.TryAdd( name, (file, animation) ) && AnimationRig.IsCommon( name, kinds ) ) tracks[name] = AnimReader.Read( zone, animation );
		}

		IndexLanguages();
		_rigs = AnimationRig.All( this ).Where( x => x.SetBones( skeletons ) ).ToArray();
		foreach ( var (zone, animation) in animations.Values ) _ = _rigs.Any( x => x.TryAdd( zone, animation, tracks.GetValueOrDefault( animation.Name ) ) );
		Box = BoxRig.Find( skeletons, animations );
		Monkey = MonkeyRig.Find( skeletons, animations );
		Font = GameFont.Find( this, _fonts );
		return found;
	}

	readonly Dictionary<string, Task<GibSet>> _gibs = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The parts that a body falls apart into. They are read once.</summary>
	internal Task<GibSet> GetGibs( string body )
	{
		if ( !_gibs.TryGetValue( body, out var set ) ) _gibs[body] = set = GibSet.LoadAsync( this, body );
		return set;
	}

	/// <summary>The names of spoken lines and guns are in a folder for each installed language.</summary>
	void IndexLanguages()
	{
		foreach ( var folder in _files.FindDirectory( "zone" ).Select( Path.GetFileName ).Where( x => x != "all" ).Order() )
		{
			foreach ( var pack in _files.FindFile( $"zone/{folder}", "*.ipak" ).Select( Path.GetFileName ).Order() )
				_packs.Add( new ImagePack( pack, () => _files.OpenRead( $"zone/{folder}/{pack}" ) ) );
			foreach ( var file in _files.FindFile( $"zone/{folder}", "*.ff" ).Select( Path.GetFileName ).Order() )
				try
				{
					var assets = Zone.Load( file, _files.ReadAllBytes( $"zone/{folder}/{file}" ).ToArray() ).Assets;
					Sounds.Add( assets.Sounds.Values );
					foreach ( var (name, text) in assets.Texts ) _texts.TryAdd( name, text );
					foreach ( var (name, font) in assets.Fonts ) _fonts.TryAdd( name, font );
				}
				catch ( InvalidDataException e ) { Log.Trace( $"Skipping {file}: {e.Message}" ); }
		}
	}

	List<SoundBank> OpenBanks()
	{
		var banks = new List<SoundBank>();
		foreach ( var file in _files.FindFile( "sound", "*.sab*" ).Select( Path.GetFileName ).Order() )
			try { banks.Add( new SoundBank( () => _files.OpenRead( $"sound/{file}" ) ) ); }
			catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {file}: {e.Message}" ); }
		return banks;
	}

	/// <summary>Group a map's helper zones with the map: so_zclassic_zm_transit and zm_transit_patch are both transit.</summary>
	static string Folder( string zone )
	{
		int at = zone.LastIndexOf( "zm_", StringComparison.Ordinal );
		if ( at < 0 ) return "common";
		var map = zone[(at + 3)..].Split( '_' );
		return map is ["transit", "dr", ..] ? "diner" : map[0];
	}

	/// <summary>Patches override map packs, which override the shared packs.</summary>
	static int PackOrder( string file )
	{
		var name = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
		if ( name.EndsWith( "_patch" ) ) return 0;
		if ( name.StartsWith( "zm_" ) ) return 1;
		if ( name.StartsWith( "patch" ) ) return 2;
		if ( name.StartsWith( "dlc" ) ) return 3;
		return name == "base" ? 5 : 4;
	}

	/// <summary>The file that has a model, by the game's name for it, or null.</summary>
	internal string ZoneOf( string model ) => _modelZones.GetValueOrDefault( model );

	/// <summary>Where a model is mounted, by the game's name for it, or null.</summary>
	internal string FindModel( string name ) => name is null ? null : _modelPaths.GetValueOrDefault( name );

	/// <summary>What the game's menu says for one of its names, or null.</summary>
	internal string TextOf( string name ) => _menuTexts.GetValueOrDefault( name );

	/// <summary>A gun by the game's name for it, or null.</summary>
	internal GunKind GetGun( string name ) => name is null ? null : _guns.GetValueOrDefault( name );

	/// <summary>A knife by the game's name for it, or null.</summary>
	internal GunKind GetBlade( string name ) => name is null ? null : _blades.GetValueOrDefault( name );

	/// <summary>How the mystery box moves, or null.</summary>
	internal BoxRig Box { get; private set; }
	/// <summary>How the Monkey Bomb moves, or null.</summary>
	internal MonkeyRig Monkey { get; private set; }
	/// <summary>The typeface of the game's screens, or null.</summary>
	internal GameFont Font { get; private set; }

	internal IEnumerable<GunKind> Guns => _guns.Values.Where( x => !x.IsCharge );

	/// <summary>A material by the game's name for it, or null.</summary>
	internal ZoneMaterial FindMaterial( string name ) => _materials.GetValueOrDefault( name );

	/// <summary>An effect by the game's name for it, or null.</summary>
	internal ZoneEffect FindEffect( string name ) => name is null ? null : _effects.GetValueOrDefault( name.Replace( "//", "/" ) );

	/// <summary>The animations a model can play, or null.</summary>
	internal AnimationRig RigFor( string model, ZoneBone[] bones ) => _rigs.FirstOrDefault( x => x.Fits( model, bones ) );

	internal bool HasZone( string name ) => !string.IsNullOrEmpty( name ) && _files?.FileExists( $"{ZoneFolder}/{name}.ff" ) == true;

	Zone ReadZone( string name )
	{
		var path = $"{ZoneFolder}/{name}.ff";
		return Zone.Load( path, _files.ReadAllBytes( path ).ToArray() );
	}

	/// <summary>An unpacked zone, from memory when it was used recently.</summary>
	internal Zone GetZone( string name )
	{
		_wanted.AddOrUpdate( name, 1, ( _, count ) => count + 1 );
		try
		{
			lock ( _zoneLock )
			{
				var zone = _zones.Find( x => x.Name == name );
				if ( zone is not null ) _zones.Remove( zone );
				else zone = ReadZone( name );
				_zones.Insert( 0, zone );
				// Zones that someone is already in line for stay a little longer, instead of being read all over again
				for ( int i = _zones.Count - 1; i >= KeptZones; i-- )
					if ( _wanted.GetValueOrDefault( _zones[i].Name ) == 0 ) _zones.RemoveAt( i );
				return zone;
			}
		}
		finally
		{
			_wanted.AddOrUpdate( name, 0, ( _, count ) => count - 1 );
		}
	}

	/// <summary>Follow a reference to a material that lives in another zone.</summary>
	internal ZoneMaterial Resolve( ZoneMaterial material ) =>
		material?.Name is [',', ..] name ? _materials.GetValueOrDefault( name[1..] ) : material;

	/// <summary>The six sides of a sky, or null.</summary>
	internal Pixels[] ReadSky( ZoneImage image )
	{
		if ( image is null ) return null;
		try
		{
			foreach ( var pack in _packs )
				if ( pack.Read( image.NameHash, image.PartHash ) is { } file ) return Iwi.ReadCube( file );
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read sky {image.Name}: {e.Message}" ); }
		return null;
	}

	/// <summary>Read an image's largest level, or null when the installation doesn't have it.</summary>
	internal Pixels? ReadImage( ZoneImage image )
	{
		if ( image?.Name is [',', ..] name ) image = _images.GetValueOrDefault( name[1..] );
		if ( image is null ) return null;

		if ( image.Embedded is null && image.EmbeddedZone is { } zone && GetZone( zone ).Assets.Images.GetValueOrDefault( image.Name ) is { } full ) image = full;
		if ( image.Embedded is { } data ) return Iwi.FromDxgi( image.DxgiFormat, image.Width, image.Height, data );

		foreach ( var pack in _packs )
			if ( pack.Read( image.NameHash, image.PartHash ) is { } file ) return Iwi.Read( file );
		return null;
	}
}
