using System;

namespace Source1.Hl2;

public abstract partial class Jeep
{
	protected override string HeadlightAttachment => "headlight";
	protected abstract string SoundPrefix { get; }
	protected override string ImpactSound( float speed, float speedChange )
	{
		if ( speed <= 350 || speedChange <= 250 ) return null;
		return _soundGear > 1 && speed > 450 && speedChange > 350 ? "ATV_impact_heavy" : "ATV_impact_medium";
	}

	// jeep_test.txt and jalopy.txt use the same sound gears. Their recordings include
	// the rev climb, so sound speed catches up more slowly than the actual wheels.
	static readonly (float Limit, float Rate, string Cue)[] SoundGears =
	[
		(0.27f, 1, "rev"),
		(0.5f, 0.05f, "firstgear"),
		(0.75f, 0.052f, "secondgear"),
		(0.95f, 0.034f, "thirdgear"),
		(1.5f, 0.033f, "fourthgear")
	];

	SoundHandle _engine, _skid;
	string _cue;
	float _soundSpeed;
	int _soundGear;
	TimeUntil _hold;

	protected override SoundHandle EngineSound( bool started )
	{
		if ( !started ) return PlaySound( CanRun() ? SoundPrefix + "engine_stop" : "ATV_stall_in_water", EnginePosition );

		_soundSpeed = 0;
		_soundGear = 0;
		ChangeEngine( "engine_start", 4 );
		return null;
	}

	void ChangeEngine( string cue, float hold = 0, bool resume = false )
	{
		if ( cue == _cue && _engine.IsValid() ) return;
		_engine?.Stop( 0.25f );
		_cue = cue;
		_hold = hold;
		_engine = PlaySound( SoundPrefix + cue + (resume ? "_noshift" : ""), EnginePosition );
	}

	void UpdateEngine( float speed )
	{
		var target = Throttle < 0 ? 0 : (MathF.Abs( speed ) / 35).Clamp( 0, 1 );
		if ( target < _soundSpeed ) _soundSpeed = target;
		else if ( Throttle > 0 ) _soundSpeed = _soundSpeed.Approach( target, SoundGears[_soundGear].Rate * Time.Delta );

		var previous = _soundGear;
		while ( _soundGear + 1 < SoundGears.Length && _soundSpeed > SoundGears[_soundGear].Limit ) _soundGear++;
		while ( _soundGear > 0 && _soundSpeed <= SoundGears[_soundGear - 1].Limit ) _soundGear--;

		if ( Boosting )
		{
			ChangeEngine( "turbo_on", 2.5f );
			return;
		}
		if ( _cue == "engine_start" && Throttle != 0 ) _hold = 0;
		if ( _hold > 0 ) return;

		if ( Throttle < 0 )
		{
			ChangeEngine( "reverse", 0.5f );
			return;
		}
		if ( Throttle == 0 )
		{
			if ( _soundGear == 0 ) ChangeEngine( "engine_idle" );
			else if ( _cue is not ("throttleoff_fastspeed" or "throttleoff_slowspeed") )
				ChangeEngine( _soundGear >= 2 ? "throttleoff_fastspeed" : "throttleoff_slowspeed" );
			return;
		}

		// Reapplying throttle in gear continues the recording without another shift.
		var resume = previous > _soundGear || _cue is "throttleoff_fastspeed" or "throttleoff_slowspeed" or "turbo_on";
		ChangeEngine( SoundGears[_soundGear].Cue, 0.5f, resume && _soundGear > 0 );
	}

	protected override void UpdateSounds( float speed )
	{
		UpdateEngine( speed );

		// FourWheelVehiclePhysics raises the skid threshold at walking speed and holds
		// a skid until lateral slip falls back below the minimum.
		var forward = MathF.Abs( speed ) * Mph;
		const float minimum = 10;
		var threshold = _skid.IsValid() ? minimum : forward * 0.15f;
		if ( threshold < minimum )
			threshold = (8 * minimum).LerpTo( minimum, (forward * 0.15f / minimum).Clamp( 0, 1 ) );
		var slip = MathF.Abs( Body.Velocity.Dot( WorldRotation.Left ) );
		if ( slip <= threshold || Suspension == Vector4.One ) Stop( ref _skid );
		else if ( !_skid.IsValid() ) _skid = PlaySound( SoundPrefix + "skid_normalfriction" );
	}

	protected override void StopSounds()
	{
		Stop( ref _engine );
		Stop( ref _skid );
	}
}

public sealed partial class Buggy
{
	SoundLoop _charge;
	TimeSince _windUp;

	protected override void UpdateSounds( float speed )
	{
		base.UpdateSounds( speed );
		if ( Charging && !_charge.Playing ) _windUp = 0;
		_charge.Play( this, "Jeep.GaussCharge", Charging ? 1 : 0, 0.5f + 2 * MathF.Min( _windUp / 3, 1 ), Gun.Pivot );
	}

	protected override void StopSounds()
	{
		base.StopSounds();
		_charge.Stop();
	}
}
