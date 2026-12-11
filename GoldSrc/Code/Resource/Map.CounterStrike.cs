using GoldSrc.Bsp;
using GoldSrc.CounterStrike;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private bool TrySpawnArmoury( Entity entity )
	{
		if ( Host is not CounterStrikeGameMount || entity.ClassName != "armoury_entity" ) return false;

		// Armoury item indices are stored in the BSP and differ from the weapon IDs.
		var (name, reserve) = entity.GetInt( "item" ) switch
		{
			0 => ("mp5navy", 60),
			1 => ("tmp", 60),
			2 => ("p90", 50),
			3 => ("mac10", 60),
			4 => ("ak47", 60),
			5 => ("sg552", 60),
			6 => ("m4a1", 60),
			7 => ("aug", 60),
			8 => ("scout", 30),
			9 => ("g3sg1", 30),
			10 => ("awp", 20),
			11 => ("m3", 24),
			12 => ("xm1014", 24),
			13 => ("m249", 60),
			14 => ("flashbang", 0),
			15 => ("hegrenade", 0),
			18 => ("smokegrenade", 0),
			_ => (null, 0)
		};
		if ( name is null ) return false;

		var path = $"mount://{Host.Ident}/entities/items/weapon_{name}.prefab";
		var prefab = GameObject.GetPrefab( path );
		if ( prefab?.GetComponent<SkinnedModelRenderer>( true ) is not { Model: { IsError: false } model } ) return false;

		var go = new GameObject( false, EntityName( entity ) )
		{
			NetworkMode = NetworkMode.Object,
			WorldTransform = new Transform( entity.Origin, entity.Rotation )
		};
		go.AddComponent<ModelRenderer>().Model = model;
		var trigger = go.AddComponent<BoxCollider>();
		trigger.Center = Vector3.Up * 8;
		trigger.Scale = new Vector3( 32, 32, 16 );
		trigger.IsTrigger = true;
		var pickup = go.AddComponent<ArmouryPickup>();
		pickup.TargetName = entity.TargetName;
		pickup.Weapon = path;
		pickup.Count = System.Math.Max( 1, entity.GetInt( "count" ) );
		pickup.ReserveRounds = reserve;
		RegisterTarget( entity, pickup, null, null, null, nameof( MapEntity.Kill ) );
		go.Enabled = true;
		return true;
	}
}
