namespace Quake.Mods.Rogue;

internal static class Monsters
{
	internal static readonly MonsterDefinition[] Types =
	[
		new( "monster_dragon", "progs/dragon.mdl", "npcs/dragon.prefab", game => new DragonPrefab( game ) ),
		new( "monster_super_wrath", "progs/s_wrath.mdl", "npcs/overlord.prefab", game => new WrathPrefab( game, true ) ),
		new( "monster_wrath", "progs/wrath.mdl", "npcs/wrath.prefab", game => new WrathPrefab( game ) ),
		new( "monster_lava_man", "progs/lavaman.mdl", "npcs/lava_man.prefab", game => new LavaManPrefab( game ) ),
		new( "monster_sword", "progs/sword.mdl", "npcs/phantom_swordsman.prefab", game => new PhantomSwordsmanPrefab( game ) ),
		new( "monster_eel", "progs/eel2.mdl", "npcs/eel.prefab", game => new EelPrefab( game ) ),
		new( "monster_mummy", "progs/mummy.mdl", "npcs/mummy.prefab", game => new MummyPrefab( game ) )
	];
}
