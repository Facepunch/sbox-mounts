namespace Source1.JabroniBrawl;

public sealed class PulseRifle : Weapon
{
	const float PulseSpeed = 2500;
	TimeUntil _nextShot;

	internal override bool UseDefaultMuzzleFlash => false;
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => Launch();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch()
	{
		if ( !IsActive || _nextShot > 0 || Holder?.GameObject is not { IsValid: true } || !TakePrimaryAmmo() ) return;
		_nextShot = PrimaryDelay;

		var aim = AimRay;
		var orientation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 18 ) + orientation.Right * 8 - orientation.Up * 5;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).Size( Vector3.One * 6 )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		Projectile.Spawn<PulseBolt>( Attacker, Mount.GameId, origin, aim.Forward * PulseSpeed,
			Setup.Data?.ScriptDamage ?? 25, 0, "models/effects/combineball.mdl", weapon: this );
		PresentShot();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentShot()
	{
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
	}
}

public sealed class PulseBolt : Projectile
{
	protected override bool DrawModel => false;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 6 );

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Visual.IsValid() ) return;
		MountedEffects.Attach( "jb_proj_pulse", Visual, MountName, global::Transform.Zero );
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( !contact.HasTag( "source1_sky" ) )
		{
			DamageVictim( contact, ["shock"], impulse: Velocity.Length * 0.5f );
			PlayImpact( contact, "JB.Projectile.PulseRiflePlasma.Explode", impactEffect: false );
			ImpactEffects( contact.HitPosition, contact.Normal );
		}
		Expire();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ImpactEffects( Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "jb_proj_pulse_explode", new Transform( position ), Mount.GameId );
		Hl2.CombineBallEffect.Bounce( position, normal, Mount.GameId );
	}
}
