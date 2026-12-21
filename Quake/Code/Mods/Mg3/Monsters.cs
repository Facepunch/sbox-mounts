namespace Quake.Mods.Mg3;

internal static class Monsters
{
	internal static readonly MonsterDefinition[] Types =
	[
		new( "monster_ranged_knight", "progs/rknight.mdl", "npcs/ranged_knight.prefab", game => new RangedKnightPrefab( game ) ),
		new( "monster_orb", "progs/teleporter_eye_blink.mdl", "npcs/orb.prefab", game => new OrbPrefab( game ) ),
		new( "monster_ogre_rocket", "progs/ogre_rocket.mdl", "npcs/rocket_ogre.prefab", game => new RocketOgrePrefab( game ) ),
		new( "monster_demodog", "progs/dog_explosive.mdl", "npcs/demodog.prefab", game => new DemodogPrefab( game ) )
	];
}
