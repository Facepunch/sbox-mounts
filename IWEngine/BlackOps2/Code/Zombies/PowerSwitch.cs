namespace BlackOps2;

/// <summary>Turns on the power for the whole map, or a generator for the machines around it.</summary>
[Hide]
public sealed class PowerSwitch : Component, IShop
{
	const float ThrowTime = 0.3f, ThrowAngle = -90, ProgressStep = 1.5f;
	const string Sparks = "maps/zombie/fx_zmb_pswitch_spark", Done = "maps/zombie_tomb/fx_tomb_capture_complete", Progress = "maps/zombie_tomb/fx_tomb_capture_progression";

	internal PowerPlan Plan { get; set; }
	internal GameObject[] Parts { get; set; } = [];

	bool _on, _checked, _starts;
	TimeSince _since;
	TimeUntil _nextPuff;
	(Transform Lever, Transform[] Others)? _rest;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;
	static ZombiesMode Mode => ZombiesMode.Current;

	IEnumerable<Vector3> IShop.Counters => Plan is null || _on || !IsThere ? [] : [Plan.Counter];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) =>
		Plan is null || _on || Mode is not { } mode || ZombiesMode.IsDown( player ) || ZombiesMode.IsDrinking( player ) || mode.ChargeOf( Plan.Id ) > 0 ? null
			: (Plan.IsGenerator ? $"start {Plan.Title}" : Plan.Title, mode.CostOf( Plan ), mode.WhyNot( player, Plan ));

	void IShop.Buy( PlayerController player )
	{
		if ( ((IShop)this).Offer( player ) is not { } offer ) return;
		if ( offer.Problem is null ) ZombiesMode.TurnOn( player, Plan.Id );
		else if ( Sounds is { } sounds ) sounds.PlayAt( sounds.FirstOf( "zmb_no_cha_ching", "evt_perk_deny" ), Plan.Middle );
	}

	/// <summary>Someone has to build it first on one of the maps.</summary>
	bool IsThere => _on || Mode?.IsThere( BuildKind.PowerSwitch ) != false;

	// Maps are built while another clock runs
	protected override void OnStart() => _since = 10;

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		_rest ??= Parts.Length == 0 ? default : (Parts[0].WorldTransform, Parts.Select( x => Parts[0].WorldTransform.ToLocal( x.WorldTransform ) ).ToArray());
		bool on = mode.IsOn( Plan.Id ), starts = mode.ChargeOf( Plan.Id ) > 0 && !on;
		if ( on != _on )
		{
			_on = on;
			_since = _checked ? 0 : 10;
			if ( on && _checked )
			{
				if ( !Plan.IsGenerator ) Sounds?.PlayAt( "zmb_switch_flip", Plan.Middle );
				EffectSystem.Play( Scene, Plan.IsGenerator ? Done : Sparks, Plan.Middle, Vector3.Up );
			}
		}
		if ( starts != _starts )
		{
			_starts = starts;
			if ( starts ) Sounds?.PlayAt( "zmb_capturezone_generator_alarm", Plan.Middle );
			Sounds?.PlayAt( starts || on ? "zmb_capturezone_generator_piston_start" : "zmb_capturezone_generator_piston_stop", Plan.Middle );
		}
		if ( starts && _nextPuff )
		{
			_nextPuff = ProgressStep;
			EffectSystem.Play( Scene, Progress, Plan.Middle, Vector3.Up );
		}
		_checked = true;
		foreach ( var part in Parts.Where( x => x.IsValid() ) ) part.Enabled = IsThere;
		if ( _rest is not { } rest || Parts.Any( x => !x.IsValid() ) ) return;
		float done = Math.Clamp( _since / ThrowTime, 0, 1 );
		var lever = rest.Lever.WithRotation( rest.Lever.Rotation * Rotation.FromRoll( ThrowAngle * (_on ? done : 1 - done) ) );
		for ( int i = 0; i < Parts.Length; i++ ) Parts[i].WorldTransform = lever.ToWorld( rest.Others[i] );
	}
}
