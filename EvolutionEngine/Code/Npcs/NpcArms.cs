using System;

namespace EvolutionEngine;

/// <summary>The sounds and effects of what an enemy fights with: a gun, a blade or its claws.</summary>
internal sealed class NpcArms( WarframeMount mount, SoundSource source, FxAnchor anchor, string weapon, NpcDefinition definition )
{
	/// <summary>From how far a muzzle flash is worth showing, in inches.</summary>
	const float FlashReach = 6000;
	/// <summary>How far around a hit its surface is looked for. A melee attack says less precisely where it hit.</summary>
	const float ShotReach = 8, StrikeReach = 24;
	/// <summary>The longest that a bolt flies, in seconds. The game's are slow, but here the damage is already done.</summary>
	const float LongestFlight = 0.3f;
	/// <summary>A shot this soon in an attack has nothing to charge, in seconds.</summary>
	const float ChargeDelay = 0.15f;
	const float ChargeFade = 0.1f;

	/// <summary>Shared by all enemies, so that a crowd is not a wall of noise and light.</summary>
	static readonly Limit Shots = new( 45 ), Flashes = new( 40 ), Tracers = new( 60 ), Hits = new( 40 ), HitSounds = new( 14 );

	readonly NpcArmsData _data = NpcArmsData.Find( mount, weapon, definition );
	readonly List<FxPlayer> _held = [], _swing = [], _charge = [];
	readonly List<SoundHandle> _chargeSounds = [];
	readonly List<(TimeUntil Until, Vector3 At, Vector3 Normal)> _landing = [];
	FxAnchor _weapon;
	float _pitch = 1;
	int _attack = -1, _serial = -1;
	TimeSince _started, _shot = 100;
	bool _hasFired, _hasCharged, _canSwing, _hasSwung;

	/// <summary>So many each second, with room for a few at once.</summary>
	sealed class Limit( float perSecond )
	{
		float _left = perSecond / 2, _time;

		public bool TryUse()
		{
			float now = RealTime.Now;
			_left = MathF.Min( _left + MathF.Max( now - _time, 0 ) * perSecond, perSecond / 2 );
			_time = now;
			if ( _left < 1 ) return false;
			_left--;
			return true;
		}
	}

	/// <summary>Runs every frame.</summary>
	/// <param name="attack">The number of the attack that is going on, or -1.</param>
	/// <param name="serial">Changes with each attack.</param>
	/// <param name="time">How far the animation of the attack is, as a fraction.</param>
	public void Update( int attack, int serial, float time )
	{
		if ( _data is null ) return;
		if ( _weapon is null ) Hold();
		for ( int i = 0; i < _landing.Count; i++ )
		{
			if ( _landing[i].Until > 0 ) continue;
			var (_, at, normal) = _landing[i];
			_landing.RemoveAt( i-- );
			Land( at, normal );
		}

		if ( serial != _serial || attack != _attack )
		{
			if ( _attack >= 0 ) EndAttack();
			// The first shot can arrive before the attack that it belongs to.
			(_attack, _serial, _started, _hasFired) = (attack, serial, 0, _shot < ChargeDelay);
			_hasCharged = _canSwing = _hasSwung = false;
		}
		if ( attack < 0 ) return;
		if ( definition.IsMelee ) UpdateSwing( attack, time );
		else if ( !_hasFired && !_hasCharged && _started > ChargeDelay ) StartCharge();
	}

	/// <summary>For each pellet of a shot.</summary>
	/// <param name="first">Whether it is the first pellet, which brings the sound and the flash.</param>
	/// <param name="to">Where it ends.</param>
	/// <param name="normal">Of what it hit, or zero for nothing.</param>
	public void Shoot( bool first, Vector3 to, Vector3 normal )
	{
		if ( _data is null || _weapon is null || _weapon.Bone( _data.Bone ) is not { } place ) return;
		var scene = anchor.Root.Scene;
		if ( first )
		{
			(_shot, _hasFired) = (0, true);
			StopCharge();
			if ( Shots.TryUse() )
				foreach ( var sound in _data.Fire ) source.Play( sound, pitch: _pitch );
			if ( (scene.Camera is not { } camera || camera.WorldPosition.Distance( place.Position ) < FlashReach) && Flashes.TryUse() ) Attach( _data.Flash, null );
		}

		var muzzle = place.PointToWorld( _data.Muzzle );
		float flight = 0;
		if ( _data.Tracer is { } tracer && Tracers.TryUse() )
		{
			FxTracer.Play( scene, tracer, muzzle, to, LongestFlight );
			flight = MathF.Min( tracer.FlightTime( muzzle.Distance( to ) ), LongestFlight );
		}
		if ( normal.IsNearZeroLength ) return;
		if ( flight > 0 ) _landing.Add( (flight, to, normal) );
		else Land( to, normal );
	}

