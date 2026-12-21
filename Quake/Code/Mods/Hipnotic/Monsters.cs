namespace Quake.Mods.Hipnotic;

internal static class Monsters
{
	internal static readonly MonsterDefinition[] Types =
	[
		new( "monster_armagon", "progs/armalegs.mdl", "npcs/armagon.prefab", game => new ArmagonPrefab( game ) ),
		new( "monster_scourge", "progs/scor.mdl", "npcs/scourge.prefab", game => new ScourgePrefab( game ) ),
		new( "monster_gremlin", "progs/grem.mdl", "npcs/gremlin.prefab", game => new GremlinPrefab( game ) )
	];
}
