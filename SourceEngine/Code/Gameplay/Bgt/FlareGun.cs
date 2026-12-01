namespace Source1.Bgt;

public sealed class FlareGun : ProjectileWeapon, Component.IDamageable.IEvents
{
	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit ) => FlameExposure.OnHit( hit, GameObject );

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		(eye, forward * 1500);
}

[WeaponProjectile( Projectile.Kinds.BgtFlare, Model = "models/weapons/flare/flare.mdl" )]
public sealed class Flare : Projectile, Component.IDamageable.IEvents
{
	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit ) => FlameExposure.OnHit( hit, GameObject );

	protected override float Gravity => _resting ? 0 : 400;
	protected override float Lifetime => 15;
	SoundHandle _burn;
	TimeUntil _nextBurn;
	bool _resting;
	protected override bool CanCollide => !_resting;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Application.IsDedicatedServer || !Visual.IsValid() ) return;
		var glow = MountedEffects.AddSprite( Visual, "effects/redflare", MountName );
		MountedEffects.SetSprite( glow, 0.8f, 255 );
		if ( Sounds.Sound( "Weapon_FlareGun.Burn", MountName ) is { } sound )
			_burn = GameObject.PlaySound( sound );
	}

	protected override void Hit( SceneTraceResult tr )
	{
		if ( tr.HasTag( "source1_sky" ) ) { GameObject.Destroy(); return; }
		if ( _nextBurn <= 0 && DamageVictim( tr, ["burn"] ) ) _nextBurn = 1;
		Reflect( tr, 0.6f );
		if ( tr.Normal.z > 0.7f && Velocity.Length < 30 )
		{
			Velocity = Vector3.Zero;
			_resting = true;
		}
	}

	protected override void OnDisabled()
	{
		_burn?.Stop();
		base.OnDisabled();
	}
}
