using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Prey.Archives;
using Prey.Audio;

namespace Prey;

/// <summary>Mounts Prey (Steam 480490) from the user's own install: its aliens, the Typhon, its robots and its crew as NPCs, their weapons, and its space station, Talos I, as maps.</summary>
public sealed class PreyGameMount : BaseGameMount
{
	internal const string Id = "prey2017";
	const long AppId = 480490;

	BaseFileSystem files;

	internal static PreyGameMount Current { get; private set; }
	internal GameFiles Files { get; private set; }

	public override string Ident => Id;
	public override string Title => "Prey (2017)";
	public override long? SteamAppId => AppId;

	protected override void Initialize( InitializeContext context )
	{
		if ( context.IsAppInstalled( AppId ) )
			files = context.GetFileSystem( AppId );
		IsInstalled = files != null && files.FileExists( GameFiles.Code );
	}

	protected override Task Mount( MountContext context )
	{
		Files = new GameFiles( path => files.OpenRead( path, FileMode.Open ), path => files.FileExists( path ) );
		foreach ( var archive in Files.Unreadable )
			Log.Warning( $"Prey: couldn't read {archive}" );
		Current = this;
		// What was loaded by an earlier mounting is gone
		rigs.Clear();
		kinds.Clear();
		clips.Clear();
		materials.Clear();
		reading.Clear();
		textures.Clear();
		assets.Clear();
		rigAssets.Clear();
		held.Clear();
		views.Clear();
		lengths.Clear();
		foam = null;
		sounds = null;
		lines = null;
		personLines = null;
		templates = null;
		Station = new Maps.StationModels( this, new Maps.StationMaterials( this ) );
		Probes = new Maps.StationProbes( this );
		Sky = new Maps.SkyParts( this );
		Talos = new Maps.StationPack( this );
		Apex = new Prey.Apex.ApexParts( this );
		Shuttle = new Vehicles.ShuttleSource( this );
		Effects = new Effects.EffectLibrary( this );

		foreach ( var rig in CreatureKind.Everyone.Select( x => x.Rig ).Distinct().Where( x => Files.Exists( $"{x.Characters}{x.Character}.cdf" ) ) )
			AddRig( context, rig );

		var listed = new HashSet<string>();
		foreach ( var kind in CreatureKind.Everyone.Where( x => Files.Exists( x.CharacterPath ) ) )
		{
			// Some look the same as another
			if ( !listed.Add( ModelPath( kind ) ) )
				continue;
			foreach ( var material in TyphonSource.MaterialsOf( Files, kind ) )
			{
				if ( listed.Add( material.Name ) )
					context.Add( ResourceType.Material, $"materials/{material.Name}", new TyphonMaterial( material ) );
			}
			context.Add( ResourceType.Model, ModelPath( kind ), new TyphonModel( kind ) );
		}

		foreach ( var kind in TyphonKind.All.Where( x => Files.Exists( x.CharacterPath ) ) )
		{
			context.Add( ResourceType.PrefabFile, $"typhon/{kind.Id}", new TyphonPrefab( kind ) );
		}

		foreach ( var kind in RobotKind.All.Where( x => Files.Exists( x.CharacterPath ) ) )
			context.Add( ResourceType.PrefabFile, $"robots/{kind.Id}", new RobotPrefab( kind ) );

		foreach ( var kind in WeaponKind.All.Where( x => ViewSource.IsThere( Files, x ) ) )
			AddWeapon( context, kind, listed );
		AddPeople( context, listed );

		if ( CoralMaterial.IsThere( this ) )
		{
			context.Add( ResourceType.Material, "coral/light", new CoralMaterial() );
			context.Add( ResourceType.Model, "coral/seed", new CoralSeedModel() );
			context.Add( ResourceType.PrefabFile, "coral/coral", new CoralPrefab() );
		}

		if ( Prey.Apex.ApexParts.IsThere( this ) )
		{
			context.Add( ResourceType.Model, "apex/figure", new Prey.Apex.ApexFigure() );
			context.Add( ResourceType.PrefabFile, "apex/apex", new Prey.Apex.ApexPrefab() );
		}

		Maps.PropModel.Register( this, context );
		Maps.StationScene.Register( this, context );
		if ( Maps.StationTable.IsThere( this ) )
		{
			context.Add( ResourceType.Model, "station/table", new Maps.StationTable() );
			context.Add( ResourceType.PrefabFile, "station/talos", new Maps.StationPrefab() );
		}

		if ( Vehicles.ShuttleSource.IsThere( this ) )
		{
			context.Add( ResourceType.Model, "vehicles/shuttle_hull", new Vehicles.ShuttleModel() );
			context.Add( ResourceType.PrefabFile, "vehicles/shuttle", new Vehicles.ShuttlePrefab() );
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	static string ModelPath( CreatureKind kind ) => $"{(kind.Rig.IsRobot ? "robots" : kind.Rig.IsPerson ? "people" : "typhon")}/{kind.Look}/{kind.Look}";
	internal string ModelUri( CreatureKind kind ) => $"mount://{Id}/{ModelPath( kind )}.vmdl";
	internal string PrefabUri( string path ) => $"mount://{Id}/{path}.prefab";
	internal string RigUri( Rig rig, string file ) => $"mount://{Id}/rigs/{rig.Id}/{file}";
	internal string ClipUri( Rig rig, string clip ) => RigUri( rig, $"{Rig.Name( clip )}.anim" );
	internal string MaterialUri( MaterialKey key ) => $"mount://{Id}/materials/{key.Name}.vmat";

	internal static string CoralUri( string material ) => $"mount://{Id}/coral/{material}.vmat";
	internal static string ApexUri => $"mount://{Id}/apex/figure.vmdl";
	internal static string CoralSeedUri => $"mount://{Id}/coral/seed.vmdl";

	/// <summary>What the maps are made of.</summary>
	internal Maps.StationModels Station { get; private set; }
	internal Maps.StationProbes Probes { get; private set; }
	internal Maps.SkyParts Sky { get; private set; }

	/// <summary>All of the station, for one that's spawned on another map.</summary>
	internal Maps.StationPack Talos { get; private set; }
	internal Prey.Apex.ApexParts Apex { get; private set; }

	/// <summary>The shuttle from the shuttle bay, for one that flies.</summary>
	internal Vehicles.ShuttleSource Shuttle { get; private set; }

	/// <summary>The game's particle effects.</summary>
	internal Effects.EffectLibrary Effects { get; private set; }

	Formats.Templates templates;
	readonly object reader = new();

	/// <summary>What many things in the levels have in common. Any thread.</summary>
	internal Formats.Templates GetTemplates()
	{
		lock ( reader )
			return templates ??= new Formats.Templates( Files.Read, Files.Paths.ToArray() );
	}

	readonly Dictionary<string, RigSource> rigs = new();
	readonly Dictionary<string, TyphonSource> kinds = new();

	/// <summary>A rig as read from the game. Any thread.</summary>
	internal RigSource GetSource( Rig rig )
	{
		lock ( rigs )
		{
			if ( !rigs.TryGetValue( rig.Id, out var source ) )
				rigs[rig.Id] = source = new RigSource( Files, rig );
			return source;
		}
	}

	/// <summary>A creature as read from the game. Any thread.</summary>
	internal TyphonSource GetSource( CreatureKind kind )
	{
		var rig = GetSource( kind.Rig );
		lock ( kinds )
		{
			if ( !kinds.TryGetValue( kind.Look, out var source ) )
				kinds[kind.Look] = source = new TyphonSource( Files, kind, rig );
			return source;
		}
	}

	/// <summary>Lets go of what was read of a creature. It's read again if need be.</summary>
	internal void Forget( CreatureKind kind )
	{
		lock ( kinds )
			kinds.Remove( kind.Look );
	}

	/// <summary>Everyone of the station's crew.</summary>
	internal PersonKind[] People { get; private set; } = Array.Empty<PersonKind>();

	void AddPeople( MountContext context, HashSet<string> listed )
	{
		try
		{
			People = PersonKind.ReadAll( Files );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: no people: {e.Message}" );
			return;
		}
		foreach ( var rig in PersonRigs.All )
			AddRig( context, rig );
		var materials = new Dictionary<string, MaterialKey[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var person in People )
		{
			foreach ( var material in TyphonSource.MaterialsOf( Files, person, materials ) )
			{
				if ( listed.Add( material.Name ) )
					context.Add( ResourceType.Material, $"materials/{material.Name}", new TyphonMaterial( material ) );
			}
			context.Add( ResourceType.Model, ModelPath( person ), new TyphonModel( person ) );
		}
		foreach ( var role in PersonRole.All.Where( x => x.Of( People ).Length > 0 ) )
			context.Add( ResourceType.PrefabFile, $"people/{role.Id}", new PersonPrefab( role ) );
	}

	void AddWeapon( MountContext context, WeaponKind kind, HashSet<string> listed )
	{
		foreach ( var material in ViewSource.MaterialsOf( Files, kind ) )
		{
			if ( listed.Add( material.Name ) )
				context.Add( ResourceType.Material, $"materials/{material.Name}", new TyphonMaterial( material ) );
		}
		context.Add( ResourceType.AnimationSkeleton, $"arms/{kind.Id}/skeleton", new ViewSkeleton( kind ) );
		foreach ( var clip in ViewSource.ClipsOf( kind ) )
			context.Add( ResourceType.AnimationClip, $"arms/{kind.Id}/{clip}", new ViewClip( kind, clip ) );
		context.Add( ResourceType.AnimationGraph, $"arms/{kind.Id}/moves", new ViewGraph( kind ) );
		context.Add( ResourceType.Model, $"arms/{kind.Id}/arms", new ViewModelLoader( kind ) );
		context.Add( ResourceType.Model, $"weapons/{kind.Id}/{kind.Id}", new WeaponModelLoader( kind ) );
		context.Add( ResourceType.PrefabFile, $"weapons/{kind.Id}", new WeaponPrefab( kind ) );
	}

	internal string ArmsUri( WeaponKind kind, string file ) => $"mount://{Id}/arms/{kind.Id}/{file}";
	internal string ModelUri( WeaponKind kind ) => $"mount://{Id}/weapons/{kind.Id}/{kind.Id}.vmdl";

	readonly ConcurrentDictionary<string, Lazy<ViewSource>> held = new();
	readonly Dictionary<string, Task<ViewAssets>> views = new();
	readonly ConcurrentDictionary<string, Lazy<Dictionary<string, float>>> lengths = new();

	/// <summary>A weapon in somebody's hands as read from the game. Any thread.</summary>
	internal ViewSource GetSource( WeaponKind kind ) => held.GetOrAdd( kind.Id, _ => new Lazy<ViewSource>( () => new ViewSource( Files, kind ) ) ).Value;

	internal ClipSource GetClip( WeaponKind kind, string clip ) => clips.TryRemove( ArmsUri( kind, clip ), out var ready ) ? ready : GetSource( kind ).ReadClip( clip );
	internal ClipSource PrepareClip( WeaponKind kind, string clip ) => clips[ArmsUri( kind, clip )] = GetSource( kind ).ReadClip( clip );

	/// <summary>How long each of a weapon's moves takes. Any thread.</summary>
	internal Dictionary<string, float> GetLengths( WeaponKind kind ) => lengths.GetOrAdd( kind.Id, _ => new Lazy<Dictionary<string, float>>( () => ViewSource.ReadLengths( Files, kind ) ) ).Value;

	Task<Model> foam;

	/// <summary>A ball of hardened foam, about a metre from its middle to its outside, and along with it what that breaks into.</summary>
	internal Task<Model> GetFoam()
	{
		if ( foam is null || foam.IsFaulted || foam.IsCanceled )
			foam = LoadFoam();
		return foam;
	}

	async Task<Model> LoadFoam()
	{
		var ball = new Maps.ModelKey( "objects/arkeffects/weapons/gloogun/gloogun_static_glooball.cgf", null );
		foreach ( var key in Maps.StationModels.Shards.Append( ball ) )
			await GameTask.RunInThreadAsync( () => Station.Prepare( key, null ) );
		await GameTask.MainThread();
		return Station.GetBreakable( ball );
	}

	/// <summary>All that's needed to see oneself with a weapon.</summary>
	internal Task<ViewAssets> GetView( WeaponKind kind )
	{
		if ( !views.TryGetValue( kind.Id, out var task ) || task.IsFaulted || task.IsCanceled )
			views[kind.Id] = task = ViewAssets.Load( this, kind );
		return task;
	}

	Task<PersonLines> personLines;

	/// <summary>What people say, and when. Read once, by another thread.</summary>
	internal Task<PersonLines> GetPersonLines() => personLines ??= LoadPersonLines();

	async Task<PersonLines> LoadPersonLines()
	{
		var banks = (await GetSounds())?.Banks;
		return banks is null ? null : await GameTask.RunInThreadAsync( () => new PersonLines( Files, banks ) );
	}

	void AddRig( MountContext context, Rig rig )
	{
		context.Add( ResourceType.AnimationSkeleton, $"rigs/{rig.Id}/skeleton", new RigSkeleton( rig ) );
		foreach ( var clip in CreatureKind.ClipsOf( rig ) )
			context.Add( ResourceType.AnimationClip, $"rigs/{rig.Id}/{Rig.Name( clip )}", new RigClip( rig, clip ) );
		context.Add( ResourceType.AnimationGraph, $"rigs/{rig.Id}/moves", new RigGraph( rig ) );
	}

	readonly ConcurrentDictionary<string, ClipSource> clips = new();

	/// <summary>An animation as read from the game, or the one that was read ahead. Any thread.</summary>
	internal ClipSource GetClip( Rig rig, string clip )
		=> clips.TryRemove( ClipUri( rig, clip ), out var ready ) ? ready : GetSource( rig ).ReadClip( Files, clip );

	/// <summary>Reads an animation ahead of its use. Any thread.</summary>
	internal ClipSource PrepareClip( Rig rig, string clip )
	{
		var source = GetSource( rig ).ReadClip( Files, clip );
		if ( source is not null )
			clips[ClipUri( rig, clip )] = source;
		return source;
	}

	readonly ConcurrentDictionary<MaterialKey, TyphonMaterial.Prepared> materials = new();

	/// <summary>Reads a material's textures ahead of its use. Any thread.</summary>
	internal bool PrepareMaterial( MaterialKey key )
	{
		if ( !materials.ContainsKey( key ) )
			materials[key] = TyphonMaterial.Prepare( this, key );
		return true;
	}

	internal TyphonMaterial.Prepared TakePrepared( MaterialKey key ) => materials.TryRemove( key, out var prepared ) ? prepared : null;

	readonly Dictionary<string, Lazy<TextureData>> reading = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<TextureData, Texture> textures = new( ReferenceEqualityComparer.Instance );

	/// <summary>Reads a texture once, however many materials have it. Any thread.</summary>
	internal TextureData ReadTexture( string key, Func<TextureData> read )
	{
		Lazy<TextureData> texture;
		lock ( reading )
		{
			if ( !reading.TryGetValue( key, out texture ) )
				reading[key] = texture = new Lazy<TextureData>( () =>
				{
					if ( read() is not { } made )
						return null;
					made.Again = read;
					return made;
				} );
		}
		return texture.Value;
	}

	/// <summary>Main thread only.</summary>
	internal Texture UseTexture( TextureData data )
	{
		if ( data is null )
			return null;
		if ( !textures.TryGetValue( data, out var texture ) || !texture.IsValid() )
			textures[data] = texture = data.Create();
		return texture;
	}

	// Raise this when these come out differently, so that ones made before aren't used
	const int TextureVersion = 1;

	/// <summary>A texture that takes a while to make, or as it was made the last time. Any thread.</summary>
	internal TextureData Remember( string key, Func<TextureData> make )
	{
		if ( Recall( key ) is { } known )
			return known;
		if ( make() is not { } made )
			return null;
		var cacheKey = $"{Id}-surface-v{TextureVersion}/{key}";
		try
		{
			var stream = new MemoryStream();
			using ( var writer = new BinaryWriter( stream ) )
			{
				writer.Write( cacheKey );
				writer.Write( made.Name );
				writer.Write( made.Width );
				writer.Write( made.Height );
				writer.Write( made.Mips );
				writer.Write( made.Data.Length );
				writer.Write( made.Data );
			}
			FileSystem.Cache?.Set( cacheKey, stream.ToArray() );
		}
		catch ( Exception )
		{
			// No room, or another thread is at it: it's only there to save time
		}
		return made;
	}

	/// <summary>A texture as it was made some other time, or null when it never was. Any thread.</summary>
	internal TextureData Recall( string key )
	{
		var cache = FileSystem.Cache;
		var cacheKey = $"{Id}-surface-v{TextureVersion}/{key}";
		try
		{
			if ( cache != null && cache.TryGet( cacheKey, out var stored ) && stored != null )
			{
				using var reader = new BinaryReader( new MemoryStream( stored ) );
				// It says whose it is, in case two keys ever share a file
				if ( reader.ReadString() == cacheKey )
				{
					var name = reader.ReadString();
					int width = reader.ReadInt32(), height = reader.ReadInt32(), mips = reader.ReadInt32(), length = reader.ReadInt32();
					var data = reader.ReadBytes( length );
					if ( data.Length == length )
						return new TextureData( name, ImageFormat.BC7, width, height, mips, data );
				}
			}
		}
		catch ( Exception )
		{
			// Can't be read, so it's made again
		}
		return null;
	}

	Task<SoundShelf> sounds;

	/// <summary>The game's sounds, or null when they can't be read.</summary>
	internal Task<SoundShelf> GetSounds() => sounds ??= LoadSounds();

	async Task<SoundShelf> LoadSounds()
	{
		try
		{
			var banks = await GameTask.RunInThreadAsync( () => new SoundBanks( Files ) );
			await GameTask.MainThread();
			return new SoundShelf( banks );
		}
		catch ( OperationCanceledException )
		{
			// Someone left a game just then. They can be read the next time
			sounds = null;
			return null;
		}
		catch ( Exception e )
		{
			await GameTask.MainThread();
			Log.Warning( $"Prey: no sounds: {e.Message}" );
			return null;
		}
	}

	readonly Dictionary<string, Task<TyphonAssets>> assets = new();

	/// <summary>Everything a creature needs to be in a scene. The slow parts are done on other threads.</summary>
	internal Task<TyphonAssets> GetAssets( CreatureKind kind )
	{
		if ( !assets.TryGetValue( kind.Id, out var task ) || task.IsFaulted || task.IsCanceled )
			assets[kind.Id] = task = TyphonAssets.Load( this, kind );
		return task;
	}

	Task<RobotLines> lines;

	/// <summary>What the game's robots say, and when. Read once, by another thread.</summary>
	internal Task<RobotLines> GetLines() => lines ??= LoadLines();

	async Task<RobotLines> LoadLines()
	{
		// Only what there's a recording of
		var banks = (await GetSounds())?.Banks;
		return banks is null ? null : await GameTask.RunInThreadAsync( () => new RobotLines( Files, banks ) );
	}

	readonly Dictionary<string, Task<RigAssets>> rigAssets = new();

	/// <summary>The animations of a rig, which several kinds may share.</summary>
	internal Task<RigAssets> GetAssets( Rig rig )
	{
		if ( !rigAssets.TryGetValue( rig.Id, out var task ) || task.IsFaulted || task.IsCanceled )
			rigAssets[rig.Id] = task = RigAssets.Load( this, rig );
		return task;
	}
}
