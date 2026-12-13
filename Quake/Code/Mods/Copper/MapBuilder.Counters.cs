namespace Quake;

partial class MapBuilder
{
	private void AddCopperCounter( GameObject world, BSP.Entity entity )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var counter = go.AddComponent<Mods.Copper.TriggerCounter>();
		counter.Map = runes;
		counter.Cooperative = mode == MatchMode.Cooperative;
		int flags = entity.SpawnFlags;
		counter.Silent = (flags & 1) != 0;
		counter.EagerReset = (flags & 4) != 0;
		counter.Required = entity.GetNonZeroInt( "count", 2 );
		counter.Wait = entity.GetFloat( "wait" );
		if ( counter.Wait == 0 ) counter.Wait = (flags & 6) != 0 ? 1 : -1;
		counter.Message = entity.GetString( "message" ) ?? (counter.Silent ? null : "Sequence completed!");
		counter.Talk = Host.AssetPath( PakDir, "sound/misc/talk.wav", "vsnd" );
		counter.UseTalkOnCompletion = string.IsNullOrEmpty( entity.GetString( "noise" ) );
		Wire( entity, output => counter.Output = output );
		RegisterInput( entity.TargetName, counter, nameof( counter.Activate ), true );
		RegisterRemoval( entity.TargetName, counter );
	}

	private void AddCopperPlayerCount( GameObject world, BSP.Entity entity )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var selector = go.AddComponent<Mods.Copper.PlayerCountTarget>();
		selector.Map = runes;
		selector.Multiplayer = mode != MatchMode.Campaign;
		int flags = entity.SpawnFlags;
		selector.Cumulative = (flags & 1) != 0;
		selector.PlayersPerTarget = (flags & 2) != 0 ? 2 : 1;
		selector.Delay = entity.GetFloat( "delay" );
		selector.Outputs = new Doo[CopperTargetKeys.Length];
		for ( int i = 0; i < CopperTargetKeys.Length; i++ )
		{
			int index = i;
			Wire( entity.GetString( CopperTargetKeys[i] ), null, 0, output => selector.Outputs[index] = output );
		}
		Wire( null, entity.GetString( "killtarget" ), 0, output => selector.RemoveTargets = output );
		RegisterInput( entity.TargetName, selector, nameof( selector.Activate ), true );
		RegisterRemoval( entity.TargetName, selector );
	}
}
