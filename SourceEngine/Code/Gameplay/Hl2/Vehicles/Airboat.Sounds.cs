using System;

namespace Source1.Hl2;

public sealed partial class Airboat
{
	protected override Vector3 EnginePosition => new( -74.51f, 0.22f, 49.55f ); // Airboat.Propeller_Solid
	protected override string HeadlightAttachment => "vehicle_headlight";
	protected override string ImpactSound( float speed, float speedChange ) => "Airboat_impact_hard";

	SoundLoop _motor, _fan, _fanFast, _lapping, _water, _gun;
	TimeUntil _startup, _nextLapping;
	float _lappingTarget, _lappingPitch, _lappingRate;
	float _fanGain, _fastGain, _fanPitch, _lappingGain;
	bool _wet, _lit;

	protected override SoundHandle EngineSound( bool started )
	{
		if ( !started ) return PlaySound( "Airboat_engine_stop", EnginePosition );
		var start = PlaySound( "Airboat_engine_start", EnginePosition );
		_startup = (start?.SoundFile?.Duration ?? 0) - 0.1f;
		_fanPitch = 0.2f;
		_wet = InWater;
		return start;
	}

	protected override void UpdateSounds( float speed )
	{
		// Source reports whole mph. A stationary boat shouldn't start the fast water loop.
		var ratio = (MathF.Floor( MathF.Abs( speed ) ) / 34).Clamp( 0, 1 );
		UpdateMotor( ratio );
		UpdateFan( ratio );
		UpdateWater( ratio );

		if ( _lit != Headlights )
		{
			_lit = Headlights;
			PlaySound( _lit ? "Airboat_headlight_on" : "Airboat_headlight_off" );
		}

		if ( !Firing && _gun.Playing ) PlaySound( "Airboat.FireGunRevDown", Gun.Pivot );
		if ( Firing ) _gun.Play( this, "Airboat.FireGunLoop", 1, offset: Gun.Pivot );
		else _gun.Stop( 0.01f );
	}

	void UpdateMotor( float ratio )
	{
		// The idle recording stays under the fan at every speed. It overlaps the last
		// tenth of the starter, then settles over four seconds before following speed.
		float remaining = _startup;
		if ( remaining > 0 ) return;
		var settle = 1 + remaining / 4;
		var gain = 0.22f + 0.4f * (settle > 0 ? settle : ratio);
		var pitch = 0.8f + (settle > 0 ? 0.2f * settle : 0.6f * ratio);
		_motor.Play( this, "Airboat_engine_idle", gain, pitch, EnginePosition );
	}

	void UpdateFan( float ratio )
	{
		// Below 80% speed the fan follows throttle. Only the top fifth blends in the fast blades.
		var throttle = MathF.Abs( Throttle );
		var fast = ((ratio - 0.8f) / 0.2f).Clamp( 0, 1 );
		var cruising = ratio >= 0.8f;
		_fanGain = _fanGain.Approach( cruising ? 1 - fast : throttle, Time.Delta * (cruising ? 1 : 4) );
		_fastGain = _fastGain.Approach( fast, Time.Delta );
		_fanPitch = _fanPitch.Approach( throttle + 0.2f, Time.Delta * 4 );
		_fan.Play( this, "Airboat_fan_idle", 0.82f * _fanGain, _fanPitch, EnginePosition );
		_fanFast.Play( this, "Airboat_fan_fullthrottle", 0.82f * _fastGain, offset: EnginePosition );
	}

	void UpdateWater( float ratio )
	{
		if ( InWater && !_wet )
		{
			var velocity = Body.Velocity;
			if ( MathF.Abs( velocity.x ) > 400 || MathF.Abs( velocity.y ) > 400 || MathF.Abs( velocity.z ) > 400 )
			{
				PlaySound( "Airboat_impact_splash" );
				if ( MathF.Abs( velocity.z ) > 200 ) PlaySound( "Airboat_impact_hard" );
			}
		}
		_wet = InWater;
		if ( !InWater )
			_lappingGain = 0;
		else if ( ratio > 0.1f )
			_lappingGain = _lappingGain.Approach( 0, Time.Delta );
		else
		{
			// Quiet water laps against the pontoons at slightly different levels and pitches.
			if ( _lappingGain == 0 )
			{
				_lappingTarget = _lappingPitch = 1;
				_lappingRate = 0.5f;
				_nextLapping = Game.Random.Float( 1, 3 );
			}
			else if ( _nextLapping <= 0 )
			{
				_lappingTarget = Game.Random.Float( 0.2f, 1 );
				_lappingPitch = Game.Random.Float( 0.9f, 1.1f );
				_lappingRate = MathF.Abs( _lappingTarget - _lappingGain ) / Game.Random.Float( 1, 3 );
				_nextLapping = Game.Random.Float( 2, 4 );
			}
			_lappingGain = _lappingGain.Approach( _lappingTarget, Time.Delta * _lappingRate );
		}
		_lapping.Play( this, "Airboat_water_stopped", _lappingGain, _lappingPitch );
		_water.Play( this, "Airboat_water_fast", InWater ? ratio : 0 );
	}

	protected override void StopSounds()
	{
		_motor.Stop();
		_fan.Stop();
		_fanFast.Stop();
		_lapping.Stop();
		_water.Stop();
		_gun.Stop( 0.01f );
		_fanGain = _fastGain = _lappingGain = 0;
		_lit = false;
	}
}
