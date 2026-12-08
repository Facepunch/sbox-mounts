using Doom.LegacyOfRust;

namespace Doom;

partial class ThingPrefabLoader
{
	private bool ConfigureLegacyMonster( GameObject go, Monster monster, float scale, float sightRange )
	{
		switch ( monster )
		{
			case Mindweaver:
				ConfigureSpider( go, monster, scale, sightRange, true, "Mindweaver", "DSCSPSIT", "DSCSPDTH" );
				break;
			case Shocktrooper:
				ConfigureVolley<ShocktrooperRifle>( go, monster, scale, sightRange, "Shocktrooper", null, "DSPPOPAI", "DSPPODTH", 30, "Plasma rifle", Projectile.Plasma, 28 );
				break;
			case Tyrant:
				ConfigureVolley<CyberdemonLauncher>( go, monster, scale, sightRange, "Tyrant", "DSTYRSIT", "DSDMPAIN", "DSTYRDTH", 20, "Rocket launcher", Projectile.Rocket, 66 );
				break;
			case Ghoul:
			case Vassago:
				bool ghoul = monster is Ghoul;
				monster.DisplayName = ghoul ? "Ghoul" : "Vassago";
				monster.PainChance = ghoul ? 128 : 100;
				monster.AlertSounds = LoadSounds( ghoul ? "DSGHLSIT" : "DSVASSIT" );
				monster.PainSound = LoadSound( ghoul ? "DSGHLPAI" : "DSVASPAI" );
				monster.DeathSound = LoadSound( ghoul ? "DSGHLDTH" : "DSVASDTH" );
				var fire = new GameObject( go, true, ghoul ? "Fireball" : "Flame" ).AddComponent<BeastAttack>();
				fire.ProjectilePath = Host.ThingPrefab( stack, ghoul ? Projectiles.GhoulBall.Id : Projectiles.VassagoFlame.Id );
				if ( !ghoul ) fire.AttackSound = LoadSound( "DSVASATK" );
				fire.DamageStep = fire.DamageRolls = 0;
				FinishBeastAttack( monster, fire, scale, sightRange, ghoul ? 16 : 24, ghoul ? 8 : 16, ghoul ? 24 : 32 );
				break;
			case Banshee banshee:
				banshee.DisplayName = "Banshee";
				banshee.UnitScale = scale;
				banshee.PainChance = 64;
				banshee.AlertSounds = LoadSounds( "DSBANACT" );
				banshee.PainSound = LoadSound( "DSBANPAI" );
				banshee.DeathSound = LoadSound( "DSBANDTH" );
				var attack = new GameObject( go, true, "Detonate" ).AddComponent<BansheeAttack>();
				attack.UsesAmmo = attack.UsesClips = false;
				attack.Npc = new() { MaxRange = 64 * scale, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
				banshee.Weapon = attack;
				break;
			default:
				return false;
		}
		return true;
	}
}
