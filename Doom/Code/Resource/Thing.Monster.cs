using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Doom;

partial class ThingPrefabLoader
{
	private SoundEvent[] LoadSounds( params string[] names ) => names.Select( LoadSound ).OfType<SoundEvent>().ToArray();

	private Monster AddMonster( GameObject go, float scale, MonsterDefinition definition )
	{
		go.NetworkMode = NetworkMode.Object;
		go.AddComponent<Rigidbody>().Locking = new() { Pitch = true, Roll = true };
		bool demon = type.Id is 3002 or 58;
		MovementLayer movement;
		if ( definition.Flying )
		{
			FlyingLayer flight = type.Id == 3006 ? go.AddComponent<LostSoulFlight>() : go.AddComponent<FlyingLayer>();
			flight.HoverHeight = 0;
			movement = flight;
		}
		else
		{
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = type.Radius * scale;
			agent.Height = type.Height * scale;
			movement = demon ? go.AddComponent<BiteNavigation>() : go.AddComponent<NavigationLayer>();
		}
		movement.WalkSpeed = movement.RunSpeed = definition.Speed * (35 * scale);
		float sightRange = 2048 * scale;
		var senses = go.AddComponent<SensesLayer>();
		senses.FieldOfView = 180;
		senses.SightRange = sightRange;
		go.AddComponent<BaseNpcInventory>();
		var monster = definition.Create( go );
		if ( Corpse.RaiseSequence( type.Id ).Frames is not null ) monster.RaisePrefab = Host.ThingPrefab( stack, type.Id );
		if ( monster is FloorBoss boss ) boss.ActorId = type.Id;
		monster.MaxHealth = monster.Health = type.Health;
		monster.EyeHeight = type.Height * scale * 0.75f;
		if ( ConfigureLegacyMonster( go, monster, scale, sightRange ) ) return monster;
		if ( monster is ArchVile vile )
		{
			monster.DisplayName = "Arch-vile";
			vile.RaiseSound = LoadSound( "DSSLOP" );
			vile.Reach = type.Radius * scale;
			monster.PainChance = 10;
			monster.AlertSounds = LoadSounds( "DSVILSIT" );
			monster.PainSound = LoadSound( "DSVIPAIN" );
			monster.DeathSound = LoadSound( "DSVILDTH" );
			var attack = new GameObject( go, true, "Fire attack" ).AddComponent<FlameAttack>();
			attack.FirePath = Host.ThingPrefab( stack, FlameAttack.Flame.Id );
			attack.UnitScale = scale;
			attack.AttackSound = LoadSound( "DSVILATK" );
			attack.IgniteSound = LoadSound( "DSFLAMST" );
			attack.CrackleSound = LoadSound( "DSFLAME" );
			attack.BlastSound = LoadSound( "DSBAREXP" );
			EquipAttack( monster, attack, 896 * scale, 94 );
			return monster;
		}
		if ( monster is PainElemental elemental )
		{
			elemental.DisplayName = "Pain Elemental";
			elemental.PainChance = 128;
			elemental.AlertSounds = LoadSounds( "DSPESIT" );
			elemental.PainSound = LoadSound( "DSPEPAIN" );
			elemental.DeathSound = LoadSound( "DSPEDTH" );
			elemental.SoulPath = Host.ThingPrefab( stack, 3006 );
			elemental.UnitScale = scale;
			var spit = new GameObject( go, true, "Lost Soul attack" ).AddComponent<SoulAttack>();
			EquipAttack( elemental, spit, sightRange, 15 );
			return monster;
		}
		if ( monster is LostSoul soul )
		{
			soul.DisplayName = "Lost Soul";
			soul.PainChance = 256;
			soul.PainSound = LoadSound( "DSDMPAIN" );
			soul.DeathSound = LoadSound( "DSFIRXPL" );
			soul.ChargeSound = LoadSound( "DSSKLATK" );
			soul.ChargeSpeed = 20 * 35 * scale;
			var charge = new GameObject( go, true, "Charge" ).AddComponent<SkullCharge>();
			EquipAttack( soul, charge, sightRange, 10 );
			return monster;
		}
		if ( monster is Revenant )
		{
			monster.DisplayName = "Revenant";
			monster.PainChance = 100;
			monster.AlertSounds = LoadSounds( "DSSKESIT" );
			monster.PainSound = LoadSound( "DSPOPAIN" );
			monster.DeathSound = LoadSound( "DSSKEDTH" );
			var attack = new GameObject( go, true, "Fist and launcher" ).AddComponent<RevenantAttack>();
			attack.ProjectilePath = Host.ThingPrefab( stack, Projectile.Tracer.Id );
			attack.MuzzleHeight = 48 * scale;
			attack.SwingSound = LoadSound( "DSSKESWG" );
			attack.ContactSound = LoadSound( "DSSKEPCH" );
			attack.Ballistics = new() { Range = 64 * scale, Radius = 0, Force = 0, Pellets = 1 };
			EquipAttack( monster, attack, sightRange, 30 );
			return monster;
		}
		if ( monster is Spider )
		{
			bool hitscan = monster is SpiderMastermind;
			ConfigureSpider( go, monster, scale, sightRange, hitscan, hitscan ? "Spider Mastermind" : "Arachnotron",
				hitscan ? "DSSPISIT" : "DSBSPSIT", hitscan ? "DSSPIDTH" : "DSBSPDTH" );
			return monster;
		}
		if ( monster is Cyberdemon )
		{
			ConfigureVolley<CyberdemonLauncher>( go, monster, scale, sightRange, "Cyberdemon", "DSCYBSIT", "DSDMPAIN", "DSCYBDTH", 20, "Rocket launcher", Projectile.Rocket, 66 );
			return monster;
		}
		if ( monster is Mancubus )
		{
			ConfigureVolley<MancubusCannons>( go, monster, scale, sightRange, "Mancubus", "DSMANSIT", "DSMNPAIN", "DSMANDTH", 80, "Cannons", Projectile.MancubusBall, 80 );
			return monster;
		}
		if ( monster is Beast )
		{
			var (title, pain, sight, death, step) = type.Id switch
			{
				3005 => ("Cacodemon", 128, "DSCACSIT", "DSCACDTH", 10),
				3001 => ("Imp", 200, "DSBGSIT1", "DSBGDTH1", 3),
				3003 => ("Baron of Hell", 50, "DSBRSSIT", "DSBRSDTH", 10),
				69 => ("Hell Knight", 50, "DSKNTSIT", "DSKNTDTH", 10),
				_ => (type.Id == 58 ? "Spectre" : "Demon", 180, "DSSGTSIT", "DSSGTDTH", 4)
			};
			monster.DisplayName = title;
			monster.PainChance = pain;
			monster.AlertSounds = monster is Imp ? LoadSounds( sight, "DSBGSIT2" ) : LoadSounds( sight );
			monster.PainSound = LoadSound( monster switch { Imp => "DSPOPAIN", _ => "DSDMPAIN" } );
			monster.DeathSound = LoadSound( death );
			var attack = new GameObject( go, true, monster switch { Demon => "Bite", Cacodemon => "Bite and fireball", _ => "Claw and fireball" } ).AddComponent<BeastAttack>();
			if ( demon ) attack.AttackSound = LoadSound( "DSSGTATK" );
			else
			{
				var shot = monster switch { Baron => Projectile.BaronShot, Cacodemon => Projectile.CacodemonBall, _ => Projectile.ImpShot };
				attack.ProjectilePath = Host.ThingPrefab( stack, shot.Id );
				if ( monster is Imp or Baron ) attack.ClawSound = LoadSound( "DSCLAW" );
			}
			attack.DamageStep = step;
			attack.DamageRolls = monster switch { Demon => 10, Cacodemon => 6, _ => 8 };
			FinishBeastAttack( monster, attack, scale, demon ? 64 * scale : sightRange, monster switch { Cacodemon => 15, Imp => 22, _ => 24 }, monster is Cacodemon ? 10 : 16, 32 );
			return monster;
		}

		var npc = (Soldier)monster;
		var (name, drop, delay, frameTics) = type.Id switch
		{
			84 => ("Wolfenstein SS", 2007, 35, 4),
			9 => ("Shotgun Guy", 2001, 30, 10),
			65 => ("Chaingunner", 2002, 4, 4),
			_ => ("Zombieman", 2007, 26, 8)
		};
		npc.DisplayName = name;
		npc.WalkFrameTics = type.Id == 3004 ? 8 : 6;
		npc.PainChance = type.Id == 3004 ? 200 : 170;
		npc.FireFrameTics = frameTics;
		npc.DropPath = Host.ThingPrefab( stack, drop );
		npc.PainSound = LoadSound( "DSPOPAIN" );
		npc.DeathSound = LoadSound( type.Id switch { 84 => "DSSSDTH", 3004 => "DSPODTH1", _ => "DSPODTH2" } );

		npc.AlertSounds = npc is WolfensteinSoldier ? LoadSounds( "DSSSSIT" ) : LoadSounds( "DSPOSIT1", "DSPOSIT2", "DSPOSIT3" );

		var gun = new GameObject( go, true, "Rifle" ).AddComponent<MonsterRifle>();
		gun.UsesAmmo = gun.UsesClips = false;
		gun.PrimaryDelay = delay / 35f;
		gun.AttackSound = LoadSound( type.Id == 3004 ? "DSPISTOL" : "DSSHOTGN" );
		gun.Ballistics = new() { Range = sightRange, Radius = 0, Force = 0, Pellets = type.Id == 9 ? 3 : 1 };
		gun.Npc = type.Id == 65
			? new() { BurstMin = 2, BurstMax = 2, RestMin = 1f / 35, RestMax = 1f / 35, MaxRange = gun.Ballistics.Range }
			: new() { BurstMin = 1, BurstMax = 1, MaxRange = gun.Ballistics.Range };
		npc.Weapon = gun;
		return npc;
	}

