namespace Quake;

partial class MapBuilder
{
	private void AddCopperTimer( GameObject world, BSP.Entity entity )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var timer = go.AddComponent<Mods.Copper.TriggerTimer>();
		timer.Map = runes;
		timer.StartsOn = (entity.SpawnFlags & 1) != 0;
		timer.Interval = entity.GetNonZeroFloat( "wait", 1 );
		timer.Variation = System.MathF.Max( 0, entity.GetFloat( "rand" ) );
		timer.Delay = entity.GetFloat( "delay" );
		timer.Limit = entity.GetNonZeroInt( "count", -1 );
		timer.Cooperative = mode == MatchMode.Cooperative;
		timer.Message = entity.GetString( "message" );
		if ( timer.Message is not null && entity.GetString( "noise" ) is null )
			timer.MessageSound = Host.AssetPath( PakDir, "sound/misc/talk.wav", "vsnd" );
		Wire( entity, action => timer.Output = action, includeDelay: false );
		RegisterInput( entity.TargetName, timer, nameof( timer.Activate ), true );
		RegisterRemoval( entity.TargetName, timer );
	}
}
