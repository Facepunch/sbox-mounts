using System;

namespace Quake;

internal sealed record MonsterDefinition( string ClassName, string Model, string Path, Func<string, ResourceLoader<GameMount>> Create )
{
	private static readonly MonsterDefinition[] Stock =
	[
		new( "monster_shambler", "progs/shambler.mdl", "npcs/shambler.prefab", game => new ShamblerPrefab( game ) ),
		new( "monster_super_shambler", "progs/shambler_blood.mdl", "npcs/super_shambler.prefab", game => new ShamblerPrefab( game, super: true ) ),
		new( "monster_boss", "progs/boss.mdl", "npcs/chthon.prefab", game => new ChthonPrefab( game ) ),
		new( "monster_oldone", "progs/oldone.mdl", "npcs/shub_niggurath.prefab", game => new OldOnePrefab( game ) ),
		new( "monster_army", GruntPrefab.ModelFile, GruntPrefab.Prefab, game => new GruntPrefab( game ) ),
		new( "monster_hell_knight", "progs/hknight.mdl", "npcs/death_knight.prefab", game => new DeathKnightPrefab( game ) ),
		new( "monster_knight", KnightPrefab.ModelFile, KnightPrefab.Prefab, game => new KnightPrefab( game ) ),
		new( "monster_fish", "progs/fish.mdl", "npcs/rotfish.prefab", game => new RotfishPrefab( game ) ),
		new( "monster_tarbaby", "progs/tarbaby.mdl", "npcs/spawn.prefab", game => new SpawnPrefab( game ) ),
		new( "monster_shalrath", "progs/shalrath.mdl", "npcs/vore.prefab", game => new VorePrefab( game ) ),
		new( "monster_wizard", "progs/wizard.mdl", "npcs/scrag.prefab", game => new ScragPrefab( game ) ),
		new( "monster_demon1", "progs/demon.mdl", "npcs/fiend.prefab", game => new FiendPrefab( game ) ),
		new( "monster_zombie", "progs/zombie.mdl", "npcs/zombie.prefab", game => new ZombiePrefab( game ) ),
		new( "monster_ogre", "progs/ogre.mdl", "npcs/ogre.prefab", game => new OgrePrefab( game ) ),
		new( "monster_enforcer", "progs/enforcer.mdl", "npcs/enforcer.prefab", game => new EnforcerPrefab( game ) ),
		new( "monster_dog", "progs/dog.mdl", "npcs/dog.prefab", game => new DogPrefab( game ) )
	];

	internal static readonly Dictionary<string, MonsterDefinition> ByClass = Stock
		.Concat( Mods.Hipnotic.Monsters.Types ).Concat( Mods.Rogue.Monsters.Types ).Concat( Mods.Mg3.Monsters.Types )
		.ToDictionary( monster => monster.ClassName, StringComparer.Ordinal );
}
