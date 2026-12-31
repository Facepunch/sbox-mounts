using System.Text;
using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>One of the game's models with its bones, before its surfaces are read.</summary>
sealed record GameShape( GameModel Model, GameBone[] Bones );

/// <summary>Mounts the models, animations, sounds, weapons, soldiers and multiplayer maps of an installed Steam copy of the first Call of Duty.</summary>
public sealed class GameMount : BaseGameMount
{
	internal const long AppId = 2620;
	const string Folder = "Main", NewerFolder = "uo", Models = "xmodel/", Bones = "xmodelparts/", Surfaces = "xmodelsurfs/", Animations = "xanim/";

	public const string Id = "cod1";
	public override string Ident => Id;
	public override string Title => "Call of Duty (2003)";
	public override long? SteamAppId => AppId;

	BaseFileSystem _files;
	readonly Dictionary<string, GameArchive> _archives = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What the expansion United Offensive adds or changes. Its changes only count where something asks for them, so that the first game stays as it was.</summary>
	readonly Dictionary<string, GameArchive> _newer = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, SurfaceLook> _looks = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _texts = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, GameAnimation> _animations = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, EffectPart[]> _effects = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, GunKind> _guns = [], _newerGuns = [];

	internal MaterialCache Materials { get; private set; }
	internal SoundLibrary Sounds { get; private set; }
	internal EffectPictures Pictures { get; private set; }
	internal GameFont Font { get; private set; }
	internal IEnumerable<GunKind> Guns => _guns.Values;
	/// <summary>A gun as it is by the rules of the moment.</summary>
	internal GunKind GetGun( string name ) => name is null ? null : Expansion.IsOn && _newerGuns.TryGetValue( name, out var newer ) ? newer : _guns.GetValueOrDefault( name );
	/// <summary>Whether United Offensive is installed too.</summary>
	internal bool HasExpansion => _newer.Count > 0;
	/// <summary>What people can drive, or sit at.</summary>
	internal VehicleKind[] Vehicles { get; private set; } = [];
	internal VehicleKind GetVehicle( string name ) => name is null ? null : Vehicles.FirstOrDefault( x => x.Id.Equals( name, StringComparison.OrdinalIgnoreCase ) );
	/// <summary>One of the guns on them, which nobody can carry.</summary>
	internal WeaponFile GetVehicleGun( string name ) => name is null ? null : _vehicleGuns.GetValueOrDefault( name );
	Dictionary<string, WeaponFile> _vehicleGuns = [];
	/// <summary>Everyone that players can be.</summary>
	internal SoldierKind[] Soldiers { get; private set; } = [];
	/// <summary>How soldiers move.</summary>
	internal Dictionary<Hold, SoldierClips> Moves { get; private set; } = [];
	/// <summary>How soldiers die, or null when the installation has no animations for that.</summary>
	internal SoldierDeaths Deaths { get; private set; }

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
		IsInstalled = _files is not null && _files.DirectoryExists( Folder ) && _files.FindFile( Folder, "pak*.pk3" ).Any();
	}

	// s&box already calls this on a worker thread
	protected override Task Mount( MountContext context )
	{
		OpenArchives();
		HudPicture.Forget();
		Materials = new MaterialCache( this );
		Sounds = new SoundLibrary( this );
		Pictures = new EffectPictures( this );
		ReadImpacts( "fx/iw_impacts.csv" );
		ReadImpacts( "fx/gmi_impacts.csv" );
		foreach ( var file in FilesIn( "scripts/" ).Where( x => x.EndsWith( ".shader", StringComparison.OrdinalIgnoreCase ) ).Order( StringComparer.OrdinalIgnoreCase ).ToArray() )
			foreach ( var look in ShaderScript.Read( ReadText( file ) ) ) _looks[look.Name] = look;
		foreach ( var file in NewerIn( "scripts/" ).Where( x => x.EndsWith( ".shader", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
			foreach ( var look in ShaderScript.Read( ReadText( file, true ) ) ) _looks.TryAdd( look.Name, look );
		foreach ( var file in FilesIn( "localizedstrings/" ).Where( x => x.EndsWith( ".str", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
			foreach ( var (name, text) in StringTable.Read( Path.GetFileNameWithoutExtension( file ), ReadText( file ) ) ) _texts[name] = text;
		foreach ( var file in FilesIn( "soundaliases/" ).ToArray() )
			foreach ( var (name, variant) in SoundTable.Read( ReadText( file ) ) ) Sounds.Add( name, variant );
		// The same tables come again with more in them
		var newer = NewerIn( "soundaliases/" ).SelectMany( x => SoundTable.Read( ReadText( x, true ) ) ).Where( x => !Sounds.Has( x.Name ) ).ToArray();
		foreach ( var (name, variant) in newer ) Sounds.Add( name, variant );
		if ( ReadFile( "fonts/fontimage_32.dat" ) is { } font ) Font = new( this, FontFile.Read( font ) );

		foreach ( var file in FilesIn( Models ).ToArray() ) context.Add( ResourceType.Model, $"models/{file[Models.Length..].ToLowerInvariant()}", new ModelLoader( file[Models.Length..] ) );
		Sounds.Register( context );
		_guns = GunKind.ReadAll( this, false );
		_newerGuns = HasExpansion ? GunKind.ReadAll( this, true ) : [];
		foreach ( var gun in _guns.Values.Concat( _newerGuns.Values ) ) gun.Register( context );
		foreach ( var gun in _guns.Values.Where( x => !x.IsOther ) ) AddPrefab( context, gun.PrefabPath, new GunPrefab( gun ), "weapon" );
		foreach ( var ammo in _guns.Values.GroupBy( x => x.AmmoName ) ) context.Add( ResourceType.GameResource, $"ammo/{ammo.Key}.ammo", new AmmoLoader( ammo.First() ) );
		Soldiers = SoldierKind.ReadAll( this ).ToArray();
		foreach ( var soldier in Soldiers ) context.Add( ResourceType.Model, $"soldiers/{soldier.Id}", new AssemblyLoader( soldier.Build, true ) );
		if ( Soldiers.Length > 0 )
		{
			var rig = new AnimationRig( this, "soldiers", () => new Assembly().Add( this, Soldiers[0].Models[0] ).Bones );
			Moves = SoldierClips.Register( context, rig );
			if ( Moves.Count > 0 ) Deaths = SoldierDeaths.Register( context, rig );
		}
		if ( GetGun( GunKind.PoseGun ) is { } pose )
			foreach ( var hands in Soldiers.Select( x => x.Hands ).Distinct().ToArray() ) context.Add( ResourceType.Model, $"soldiers/{hands}", new AssemblyLoader( x => pose.BuildHands( x, hands ), false ) );
		_vehicleGuns = new( StringComparer.OrdinalIgnoreCase );
		Vehicles = HasExpansion ? VehicleKind.ReadAll( this ) : [];
		foreach ( var vehicle in Vehicles )
		{
			context.Add( ResourceType.Model, VehicleShape.PathOf( vehicle.Id ), new VehicleShape( vehicle ) );
			if ( vehicle.Model is { } model ) AddPrefab( context, vehicle.PrefabPath, new VehiclePrefab( vehicle, model ), "item" );
			if ( vehicle.WinterModel is { } winter ) AddPrefab( context, $"{vehicle.PrefabPath}_winter", new VehiclePrefab( vehicle, winter ), "item" );
			foreach ( var gun in new[] { vehicle.MainGun, vehicle.SideGun, vehicle.TopGun } ) if ( gun is not null ) _vehicleGuns[gun.Name] = gun;
		}
		if ( Moves.Count > 0 ) SoldierPrefab.Register( context, this );
		foreach ( var map in MapKind.All.Where( x => HasFile( x.File ) ) ) context.Add( ResourceType.Scene, map.Path, new GameMap( map ) );
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>Sandbox lists everything with its tag on this game's page of the spawn menu.</summary>
	static void AddPrefab( MountContext context, string path, ResourceLoader prefab, string tag )
	{
		prefab.Tags.Add( tag );
		context.Add( ResourceType.PrefabFile, path, prefab );
	}

	protected override void Shutdown()
	{
		_archives.Clear();
		_newer.Clear();
		_looks.Clear();
		_texts.Clear();
		_animations.Clear();
		_effects.Clear();
		(_guns, _newerGuns) = ([], []);
		(Vehicles, _vehicleGuns) = ([], []);
		Soldiers = [];
		Moves = [];
		Deaths = null;
		Materials = null;
		Sounds = null;
		Pictures = null;
		_impacts.Clear();
		Font = null;
	}

	/// <summary>Later archives replace files of earlier ones, and those of the installed language come first.</summary>
	void OpenArchives()
	{
		OpenArchives( Folder, _archives );
		if ( _files.DirectoryExists( NewerFolder ) ) OpenArchives( NewerFolder, _newer );
	}

	void OpenArchives( string folder, Dictionary<string, GameArchive> into )
	{
		foreach ( var file in _files.FindFile( folder, "*.pk3" ).Select( Path.GetFileName ).OrderBy( x => !x.StartsWith( "localized", StringComparison.OrdinalIgnoreCase ) ).ThenBy( x => x, StringComparer.OrdinalIgnoreCase ).ToArray() )
			try
			{
				var archive = new GameArchive( () => _files.OpenRead( $"{folder}/{file}" ) );
				foreach ( var path in archive.Files.Where( x => !x.EndsWith( '/' ) ) ) into[path] = archive;
			}
			catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {file}: {e.Message}" ); }
	}

	internal bool HasFile( string path ) => _archives.ContainsKey( path ) || _newer.ContainsKey( path );
	/// <summary>Whether only United Offensive has a file.</summary>
	internal bool IsNewer( string path ) => !_archives.ContainsKey( path ) && _newer.ContainsKey( path );
	/// <summary>Whether United Offensive has a file, or its own version of one.</summary>
	internal bool HasNewer( string path ) => _newer.ContainsKey( path );
	/// <summary>A file of the archives, or null.</summary>
	/// <param name="newer">Prefer the version of United Offensive.</param>
	internal byte[] ReadFile( string path, bool newer = false ) => (newer ? _newer.GetValueOrDefault( path ) ?? _archives.GetValueOrDefault( path ) : _archives.GetValueOrDefault( path ) ?? _newer.GetValueOrDefault( path ))?.Read( path );
	internal string ReadText( string path, bool newer = false ) => ReadFile( path, newer ) is { } data ? Encoding.Latin1.GetString( data ) : null;
	internal IEnumerable<string> FilesIn( string start ) => _archives.Keys.Concat( _newer.Keys.Where( x => !_archives.ContainsKey( x ) ) ).Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) );
	IEnumerable<string> NewerIn( string start ) => _newer.Keys.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) );
	/// <summary>One of the game's texts by its name, or null.</summary>
	internal string TextOf( string name ) => name is null ? null : _texts.GetValueOrDefault( name );

	/// <summary>Where a model is mounted, by the game's name for it, or null.</summary>
	internal string FindModel( string name ) => name is not null && HasFile( Models + name ) ? $"mount://{Id}/models/{name.ToLowerInvariant()}.vmdl" : null;

	/// <summary>A model's bones and what it's made of, or null.</summary>
	internal GameShape ReadShape( string name )
	{
		if ( name is null || ReadFile( Models + name ) is not { } file ) return null;
		try
		{
			var model = GameModel.Read( name, file );
			return ReadFile( Bones + model.Levels[0].File, IsNewer( Models + name ) ) is { } bones ? new( model, GameModel.ReadBones( bones ) ) : null;
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read model {name}: {e.Message}" ); }
		return null;
	}

	/// <param name="spots">Where its bones are.</param>
	/// <param name="map">Their numbers in a bigger model, or null.</param>
	internal ModelPiece[] ReadPieces( GameShape shape, BoneSpot[] spots, int[] map )
	{
		var level = shape.Model.Levels[0];
		if ( ReadFile( Surfaces + level.File, IsNewer( Models + shape.Model.Name ) ) is not { } file ) return [];
		return ModelPiece.SplitSides( GameMesh.Read( file, spots ).Select( ( x, i ) => x.Indices.Length == 0 ? null : ModelPiece.Of( $"skins/{level.Pictures[i]}", x, map is not null || shape.Bones.Length > 1, map ) )
			.Where( x => x is not null && !LookOf( x.Look ).Hidden ).ToArray(), x => LookOf( x ).TwoSided );
	}

	/// <summary>What a surface looks like by the game's name for it.</summary>
	internal SurfaceLook LookOf( string name )
	{
		var bare = Path.GetExtension( name ).ToLowerInvariant() is ".dds" or ".tga" or ".jpg" ? name[..^4] : name;
		return _looks.GetValueOrDefault( bare ) ?? SurfaceLook.ByName( bare );
	}

	/// <summary>An animation by its name, or null.</summary>
	internal GameAnimation ReadAnimation( string name )
	{
		if ( name is null ) return null;
		if ( _animations.TryGetValue( name, out var known ) ) return known;
		if ( ReadFile( Animations + name ) is not { } file ) return null;
		return _animations[name] = GameAnimation.Read( name.ToLowerInvariant(), file );
	}

	/// <summary>What an effect is made of, or null.</summary>
	internal EffectPart[] ReadEffect( string name )
	{
		if ( name is null ) return null;
		if ( _effects.TryGetValue( name, out var known ) ) return known;
		var path = name.StartsWith( "fx/", StringComparison.OrdinalIgnoreCase ) ? name : $"fx/{name}";
		// Some weapons say it twice
		path = path.Replace( ".efx", "", StringComparison.OrdinalIgnoreCase ) + ".efx";
		return _effects[name] = ReadText( path ) is { } text ? EffectFile.Read( text ) : null;
	}

	readonly Dictionary<(string, string), string> _impacts = [];
	/// <summary>Which effects come when something hits something.</summary>
	void ReadImpacts( string file )
	{
		foreach ( var line in (ReadText( file ) ?? "").Split( '\n' ) )
			if ( line.Trim().Split( ',' ) is [var kind, var ground, { Length: > 0 } effect, ..] && !kind.StartsWith( '#' ) && !kind.StartsWith( '"' ) ) _impacts[(kind, ground)] = effect.Trim().Replace( '\\', '/' );
	}

	/// <param name="kind">Such as "bullet_small_normal" or "grenade_explode".</param>
	internal string ImpactOf( string kind, string ground ) => _impacts.GetValueOrDefault( (kind, ground) ) ?? _impacts.GetValueOrDefault( (kind, "default") );

	/// <summary>Read a picture by its name without an ending, or null when the installation doesn't have it.</summary>
	static Pixels Turn( Pixels picture )
	{
		var data = TextureDecoder.ToRgba( picture );
		for ( int i = 3; i < data.Length; i += 4 ) data[i] = (byte)(255 - data[i]);
		return new( PixelFormat.Rgba8, picture.Width, picture.Height, data );
	}

	internal Pixels? ReadPicture( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( Path.GetExtension( name ).ToLowerInvariant() is ".dds" or ".tga" or ".jpg" ) name = name[..^4];
		try
		{
			// Leaves and grass say where they aren't, instead of where they are
			bool turned = name.StartsWith( "skins/foliage_", StringComparison.OrdinalIgnoreCase );
			if ( ReadFile( $"{name}.dds" ) is { } dds ) return turned ? Turn( Pixels.ReadDds( dds ) ) : Pixels.ReadDds( dds );
			if ( ReadFile( $"{name}.tga" ) is { } tga )
				return turned ? Turn( Pixels.ReadTga( tga ) ) : Pixels.ReadTga( tga );
			if ( ReadFile( $"{name}.jpg" ) is not { } jpg )
				// Some only are a name for another one
				return LookOf( name ).Picture is { } other && !other.Equals( name, StringComparison.OrdinalIgnoreCase ) ? ReadPicture( other ) : null;
			if ( Bitmap.CreateFromBytes( jpg ) is not { } bitmap ) return null;
			var colors = bitmap.GetPixels32();
			var data = new byte[colors.Length * 4];
			for ( int i = 0; i < colors.Length; i++ ) (data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = (colors[i].r, colors[i].g, colors[i].b, 255);
			var pixels = new Pixels( PixelFormat.Rgba8, bitmap.Width, bitmap.Height, data );
			bitmap.Dispose();
			return pixels;
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read picture {name}: {e.Message}" ); }
		return null;
	}
}
