namespace Source1.Csgo.Prefabs;

[Library]
public static class Npcs
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return new( "csgo", EntityKind.Npc, "hostage", "Hostage", Hostage.GroundModel, "Bound_Hands_Idle" )
		{
			Build = p =>
			{
				var hostage = p.Npc<Hostage>();
				hostage.MaxHealth = hostage.Health = 100;
				p.Box( 32, 72 );
			}
		};
		yield return Team( "counter_terrorist", "Counter-Terrorist", "ctm_sas", "m4a1", true );
		yield return Team( "terrorist", "Terrorist", "tm_phoenix", "ak47", false );
	}

	static EntityDefinition Team( string name, string title, string model, string weapon, bool friendly ) =>
		new( "csgo", EntityKind.Npc, name, title, $"models/player/custom_player/legacy/{model}.mdl", null )
		{
			RequiredPrefabs = [$"entities/weapons/{weapon}.prefab"],
			Build = p =>
			{
				p.Root.AddComponent<PlayerAnimator>();
				var npc = p.Npc<CombatNpc>();
				npc.Friendly = friendly;
				npc.PatrolRadius = 2048;
				p.Navigation( radius: 16, opensDoors: true );
				p.Box( 32, 72 );
				npc.Weapon = p.Equip( weapon );
			}
		};
}
