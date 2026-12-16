using System.Numerics;

namespace Unity;

/// <summary>Registers the assets in a Unity game's data folder. Each game gives its own id, folder and materials.</summary>
public abstract class GameMount : BaseGameMount
{
	protected abstract long AppId { get; }

	/// <summary>The folder with the game's serialized files, next to its executable.</summary>
	protected abstract string DataFolder { get; }

	public override long? SteamAppId => AppId;

	internal UnityData Data { get; private set; }
	internal VorbisHeaders VorbisHeaders { get; private set; }

	BaseFileSystem files;
	readonly Dictionary<ObjectRef, string> paths = [];
	readonly Dictionary<ObjectRef, ModelPlacement> models = [];
	readonly Dictionary<ObjectRef, string> shaders = [];
	readonly HashSet<string> used = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The model made from a game object, and the scale it was made with.</summary>
	internal readonly record struct ModelPlacement( string Path, Vector3 Scale );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		files = context.GetFileSystem( AppId );
		IsInstalled = files is not null && files.FileExists( $"{DataFolder}/globalgamemanagers" );
	}

	protected override void Shutdown()
	{
		Data?.Dispose();
		Data = null;
		VorbisHeaders = null;
		paths.Clear();
		models.Clear();
		shaders.Clear();
		used.Clear();
	}

	protected override Task Mount( MountContext context )
	{
		if ( files is null ) return Task.CompletedTask;

		Data = new( name => files.OpenRead( $"{DataFolder}/{name}" ), name => files.FileExists( $"{DataFolder}/{name}" ) );
		VorbisHeaders = new( () => files.ReadAllBytes( "UnityPlayer.dll" ).ToArray() );

		var managers = Data.File( "globalgamemanagers" );
		var scenes = managers.All( ClassId.BuildSettings ).First().Open() is var settings ? settings.Array( settings.String ) : [];
		ReadShaderNames( managers.All( ClassId.ScriptMapper ).First().Open() );

		string[] shared = ["globalgamemanagers.assets", "resources.assets", .. scenes.Select( ( _, i ) => $"sharedassets{i}.assets" )];
		var assets = shared.Select( Data.File ).Where( f => f is not null ).ToArray();
		var levels = scenes.Select( ( _, i ) => Data.File( $"level{i}" ) ).ToArray();
		var preloaded = assets.Concat( levels ).Where( f => f is not null ).Select( f => f.Preload() ).ToList();
		try
		{
			foreach ( var file in assets ) AddAssets( context, file );

			// Prefabs come first, so that models get their names and scales from them rather than from a copy in a level.
			var known = new Dictionary<string, ModelPlacement>();
			foreach ( var file in assets ) AddModels( context, new( file ), known, true );
			for ( int i = 0; i < levels.Length; i++ )
			{
				if ( levels[i] is null ) continue;
				var graph = new SceneGraph( levels[i] );
				AddModels( context, graph, known, false );
				var name = Path.GetFileNameWithoutExtension( scenes[i] );
				if ( IsMap( name ) ) context.Add( ResourceType.Scene, $"maps/{name}", new MapLoader( graph, levels[i], MapTitle( name ) ) );
			}
		}
		finally
		{
			foreach ( var file in preloaded ) file.Dispose();
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	void ReadShaderNames( ObjectReader reader )
	{
		for ( int i = reader.Count(); i > 0; i-- )
		{
			var shader = reader.Reference();
			var name = reader.String();
			if ( !shader.IsNull ) shaders[shader] = name;
		}
	}

	void AddAssets( MountContext context, SerializedFile file )
	{
		foreach ( var (id, info) in file.Objects )
		{
			var asset = new ObjectRef( file, id );
			(ResourceType Type, string Folder, string Extension, ResourceLoader Loader) entry = info.Class switch
			{
				ClassId.Texture2D or ClassId.Cubemap when TextureData.HasPixels( asset ) => (ResourceType.Texture, "textures", "vtex", new TextureLoader( asset )),
				ClassId.Material => (ResourceType.Material, "materials", "vmat", new MaterialLoader( asset )),
				ClassId.AudioClip => (ResourceType.Sound, "sounds", "vsnd", new SoundLoader( asset )),
				_ => default
			};
			if ( entry.Loader is null ) continue;

			var path = UniquePath( entry.Folder, asset.Name, id );
			context.Add( entry.Type, path, entry.Loader );
			paths[asset] = $"mount://{Ident}/{path}.{entry.Extension}";
		}
	}

	void AddModels( MountContext context, SceneGraph graph, Dictionary<string, ModelPlacement> known, bool arePrefabs )
	{
		foreach ( var root in graph.Roots )
		{
			if ( !arePrefabs && !root.IsActive ) continue;
			foreach ( var source in ModelSource.Find( this, root, arePrefabs ) )
			{
				var key = source.Key;
				if ( !known.TryGetValue( key, out var placement ) )
				{
					var path = UniquePath( source.IsCharacter ? "characters" : "models", ModelName( source.Root.Name ), source.Root.Object.Id );
					context.Add( ResourceType.Model, path, source.IsCharacter ? new CharacterLoader( source ) : new ModelLoader( source, pieces: AddPieces( context, graph, source ) ) );
					known[key] = placement = new( $"mount://{Ident}/{path}.vmdl", source.Scale );
				}
				models[source.Root.Object] = placement;
				AddEntities( context, source.Root, placement.Path );
			}
		}
	}

	/// <summary>Adds what a prop breaks into as models that have their origin where the whole prop has it.</summary>
	string[] AddPieces( MountContext context, SceneGraph graph, ModelSource whole )
	{
		if ( PiecesOf( whole.Root ) is not { IsNull: false } pieces || graph.FromObject( pieces ) is not { } parent
			|| !Matrix4x4.Invert( whole.Root.World, out var inverse ) ) return [];
		inverse *= Matrix4x4.CreateScale( whole.Scale.x, whole.Scale.y, whole.Scale.z );
		var result = new List<string>();
		foreach ( var piece in ModelSource.Find( this, parent, false ) )
		{
			var path = UniquePath( "pieces", ModelName( whole.Root.Name ), piece.Root.Object.Id );
			context.Add( ResourceType.Model, path, new ModelLoader( piece, piece.Root.World * inverse ) { Flags = ResourceFlags.DeveloperOnly } );
			result.Add( $"mount://{Ident}/{path}.vmdl" );
		}
		return [.. result];
	}

	/// <summary>Adds a prefab to the spawn menu, unless there is one with that name.</summary>
	/// <param name="kind">Either "npc" or "item".</param>
	protected void AddEntity( MountContext context, string kind, string name, ResourceLoader loader )
	{
		var path = $"entities/{kind}s/{name}";
		if ( !used.Add( path ) ) return;
		loader.Tags.Add( kind );
		context.Add( ResourceType.PrefabFile, path, loader );
	}

	/// <summary>Copies of an object have a number after their name.</summary>
	protected static string ModelName( string name )
	{
		int end = name.LastIndexOf( " (", StringComparison.Ordinal );
		return end > 0 && name.EndsWith( ')' ) && name[(end + 2)..^1].All( char.IsAsciiDigit ) ? name[..end] : name;
	}

	string UniquePath( string folder, string name, long id )
	{
		name = string.Concat( name.Trim().Select( c => char.IsLetterOrDigit( c ) || c is ' ' or '_' or '-' or '.' or '(' or ')' or '+' ? c : '_' ) );
		if ( name.Length == 0 ) name = "unnamed";
		var path = $"{folder}/{name}";
		if ( used.Add( path ) ) return path;
		path += $"_{(uint)id}";
		for ( int i = 2; !used.Add( path ); i++ ) path = $"{folder}/{name}_{(uint)id}_{i}";
		return path;
	}

	internal string PathOf( ObjectRef asset ) => paths.GetValueOrDefault( asset );
	internal bool TryGetModel( ObjectRef gameObject, out ModelPlacement placement ) => models.TryGetValue( gameObject, out placement );
	internal string ShaderName( ObjectRef shader ) => shaders.GetValueOrDefault( shader, "" );
	internal Texture LoadTexture( ObjectRef texture ) => PathOf( texture ) is { } path ? Texture.Load( path ) : null;
	internal Material LoadMaterial( ObjectRef material ) => PathOf( material ) is { } path ? Material.Load( path ) : null;

	/// <summary>Whether a scene is a place to walk around in, rather than a menu or loading screen.</summary>
	protected virtual bool IsMap( string scene ) => true;
	protected virtual string MapTitle( string scene ) => scene;

	/// <summary>Called for all objects that have a model, to add what players can spawn.</summary>
	private protected virtual void AddEntities( MountContext context, SceneNode node, string model ) { }

	/// <summary>Animations of others that a character can play as well.</summary>
	internal virtual IEnumerable<AnimationData> MoreClips( SceneNode character ) => [];

	/// <summary>The object that holds what a prop breaks into.</summary>
	internal virtual ObjectRef PiecesOf( SceneNode node ) => default;

	/// <summary>Whether players start at an object.</summary>
	internal virtual bool IsPlayerStart( SceneNode node ) => false;

	/// <summary>Layers that the game's camera doesn't draw.</summary>
	internal virtual bool IsHidden( int layer ) => false;

	/// <summary>Materials that only show the game's developers where something is. Scripts hide what has them.</summary>
	internal virtual bool IsMarker( string material ) => false;

	/// <summary>Whether an object's collision only matters to the game, like the borders of where it lets its player go.</summary>
	internal virtual bool IsPassable( SceneNode node ) => false;

	/// <summary>Models of characters that players can spawn, so they aren't placed in maps.</summary>
	internal virtual bool IsNpc( string model ) => false;

	/// <summary>The s&amp;box surface for a physics material.</summary>
	internal virtual string SurfaceName( string material ) => "default";

	internal virtual Material CreateMaterial( string path, MaterialData data ) => StandardMaterial.Create( this, path, data );
}
