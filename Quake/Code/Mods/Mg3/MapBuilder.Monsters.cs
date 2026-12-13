namespace Quake;

partial class MapBuilder
{
	private readonly bool mg3Campaign = string.Equals( System.IO.Path.GetFileName( PakDir ), "mg3", System.StringComparison.OrdinalIgnoreCase );

	private void FilterMonster( BSP.Entity entity, Component actor )
	{
		int excludedCounts = (entity.SpawnFlags >> 18) & 31;
		if ( !mg3Campaign || excludedCounts == 0 ) return;
		var filter = campaign.GetOrAddComponent<Mods.Mg3.MonsterFilter>();
		filter.Entries.Add( new() { Actor = actor, ExcludedCounts = excludedCounts } );
	}

	private void AddTriggeredMonster( BSP.Entity entity, Monster monster, GameObject world )
	{
		var spot = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		monster.GameObject.SetParent( spot, true );
		monster.GameObject.Enabled = false;
		var spawn = spot.AddComponent<Mods.Mg3.MonsterSpawn>();
		spawn.Monster = monster;
		int flags = entity.SpawnFlags;
		spawn.WakeOnArrival = (flags & 8) != 0;
		if ( (flags & 16) != 0 )
		{
			spawn.Colors = TeleportColors();
			spawn.Sounds = TeleportSounds();
		}
		RegisterInput( entity.TargetName, spawn, nameof( spawn.Activate ), passUser: true );
	}
}
