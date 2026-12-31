using System;

namespace Descent;

// Port of descent_impact.lua.
public sealed partial class DescentRobot
{
	Angles? _impactAngularVelocity;
	int _impactSkipAi;

	/// <summary>Descent_ApplyImpactRotation.</summary>
	void ApplyImpactRotation( Vector3 force, float mass )
	{
		if ( force.LengthSquared == 0 ) return;
		float magnitude = force.Length / 8;
		float rate = 4;
		if ( magnitude >= 1f / 256 && magnitude >= mass / 16384 )
		{
			rate = MathF.Max( mass / magnitude, 0.25f );
			_impactSkipAi = 2; // an effective hit skips the next two AI frames
		}
		var goal = ToAngles( force );
		var current = ToAngles( Forward );
		var previous = _impactAngularVelocity ?? default;

		static float AngularVelocity( float target, float angle, float old, float rate )
		{
			float delta = AngleDifference( target, angle ) / rate;
			if ( MathF.Abs( delta ) < 360f / 16 ) delta *= 4;
			if ( delta * old < 0 && MathF.Abs( delta ) < 360f / 8 ) delta /= 4;
			return delta;
		}

		_impactAngularVelocity = new Angles( AngularVelocity( goal.pitch, current.pitch, previous.pitch, rate ),
			AngularVelocity( goal.yaw, current.yaw, previous.yaw, rate ), 0 );
	}

	/// <summary>Descent_ApplyImpact.</summary>
	internal void ApplyImpact( Vector3 force, bool blast, float? worldScale = null )
	{
		if ( Dead || Health <= 0 ) return;
		// Hits only shove a boss when they are blasts.
		if ( !blast && IsBoss ) return;
		var profile = Profile;
		float impulseScale = worldScale ?? (blast ? MovementScale : UnitScale);
		Velocity += force * (impulseScale / profile.mass);
		int difficulty = Math.Clamp( Difficulty, 0, 4 );
		var rotationForce = blast ? force * (-2f * (7 - difficulty) / 8) : force / (4 + difficulty);
		ApplyImpactRotation( rotationForce, profile.mass );
	}

	/// <summary>
	/// Descent_UpdateImpact: returns true when this AI frame is skipped.
	/// </summary>
	bool UpdateImpact( float dt, FlightProfile profile )
	{
		if ( _impactAngularVelocity is { } angular )
		{
			float decay = Damping( Math.Clamp( profile.drag * 2.5f, 0, 1 ), dt );
			angular.pitch *= decay;
			angular.yaw *= decay;
			_impactAngularVelocity = angular;
			ApplyAngularTurn( angular, dt );
		}
		if ( _impactSkipAi > 0 )
		{
			_impactSkipAi--;
			Velocity *= Damping( Math.Clamp( profile.drag, 0, 1 ), dt );
			return true;
		}
		_impactAngularVelocity = null;
		return false;
	}

	/// <summary>
	/// Descent_WeaponImpact. The addon reads Descent weapon data off the inflictor; <paramref name="weapon"/>
	/// is that profile (null for non-Descent damage: Vulcan-style bullets and generic force use the addon's reference weapons).
	/// </summary>
	internal void WeaponImpact( DamageContext hit )
	{
		if ( Dead || Health <= 0 ) return;
		var weapon = hit.Weapon;
		if ( weapon is not null )
		{
			var impact = hit.Impact;
			if ( hit.Blast && weapon.DamageRadius > 0 )
			{
				var origin = impact?.Position ?? hit.InflictorPosition;
				var offset = WorldPosition - origin;
				float radius = hit.RadiusDamageRadius ?? weapon.DamageRadius * MovementScale;
				float falloff = MathF.Max( 1 - offset.Length / radius, 0 );
				int d = Math.Clamp( hit.Difficulty ?? 2, 0, 4 );
				float strength = weapon.Strength[d];
				ApplyImpact( offset.Normal * strength * falloff, true );
			}
			// A direct hit by a player's projectile transfers momentum as an elastic collision.
			if ( impact is not null && impact.Target == GameObject && hit.AttackerIsPlayer && (!hit.Blast || hit.DirectDamage <= 0) )
			{
				float robotMass = Profile.mass;
				float weaponMass = MathF.Max( weapon.Mass, 0.01f );
				var relativeVelocity = (impact.Velocity - Velocity) / UnitScale;
				ApplyImpact( relativeVelocity * (2 * robotMass * weaponMass / (robotMass + weaponMass)), false );
			}
			return;
		}

		if ( hit.Bullet )
		{
			var vulcan = GameMount.Current.Pig.Weapons[11];
			if ( vulcan is null ) return;
			var direction = hit.Force;
			if ( direction.LengthSquared <= 0 )
			{
				if ( !hit.Attacker.IsValid() ) return;
				direction = Center - hit.AttackerShootPosition;
			}
			if ( direction.LengthSquared <= 0 ) return;
			var p = Profile;
			int d = Math.Clamp( Difficulty, 0, 4 );
			float worldScale = MovementScale;
			float weaponMass = vulcan.Mass, weaponSpeed = vulcan.Speed[d];
			var relativeVelocity = direction.Normal * weaponSpeed - Velocity / worldScale;
			ApplyImpact( relativeVelocity * (2 * p.mass * weaponMass / (p.mass + weaponMass)), false, worldScale );
			return;
		}

		// Everything else: the addon's reference weapon 0 (laser) momentum, scaled by DescentGModImpulseScale (1).
		var force = hit.Force;
		if ( force.LengthSquared <= 0 ) return;
		var reference = GameMount.Current.Pig.Weapons[0];
		if ( reference is null ) return;
		var prof = Profile;
		int diff = Math.Clamp( Difficulty, 0, 4 );
		float refMass = reference.Mass;
		if ( refMass <= 0 ) refMass = 0.5f;
		float refSpeed = reference.Speed[diff];
		float momentum = 2 * prof.mass * refMass * refSpeed / (prof.mass + refMass);
		ApplyImpact( force.Normal * momentum, hit.Blast, MovementScale );
		float speedCap = prof.maxSpeed * MovementScale;
		if ( speedCap > 0 && Velocity.Length > speedCap ) Velocity = Velocity.Normal * speedCap;
	}
}
