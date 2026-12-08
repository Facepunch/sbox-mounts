using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

sealed class FlareEffects( GameObject parent )
{
	const string BurnSample = "weapons/flare/flare_burn.wav";

	GameObject _root;
	SoundHandle _burn;
	TimeUntil _nextBurnSound;

	internal void Update( GameMount mount, Vector3 position )
	{
		if ( mount is null ) return;
		if ( !_root.IsValid() ) Create( mount, position );
		_root.WorldPosition = position;

		if ( _nextBurnSound <= 0 )
		{
			_burn?.Stop();
			_burn = NpcAudio.Play( mount.NpcAudio.Find( BurnSample ), position, volume: 0.3f, attenuation: 0.8f );
			_nextBurnSound = 6.9f;
		}
		if ( _burn.IsValid() ) _burn.Position = position;
	}

	void Create( GameMount mount, Vector3 position )
	{
		_root = new GameObject( parent, false, "Burning flare effects" ) { NetworkMode = NetworkMode.Never, WorldPosition = position };
		var light = _root.AddComponent<PointLight>();
		light.LightColor = new Color( 1, 0.43f, 0.2f );
		light.Radius = 200;
		light.Shadows = true;

		AddSparks( _root, mount, 3 );
		if ( AddParticles( _root, mount, "muzzleflash", "Flare glow", 10, 1, 5, 10, 1, 0, additive: true ) is { } glow )
		{
			glow.ForceDirection = Vector3.Down;
			glow.ForceScale = 5;
		}
		if ( AddParticles( _root, mount, "fire", "Flare signal", 10, 2, 0, 40, 0.3f, 0, additive: false ) is { } signal )
		{
			signal.ForceDirection = Vector3.Up;
			signal.ForceScale = 40;
		}
		if ( AddParticles( _root, mount, "blacksmoke", "Flare smoke", 10, 2, 0, 90, 1, 1, additive: false ) is { } smoke )
		{
			smoke.ForceDirection = Vector3.Up + (Vector3.Forward + Vector3.Right).Normal * (30f / 70);
			smoke.ForceScale = 70;
		}

		_nextBurnSound = 0;
		_root.Enabled = true;
	}

	internal static void Strike( GameMount mount, Vector3 position )
	{
		var strike = new GameObject( false, "Flare strike" ) { NetworkMode = NetworkMode.Never, WorldPosition = position };
		var sparks = AddSparks( strike, mount, 0.2f );
		if ( !sparks.IsValid() )
		{
			strike.Destroy();
			return;
		}

		var emitter = sparks.GetComponent<ParticleSphereEmitter>( true );
		emitter.Loop = false;
		emitter.Duration = 0.25f;
		strike.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.45f;
		strike.Enabled = true;
	}

	static ParticleEffect AddSparks( GameObject root, GameMount mount, float lifetime )
	{
		var sparks = AddParticles( root, mount, "yelflare2", "Flare sparks", 40, lifetime, 10, 2, 0.25f, 0.05f, additive: true );
		if ( !sparks.IsValid() ) return null;
		sparks.Tint = new Color( 1, 0.5f, 0.25f );
		sparks.StartVelocity = 90;
		sparks.Damping = 1;
		sparks.ForceDirection = Vector3.Down;
		sparks.ForceScale = 300;
		sparks.Collision = true;
		sparks.CollisionRadius = 1;
		return sparks;
	}

	static ParticleEffect AddParticles( GameObject root, GameMount mount, string spriteName, string name, int rate, float lifetime,
		float startSize, float endSize, float startAlpha, float endAlpha, bool additive )
	{
		if ( mount.GetIndexedSprite( spriteName ) is not { } sprite ) return null;

		var go = new GameObject( root, true, name ) { NetworkMode = NetworkMode.Never };
		var particles = go.AddComponent<ParticleEffect>();
		particles.MaxParticles = (int)(rate * lifetime) + 1;
		particles.Lifetime = lifetime;
		particles.ApplyShape = true;
		particles.Scale = Ramp( startSize * 0.5f, endSize * 0.5f );
		particles.ApplyRotation = true;
		particles.InitialRoll = new ParticleFloat( 0, 360 );
		particles.ApplyColor = true;
		particles.ApplyAlpha = true;
		particles.Alpha = Ramp( startAlpha, endAlpha );
		particles.Force = true;
		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Additive = additive;
		var emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Rate = rate;
		emitter.Burst = 0;
		emitter.Radius = 0;
		emitter.Velocity = 0;
		return particles;
	}

	static ParticleFloat Ramp( float start, float end ) => new()
	{
		Type = ParticleFloat.ValueType.Curve,
		CurveA = new Curve(
			new Curve.Frame( 0, start ) { Mode = Curve.HandleMode.Linear },
			new Curve.Frame( 1, end ) { Mode = Curve.HandleMode.Linear } )
	};

	internal void Stop()
	{
		if ( _root.IsValid() ) _root.Destroy();
		_root = null;
		_burn?.Stop();
		_burn = null;
	}
}
