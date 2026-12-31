using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>Mounts the models, sounds, guns and multiplayer maps of an installed Steam copy of Call of Duty: Modern Warfare 2 (2009).</summary>
public sealed partial class GameMount : BaseGameMount
{
	internal const long AppId = 10190;
	const string ZoneRoot = "zone", ArchiveFolder = "main", Patch = "patch_mp", Shared = "common_mp", Spoken = "localized_common_mp", Screens = "code_post_gfx_mp", Letters = "localized_code_post_gfx_mp", Menus = "ui_mp", MenuLetters = "localized_ui_mp";
	/// <summary>Missions with guns that multiplayer doesn't have, see <see cref="GunKind.IsGuest"/>.</summary>
	static string[] Guests => ["oilrig", "estate", "cliffhanger", "ending", "so_bridge"];
	/// <summary>Unpacked zones to keep. They run to more than a hundred megabytes each.</summary>
	const int KeptZones = 2;
	/// <summary>How many to unpack at once while looking through all of them.</summary>
	const int Together = 4;

	public const string Id = "mw2";
	public override string Ident => Id;
	public override string Title => "Call of Duty: Modern Warfare 2";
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
	readonly Dictionary<string, string> _texts = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What the game knows its soldiers by, and other tables of its own.</summary>
	readonly Dictionary<string, string> _scripts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string[][]> _tables = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneFont> _fonts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (string Zone, ZoneModel Model)> _people = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ZoneAnimation> _moves = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Zone> _zones = [];
	readonly object _zoneLock = new();

	internal MaterialCache Materials { get; private set; }
	internal SoundLibrary Sounds { get; private set; }
	internal EffectPictures Pictures { get; private set; }
	internal IEnumerable<GunKind> Guns => _guns.Values;
	/// <summary>How deep bullets go, see <see cref="Piercing"/>.</summary>
	internal string PierceTable { get; private set; }
	/// <summary>What happens where something hits, see <see cref="Ground"/>.</summary>
	internal string[][] Impacts { get; private set; } = [];

	internal GameFont Font { get; private set; }
	/// <summary>The letters of titles.</summary>
	internal GameFont BigFont { get; private set; }
	internal SoldierKind[] Soldiers { get; private set; } = [];
	internal SoldierRig SoldierRig { get; private set; }
	/// <summary>How soldiers move with each sort of thing in their hands.</summary>
	internal Dictionary<Hold, SoldierClips> Moves { get; private set; } = [];
	internal SoldierDeaths Deaths { get; private set; }

