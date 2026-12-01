namespace Source1.JabroniBrawl;

public sealed class ChargeRifle : ScopedRifle
{
	const float ChargeDuration = 5;
	const float MinimumDamage = 17;
	const float MaximumDamage = 300;
	const float DotRange = 56755.84f;
	const float DotSize = 16;

	[Sync] public bool Charging { get; private set; }
	[Sync] TimeSince ChargeTime { get; set; }
	public float ChargeFraction => Charging ? ((float)ChargeTime / ChargeDuration).Clamp( 0, 1 ) : 0;

	float _releasedDamage;
	bool _playedReadySound;
	SpriteRenderer _chargeDot;

	protected override string ScopeTexture => "scope_sniper_ul";
	protected override float HipSpread => 0.075f;
	internal override bool ShouldPlayIdle => !Charging && base.ShouldPlayIdle;

	public override bool CanPrimaryAttack() => !Charging && !IsDeploying && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		if ( !IsZoomed )
		{
			base.PrimaryAttack();
			return;
		}
		if ( Charging || IsReloading || IsDeploying || !HasPrimaryAmmo() ) return;

		ChargeTime = 0;
		Charging = true;
		_playedReadySound = false;
	}

	protected override void Think()
	{
		base.Think();
		if ( Charging && !Input.Down( "attack1" ) ) ReleaseCharge();
	}

	void ReleaseCharge()
	{
		if ( !Charging ) return;
		var damage = float.Lerp( MinimumDamage, MaximumDamage, ChargeFraction );
		CancelCharge();
		if ( !IsActive || !IsZoomed || IsReloading || !TakePrimaryAmmo() ) return;

		ShotEffect[] volley;
		_releasedDamage = damage;
		try { volley = FireVolley( 1 ); }
		finally { _releasedDamage = 0; }

		SetNextPrimaryFire( PrimaryDelay );
		AlternateEffects( volley );
		KickView();
	}

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
		=> ShootBullets( count, spread, Ballistics.Range, Ballistics.Radius,
			_releasedDamage > 0 ? _releasedDamage : MinimumDamage, Ballistics.Force );

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		var travel = end - start;
		if ( travel.LengthSquared <= 32 * 32 ) return;
		var direction = travel.Normal;
		var distance = travel.Length - 32;
		var origin = start + direction * 32;
		var fraction = (travel.Length / 320).Clamp( 0, 1 );
		var streakWidth = Game.Random.Float( 2, 2.5f ) * float.Lerp( 0.25f, 1, fraction );
		var glowScale = float.Lerp( 0.1f, 1, fraction );
		Tracer.Create( "effects/jb/tracers/tracer", origin, direction, distance, 512 * float.Lerp( 0.5f, 1, fraction ),
			streakWidth, 15000, Mount.GameId, new Color( 193 / 255f, 108 / 255f, 42 / 255f ), growTime: 0.1f );
		Tracer.Create( "effects/jb/tracers/tracer_glow", origin, direction, distance, 512 * glowScale,
			8 * glowScale, 15000, Mount.GameId, new Color( 251 / 255f, 113 / 255f, 45 / 255f ), growTime: 0.1f );
	}

	protected override void SetZoom( int level )
	{
		base.SetZoom( level );
		if ( level == 0 ) CancelCharge();
	}

	void CancelCharge()
	{
		if ( !IsProxy ) Charging = false;
		_playedReadySound = false;
		if ( _chargeDot.IsValid() ) _chargeDot.Enabled = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;

		if ( !Charging || !IsActive || !HasOwner )
		{
			if ( _chargeDot.IsValid() ) _chargeDot.Enabled = false;
			return;
		}

		var fraction = ChargeFraction;
		if ( !IsProxy && fraction >= 1 && !_playedReadySound )
		{
			_playedReadySound = true;
			Sounds.PlayWeaponSound( this, "special1" );
		}

		var aim = IsProxy ? Owner.EyeTransform.ForwardRay : AimRay;
		var hit = Scene.Trace.Ray( aim, DotRange ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "projectile", "trigger" ).UseHitboxes().Run();
		if ( !hit.Hit || hit.StartedSolid || hit.HasTag( "source1_sky" ) )
		{
			if ( _chargeDot.IsValid() ) _chargeDot.Enabled = false;
			return;
		}

		_chargeDot ??= MountedEffects.AddSprite( GameObject, "sprites/sniperdot_chargerifle", Mount.GameId, useViewModelLayer: false );
		if ( !_chargeDot.IsValid() ) return;
		_chargeDot.WorldPosition = hit.EndPosition - aim.Forward * 2;
		_chargeDot.Color = Color.White.WithAlpha( fraction );
		_chargeDot.Size = DotSize * fraction;
		_chargeDot.Enabled = true;
	}
}
