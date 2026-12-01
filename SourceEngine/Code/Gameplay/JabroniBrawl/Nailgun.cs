namespace Source1.JabroniBrawl;

public sealed class Nailgun : Weapon
{
	const string NailModel = "models/tfc/nail.mdl";

	[Property] public bool DualBarrels { get; set; }

	bool _nextBarrel;
	bool _presentSecondBarrel;
	TimeUntil _nextShot;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	internal override float ScriptCycleTime( float cycle ) => DualBarrels ? cycle * 0.5f : cycle;

	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Launch();

	internal override string WorldMuzzleAttachment => DualBarrels && _presentSecondBarrel ? "muzzle2" : DualBarrels ? "muzzle1" : "muzzle";

	internal override string SelectAttackClip( WeaponClips clips ) =>
		DualBarrels && _presentSecondBarrel ? clips.SecondaryFire ?? clips.Fire : null;

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch()
	{
		if ( !IsActive || _nextShot > 0 || Holder?.GameObject is not { IsValid: true } || !TakePrimaryAmmo() ) return;
		_nextShot = PrimaryDelay;
		var secondBarrel = DualBarrels && _nextBarrel;
		if ( DualBarrels ) _nextBarrel = !_nextBarrel;

		var aim = AimRay;
		var orientation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 18 ) + orientation.Right * (secondBarrel ? -8 : 8) - orientation.Up * 5;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "projectile" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		Projectile.Spawn<FiredNail>( Attacker, Mount.GameId, origin, aim.Forward * (DualBarrels ? 2000 : 1800),
			11, 0, NailModel, weapon: this );
		PresentShot( secondBarrel );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentShot( bool secondBarrel )
	{
		_presentSecondBarrel = secondBarrel;
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
		if ( Owner is { IsProxy: false } ) KickView();
	}
}

public sealed class FiredNail : Projectile
{
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 4 );

	protected override void Hit( SceneTraceResult contact )
	{
		if ( !contact.HasTag( "source1_sky" ) )
		{
			var damaged = DamageVictim( contact, ["slash"], impulse: 0.45f * Velocity.Length );
			if ( !damaged ) PlayImpact( contact, "Impact.Concrete" );
		}
		Expire();
	}
}
