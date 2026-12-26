namespace ModernWarfareTwo;

/// <summary>
/// One page of the spawn menu. Sandbox makes a single page for each mounted game, so everything the players can hold is
/// listed by small mounts of its own, which only point to what <see cref="GameMount"/> has.
/// </summary>
public abstract class Shelf : BaseGameMount
{
	const string WeaponTag = "weapon";

	public sealed override long? SteamAppId => GameMount.AppId;

	protected sealed override void Initialize( InitializeContext context ) => IsInstalled = context.IsAppInstalled( GameMount.AppId );

	/// <remarks>Can't wait for the game here. <see cref="ShelfSystem"/> comes back once that is there.</remarks>
	protected sealed override Task Mount( MountContext context )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true, IsIndexed: true } game ) return Task.CompletedTask;
		var things = Fill( game ).ToArray();
		// Its files were read again meanwhile, so some could be missing
		if ( !game.IsIndexed ) return Task.CompletedTask;
		foreach ( var (path, prefab) in things )
		{
			prefab.Tags.Add( WeaponTag );
			context.Add( ResourceType.PrefabFile, path, prefab );
		}
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>Everything on it.</summary>
	private protected abstract IEnumerable<(string Path, ResourceLoader Prefab)> Fill( GameMount game );

	private protected static IEnumerable<(string, ResourceLoader)> Guns( GameMount game, GunShelfKind shelf ) =>
		game.Guns.Where( x => x.Shelf == shelf ).OrderBy( x => x.Title ).Select( x => (x.PrefabPath, (ResourceLoader)new GunPrefab( x )) );
}

/// <summary>Which page of the spawn menu a gun is on.</summary>
enum GunShelfKind { None, Guns, Attachments, Launchers, Grenades, Knives }

public sealed class GunShelf : Shelf
{
	public const string Id = "mw2_guns";
	public override string Ident => Id;
	public override string Title => "Modern Warfare 2 - Guns";
	private protected override IEnumerable<(string, ResourceLoader)> Fill( GameMount game ) => Guns( game, GunShelfKind.Guns );
}

/// <summary>The same guns with sights, silencers, grips and grenade launchers.</summary>
public sealed class AttachmentShelf : Shelf
{
	public const string Id = "mw2_attachments";
	public override string Ident => Id;
	public override string Title => "Modern Warfare 2 - Attachments";
	private protected override IEnumerable<(string, ResourceLoader)> Fill( GameMount game ) => Guns( game, GunShelfKind.Attachments );
}

public sealed class LauncherShelf : Shelf
{
	public const string Id = "mw2_launchers";
	public override string Ident => Id;
	public override string Title => "Modern Warfare 2 - Launchers";
	private protected override IEnumerable<(string, ResourceLoader)> Fill( GameMount game ) => Guns( game, GunShelfKind.Launchers );
}

public sealed class GrenadeShelf : Shelf
{
	public const string Id = "mw2_grenades";
	public override string Ident => Id;
	public override string Title => "Modern Warfare 2 - Grenades";
	private protected override IEnumerable<(string, ResourceLoader)> Fill( GameMount game ) => Guns( game, GunShelfKind.Grenades );
}

public sealed class KnifeShelf : Shelf
{
	public const string Id = "mw2_melee";
	public override string Ident => Id;
	public override string Title => "Modern Warfare 2 - Melee";
	private protected override IEnumerable<(string, ResourceLoader)> Fill( GameMount game ) => Guns( game, GunShelfKind.Knives );
}

/// <summary>Whoever has the game mounted gets the pages as well, without having to turn on each of them.</summary>
[Hide]
public sealed class ShelfSystem : GameObjectSystem<ShelfSystem>
{
	static string[] All => [GunShelf.Id, AttachmentShelf.Id, LauncherShelf.Id, GrenadeShelf.Id, KnifeShelf.Id];

	const int MostTries = 10;

	/// <summary>How often each page was filled again, as an installation can have nothing for it.</summary>
	readonly Dictionary<string, int> _tries = [];
	RealTimeUntil _next;
	bool _busy;

	public ShelfSystem( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Tend, "Modern Warfare 2 spawn menu" );

	void Tend()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || _busy || !_next ) return;
		_next = 1;
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not { IsMounted: true } || !All.Any( IsMissing ) ) return;
		_ = Mount();
	}

	/// <summary>Whether a page failed, or was filled before the game's files were there.</summary>
	bool IsMissing( string id ) => _tries.GetValueOrDefault( id ) < MostTries && Sandbox.Mounting.Directory.Get( id ) is { } page && (!page.IsMounted || page.IsIndexed && page.Resources.Count == 0);

	async Task Mount()
	{
		_busy = true;
		try
		{
			// Being turned on doesn't mean that its files have been read
			if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is { IsIndexed: false } game ) await game.PrepareAsync();
			foreach ( var id in All.Where( IsMissing ).ToArray() )
			{
				_tries[id] = _tries.GetValueOrDefault( id ) + 1;
				// Gives nothing back for those that failed
				await Sandbox.Mounting.Directory.Mount( id );
				if ( Sandbox.Mounting.Directory.Get( id ) is not { } page ) continue;
				await page.PrepareAsync();
				// Once it failed, only this makes it try again
				if ( IsMissing( id ) ) await page.RefreshInternal();
				else _tries.Remove( id );
			}
		}
		finally
		{
			_busy = false;
		}
	}
}
