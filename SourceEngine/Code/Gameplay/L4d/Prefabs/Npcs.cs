namespace Source1.L4d.Prefabs;

[Library]
public static class Npcs
{
	/// <summary>The common infected of the first game, which the second ships as well. A spawn skips any the mount lacks.</summary>
	internal static readonly string[] Classic =
	[
		"common_male01", "common_female01", "common_police_male01", "common_military_male01", "common_patient_male01",
		"common_surgeon_male01", "common_worker_male01", "common_tsaagent_male01", "common_female_nurse01", "common_female_rural01",
		"common_male_rural01", "common_male_suit", "common_female01_suit", "common_male_pilot", "common_male_baggagehandler_01",
		"common_female_baggagehandler_01"
	];

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() => [Common( "l4d", Classic ), Hunter( "l4d" )];

	/// <summary>The Hunter, with the game's z_hunter_health, z_hunter_speed and hunter claw (hunter_pz_claw_dmg) defaults.</summary>
	internal static EntityDefinition Hunter( string game ) => new( game, EntityKind.Npc, "hunter", "Hunter", "models/infected/hunter.mdl", "Idle_Standing_01" )
	{
		Build = p =>
		{
			var npc = p.Npc<L4d.Hunter>();
			p.Navigation();
			p.Root.AddComponent<HunterPounce>();
			npc.MaxHealth = npc.Health = 250;
			// Its run is a blend grid with no ground speed of its own, so the chase goes at 1.6 times this: z_hunter_speed's 300
			npc.MoveSpeed = 300 / 1.6f;
			npc.AttackDamage = 6;
			npc.AttackInterval = 1;
			// HunterAttack claws a survivor within 50 of it, to the nearest point of their body
			npc.AttackRange = L4d.HunterPounce.ClawRange;
			npc.Voice = "HunterZombie";
			npc.MeleeHitSound = "PlayerZombie.AttackHit";
			npc.MeleeMissSound = "PlayerZombie.AttackMiss";
			npc.EyeHeight = 64;
			p.Box( 26, 72 );
		}
	};

	/// <summary>The Smoker, with the game's z_gas_health, z_gas_speed and smoker claw (smoker_pz_claw_dmg) defaults.</summary>
	internal static EntityDefinition Smoker( string game ) => new( game, EntityKind.Npc, "smoker", "Smoker", "models/infected/smoker.mdl", "Idle_Upper_KNIFE" )
	{
		Build = p =>
		{
			var npc = p.Npc<L4d.Smoker>();
			p.Navigation();
			p.Root.AddComponent<SmokerTongue>();
			npc.MaxHealth = npc.Health = 250;
			// Its run is a blend grid with no ground speed of its own, so the chase goes at 1.6 times this: z_gas_speed's 210
			npc.MoveSpeed = 210 / 1.6f;
			npc.AttackDamage = 4;
			npc.AttackInterval = 1;
			npc.AttackRange = SpecialInfected.ClawRange;
			npc.Voice = "SmokerZombie";
			npc.MeleeHitSound = "PlayerZombie.AttackHit";
			npc.MeleeMissSound = "PlayerZombie.AttackMiss";
			npc.EyeHeight = 64;
			p.Box( 26, 72 );
		}
	};

	internal static EntityDefinition Common( string game, string[] models )
	{
		static string Model( string name ) => $"models/infected/{name}.mdl";
		return new( game, EntityKind.Npc, "common_infected", "Common Infected", Model( models[0] ), "Idle_Neutral_01" )
		{
			Build = p =>
			{
				var npc = p.Npc<CommonInfected>();
				p.Navigation();
				// Infected haul themselves up a ledge (its climb clip plays) instead of leaping over it; a little clearance keeps them from slipping back off the edge
				p.Root.GetComponent<DoorNavigation>( true ).JumpHeight = 4;
				p.Root.AddComponent<InfectedState>();
				p.Root.AddComponent<InfectedDeath>();
				p.Root.AddComponent<InfectedWounds>();
				p.Root.AddComponent<InfectedModel>().ModelChoices = [.. models.Select( Model )];
				// z_health, z_speed and z_attack_interval defaults, read from the game's server.dll
				npc.MaxHealth = npc.Health = 50;
				// Its run is a blend grid with no ground speed of its own, so the chase goes at 1.6 times this: z_speed's 250
				npc.MoveSpeed = 250 / 1.6f;
				npc.AttackInterval = 1;
				// A hit on Normal: server.dll scales a base of 1 by 1/2/5/20 for Easy/Normal/Advanced/Expert (z_difficulty defaults to Normal)
				npc.AttackDamage = 2;
				npc.Voice = "Zombie";
				npc.MeleeHitSound = "Zombie.Punch";
				npc.MeleeMissSound = "Zombie.AttackMiss";
				npc.EyeHeight = 64;
				p.Box( 26, 72 );
			}
		};
	}
}
