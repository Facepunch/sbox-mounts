using Sandbox;

namespace SourceEngine2.Dota2;

sealed partial class GameMount
{
	protected override string ResolveMapEntity( string name ) => name switch
	{
		"info_player_start_goodguys" or "info_player_start_badguys" => "info_player_start",
		"ent_dota_tree" or "ent_dota_shop" or "ent_dota_fountain" or "ent_dota_halloffame" or "ent_dota_neutral_item_stash"
			or "npc_dota_tower" or "npc_dota_barracks" or "npc_dota_fort" or "npc_dota_building" or "npc_dota_lantern"
			or "npc_dota_lotus_pool" or "npc_dota_watch_tower" or "npc_dota_xp_fountain" or "npc_dota_unit_twin_gate"
			or "dota_prop_customtexture" or "prop_dynamic_client_fadeout" => "prop_dynamic",
		_ => name
	};

	protected override void ApplyBodyGroups( ModelRenderer renderer, MapLoader.ObjectEntry entity )
	{
		// Standing trees select the first model after the empty choice. Some terrain
		// variants leave body blank. The separate stump group stays at its default.
		if ( entity.TypeName == "ent_dota_tree" )
		{
			var body = entity.GetValue( "body", 1 );
			if ( renderer.Model.Parts.Get( "default" ) is { } part && (uint)body < part.Choices.Count )
				renderer.SetBodyGroup( part.Index, body );
		}

		base.ApplyBodyGroups( renderer, entity );
	}
}
