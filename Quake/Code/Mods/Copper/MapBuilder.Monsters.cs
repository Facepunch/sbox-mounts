namespace Quake;

partial class MapBuilder
{
	private void AddCopperMonsterSpawn( BSP.Entity entity, string prefab, string monsterClass, GameObject world )
	{
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
		var go = new GameObject( world, true, entity.TargetName ) { WorldTransform = entity.Transform };
		var spawn = go.AddComponent<Mods.Copper.MonsterSpawn>();
		spawn.Map = runes;
		spawn.Level = transition;
		spawn.Prefab = prefab;
		spawn.Skill = skill;
		spawn.Count = entity.GetInt( "count" );
		if ( spawn.Count == 0 || (spawn.Count == -4 && mode != MatchMode.Cooperative) ) spawn.Count = 1;
		if ( transition.IsValid() && spawn.Count > 0 ) transition.TotalMonsters += spawn.Count;
		spawn.Wait = entity.GetFloat( "wait" );
		spawn.Variation = entity.GetFloat( "rand" );
		int flags = entity.SpawnFlags;
		spawn.WaitForClear = (flags & 64) != 0;
		spawn.WakeOnArrival = (flags & 128) != 0;
		if ( (flags & 32) == 0 )
		{
			spawn.Colors = TeleportColors();
			spawn.Sounds = TeleportSounds();
		}
		var relative = entity.GetVector( "rmovedir" );
		spawn.Velocity = relative == Vector3.Zero ? entity.GetVector( "movedir" ) :
			entity.Rotation.Forward * relative.x + entity.Rotation.Right * relative.y + entity.Rotation.Up * relative.z;
		if ( entity.GetString( "target" ) is { Length: > 0 } name && copperCorners.TryGetValue( name, out var route ) )
		{
			spawn.Patrol = route[0];
			if ( monsterClass == "monster_ogre" ) spawn.CornerSound = Host.AssetPath( PakDir, "sound/ogre/ogdrag.wav", "vsnd" );
		}
		go.Scene.NavMesh.IsEnabled = true;
		Wire( entity, action => spawn.OnKilled = action );
		RegisterInput( entity.TargetName, spawn, nameof( spawn.Activate ), true );
		RegisterRemoval( entity.TargetName, spawn );
	}
}
