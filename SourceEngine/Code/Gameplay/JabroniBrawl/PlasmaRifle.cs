namespace Source1.JabroniBrawl;

public sealed class PlasmaRifle : BulletWeapon
{
	const float StartingInterval = 0.4f;
	const float MinimumInterval = 0.015f;
	const float SpinStepTime = 0.2f;
	const float SpinStep = 0.85f;
	const float RapidFireInterval = 0.05f;
	const float SoundTimeout = 0.15f;

	float _interval = StartingInterval;
	TimeUntil _nextSpinStep;
	SoundHandle _rapidSound;
	TimeUntil _soundTimeout;

	public PlasmaRifle()
	{
		TracerFrequency = 1;
		PunchPitch = new( -2.63f, -2.13f );
		PunchYaw = new( -1.7f, 1.7f );
	}

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( 0.04f );

	public override void PrimaryAttack()
	{
		var rounds = Clip1;
		base.PrimaryAttack();
		if ( Clip1 >= rounds ) return;

		var rapid = _interval <= RapidFireInterval;
		if ( _nextSpinStep <= 0 )
		{
			_interval = System.MathF.Max( _interval * SpinStep, MinimumInterval );
			_nextSpinStep = SpinStepTime;
		}
		SetNextPrimaryFire( _interval );
		PresentShotSound( rapid );
	}

	protected override void Think()
	{
		if ( IsReloading || !Input.Down( "attack1" ) ) ResetRamp();
		base.Think();
	}

	protected override void OnHolstered()
	{
		ResetRamp();
		StopRapidSound( playTail: false );
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		StopRapidSound( playTail: false );
		base.OnDisabled();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _rapidSound is not null && _soundTimeout <= 0 ) StopRapidSound( playTail: true );
	}

	void ResetRamp()
	{
		if ( _interval <= RapidFireInterval ) EndRapidSound();
		_interval = StartingInterval;
		_nextSpinStep = 0;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PresentShotSound( bool rapid )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !rapid )
		{
			Sounds.PlayWeaponSound( this, "special1" );
			return;
		}
		_soundTimeout = SoundTimeout;
		if ( !_rapidSound.IsValid() && Sounds.WeaponSound( this, "burst" ) is { } sound )
			_rapidSound = Sounds.PlayWeaponSound( this, sound );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void EndRapidSound() => StopRapidSound( playTail: true );

	void StopRapidSound( bool playTail )
	{
		if ( _rapidSound is null ) return;
		_rapidSound.Stop();
		_rapidSound = null;
		if ( playTail ) Sounds.PlayWeaponSound( this, "nearlyempty" );
	}

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		var travel = end - start;
		if ( travel.LengthSquared <= 32 * 32 ) return;
		var direction = travel.Normal;
		var distance = travel.Length - 32;
		var origin = start + direction * 32;
		var scale = System.MathF.Min( 1, travel.Length / 320 );
		var glowScale = float.Lerp( 0.1f, 1, scale );
		Tracer.Create( "effects/jb/tracers/tracer", origin, direction, distance, 256 * float.Lerp( 0.5f, 1, scale ),
			Game.Random.Float( 1.5f, 2 ) * float.Lerp( 0.25f, 1, scale ), 15000,
			Mount.GameId, new Color( 63 / 255f, 167 / 255f, 187 / 255f ), growTime: 0.1f );
		Tracer.Create( "effects/jb/tracers/tracer_glow", origin, direction, distance, 256 * glowScale,
			8 * glowScale, 15000, Mount.GameId, new Color( 57 / 255f, 152 / 255f, 251 / 255f ), growTime: 0.1f );
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( !shot.Hit || shot.HitObject?.Tags.Has( "source1_sky" ) == true ) return;
		MountedEffects.Spawn( "jb_plasmarifle_tracer_impact", new Transform( shot.HitPosition,
			Rotation.LookAt( shot.Normal ) ), Mount.GameId );
		base.OnShootImpact( shot );
	}
}
