namespace Source1.L4d2.Prefabs;

[Library]
public static class Npcs
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() =>
	[
		L4d.Prefabs.Npcs.Common( "l4d2",
		[
			"common_male_tshirt_cargos", "common_male_tshirt_cargos_swamp", "common_male_tanktop_jeans", "common_male_tanktop_jeans_rain",
			"common_male_tanktop_jeans_swamp", "common_male_tanktop_overalls", "common_male_tanktop_overalls_rain", "common_male_tanktop_overalls_swamp",
			"common_male_dressshirt_jeans", "common_male_polo_jeans", "common_male_formal", "common_male_biker", "common_male02",
			"common_male_baggagehandler_02", "common_patient_male01_l4d2", "common_female_tanktop_jeans", "common_female_tanktop_jeans_rain",
			// Not common_female_tanktop_jeans_swamp: the game ships no texture for its body
			"common_female_tshirt_skirt", "common_female_tshirt_skirt_swamp", "common_female_formal",
			.. L4d.Prefabs.Npcs.Classic.Where( name => name != "common_patient_male01" )
		] ),
		L4d.Prefabs.Npcs.Hunter( "l4d2" ),
		L4d.Prefabs.Npcs.Smoker( "l4d2" )
	];
}
