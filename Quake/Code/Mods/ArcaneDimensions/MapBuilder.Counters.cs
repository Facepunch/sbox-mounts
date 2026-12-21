namespace Quake;

partial class MapBuilder
{
	private void AddArcaneCounter( GameObject world, BSP.Entity entity )
	{
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
		var go = new GameObject( world, true, entity.TargetName ) { WorldPosition = entity.Position };
		var counter = go.AddComponent<Mods.ArcaneDimensions.Counter>();
		int flags = entity.SpawnFlags;
		counter.Silent = (flags & 1) != 0;
		counter.Exact = (flags & 16) != 0;
		counter.Locked = (flags & 32) != 0;
		counter.AwaitingUse = (flags & 64) != 0;
		counter.Capacity = counter.Remaining = entity.GetNonZeroInt( "count", 2 );
		float wait = entity.GetFloat( "wait" );
		counter.IntroTime = wait > 0 ? wait : 2;
		counter.Intro = entity.GetString( "startmsg" );
		counter.Completion = entity.GetString( "message2" );
		counter.Message = entity.GetString( "message" );
		string sample = entity.GetInt( "sounds" ) switch
		{
			1 => "misc/secret.wav", 2 => "misc/talk.wav", 3 => "misc/trigger1.wav",
			5 => entity.GetString( "noise" ), 6 => "misc/secret3.wav", _ => null
		};
		if ( sample is not null ) counter.Sound = Host.AssetPath( PakDir, $"sound/{sample}", "vsnd" );
		float volume = entity.GetFloat( "volume" );
		counter.Volume = volume is > 0 and <= 1 ? volume : 1;
		Wire( entity.GetString( "target" ), entity.GetString( "killtarget" ), entity.GetFloat( "delay" ),
			action => counter.Output = action, extra: [entity.GetString( "target2" )] );
		RegisterRemoval( entity.TargetName, counter );
		RegisterInput( entity.TargetName, counter, nameof( counter.Activate ), true );
		RegisterReset( entity.TargetName, counter, nameof( counter.ResetCount ) );
		RegisterStateTarget( entity.TargetName, counter );
	}
}