	/// <summary>A melee attack that hit something.</summary>
	/// <param name="normal">Back to the enemy.</param>
	public void Strike( Vector3 at, Vector3 normal )
	{
		if ( _data is not null && !normal.IsNearZeroLength ) Hit( at, normal, StrikeReach, true );
	}

	public void Stop()
	{
		StopCharge();
		Finish( _swing );
		Finish( _held );
		_landing.Clear();
		_weapon = null;
	}

	void Hold()
	{
		// Effects can name bones that only the weapon had, and those are then at the weapon.
		_weapon = new( anchor.Root, x => x == _data.Bone && anchor.Bone( x ) is { } bone ? bone.WithScale( 1 ).ToWorld( _data.Hand ) : null );
		_pitch = Game.Random.Float( _data.FirePitch.Min, _data.FirePitch.Max );
		Attach( _data.Held, _held );
	}

	void EndAttack()
	{
		StopCharge();
		Finish( _swing );
		if ( !_hasFired || definition.IsMelee ) return;
		foreach ( var sound in _data.StopFire ) source.Play( sound );
	}

	void UpdateSwing( int attack, float time )
	{
		if ( attack >= _data.Sweeps.Length ) return;
		var (start, end) = _data.Sweeps[attack];
		// The animation can still be at the end of the attack before.
		_canSwing |= time < start;
		if ( _canSwing && !_hasSwung && time >= start )
		{
			_hasSwung = true;
			foreach ( var sound in _data.Swing ) source.Play( sound );
			Attach( _data.Swinging, _swing );
		}
		else if ( _hasSwung && time > end ) Finish( _swing );
	}

	void StartCharge()
	{
		_hasCharged = true;
		foreach ( var sound in _data.Charge )
			if ( source.Play( sound ) is { } handle ) _chargeSounds.Add( handle );
		Attach( _data.Charging, _charge );
	}

	void StopCharge()
	{
		foreach ( var sound in _chargeSounds )
			if ( sound.IsValid() ) sound.Stop( ChargeFade );
		_chargeSounds.Clear();
		Finish( _charge );
	}

	void Land( Vector3 at, Vector3 normal )
	{
		if ( Hits.TryUse() ) Hit( at, normal, ShotReach, HitSounds.TryUse() );
	}

	/// <summary>Finds the surface on each computer, which is cheaper than to send it.</summary>
	void Hit( Vector3 at, Vector3 normal, float reach, bool hasSound )
	{
		if ( !anchor.Root.IsValid() ) return;
		var scene = anchor.Root.Scene;
		var trace = scene.Trace.Ray( at + normal * reach, at - normal * reach ).IgnoreGameObjectHierarchy( anchor.Root.Root ).WithoutTags( "trigger", "playercontroller", "playerclip" ).UseHitboxes( true ).Run();
		FxPlayer.Hit( scene, _data.Hit, at, normal, trace.Surface, trace.GameObject );
		if ( !hasSound ) return;
		// The game has other recordings for players than for its enemies.
		bool isPlayer = trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<PlayerController>() is not null;
		foreach ( var sound in _data.HitSounds.For( isPlayer ? "PLAYER_FLESH" : WeaponEffects.MaterialOf( trace.Surface, trace.GameObject ) ) ) Sound.Play( sound.Event, at );
	}

	/// <param name="players">Remembers them, for those that have to end. Null for those that end by themselves.</param>
	void Attach( WeaponEffect[] effects, List<FxPlayer> players )
	{
		foreach ( var effect in effects )
		{
			if ( !effect.Shows( false ) ) continue;
			var place = effect.Place.WithPosition( effect.Place.Position * _data.Scale );
			if ( FxPlayer.Attach( _weapon, effect.Path, _data.Bone, place, null, effect.Scale * _data.Scale ) is { } player ) players?.Add( player );
		}
	}

	static void Finish( List<FxPlayer> players )
	{
		foreach ( var player in players )
			if ( player.IsValid() ) player.Finish();
		players.Clear();
	}
}
