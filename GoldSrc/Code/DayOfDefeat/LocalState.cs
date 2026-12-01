using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Local State" ), Category( "Day of Defeat" )]
public sealed class LocalState : MapEntity
{
	public enum Phase
	{
		Off,
		TurningOn,
		On,
		TurningOff
	}

	[Property, Sync( SyncFlags.FromHost )] public Phase State { get; set; }
	[Property] public float TurnOnTime { get; set; }
	[Property] public float TurnOffTime { get; set; }
	[Property] public Doo TargetsWhenOn { get; set; }
	[Property] public Doo TargetsWhenOff { get; set; }
	[Property] public Doo OnTurnedOn { get; set; }
	[Property] public Doo OnTurnedOff { get; set; }

	internal bool IsTriggered => State == Phase.On;

	TimeUntil _transition;
	Phase _initialState;
	bool WantsOn => State is Phase.On or Phase.TurningOn;

	protected override void OnStart() => _initialState = State;

	internal void ResetRound() => State = _initialState;

	public override void Trigger( GameObject activator = null ) => SetState( !WantsOn, activator );
	public override void TurnOn( GameObject activator = null ) => SetState( true, activator );
	public override void TurnOff( GameObject activator = null ) => SetState( false, activator );

	void SetState( bool on, GameObject activator )
	{
		if ( !Networking.IsHost || !CanTrigger || WantsOn == on || !IsMasterTriggered( activator ) ) return;
		var delay = on ? TurnOnTime : TurnOffTime;
		if ( delay <= 0 )
		{
			Finish( on, activator );
			return;
		}

		State = on ? Phase.TurningOn : Phase.TurningOff;
		_transition = delay;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !CanTrigger || _transition > 0 ) return;
		if ( State is Phase.TurningOn or Phase.TurningOff )
			Finish( State == Phase.TurningOn, GameObject );
	}

	void Finish( bool on, GameObject activator )
	{
		State = on ? Phase.On : Phase.Off;
		Fire( on ? TargetsWhenOn : TargetsWhenOff, activator );
		Fire( on ? OnTurnedOn : OnTurnedOff, activator );
	}
}
