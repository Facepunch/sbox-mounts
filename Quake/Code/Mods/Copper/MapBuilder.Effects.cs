namespace Quake;

partial class MapBuilder
{
	private void AddCopperEffect( GameObject world, BSP.Entity entity )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var effect = go.AddComponent<Mods.Copper.PointEffect>();
		effect.Map = runes;
		int count = entity.GetInt( "count" );
		effect.Count = count switch { 0 => 1, -1 => 0, _ => count };
		effect.Cooperative = mode == MatchMode.Cooperative;
		effect.Delay = entity.GetFloat( "delay" );
		effect.Interval = entity.GetNonZeroFloat( "wait", 1 );
		effect.Variation = entity.GetFloat( "rand" );
		if ( entity.TypeName == "target_telefog" )
		{
			effect.TeleportSounds = TeleportSounds();
			effect.Colors = TeleportColors();
		}
		else
		{
			effect.Damage = entity.GetFloat( "dmg" );
			effect.SpritePath = Host.AssetPath( PakDir, "progs/s_explod.spr", "sprite" );
			effect.Sound = Host.AssetPath( PakDir, "sound/weapons/r_exp3.wav", "vsnd" );
		}
		RegisterInput( entity.TargetName, effect, nameof( effect.Activate ) );
		RegisterRemoval( entity.TargetName, effect );
	}
}
