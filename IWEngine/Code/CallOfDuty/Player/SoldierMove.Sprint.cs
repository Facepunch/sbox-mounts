namespace IWEngine.CallOfDuty;

// Running as fast as one can, which came with the expansion
public sealed partial class SoldierMove
{
	/// <summary>How many seconds someone can keep it up, and how many it takes to rest. The game keeps its own numbers to itself, so these were chosen by eye.</summary>
	const float SprintTime = 4.5f, RestTime = 7, RestWait = 0.8f;
	/// <summary>How much breath it takes to start again after running out of it.</summary>
	const float LeastBreath = 0.25f;

	/// <summary>From 1 for someone who's rested down to 0.</summary>
	internal float Breath { get; private set; } = 1;
	internal bool IsSprinting { get; private set; }
	bool _tired;
	TimeSince _sinceSprint = 100;
	TimeUntil _nextPant;

	void TendSprint( Vector3 input, Held held )
	{
		bool wants = Expansion.IsOn && Match.WantsSprint;
		if ( !wants && Breath > LeastBreath ) _tired = false;
		IsSprinting = wants && !_tired && Stance == Stance.Standing && OnGround && input.x > 0.5f && !Input.Down( "attack1" ) && held is not ({ IsAimed: true } or { IsReloading: true } or { IsStriking: true });
		if ( IsSprinting )
		{
			_sinceSprint = 0;
			Breath = MathF.Max( 0, Breath - Time.Delta / SprintTime );
			if ( Breath > 0 ) return;
			_tired = true;
			IsSprinting = false;
			Sounds?.PlayFlat( "sprint_breath_last" );
			_nextPant = 1.5f;
			return;
		}
		if ( _sinceSprint < RestWait ) return;
		Breath = MathF.Min( 1, Breath + Time.Delta / RestTime );
		if ( Breath > 0.6f || !_nextPant ) return;
		_nextPant = 1.6f;
		Sounds?.PlayFlat( "fatigue_breath" );
	}
}
