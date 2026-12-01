namespace Source1.JabroniBrawl;

public sealed class QuadRocket : RocketProjectile
{
	const float InitialThrust = 400;
	const float SeekInterval = 0.1f;
	const float DeviationInterval = 0.2f;
	const float MinBurnoutSpeed = 1000;
	TimeUntil _nextSeek;
	TimeUntil _nextDeviation = DeviationInterval;
	Rotation _heading;
	bool _burnedOut;

	internal bool Barrage { get; set; }
	protected override string FlightSound => "JB.Projectile.ClassicRocket.Flight";
	protected override string ExplosionSound => "JB.Projectile.ClassicRocket.Explode";

	protected override void OnStart()
	{
		base.OnStart();
		_heading = WorldRotation;
		if ( !Visual.IsValid() || MountedEffects.BeamTexture( "sprites/smoke", MountName ) is not { } smoke ) return;
		var trail = Visual.AddComponent<TrailRenderer>();
		trail.Texturing = smoke;
		trail.LifeTime = 0.5f;
		trail.Width = 5;
		trail.Color = Gradient.FromColors( Color.White, Color.White.WithAlpha( 0 ) );
		trail.Opaque = false;
		trail.Face = SceneLineObject.FaceMode.Camera;
	}

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace;

	protected override Rotation NextRotation() => _heading;

	protected override void Steer()
	{
		if ( Barrage && _nextDeviation <= 0 )
		{
			_nextDeviation += DeviationInterval;
			var angles = _heading.Angles() + new Angles( Game.Random.Float( -8, 8 ), Game.Random.Float( -8, 8 ), 0 );
			_heading = angles.ToRotation();
		}
		if ( _nextSeek > 0 ) return;
		_nextSeek += SeekInterval;

		var speed = Velocity.Length;
		var burning = Age < 1;
		var drive = burning ? 0.8f * speed + InitialThrust : 0.798f * speed;
		Velocity = _heading.Forward * drive + Velocity * 0.2f;
		var inWater = SourceWaterMap.IsUnderwater( Scene, WorldPosition );
		if ( burning )
		{
			var limit = inWater ? 300 : 2000;
			if ( Velocity.Length > limit ) Velocity = Velocity.Normal * limit;
		}
		else if ( !inWater && Velocity.Length < MinBurnoutSpeed )
		{
			_burnedOut = true;
		}
	}

	protected override bool Simulate()
	{
		if ( !_burnedOut ) return true;
		Explode( particle: "jb_explosion_base", sound: ExplosionSound );
		return false;
	}

	protected override float BlastDamageAt( GameObject target, Vector3 origin, Vector3 center, out Vector3 position )
	{
		var damage = base.BlastDamageAt( target, origin, center, out position );
		return !Barrage && target == Attacker ? damage * 0.1f : damage;
	}

	protected override float BlastImpulse( GameObject target, float damage )
	{
		if ( Barrage ) return 50000 * damage / Damage;
		// Self damage is scaled separately from the rocket jump's impulse.
		return target == Attacker ? 600 * damage / (Damage * 0.1f) : 150 * damage / Damage;
	}
}
