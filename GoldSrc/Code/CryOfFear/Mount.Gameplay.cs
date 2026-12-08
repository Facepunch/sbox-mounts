using GoldSrc.Bsp;
using GoldSrc.HalfLife;

namespace GoldSrc;

public partial class CryOfFearMount
{
	internal override string GetWeaponArtwork( string className )
	{
		if ( CryOfFear.InventoryItemManifest.Read( this, $"inventoryitems/weapons/{className}.txt" ) is not { } fields )
			return null;

		var artwork = fields.GetValueOrDefault( "quick_picture" );
		return string.IsNullOrWhiteSpace( artwork ) ? fields.GetValueOrDefault( "inventory_picture" ) : artwork;
	}

	internal override void ConfigureMapNpc( Npc npc, Bsp.Entity entity, BspFile bsp )
	{
		if ( npc is CryOfFear.Watro watro ) watro.WaterSurface = WatroWaterSurface( bsp, entity.Origin );
		if ( npc is CryOfFear.Carcass carcass )
			carcass.Waypoints = bsp.Entities.Where( marker => marker.ClassName == "info_roofboss_target" )
				.Select( marker => marker.Origin ).ToArray();
	}

	static float? WatroWaterSurface( BspFile bsp, Vector3 position )
	{
		float? height = null;
		foreach ( var entity in bsp.Entities )
		{
			if ( entity.ClassName != "func_water" || entity.GetInt( "skin" ) != -3 ||
				entity.BrushModelIndex <= 0 || entity.BrushModelIndex >= bsp.Models.Length ) continue;
			var brush = bsp.Models[entity.BrushModelIndex];
			var mins = brush.Mins + entity.Origin;
			var maxs = brush.Maxs + entity.Origin;
			if ( position.x < mins.x || position.x > maxs.x || position.y < mins.y || position.y > maxs.y ||
				position.z < mins.z || position.z > maxs.z + 128 ) continue;
			if ( height is null || maxs.z > height.Value ) height = maxs.z;
		}
		return height;
	}
}
