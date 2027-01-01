using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed partial class Firearm : Component.IDamageable.IEvents
{
	[Property] public int RecoilSeed { get; set; }

	Vector2[] primaryKicks, alternateKicks;
	Vector2 punch, velocity, viewPunch, flinch;
	Angles cameraKick;
	float recoilIndex;
	int settledStep = int.MaxValue, flinchEnd;
	double recoveryStart, lastKick, lastHit;
	bool HasPunch => recoilIndex > 0 || punch != default || flinch != default;

	const float ViewTracking = 0.45f;
	const float ViewPunchScale = 0.055f;
	const float ViewPunchDecay = 18;
	const float TickInterval = 1 / 64f;
	const float Step = TickInterval / 2;
	const float MinPunch = 1 / 32f;
	const float MinSpeed = MinPunch / Step;
	static readonly float PunchDecay = MathF.Exp( -8 * Step );
	static readonly float VelocityDecay = MathF.Exp( -4.5f * Step );

	public override Ray AimRay => AimAt( Time.NowDouble );

	Ray AimAt( double time )
	{
		var ray = base.AimRay;
		if ( !HasPunch || !Owner.IsValid() ) return ray;

		// Shots use the previous simulation tick. In third person remove the kick applied to the last rendered view.
		var offset = Recoil( time - TickInterval );
		if ( Owner.ThirdPerson && Scene.Camera.IsValid() ) offset -= cameraKick;
		return ray with { Forward = (Rotation.LookAt( ray.Forward ).Angles() + offset).Forward };
	}

	// The short kick on each shot affects the camera only, independently of aim recovery.
	Angles CameraRecoil( double time )
	{
		if ( !HasPunch ) return default;
		var elapsed = (float)(time - lastKick);
		var extra = viewPunch * MathF.Exp( -ViewPunchDecay * elapsed );
		var offset = PunchAt( elapsed, camera: true ) * (2 * ViewTracking) + extra;
		var hit = FlinchAt( time, camera: true ) * (2 * ViewTracking);
		return new Angles( offset.x + hit.x, offset.y, hit.y );
	}

	Angles Recoil( double time )
	{
		var offset = PunchAt( (float)(time - lastKick) ) * 2;
		var hit = FlinchAt( time, camera: false ) * 2;
		return new Angles( offset.x + hit.x, offset.y, hit.y );
	}

	static readonly TagSet ArmTags = ["arm", "hand", "left_arm", "right_arm"];

	// CS2 keeps damage pitch and roll separate from the weapon's pitch and yaw.
	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || !IsActive || hit.Victim != Owner?.GameObject || hit.Cancelled || hit.AcceptedDamage <= 0 ) return;
		var tags = hit.DamageInfo.Tags;
		if ( !tags.Has( "bullet" ) || tags.HasAny( ArmTags ) || tags.HasAny( LegTags ) ) return;

		// Citizen tags the neck as head too. CS2 gives it the torso response.
		Flinch( hit.AcceptedDamage, tags.Has( "head" ) && !tags.Has( "neck" ) );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void Flinch( float damage, bool head )
	{
		if ( !IsActive ) return;
		var pitch = head ? Math.Min( 36, damage * 0.6f ) : damage * 0.1f;
		var roll = head ? Math.Clamp( damage * Game.Random.Float( -3, 3 ), -27, 27 ) : 0;
		flinch = FlinchAt( Time.NowDouble, camera: true ) + new Vector2( -pitch, roll );
		lastHit = Time.NowDouble;
		flinchEnd = int.MaxValue;
	}

	Vector2 FlinchAt( double time, bool camera ) =>
		SamplePunch( flinch, default, (float)(time - lastHit), camera, ref flinchEnd );

	Vector2 PunchAt( float elapsed, bool camera = false ) =>
		SamplePunch( punch, velocity, elapsed, camera, ref settledStep );

	// CS2 samples between two half-tick steps. Integrate from the previous shot so
	// rendering more frames never changes the next shot's direction.
	static Vector2 SamplePunch( Vector2 offset, Vector2 speed, float elapsed, bool camera, ref int settledStep )
	{
		// Aim samples one half-tick ahead, including a shot just after landing.
		var steps = elapsed / Step + (camera ? 0 : 1);
		if ( steps < 0 || steps >= settledStep ) return default;
		var count = (int)steps;
		for ( int i = 0; i < count; i++ )
		{
			// Once neither the angle nor a full step of velocity can clear the threshold,
			// subsequent camera frames can skip the integration until another shot.
			if ( offset.LengthSquared < MinPunch * MinPunch && speed.LengthSquared < MinSpeed * MinSpeed )
			{
				settledStep = i;
				return default;
			}
			offset = AdvancePunch( offset, speed );
			speed *= VelocityDecay;
		}

		var result = Vector2.Lerp( offset, AdvancePunch( offset, speed ), steps - count );
		return result.Length < MinPunch ? default : result;
	}

	static Vector2 AdvancePunch( Vector2 offset, Vector2 speed )
	{
		var length = offset.Length;
		var drag = length > 0 ? Math.Max( 0, PunchDecay - 18 * Step / length ) : 0;
		return offset * drag + speed * (Step * (1 + VelocityDecay) / 2);
	}

	// Recovery starts at the next eligible tick, then falls tenfold every half second.
	float RecoveredIndex( double time )
	{
		var rest = time - recoveryStart;
		if ( rest <= 0 || recoilIndex == 0 ) return recoilIndex;
		var index = recoilIndex * MathF.Pow( 0.1f, (float)rest * 2 );
		return index < 0.1f ? 0 : index;
	}

	// Landings add an angle to the current pose. Only shots add velocity and advance the spray.
	void AdvanceRecoil( double time, bool landing )
	{
		var elapsed = Math.Max( 0, (float)(time - lastKick) );
		punch = PunchAt( elapsed, camera: landing );
		velocity *= MathF.Exp( -4.5f * elapsed );
		if ( velocity.LengthSquared < MinPunch * MinPunch ) velocity = default;
		viewPunch *= MathF.Exp( -ViewPunchDecay * elapsed );
		lastKick = time;
		settledStep = int.MaxValue;
	}

	void Kick( Accuracy mode, float index, double firedAt )
	{
		if ( !IsHeld && !IsProxy && GetComponent<Rigidbody>() is { } body )
		{
			// Use the same physical kick as a loose Source weapon.
			body.ApplyForce( GetMuzzleTransform().Rotation.Up * 100000f );
			return;
		}
		if ( !Owner.IsValid() || IsProxy || mode.Kick == 0 ) return;
		AdvanceRecoil( firedAt, landing: false );
		ref var pattern = ref (Alternate ? ref alternateKicks : ref primaryKicks);
		pattern ??= BuildPattern( mode );
		int kick = PrimaryAutomatic ? (int)index % pattern.Length : Game.Random.Next( pattern.Length );
		velocity += pattern[kick];
		viewPunch += pattern[kick] * ViewPunchScale;
		recoilIndex = index + 1;
	}

	void ResetRecoil()
	{
		punch = velocity = viewPunch = flinch = default;
		flinchEnd = 0;
		settledStep = int.MaxValue;
		cameraKick = default;
		lastKick = recoveryStart = 0;
		recoilIndex = 0;
	}

	Vector2[] BuildPattern( Accuracy mode )
	{
		var random = new WeaponRandom();
		random.Reset( RecoilSeed );
		var pattern = new Vector2[64];
		float angle = 0, magnitude = 0;
		for ( int i = 0; i < pattern.Length; i++ )
		{
			var weight = PrimaryAutomatic && i > 0 ? 0.55f : 1;
			angle = float.Lerp( angle, mode.KickAngle + random.Variation( mode.AngleVariance ), weight );
			magnitude = float.Lerp( magnitude, mode.Kick + random.Variation( mode.KickVariance ), weight );
			if ( PrimaryAutomatic && i < 4 ) magnitude *= float.Lerp( 0.75f, 1, i / 4f );
			var (sin, cos) = MathF.SinCos( angle.DegreeToRadian() );
			pattern[i] = new Vector2( -cos, -sin ) * magnitude;
		}
		return pattern;
	}
}