	/// <summary>The words of the game for something, in the language it is installed in.</summary>
	internal string TextOf( string name ) => _texts.GetValueOrDefault( name ?? "" );
	internal string ScriptOf( string name ) => _scripts.GetValueOrDefault( name );
	internal string[][] TableOf( string name ) => _tables.GetValueOrDefault( name );
	/// <summary>A part of a soldier, or null.</summary>
	internal (string Zone, ZoneModel Model)? FindPart( string name ) => _people.TryGetValue( name, out var part ) ? part : null;
	/// <summary>Everything the game calls a weapon, also what nobody can hold.</summary>
	readonly Dictionary<string, Formats.ZoneWeapon> _weapons = new( StringComparer.OrdinalIgnoreCase );
	internal Formats.ZoneWeapon WeaponOf( string name ) => name is null ? null : _weapons.GetValueOrDefault( name );
	/// <summary>A gun as the game has it, or null.</summary>
	internal GunKind GetOwnGun( string name ) => name is null ? null : _guns.GetValueOrDefault( name );
	/// <summary>Also one with more attachments than the game allows.</summary>
	internal GunKind GetGun( string name ) => GetOwnGun( name ) is { } gun ? gun : name is null || !IsMounted ? null : _mixed.GetOrAdd( name, x => GunKind.Mix( this, x ) );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, GunKind> _mixed = new( StringComparer.OrdinalIgnoreCase );
	internal ZoneEffect FindEffect( string name ) => name is null ? null : _effects.GetValueOrDefault( name );
	internal string VisionOf( string name ) => _visions.GetValueOrDefault( $"vision/{name}.vision" );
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
		var known = new HashSet<string>();
		foreach ( var gun in _guns.Values ) gun.Register( context, known );
		RegisterSoldiers( context );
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
		_mixed.Clear();
		_weapons.Clear();
		_visions.Clear();
		_texts.Clear();
		_scripts.Clear();
		_tables.Clear();
		_fonts.Clear();
		_people.Clear();
		_moves.Clear();
		(Font, Soldiers, SoldierRig, Moves, Deaths) = (null, [], null, [], null);
		HudPicture.Forget();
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
		// What was changed later first, and then the shared zones, so what's in them is listed once under the shared folder
		string[] names = [Patch, Shared, Spoken, Screens, Letters, Menus, MenuLetters, .. MapKind.All.Select( x => x.Zone ), .. Guests];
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
		foreach ( var (name, text) in parts.Texts ) _texts.TryAdd( name, text );
		foreach ( var gun in GunKind.All( this, parts ) ) _guns.TryAdd( gun.Id, gun );
		return found;
	}

	void Collect( string file, Zone zone, Dictionary<string, ModelLoader> found, GunParts parts )
	{
		var assets = zone.Assets;
		bool guest = Guests.Contains( file );
		if ( !guest ) foreach ( var (name, weapon) in assets.Weapons ) _weapons.TryAdd( name, weapon );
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
		if ( file == Shared && assets.Files.Contains( Piercing.File ) ) PierceTable = assets.ReadFile( Piercing.File );
		if ( file == Shared ) foreach ( var (name, animation) in assets.Animations.Where( x => x.Key.StartsWith( "pb_" ) || x.Key.StartsWith( "pt_" ) || x.Key.StartsWith( "mp_mantle_" ) ) ) _moves.TryAdd( name, animation );
		if ( !guest )
		{
			foreach ( var name in assets.Files.Where( SoldierKind.IsScript ) ) _scripts.TryAdd( name, assets.ReadFile( name ) );
			foreach ( var (name, table) in assets.Tables ) _tables.TryAdd( name, table );
			foreach ( var (name, font) in assets.Fonts ) _fonts.TryAdd( name, font );
			foreach ( var (name, model) in assets.Models.Where( x => SoldierKind.IsPart( x.Key ) ) ) _people.TryAdd( name, (file, model) );
		}
		parts.Add( file, zone, guest );
		Sounds.Add( file, assets, guest || file == Spoken, guest ? parts.SoundsOf( file ) : null );
		foreach ( var (name, model) in assets.Models )
		{
			if ( guest && !parts.IsUsed( name ) || _modelPaths.ContainsKey( name ) || !model.Surfaces.Any( x => x.TriangleCount > 0 ) ) continue;
			var path = $"models/{MapKind.All.FirstOrDefault( x => x.Zone == file )?.Id ?? "common"}/{name}".ToLowerInvariant();
			found[path] = new ModelLoader( file, name );
			_modelPaths[name] = $"mount://{Id}/{path}.vmdl";
		}
	}

	void RegisterSoldiers( MountContext context )
	{
		(Font, BigFont) = (GameFont.Find( this, _fonts.Values, "normalFont", "bigFont", "extraBigFont" ), GameFont.Find( this, _fonts.Values, "hudSmallFont", "hudBigFont" ));
		Soldiers = SoldierKind.ReadAll( _scripts, _people.ContainsKey ).ToArray();
		if ( Soldiers.Length == 0 ) return;
		SoldierRig = new( this, Shared, _moves, () => RigOf( Soldiers.FirstOrDefault( x => x.Models.Length > 1 ) ?? Soldiers[0] ) );
		Moves = SoldierClips.Register( context, SoldierRig );
		Deaths = SoldierDeaths.Register( context, SoldierRig );
		foreach ( var who in Soldiers ) context.Add( ResourceType.Model, $"soldiers/{who.Id}", new SoldierLoader( who ) );
		SoldierPrefab.Register( context, this );
	}

	/// <summary>The bones that every soldier has, which the animations are put on. Faces and coats differ.</summary>
	ZoneBone[] RigOf( SoldierKind who )
	{
		var whole = new GunSkeleton();
		foreach ( var name in who.Models ) whole.Add( name, _people[name].Model.Bones, null );
		var sets = Soldiers.Select( x => x.Models.SelectMany( y => _people[y].Model.Bones ).Select( y => y.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase ) ).ToArray();
		var (all, kept, places) = (whole.Bones, new List<ZoneBone>(), new Dictionary<int, int> { [-1] = -1 });
		for ( int i = 0; i < all.Length; i++ )
		{
			if ( !places.TryGetValue( all[i].Parent, out int parent ) || !sets.All( x => x.Contains( all[i].Name ) ) ) continue;
			places[i] = kept.Count;
			kept.Add( all[i] with { Parent = parent } );
		}
		return kept.ToArray();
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
	internal ZoneMaterial FindMaterial( string name ) => _materials.GetValueOrDefault( name?.TrimStart( ',' ) ?? "" );

	internal bool HasZone( string name ) => _files?.FileExists( $"{_zoneFolder}/{name}.ff" ) == true;

	Zone ReadZone( string name )
	{
		var (files, path) = (_files, $"{_zoneFolder}/{name}.ff");
		return Zone.Load( path, files.ReadAllBytes( path ).ToArray() );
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
	internal byte[] ReadFile( string path )
	{
		if ( _archives.TryGetValue( path, out var archive ) ) return archive.Read( path );
		byte[] data = null;
		return data;
	}

	internal bool HasFile( string path )
	{
		bool has = _archives.ContainsKey( path );
		return has;
	}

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

	/// <summary>The picture of a material, or null.</summary>
	internal Pixels? ReadPicture( string material ) => FindMaterial( material ) is { Textures.Length: > 0 } found ? ReadImage( found.Textures[0].Image ) : null;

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