	private static void EquipAttack( Monster monster, MonsterAttack attack, float range, int tics, int burst = 1 )
	{
		attack.UsesAmmo = attack.UsesClips = false;
		attack.PrimaryDelay = tics / 35f;
		attack.Npc = new() { MaxRange = range, BurstMin = burst, BurstMax = burst, RestMin = 0, RestMax = 0 };
		monster.Weapon = attack;
	}

	private void ConfigureSpider( GameObject go, Monster monster, float scale, float sightRange, bool chaingun, string title, string alert, string death )
	{
		monster.DisplayName = title;
		monster.PainChance = chaingun ? 40 : 128;
		monster.AlertSounds = LoadSounds( alert );
		monster.PainSound = LoadSound( "DSDMPAIN" );
		monster.DeathSound = LoadSound( death );
		var gunMount = new GameObject( go, true, chaingun ? "Chaingun" : "Plasma gun" );
		var cannon = gunMount.AddComponent<SpiderGun>();
		cannon.Hitscan = chaingun;
		cannon.MuzzleHeight = (chaingun ? type.Height / 2f + 8 : 32) * scale;
		if ( chaingun )
		{
			cannon.Ballistics = new() { Range = sightRange, Radius = 0, Force = 0, Pellets = 3 };
			cannon.AttackSound = LoadSound( "DSSHOTGN" );
		}
		else cannon.ProjectilePath = Host.ThingPrefab( stack, Projectile.ArachnotronPlasma.Id );
		EquipAttack( monster, cannon, sightRange, 9, burst: 20 );
	}

