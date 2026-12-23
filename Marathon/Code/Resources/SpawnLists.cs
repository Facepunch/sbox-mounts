using System.Text.Json;

namespace Marathon;

/// <summary>
/// Two lists for the spawn menu's Spawnlists tab: every weapon with its skins under its own heading, and the enemies by
/// kind. The menu's own tabs for weapons and NPCs show what a mounted game brings as one plain grid without headings.
/// A spawnlist is a resource of the sandbox game, which a mount can't name in code: it is made by name and filled from JSON.
/// </summary>
internal sealed class SpawnListLoader( string title, string icon, int order, Func<MarathonMount, List<(string Heading, string Title, string Path)>> items ) : ResourceLoader<MarathonMount>
{
	protected override object Load()
	{
		if ( Sandbox.Game.TypeLibrary.GetType( SpawnLists.TypeName ) is null ) return null;
		var rows = new List<object>();
		foreach ( var group in items( Host ).GroupBy( x => x.Heading ).OrderBy( g => g.Key == "Unidentified" ).ThenBy( g => g.Key, StringComparer.OrdinalIgnoreCase ) )
		{
			rows.Add( new { Kind = "Title", Title = group.Key } );
			foreach ( var item in group ) rows.Add( new { Kind = "Item", Ident = $"mountprefab:{item.Path}", item.Title } );
		}
		var list = Sandbox.Game.TypeLibrary.Create<GameResource>( SpawnLists.TypeName );
		list.LoadFromJson( JsonSerializer.Serialize( new { Title = title, Icon = icon, RequiredMount = "marathon", Order = order, Items = rows } ) );
		return list;
	}
}

/// <summary>Has the lists ready in every scene: the menu only shows those that are loaded.</summary>
public sealed class SpawnLists : GameObjectSystem<SpawnLists>
{
	internal const string TypeName = "SpawnlistResource";
	static readonly string[] Paths = ["spawnlists/marathon_weapons.spawn", "spawnlists/marathon_npcs.spawn"];

	public SpawnLists( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Offer, "MarathonSpawnLists" );

	internal static void Register( MountContext context )
	{
		context.Add( ResourceType.GameResource, Paths[0], new SpawnListLoader( "Marathon Weapons", "target", 900, m => m.WeaponItems ) );
		context.Add( ResourceType.GameResource, Paths[1], new SpawnListLoader( "Marathon NPCs", "smart_toy", 901, m => m.EnemyItems ) );
	}

	RealTimeUntil _next;

	void Offer()
	{
		if ( !_next ) return;
		_next = 1;
		if ( MarathonMount.Current is not { IsMounted: true } || Sandbox.Game.TypeLibrary.GetType( TypeName ) is null ) return;
		foreach ( var path in Paths )
			if ( !ResourceLibrary.TryGet<GameResource>( $"mount://marathon/{path}", out _ ) ) _ = ResourceLibrary.LoadAsync<GameResource>( $"mount://marathon/{path}" );
	}
}
