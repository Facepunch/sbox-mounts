namespace Quake;

partial class MapBuilder
{
	private void AddGravityWell( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var well = go.AddComponent<Mods.Hipnotic.GravityWell>();
		well.Core = go.AddComponent<BoxCollider>();
		well.Core.IsTrigger = true;
		well.Core.Scale = new Vector3( 32 );
		well.Strength = entity.GetNonZeroFloat( "speed", 210 );
		well.Radius = entity.GetNonZeroFloat( "distance", 600 );
		well.Damage = entity.GetNonZeroFloat( "dmg", 10000 );
		well.Limit = entity.GetInt( "count" );
		var flags = entity.SpawnFlags;
		well.PullMonsters = (flags & 1) != 0;
		well.Underwater = (flags & 2) != 0;
		RegisterRemoval( entity.TargetName, well );
	}
}
