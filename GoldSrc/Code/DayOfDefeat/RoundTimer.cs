using System;
using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Round Timer" ), Category( "Day of Defeat" )]
public sealed class RoundTimer : MapEntity
{
	[Property] public int Duration { get; set; }
	[Property] public bool ShowClock { get; set; }
	[Property] public bool StartOnRoundStart { get; set; } = true;

	[Sync( SyncFlags.FromHost )] public bool Running { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SecondsLeft { get; private set; }
	TimeUntil _expires;
	float _remaining;
	bool _clockLoaded;
	RoundTimerHud _clock;

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		ResetRound();
		StartRound();
	}

	// Retail's Use toggles the timer for every use type.
	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		if ( Running ) StopTimer();
		else StartTimer( activator );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	void StartTimer( GameObject activator )
	{
		if ( !RoundState.IsPlaying( Map ) || _remaining <= 0 || !IsMasterTriggered( activator ) ) return;
		_expires = _remaining;
		Running = true;
	}

	internal void StopTimer()
	{
		if ( !Running ) return;
		_remaining = MathF.Max( 0, _expires );
		SecondsLeft = (int)MathF.Ceiling( _remaining );
		Running = false;
	}

	internal void ResetRound()
	{
		Running = false;
		_remaining = SecondsLeft = Math.Max( 0, Duration );
	}

	internal void StartRound()
	{
		if ( StartOnRoundStart ) StartTimer( null );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !CanTrigger || !Running ) return;
		var seconds = Math.Max( 0, (int)MathF.Ceiling( _expires ) );
		if ( SecondsLeft != seconds ) SecondsLeft = seconds;
		if ( seconds > 0 ) return;

		StopTimer();
		Fire( OnTrigger );
	}

	protected override void OnPreRender()
	{
		if ( !ShowClock || !Running || !Scene.Camera.IsValid() ) return;
		if ( !_clockLoaded && Sandbox.Mounting.Directory.Get( "dod" ) is DayOfDefeatMount { IsMounted: true } mount )
		{
			_clockLoaded = true;
			_clock = RoundTimerHud.Load( mount );
		}
		_clock?.Draw( Scene.Camera, SecondsLeft );
	}
}