	private void ConfigureVolley<T>( GameObject go, Monster monster, float scale, float sightRange, string title, string alert, string pain,
		string death, int chance, string weaponName, ThingType shot, int tics ) where T : VolleyAttack, new()
	{
		monster.DisplayName = title;
		monster.PainChance = chance;
		if ( alert is not null ) monster.AlertSounds = LoadSounds( alert );
		monster.PainSound = LoadSound( pain );
		monster.DeathSound = LoadSound( death );
		var mount = new GameObject( go, true, weaponName );
		var cannons = mount.AddComponent<T>();
		cannons.MuzzleHeight = 32 * scale;
		cannons.ProjectilePath = Host.ThingPrefab( stack, shot.Id );
		if ( monster is Mancubus ) cannons.AttackSound = LoadSound( "DSMANATK" );
		EquipAttack( monster, cannons, sightRange, tics );
	}

	private static void FinishBeastAttack( Monster monster, BeastAttack attack, float scale, float range, int tics, int strike, int height )
	{
		attack.StrikeTic = strike;
		attack.MuzzleHeight = height * scale;
		attack.AttackDamageTags = ["melee", "slash"];
		attack.Ballistics = new() { Range = 64 * scale, Damage = attack.DamageStep * attack.DamageRolls, Pellets = 1, Force = 0 };
		EquipAttack( monster, attack, range, tics );
	}
}
