using Sandbox.Npcs.Layers;

namespace Source1.Dods.Prefabs;

[Library]
public static class Npcs
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		foreach ( var (role, title, us, german) in new[]
		{
			("rifleman", "Rifleman", "garand", "k98"),
			("assault", "Assault", "thompson", "mp40"),
			("support", "Support", "bar", "mp44"),
			("sniper", "Sniper", "spring", "k98_scoped"),
			("mg", "Machine Gunner", "30cal", "mg42"),
			("rocket", "Rocket Infantry", "bazooka", "pschreck")
		} )
		{
			yield return SoldierClass( "american", role, $"American {title}", us, true );
			yield return SoldierClass( "german", role, $"German {title}", german, false );
		}
	}

	static EntityDefinition SoldierClass( string team, string role, string title, string weapon, bool friendly )
	{
		var name = $"{team}_{role}";
		var sidearm = role == "mg" ? (friendly ? "colt" : "p38") : null;
		return new( "dods", EntityKind.Npc, name, title, $"models/player/{name}.mdl", $"StandIdle_{SoldierAnimator.Extension( weapon )}" )
		{
			RequiredPrefabs = sidearm is null ? [$"entities/weapons/{weapon}.prefab"] : [$"entities/weapons/{weapon}.prefab", $"entities/weapons/{sidearm}.prefab"],
			Build = p =>
			{
				p.Root.AddComponent<SoldierAnimator>();
				var npc = p.Npc<Soldier>();
				npc.Friendly = friendly;
				npc.Voice = friendly ? "US" : "German";
				npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				p.Root.GetComponent<SensesLayer>( true ).SightRange = 8192;
				p.Navigation( radius: 16, run: 220, walk: 100, opensDoors: true );
				p.Box( 32, 72 );
				npc.Weapon = p.Equip( weapon );
				if ( sidearm is not null ) npc.Sidearm = p.WeaponChoices( sidearm ).FirstOrDefault();
			}
		};
	}
}
