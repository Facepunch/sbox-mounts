using GoldSrc.HalfLife;

namespace GoldSrc.HalfLifeMMod;

[Title( "Zombie" ), Category( "Half-Life: MMod" )]
[NpcDefinition( "monster_zombie", "zombie", MonsterClass.AlienMonster, 50, 16, 72, 85,
	Mount = "hl1mmod", Attack = NpcAttack.Melee, Damage = 20, Range = 64, Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class MModZombie : Zombie;

[Title( "Security Guard Zombie" ), Category( "Half-Life: MMod" )]
[NpcDefinition( "monster_zombie_guard", "zombie", MonsterClass.AlienMonster, 50, 16, 72, 85,
	Mount = "hl1mmod", DefaultBody = 1, Attack = NpcAttack.Melee, Damage = 20, Range = 64, Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class MModSecurityZombie : Zombie;

[Title( "Grunt Zombie" ), Category( "Half-Life: MMod" )]
[NpcDefinition( "monster_zombie_grunt", "zombie", MonsterClass.AlienMonster, 75, 16, 72, 85,
	Mount = "hl1mmod", DefaultBody = 2, Attack = NpcAttack.Melee, Damage = 20, Range = 64, Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class MModGruntZombie : Zombie;
