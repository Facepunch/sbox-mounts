namespace Quake;

partial class MapBuilder
{
	private void AddLore( GameObject volume, BSP.Entity entity )
	{
		var key = entity.GetString( "message" );
		if ( string.IsNullOrEmpty( key ) ) return;
		var text = key[0] == '$' ? CampaignText( key[1..] ) : key;
		if ( string.IsNullOrEmpty( text ) ) return;
		var display = campaign.GetComponent<CenterMessage>();
		var sign = volume.AddComponent<Mods.Mg3.Lore>();
		sign.Display = display;
		sign.Field = volume.GetComponent<Collider>();
		sign.Progress = runes;
		sign.Message = text;
		if ( FileName == "maps/hub.bsp" )
		{
			sign.Rune = key switch { "$mg3_hub_rune1_hint" => 1, "$mg3_hub_rune2_hint" => 2, "$mg3_hub_rune3_hint" => 4, _ => 0 };
			if ( sign.Rune != 0 ) sign.Completed = CampaignText( key[1..] + "_complete" );
		}
		if ( FileName == "maps/map4.bsp" && key == "$mg3_hint_bloody_nightmare_new" )
			sign.HideFlags = Mods.Mg3.KnightHead.Active | Mods.Mg3.KnightHead.Discovered | Mods.Mg3.KnightHead.NewGamePlus;
		RegisterRemoval( entity.TargetName, sign );
	}
}
