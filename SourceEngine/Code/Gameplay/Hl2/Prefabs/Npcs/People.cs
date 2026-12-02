namespace Source1.Hl2.Prefabs.Npcs;

[Library]
public static class People
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return new( "hl2", EntityKind.Npc, "alyx", "Alyx", "models/alyx.mdl", "Idle_subtle" )
		{
			RequiredPrefabs = ["entities/weapons/alyxgun.prefab"],
			Build = p =>
			{
				var npc = p.Npc<PlayerAlly>();
				p.Navigation( run: 180, walk: 85, opensDoors: true );
				npc.Health = npc.MaxHealth = 80;

				npc.Friendly = true;
				npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				npc.Voice = "NPC_Alyx";
				npc.EyeHeight = 57.6f;
				npc.ReloadWhenLow = true;
				p.Root.AddComponent<CompanionAnimator>();
				p.Box( 26, 72 );
				npc.Weapon = p.Equip( "alyxgun" );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "barney", "Barney", "models/barney.mdl", "idle_subtle" )
		{
			RequiredPrefabs = ["entities/weapons/smg.prefab"],
			Build = p =>
			{
				var npc = p.Npc<PlayerAlly>();
				p.Navigation( run: 180, walk: 85, opensDoors: true );
				npc.Health = npc.MaxHealth = 80;

				npc.Friendly = true;
				npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				npc.Voice = "NPC_Barney";
				npc.EyeHeight = 57.6f;
				npc.ReloadWhenLow = true;
				p.Root.AddComponent<NpcAnimator>();
				p.Box( 26, 72 );
				npc.Weapon = p.Equip( "smg" );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "breen", "Dr. Breen", "models/breen.mdl", "idle_subtle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( opensDoors: true );
				npc.Health = npc.MaxHealth = 8;

				npc.Idle = "idle_subtle";
				npc.Move = "walk_all";
				npc.Attack = "idle_subtle";
				npc.Passive = true;
				npc.MoveSpeed = 85;
				npc.EyeHeight = 57.6f;
				p.Box( 26, 72 );
			}
		};

		yield return Citizen( "citizen", "Citizen", "group01" );

		yield return new( "hl2", EntityKind.Npc, "eli", "Eli Vance", "models/eli.mdl", "idle_subtle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( opensDoors: true );
				npc.Health = npc.MaxHealth = 8;

				npc.Idle = "idle_subtle";
				npc.Move = "walk_all";
				npc.Attack = "idle_subtle";
				npc.Passive = true;
				npc.MoveSpeed = 85;
				npc.EyeHeight = 57.6f;
				p.Box( 26, 72 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "gman", "G-Man", "models/gman.mdl", "idle_subtle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( opensDoors: true );
				npc.Health = npc.MaxHealth = 8;

				npc.Idle = "idle_subtle";
				npc.Move = "walk_all";
				npc.Attack = "idle_subtle";
				npc.Passive = true;
				npc.MoveSpeed = 85;
				npc.EyeHeight = 57.6f;
				p.Box( 26, 72 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "grigori", "Father Grigori", "models/monk.mdl", "Idle01" )
		{
			RequiredPrefabs = ["entities/weapons/annabelle.prefab"],
			Build = p =>
			{
				var npc = p.Npc<PlayerAlly>();
				p.Navigation( run: 180, walk: 85, opensDoors: true );
				npc.Health = npc.MaxHealth = 100;

				npc.Friendly = true;
				npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				npc.EyeHeight = 57.6f;
				p.Root.AddComponent<NpcAnimator>();
				p.Box( 26, 72 );
				npc.Weapon = p.Equip( "annabelle" );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "kleiner", "Dr. Kleiner", "models/kleiner.mdl", "idle_subtle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( opensDoors: true );
				npc.Health = npc.MaxHealth = 8;

				npc.Idle = "idle_subtle";
				npc.Move = "walk_all";
				npc.Attack = "idle_subtle";
				npc.Passive = true;
				npc.MoveSpeed = 85;
				npc.EyeHeight = 57.6f;
				p.Box( 26, 72 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "mossman", "Dr. Mossman", "models/mossman.mdl", "idle_subtle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( opensDoors: true );
				npc.Health = npc.MaxHealth = 8;

				npc.Idle = "idle_subtle";
				npc.Move = "walk_all";
				npc.Attack = "idle_subtle";
				npc.Passive = true;
				npc.MoveSpeed = 85;
				npc.EyeHeight = 57.6f;
				p.Box( 26, 72 );
			}
		};

		yield return new( "hl2", EntityKind.Npc, "odessa", "Odessa Cubbage", "models/odessa.mdl", "idle_subtle" )
		{
			Build = p =>
			{
				var npc = p.Npc<PlayerAlly>();
				p.Navigation( run: 180, walk: 85, opensDoors: true );
				p.Skill( "sk_odessa_health" );

				npc.Friendly = true;
				npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				npc.EyeHeight = 57.6f;
				p.Root.AddComponent<NpcAnimator>();
				p.Box( 26, 72 );
			}
		};

		yield return Citizen( "rebel", "Rebel", "group03", "smg" );

		yield return Citizen( "rebel_medic", "Rebel Medic", "group03m", "smg", medic: true );
	}

	// npc_citizen's heads: every group has the same nine men and six women (there is no female_05).
	static readonly string[] Heads = ["male_01", "male_02", "male_03", "male_04", "male_05", "male_06", "male_07", "male_08", "male_09",
		"female_01", "female_02", "female_03", "female_04", "female_06", "female_07"];

	static EntityDefinition Citizen( string name, string title, string group, string weapon = null, bool medic = false ) =>
		new( "hl2", EntityKind.Npc, name, title, $"models/humans/{group}/male_07.mdl", "idle_subtle" )
		{
			RequiredPrefabs = weapon is null ? [] : [$"entities/weapons/{weapon}.prefab"],
			Build = p =>
			{
				var npc = p.Npc<PlayerAlly>();
				p.Navigation( run: 180, walk: 85, opensDoors: true );
				p.Skill( "sk_citizen_health" );
				p.Root.AddComponent<SpawnChoice>().ModelChoices = [.. Heads.Select( head => $"models/humans/{group}/{head}.mdl" )];

				npc.Friendly = true;
				npc.Medic = medic;
				p.Root.AddComponent<CitizenExpression>().Rebel = group != "group01";
				// Unarmed citizens potter about; rebels hold where they're put
				if ( weapon is null ) npc.IdleBehaviour = CombatNpc.IdleBehaviours.Patrol;
				else npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				npc.EyeHeight = 57.6f;
				npc.ReloadWhenLow = true;
				p.Root.AddComponent<CompanionAnimator>();
				p.Box( 26, 72 );
				if ( weapon is not null ) npc.Weapon = p.Equip( weapon );
			}
		};
}
