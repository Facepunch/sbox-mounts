namespace Quake;

partial class MapBuilder
{
	private void AddRepeatingRelay( GameObject go, BSP.Entity entity )
	{
		var relay = go.AddComponent<Mods.ArcaneDimensions.RepeatingRelay>();
		relay.Locked = (entity.SpawnFlags & 32) != 0;
		relay.AutoStart = string.IsNullOrEmpty( entity.TargetName );
		relay.NextIsSecond = entity.GetInt( "state" ) == 2;
		relay.EndState = System.Math.Clamp( entity.GetInt( "endstate" ), 0, 2 );
		relay.FirstWait = System.MathF.Max( 0, entity.GetFloat( "wait" ) );
		float wait = entity.GetFloat( "wait2" );
		relay.SecondWait = wait > 0 ? wait : relay.FirstWait;
		float delay = System.MathF.Max( 0, entity.GetFloat( "delay" ) );
		float variation = entity.GetFloat( "cnt" );
		relay.FirstDelay = variation > 0 ? delay + Game.Random.Float( 0, variation ) : delay;
		float delay2 = entity.GetFloat( "delay2" );
		relay.SecondDelay = delay2 > 0 ? delay2 : relay.FirstDelay;
		string Sample( string key ) => entity.GetString( key ) is { Length: > 0 } file
			? Host.AssetPath( PakDir, $"sound/{file}", "vsnd" ) : null;
		relay.FirstSound = Sample( "noise1" );
		relay.SecondSound = Sample( "noise2" );
		float volume = entity.GetFloat( "volume" );
		relay.Volume = volume is > 0 and <= 1 ? volume : 1;
		string first = entity.GetString( "target" );
		Wire( first, null, 0, action => relay.First = action );
		Wire( entity.GetString( "target2" ) ?? first, null, 0, action => relay.Second = action );
		RegisterStateTarget( entity.TargetName, relay );
		RegisterReset( entity.TargetName, relay, nameof( relay.ResetCycle ) );
		RegisterInput( entity.TargetName, relay, nameof( relay.Activate ) );
		RegisterRemoval( entity.TargetName, relay );
	}

	private void WireArcaneRelay( MapTrigger trigger, BSP.Entity entity )
	{
		int flags = entity.SpawnFlags;
		// A named relay can receive an explicit state command from elsewhere in the map.
		trigger.Locked = (flags & 32) != 0;
		RegisterStateTarget( entity.TargetName, trigger );
		RegisterReset( entity.TargetName, trigger, nameof( trigger.ResetRelay ) );
		string first = entity.GetString( "target" );
		string second = entity.GetString( "target2" );
		string kill = entity.GetString( "killtarget" );
		float delay = System.MathF.Max( 0, entity.GetFloat( "delay" ) );
		float variation = entity.GetFloat( "cnt" );
		if ( variation > 0 ) delay += Game.Random.Float( 0, variation );

		if ( (flags & 6) == 0 )
		{
			Wire( first, kill, delay, action => trigger.OnTriggered = action, extra: second is null ? null : [second] );
			return;
		}

		var choice = trigger.GameObject.AddComponent<Mods.ArcaneDimensions.RelayChoice>();
		choice.Random = (flags & 2) != 0;
		float chance = entity.GetFloat( "waitmin" );
		choice.FirstChance = chance is > 0 and < 1 ? chance : 0.5f;
		choice.StartWithSecond = entity.GetInt( "state" ) == 2;
		RegisterReset( entity.TargetName, choice, nameof( choice.ResetCycle ) );
		Wire( first, kill, delay, action => choice.First = action );
		Wire( second ?? first, kill, delay, action => choice.Second = action );
		trigger.OnTriggered = new Doo { Body = [Invoke( choice, nameof( choice.Activate ), true )] };
	}
}
