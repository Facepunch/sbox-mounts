using System.Text;

namespace IWEngine;

/// <summary>What the mounts of all games with this engine have in common. Each game is a small class of its own, so that it's listed by itself.</summary>
public abstract class IWMount : BaseGameMount
{
	private protected BaseFileSystem Files { get; set; }
	readonly Dictionary<string, GameArchive> _archives = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The words of the game, in the language it is installed in.</summary>
	private protected Dictionary<string, string> Texts { get; } = new( StringComparer.OrdinalIgnoreCase );

	internal SoundPlayer Speaker { get; private protected set; }
	internal GameFont Font { get; private protected set; }
	/// <summary>What effects are made of.</summary>
	internal EffectPictures Pictures { get; private protected set; }
	/// <summary>Pictures for the screen.</summary>
	internal HudPictures Icons { get; }

	private protected IWMount() => Icons = new( this );

	internal void LogWarning( string message ) => Log.Warning( message );
	internal void LogInfo( string message ) => Log.Info( message );

	/// <summary>A mounted game, or null.</summary>
	internal static IWMount Of( string id ) => Sandbox.Mounting.Directory.Get( id ) is IWMount { IsMounted: true } game ? game : null;

	/// <summary>The resource behind a path such as "mount://cod4/models/common/thing.vmdl", or null.</summary>
	internal static ResourceLoader Find( string path )
	{
		const string start = "mount://";
		if ( path?.StartsWith( start ) != true || path.IndexOf( '/', start.Length ) is not (> 0 and var end) ) return null;
		return Sandbox.Mounting.Directory.Get( path[start.Length..end] )?.GetByPath( path );
	}

	/// <summary>Mount a game and read its files, or null without the game. s&amp;box calls it mounted before it has read anything.</summary>
	private protected static async Task<T> ReadyAsync<T>( string id ) where T : IWMount
	{
		await Sandbox.Mounting.Directory.Mount( id );
		if ( Sandbox.Mounting.Directory.Get( id ) is not T { IsMounted: true } game ) return null;
		if ( !game.IsIndexed ) await game.PrepareAsync();
		return game is { IsMounted: true, IsIndexed: true } ? game : null;
	}

	/// <summary>Sandbox lists everything with its tag on this game's page of the spawn menu.</summary>
	private protected static void AddPrefab( MountContext context, string path, ResourceLoader prefab, string tag )
	{
		prefab.Tags.Add( tag );
		context.Add( ResourceType.PrefabFile, path, prefab );
	}

	/// <summary>Let people choose where matches of this game start.</summary>
	private protected static void AddStartPoints( MountContext context ) => AddPrefab( context, "entities/spawn_point.prefab", new StartPoint.Prefab( "Spawn Point", true, false ), "item" );

	/// <summary>Look through the archives of a folder. Later ones replace files of earlier ones.</summary>
	/// <param name="first">Those that come before all others.</param>
	/// <param name="ending">What their names end with.</param>
	/// <param name="into">Where to list what's in them, or null for the game's own files.</param>
	private protected void OpenArchives( string folder, Func<string, bool> first = null, string ending = ".iwd", Dictionary<string, GameArchive> into = null )
	{
		foreach ( var file in Files.FindFile( folder, $"*{ending}" ).Select( Path.GetFileName ).OrderBy( x => first?.Invoke( x ) != true ).ThenBy( x => x, StringComparer.OrdinalIgnoreCase ).ToArray() )
			try
			{
				var archive = new GameArchive( () => Files.OpenRead( $"{folder}/{file}" ) );
				foreach ( var path in archive.Files.Where( x => !x.EndsWith( '/' ) ) ) (into ?? _archives)[path] = archive;
			}
			catch ( InvalidDataException e ) { Log.Warning( $"Couldn't read {file}: {e.Message}" ); }
	}

	internal virtual bool HasFile( string path ) => _archives.ContainsKey( path );
	/// <summary>A file of the archives, or null.</summary>
	internal virtual byte[] ReadFile( string path ) => _archives.TryGetValue( path, out var archive ) ? archive.Read( path ) : null;
	/// <summary>The first bytes of a file that isn't packed, or null.</summary>
	private protected byte[] ReadStart( string path, int most ) => _archives.TryGetValue( path, out var archive ) ? archive.ReadStart( path, most ) : null;
	internal string ReadText( string path ) => ReadFile( path ) is { } data ? Encoding.Latin1.GetString( data ) : null;
	internal virtual IEnumerable<string> FilesIn( string start ) => _archives.Keys.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) );
	/// <summary>One of the game's texts by its name, or null.</summary>
	internal string TextOf( string name ) => name is null ? null : Texts.GetValueOrDefault( name );

	internal abstract bool HasEffect( string name );
	/// <summary>Begin an effect that there is.</summary>
	internal abstract LiveEffect StartEffect( EffectSystem system, string name, in EffectStart start );

	/// <summary>How soldiers move with each sort of thing in their hands.</summary>
	internal Dictionary<Hold, SoldierClips> Moves { get; private protected set; } = [];
	/// <summary>How soldiers die, or null when the installation has no animations for that.</summary>
	internal SoldierDeaths Deaths { get; private protected set; }
	/// <summary>Whether they should die like that, and not as ragdolls.</summary>
	internal abstract bool DiesByClip { get; }
	/// <summary>Who a player looks like, or null when it's their own avatar.</summary>
	internal abstract ISoldier SoldierFor( PlayerController player );
	/// <summary>The arms of those who have none of their own.</summary>
	internal abstract string UsualHands { get; }
	/// <summary>What something in the world is made of, by the game's name for it.</summary>
	internal abstract string GroundOf( GameObject thing, Surface surface );
	internal abstract IMatch Match { get; }

	/// <summary>The games in this project.</summary>
	static string[] Ids => [CallOfDuty.GameMount.Id, CallOfDuty2.GameMount.Id, CallOfDuty4.GameMount.Id, ModernWarfare2.GameMount.Id, WorldAtWar.GameMount.Id];
	/// <summary>The match that's going on, or null.</summary>
	internal static IMatch Playing => Ids.Select( x => Of( x )?.Match ).FirstOrDefault( x => x is { IsOn: true } );

	/// <summary>Where a model is mounted, by the game's name for it, or null.</summary>
	internal abstract string FindModel( string name );
	/// <summary>Read a picture by the name of what's painted with it. Null when the installation doesn't have it.</summary>
	internal abstract Pixels? ReadPicture( string name );
	/// <summary>The same as a texture, or null.</summary>
	/// <param name="known">What the engine should know it by.</param>
	internal abstract Texture LoadPicture( string name, string known );

	protected override void Shutdown()
	{
		_archives.Clear();
		Texts.Clear();
		Icons.Forget();
		(Speaker, Font, Pictures, Deaths) = (null, null, null, null);
		Moves = [];
	}
}
