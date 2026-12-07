using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class PlayerEquip : MapEntity
{
	public record struct Grant( string Path, int Count );

	[Property] public List<Grant> Equipment { get; set; } = [];
	[Property] public bool UseOnly { get; set; }
	[Property] public bool EquipOnSoloSpawn { get; set; }
	internal bool HasCheckedSpawn( PlayerController player ) => _spawned.Contains( player );
	internal void MarkSpawnChecked( PlayerController player )
	{
		if ( player.IsValid() ) _spawned.Add( player );
	}
	readonly HashSet<PlayerController> _spawned = [];
	TimeUntil _nextCheck;

	internal static PlayerEquip Create( HalfLifeMount mount, Entity entity )
	{
		var equip = MapBuilder.CreatePoint( entity ).AddComponent<PlayerEquip>();
		equip.UseOnly = (entity.SpawnFlags & 1) != 0;
		foreach ( var (key, value) in entity.KeyValues )
		{
			var name = HalfLifeMount.PickupClass( key.Split( '#' )[0].ToLowerInvariant() );
			var path = $"mount://{mount.Ident}/entities/items/{name}.prefab";
			if ( mount.GetByPath( path ) is not (WeaponPickupLoader or AmmoPickupLoader or SuitItemLoader) ) continue;
			int.TryParse( value, out var count );
			equip.Equipment.Add( new( path, System.Math.Max( 1, count ) ) );
			if ( equip.Equipment.Count == 32 ) break;
		}
		return equip;
	}

	protected override void OnFixedUpdate()
	{
		if ( UseOnly || !Networking.IsHost || _nextCheck > 0 ) return;
		_nextCheck = 0.25f;
		_spawned.RemoveWhere( player => !player.IsValid() );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( _spawned.Contains( player ) || !player.GetComponentInChildren<BaseInventoryComponent>().IsValid() ) continue;
			_spawned.Add( player );
			if ( (EquipOnSoloSpawn || !MapState.SoloCampaign) && IsMasterTriggered( player.GameObject ) ) Trigger( player.GameObject );
		}
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !activator.IsValid() || activator.GetComponent<PlayerController>() is not { } player ) return;
		var inventory = player.GetComponentInChildren<BaseInventoryComponent>();
		foreach ( var grant in Equipment )
		{
			var prefab = GameObject.GetPrefab( grant.Path );
			if ( !prefab.IsValid() ) continue;
			var suitItem = prefab.GetComponent<SuitItem>( true ).IsValid();
			for ( int i = 0; i < grant.Count; i++ )
			{
				if ( !suitItem )
				{
					if ( inventory.IsValid() ) inventory.Pickup( prefab );
					continue;
				}
				var item = prefab.Clone( player.WorldTransform, startEnabled: false );
				item.GetComponent<SuitItem>( true ).Collect( player );
				if ( item.IsValid() ) item.Destroy();
			}
		}
	}
}
