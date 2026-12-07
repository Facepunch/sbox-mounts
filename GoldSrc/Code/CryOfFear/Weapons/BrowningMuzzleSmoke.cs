namespace GoldSrc.CryOfFear;

[Hide]
public sealed class BrowningMuzzleSmoke : ParticleEmitter
{
	const int ParticleLimit = 20;
	const int SprayRate = 30;
	const float Lifetime = 1;

	internal static void Emit( GameMount mount, Transform muzzle, Rotation aim )
	{
		if ( mount?.GetIndexedSprite( "fog2" ) is not { } sprite ) return;
		var go = new GameObject( false, "Browning muzzle smoke" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = muzzle.Position,
			WorldRotation = aim * Rotation.FromYaw( 45 )
		};
		var particles = go.AddComponent<ParticleEffect>();
		particles.MaxParticles = ParticleLimit;
		particles.Lifetime = Lifetime;
		particles.ApplyShape = true;
		particles.Scale = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, CurveA = Ramp( 0, 50 ) };
		particles.ApplyRotation = true;
		particles.InitialRoll = new ParticleFloat( 0, 360 );
		particles.AngularVelocity = new ParticleVector3 { Z = new ParticleFloat( -50, 50 ) };
		particles.ApplyColor = true;
		particles.Gradient = new ParticleGradient
		{
			Type = ParticleGradient.ValueType.Gradient,
			GradientA = new Gradient(
				new Gradient.ColorFrame( 0, new Color( 0.016f, 0.02f, 0.024f ) ),
				new Gradient.ColorFrame( 1, new Color( 0.004f, 0.004f, 0.004f ) ) )
		};
		particles.ApplyAlpha = true;
		particles.Alpha = new ParticleFloat
		{
			Type = ParticleFloat.ValueType.CurveRange,
			CurveA = Ramp( 0, 0.1f ),
			CurveB = new Curve(
				LinearFrame( 0, 1 ),
				LinearFrame( 4f / 4.9f, 1 ),
				LinearFrame( 1, 0.1f ) )
		};
		particles.Damping = 0.5f;
		particles.Force = true;
		particles.ForceDirection = Vector3.Down;
		particles.ForceScale = 10;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Additive = true;
		var emitter = go.AddComponent<BrowningMuzzleSmoke>();
		emitter.Rate = SprayRate;
		emitter.Burst = 0;
		emitter.Loop = false;
		emitter.Duration = (float)ParticleLimit / SprayRate;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Lifetime + (float)ParticleLimit / SprayRate;
		go.Enabled = true;
	}

	public override bool Emit( ParticleEffect target )
	{
		if ( target.Emit( WorldPosition, Delta ) is not { } particle ) return false;
		var pitch = Rotation.FromPitch( Game.Random.Float( -45, 45 ) );
		particle.Velocity = (WorldRotation * pitch).Forward * 100;
		return true;
	}

	static Curve Ramp( float start, float end ) => new( LinearFrame( 0, start ), LinearFrame( 1, end ) );

	static Curve.Frame LinearFrame( float time, float value ) => new( time, value ) { Mode = Curve.HandleMode.Linear };
}
