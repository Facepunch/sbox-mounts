using System.Text;
using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>One of the game's models with its bones, before its surfaces are read.</summary>
sealed record GameShape( GameModel Model, GameBone[] Bones );

/// <summary>Mounts the models, animations, sounds, weapons, soldiers and multiplayer maps of an installed Steam copy of Call of Duty 2.</summary>
public sealed class GameMount : BaseGameMount
{
	internal const long AppId = 2630;
	const string Folder = "main", Models = "xmodel/", Bones = "xmodelparts/", Surfaces = "xmodelsurfs/", Animations = "xanim/", Paints = "materials/", Images = "images/";

	public const string Id = "cod2";
	public override string Ident => Id;
	public override string Title => "Call of Duty 2";
	public override long? SteamAppId => AppId;

	BaseFileSystem _files;
	readonly Dictionary<string, GameArchive> _archives = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, SurfaceLook> _looks = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _texts = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, GameAnimation> _animations = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, EffectPart[]> _effects = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, GunKind> _guns = [];

	internal MaterialCache Materials { get; private set; }
	internal SoundLibrary Sounds { get; private set; }
	internal EffectPictures Pictures { get; private set; }
	internal GameFont Font { get; private set; }
	internal IEnumerable<GunKind> Guns => _guns.Values;
	internal GunKind GetGun( string name ) => name is null ? null : _guns.GetValueOrDefault( name );
	/// <summary>Everyone that players can be.</summary>
	internal SoldierKind[] Soldiers { get; private set; } = [];
	/// <summary>How soldiers move.</summary>
	internal Dictionary<Hold, SoldierClips> Moves { get; private set; } = [];
	/// <summary>The skeleton that all of them move with.</summary>
	internal AnimationRig SoldierRig { get; private set; }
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
		IsInstalled = _files is not null && _files.DirectoryExists( Folder ) && _files.FindFile( Folder, "iw_*.iwd" ).Any();
	}

	// s&box already calls this on a worker thread
	protected override Task Mount( MountContext context )
	{
		OpenArchives();
		HudPicture.Forget();
		Materials = new MaterialCache( this );
		Sounds = new SoundLibrary( this );
		Pictures = new EffectPictures( this );
		ReadImpacts();
		foreach ( var file in FilesIn( "localizedstrings/" ).Where( x => x.EndsWith( ".str", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
			foreach ( var (name, text) in StringTable.Read( Path.GetFileNameWithoutExtension( file ), ReadText( file ) ) ) _texts[name] = text;
		foreach ( var file in FilesIn( "soundaliases/" ).ToArray() )
			foreach ( var (name, variant) in SoundTable.Read( ReadText( file ) ) ) Sounds.Add( name, variant );
		if ( ReadFile( "fonts/bigfont" ) is { } font ) Font = new( this, FontFile.Read( font ) );

		foreach ( var file in FilesIn( Models ).ToArray() ) context.Add( ResourceType.Model, $"models/{file[Models.Length..].ToLowerInvariant()}", new ModelLoader( file[Models.Length..] ) );
		Sounds.Register( context );
		_guns = GunKind.ReadAll( this );
		foreach ( var gun in _guns.Values ) gun.Register( context );
		foreach ( var gun in _guns.Values.Where( x => !x.IsOther ) ) AddPrefab( context, gun.PrefabPath, new GunPrefab( gun ), "weapon" );
		foreach ( var ammo in _guns.Values.GroupBy( x => x.AmmoName ) ) context.Add( ResourceType.GameResource, $"ammo/{ammo.Key}.ammo", new AmmoLoader( ammo.First() ) );
		Soldiers = SoldierKind.ReadAll( this ).ToArray();
		foreach ( var soldier in Soldiers ) context.Add( ResourceType.Model, $"soldiers/{soldier.Id}", new AssemblyLoader( soldier.Build, true ) );
		if ( Soldiers.Length > 0 )
		{
			var rig = SoldierRig = new AnimationRig( this, "soldiers", () => Soldiers.SelectMany( x => x.Models ).Distinct( StringComparer.OrdinalIgnoreCase ).Aggregate( new Assembly(), ( all, x ) => all.Add( this, x, seen: false ) ).Bones );
			Moves = SoldierClips.Register( context, rig );
			if ( Moves.Count > 0 ) Deaths = SoldierDeaths.Register( context, rig );
		}
		if ( GetGun( GunKind.PoseGun ) is { } pose )
			foreach ( var hands in Soldiers.Select( x => x.Hands ).Distinct().ToArray() ) context.Add( ResourceType.Model, $"soldiers/{hands}", new AssemblyLoader( x => pose.BuildHands( x, hands ), false ) );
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
		_looks.Clear();
		_texts.Clear();
		_animations.Clear();
		_effects.Clear();
		_guns = [];
		Soldiers = [];
		Moves = [];
		Deaths = null;
		SoldierRig = null;
		Materials = null;
		Sounds = null;
		Pictures = null;
		_impacts.Clear();
		Font = null;
	}

	/// <summary>Later archives replace files of earlier ones, and those of the installed language come first.</summary>
	void OpenArchives()
	{
		foreach ( var file in _files.FindFile( Folder, "*.iwd" ).Select( Path.GetFileName ).OrderBy( x => !x.StartsWith( "localized", StringComparison.OrdinalIgnoreCase ) ).ThenBy( x => x, StringComparer.OrdinalIgnoreCase ).ToArray() )
			try
			{
				var archive = new GameArchive( () => _files.OpenRead( $"{Folder}/{file}" ) );
				foreach ( var path in archive.Files.Where( x => !x.EndsWith( '/' ) ) ) _archives[path] = archive;
			}
			catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {file}: {e.Message}" ); }
	}

	internal bool HasFile( string path ) => _archives.ContainsKey( path );
	/// <summary>A file of the archives, or null.</summary>
	internal byte[] ReadFile( string path ) => _archives.TryGetValue( path, out var archive ) ? archive.Read( path ) : null;
	internal string ReadText( string path ) => ReadFile( path ) is { } data ? Encoding.Latin1.GetString( data ) : null;
	internal IEnumerable<string> FilesIn( string start ) => _archives.Keys.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) );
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
			return ReadFile( Bones + model.Levels[0].File ) is { } bones ? new( model, GameModel.ReadBones( bones ) ) : null;
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read model {name}: {e.Message}" ); }
		return null;
	}

	/// <param name="spots">Where its bones are.</param>
	/// <param name="map">Their numbers in a bigger model, or null.</param>
	internal ModelPiece[] ReadPieces( GameShape shape, BoneSpot[] spots, int[] map )
	{
		var level = shape.Model.Levels[0];
		if ( ReadFile( Surfaces + level.File ) is not { } file ) return [];
		return ModelPiece.SplitSides( GameMesh.Read( file, spots ).Select( ( x, i ) => x.Indices.Length == 0 ? null : ModelPiece.Of( level.Pictures[i], x, map is not null || shape.Bones.Length > 1, map ) )
			.Where( x => x is not null && LookOf( x.Look ).Picture is not null ).ToArray(), x => LookOf( x ).TwoSided );
	}

	/// <summary>What a surface looks like by the game's name for it. Safe on any thread.</summary>
	internal SurfaceLook LookOf( string name ) => _looks.GetOrAdd( name, ReadLook );

	SurfaceLook ReadLook( string name )
	{
		try
		{
			if ( ReadFile( Paints + name ) is { } file ) return SurfaceLook.Read( name, file );
		}
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentException ) { LogWarning( $"Couldn't read material {name}: {e.Message}" ); }
		return new( name, null, Blending.None );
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
		// Those that play others put a slash in front
		var path = name.TrimStart( '/' );
		if ( !path.StartsWith( "fx/", StringComparison.OrdinalIgnoreCase ) ) path = $"fx/{path}";
		if ( !path.EndsWith( ".efx", StringComparison.OrdinalIgnoreCase ) ) path += ".efx";
		return _effects[name] = ReadText( path ) is { } text ? EffectFile.Read( text ) : null;
	}

	Dictionary<(string, string), string> _impacts = [];
	/// <summary>Which effects come when something hits something. Maps in the snow have their own.</summary>
	internal void ReadImpacts( string map = null )
	{
		var impacts = new Dictionary<(string, string), string>();
		foreach ( var file in new[] { "fx/iw_impacts.csv", $"fx/maps/mp/{map}/iw_impacts.csv" }.Where( HasFile ) )
			foreach ( var line in ReadText( file ).Split( '\n' ) )
				if ( line.Trim().Split( ',' ) is [var kind, var ground, { Length: > 0 } effect, ..] && !kind.StartsWith( '#' ) && !kind.StartsWith( '"' ) ) impacts[(kind, ground)] = effect;
		_impacts = impacts;
	}

	/// <param name="kind">Such as "bullet_small_normal" or "grenade_explode".</param>
	internal string ImpactOf( string kind, string ground ) => _impacts.GetValueOrDefault( (kind, ground) ) ?? _impacts.GetValueOrDefault( (kind, "default") );

	/// <summary>Read a picture by the name of what's painted with it, or by its own. Null when the installation doesn't have it.</summary>
	internal Pixels? ReadPicture( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		// Some of their names end like a file, but not where the game itself speaks of them
		if ( !HasFile( Paints + name ) && HasFile( $"{Paints}{name}.tga" ) ) name += ".tga";
		return ReadImage( HasFile( Paints + name ) ? LookOf( name ).Picture : name );
	}

	/// <summary>Read a picture by its own name, or null.</summary>
	internal Pixels? ReadImage( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		try
		{
			if ( ReadFile( $"{Images}{name}.iwi" ) is { } own ) return Iwi.Read( own );
			if ( ReadFile( $"{name}.tga" ) is { } tga ) return Pixels.ReadTga( tga );
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read picture {name}: {e.Message}" ); }
		return null;
	}

	/// <summary>The six sides of a sky, or null.</summary>
	internal Pixels[] ReadSky( string name )
	{
		try
		{
			return ReadFile( $"{Images}{name}.iwi" ) is { } file ? Iwi.ReadCube( file ) : null;
		}
		catch ( InvalidDataException e ) { LogWarning( $"Couldn't read sky {name}: {e.Message}" ); }
		return null;
	}
}
