namespace Source1.Hl2.Prefabs.Npcs;

[Library]
public static class Zombies
{
	static void ClawSkill( EntityPrefab p, string health, string config = null )
	{
		var npc = p.Root.GetComponent<CreatureNpc>( true );
		npc.MeleeHullHalfSize = new Vector3( 13 );
		npc.MeleeRange = 55;
		npc.PlayerShoveByEvent = new()
		{
			["AE_ZOMBIE_ATTACK_RIGHT"] = new( 200, 100 ),
			["AE_ZOMBIE_ATTACK_LEFT"] = new( 200, -100 ),
			["AE_ZOMBIE_ATTACK_BOTH"] = new( 200, 0 ),
			["AE_ZOMBIE_POISON_SPIT"] = new( 200, 0 )
		};
		var skill = p.Skill( health, damage: "sk_zombie_dmg_one_slash", config: config );
		skill.AttackEventSettings = new() { ["AE_ZOMBIE_ATTACK_BOTH"] = "sk_zombie_dmg_both_slash" };
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return new( "hl2", EntityKind.Npc, "fast_headcrab", "Fast Headcrab", "models/headcrab.mdl", "Idle01" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( height: 20, radius: 12.5f );
				// The fast crab's spawn reads the classic crab's health setting
				p.Skill( "sk_headcrab_health", damage: "sk_headcrab_melee_dmg" );

				npc.Idle = "Idle01";
				npc.Move = "Run1";
				npc.MoveSpeed = 210;
				npc.AttackDamage = 10;
				npc.AttackHeight = 15;
				npc.AttackDelay = 0.1f;
				npc.AttackInterval = 0.7f;
				npc.Voice = "NPC_FastHeadcrab";
				npc.PainSound = "NPC_FastHeadcrab.Pain";
				npc.EyeHeight = 15;
				var leap = p.Root.AddComponent<Leap>();
				leap.Kind = Leap.Leaper.FastHeadcrab;
				leap.SoundPrefix = "NPC_FastHeadcrab";
				p.Box( 25, 20 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "fast_zombie", "Fast Zombie", "models/zombie/fast.mdl", "idle" )
		{
			RequiredPrefabs = ["entities/npcs/fast_headcrab.prefab"],
			Build = p =>
			{
				var npc = p.Npc<FastZombie>();
				npc.MeleeHullHalfSize = new Vector3( 13 );
				npc.MeleeRange = 50;
				npc.PlayerShoveByEvent = new()
				{
					["AE_ZOMBIE_ATTACK_RIGHT"] = new( 0, -50 ),
					["AE_ZOMBIE_ATTACK_LEFT"] = new( 0, 50 )
				};
				npc.BloodImpactParticle = "blood_impact_yellow_01";
				p.Navigation();
				p.Skill( "sk_zombie_health" );

				npc.Move = "Run";
				npc.Attack = "Melee";
				npc.MoveSpeed = 220;
				npc.AttackDamage = 3;
				npc.AttackInterval = 0.8f;
				npc.AttackDelay = 0.2f;
				npc.Voice = "NPC_FastZombie";
				npc.MeleeHitSound = "NPC_FastZombie.AttackHit";
				npc.MeleeMissSound = "NPC_FastZombie.AttackMiss";
				npc.EyeHeight = 57.6f;
				var leap = p.Root.AddComponent<Leap>();
				leap.Kind = Leap.Leaper.FastZombie;
				leap.SoundPrefix = "NPC_FastZombie";
				var zombie = p.Root.AddComponent<Zombie>();
				zombie.Headcrab = "fast_headcrab";
				zombie.LegsModel = "models/gibs/fast_zombie_legs.mdl";
				zombie.TorsoModel = "models/gibs/fast_zombie_torso.mdl";
				zombie.GibsFromBlasts = true;
				p.Renderer.BodyGroups = 5;
				p.Box( 26, 72 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "headcrab", "Headcrab", "models/headcrabclassic.mdl", "Idle01" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( height: 16, radius: 12 );
				p.Skill( "sk_headcrab_health", damage: "sk_headcrab_melee_dmg" );

				npc.Idle = "Idle01";
				npc.Move = "Run1";
				npc.Attack = "jumpattack_broadcast";
				npc.MoveSpeed = 110;
				npc.AttackDamage = 10;
				npc.AttackHeight = 12;
				npc.AttackDelay = 0.2f;
				npc.AttackRange = 60;
				npc.Voice = "NPC_Headcrab";
				npc.PainSound = "NPC_Headcrab.Pain";
				npc.EyeHeight = 12;
				var leap = p.Root.AddComponent<Leap>();
				leap.SoundPrefix = "NPC_Headcrab";
				p.Box( 24, 16 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "poison_headcrab", "Poison Headcrab", "models/headcrabblack.mdl", "Idle01" )
		{
			Build = p =>
			{
				var npc = p.Npc<PoisonHeadcrab>();
				p.Navigation( height: 22, radius: 14 );
				p.Skill( "sk_headcrab_poison_health", damage: "sk_headcrab_melee_dmg" );

				npc.Idle = "Idle01";
				npc.Move = "Run1";
				npc.Attack = "Spitattack";
				npc.MoveSpeed = 100;
				npc.AttackDamage = 30;
				npc.AttackHeight = 16;
				npc.AttackInterval = 2;
				npc.Voice = "NPC_BlackHeadcrab";
				npc.PainSound = "NPC_BlackHeadcrab.Pain";
				npc.EyeHeight = 16;
				var leap = p.Root.AddComponent<Leap>();
				leap.Kind = Leap.Leaper.PoisonHeadcrab;
				leap.SoundPrefix = "NPC_BlackHeadcrab";
				p.Box( 28, 22 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "poison_zombie", "Poison Zombie", "models/zombie/poison.mdl", "Idle01" )
		{
			RequiredPrefabs = ["entities/npcs/poison_headcrab.prefab"],
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				npc.BloodImpactParticle = "blood_impact_yellow_01";
				p.Navigation( height: 70, radius: 21 );
				ClawSkill( p, "sk_zombie_poison_health" );

				npc.Idle = "Idle01";
				npc.Move = "Walk";
				npc.Attack = "Throw";
				npc.MoveSpeed = 65;
				npc.AttackDamage = 25;
				npc.AttackRange = 70;
				npc.AttackInterval = 1.5f;
				npc.AttackDelay = 0.8f;
				npc.Voice = "NPC_PoisonZombie";
				npc.PainSound = "NPC_PoisonZombie.Pain";
				npc.PainSoundInterval = new( 4, 7 );
				npc.MeleeHitSound = "Zombie.AttackHit";
				npc.MeleeMissSound = "Zombie.AttackMiss";
				npc.EyeHeight = 56;
				var zombie = p.Root.AddComponent<Zombie>();
				zombie.Headcrab = "poison_headcrab";
				zombie.ThrowsCrabs = true;
				var props = p.Root.AddComponent<ZombieProps>();
				props.AttackSound = "NPC_PoisonZombie.Attack";
				p.Renderer.BodyGroups = 341;
				p.Box( 42, 70 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "zombie", "Zombie", "models/zombie/classic.mdl", "Idle01" )
		{
			RequiredPrefabs = ["entities/npcs/headcrab.prefab", "entities/npcs/zombie_torso.prefab"],
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				npc.BloodImpactParticle = "blood_impact_yellow_01";
				p.Navigation();
				ClawSkill( p, "sk_zombie_health" );

				npc.Idle = "Idle01";
				npc.Attack = "attackA";
				npc.MoveSpeed = 55;
				npc.AttackInterval = 1.9f;
				npc.AttackDelay = 0.55f;
				npc.Voice = "Zombie";
				npc.PainSound = "Zombie.Pain";
				npc.MeleeHitSound = "Zombie.AttackHit";
				npc.MeleeMissSound = "Zombie.AttackMiss";
				npc.EyeHeight = 57.6f;
				var zombie = p.Root.AddComponent<Zombie>();
				zombie.Headcrab = "headcrab";
				zombie.Torso = "zombie_torso";
				zombie.LegsModel = "models/zombie/classic_legs.mdl";
				zombie.TorsoModel = "models/zombie/classic_torso.mdl";
				zombie.GibsFromBlasts = true;
				var props = p.Root.AddComponent<ZombieProps>();
				props.AttackSound = "Zombie.Attack";
				p.Renderer.BodyGroups = 5;
				p.Box( 26, 72 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "zombie_torso", "Zombie Torso", "models/zombie/classic_torso.mdl", "Idle01" )
		{
			RequiredPrefabs = ["entities/npcs/headcrab.prefab"],
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				npc.BloodImpactParticle = "blood_impact_yellow_01";
				p.Navigation( height: 24 );
				ClawSkill( p, "sk_zombie_health" );
				npc.MeleeHullHalfSize = new Vector3( 12 );

				npc.Idle = "Idle01";
				npc.Move = "crawl";
				npc.MoveSpeed = 35;
				npc.AttackDamage = 10;
				npc.AttackHeight = 15;
				npc.Voice = "Zombie";
				npc.PainSound = "Zombie.Pain";
				npc.MeleeHitSound = "Zombie.AttackHit";
				npc.MeleeMissSound = "Zombie.AttackMiss";
				npc.EyeHeight = 15;
				var zombie = p.Root.AddComponent<Zombie>();
				zombie.Headcrab = "headcrab";
				zombie.IsTorso = true;
				p.Renderer.BodyGroups = 5;
				p.Box( 26, 24 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "zombine", "Zombine", "models/zombie/zombie_soldier.mdl", "Idle01" )
		{
			Description = "Half-Life 2: Episode One",
			RequiredPrefabs = ["entities/npcs/headcrab.prefab"],
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				npc.BloodImpactParticle = "blood_impact_yellow_01";
				p.Navigation();
				ClawSkill( p, "sk_zombie_soldier_health", config: "skill_episodic.cfg" );

				npc.Idle = "Idle01";
				npc.Move = "walk_All";
				npc.Attack = "AttackA";
				npc.MoveSpeed = 80;
				npc.AttackRange = 75;
				npc.AttackDamage = 10;
				npc.Voice = "Zombine";
				npc.PainSound = "Zombine.Pain";
				npc.MeleeHitSound = "Zombie.AttackHit";
				npc.MeleeMissSound = "Zombie.AttackMiss";
				npc.EyeHeight = 57.6f;
				p.Root.AddComponent<ZombineGrenade>();
				var zombie = p.Root.AddComponent<Zombie>();
				zombie.Headcrab = "headcrab";
				zombie.LegsModel = "models/zombie/zombie_soldier_legs.mdl";
				zombie.TorsoModel = "models/zombie/zombie_soldier_torso.mdl";
				var props = p.Root.AddComponent<ZombieProps>();
				props.EnemyMustSeeProp = true;
				p.Renderer.BodyGroups = 5;
				p.Box( 26, 72 );
			}
		};
	}
}
