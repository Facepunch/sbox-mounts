namespace Source1.JabroniBrawl;

public sealed class ScientistShotgun : BulletWeapon
{
	internal const float ReloadSpeed = 1.16f;
	const float CycleActionTime = 0.6f;
	const float LaunchSpeed = 1200;
	const float LiftAngle = 8;
	const float ProjectileDamage = 150;
	const float BlastRadius = 350;

	TimeUntil _nextLaunch;
	TimeUntil? _cycleAt;
	SourceViewModel _arcView;

	public ScientistShotgun()
	{
		PunchPitch = new( -25, -15 );
		PunchYaw = new( -20, 20 );
	}

	internal override bool AutomaticPump => false;
	internal override bool UseDefaultMuzzleFlash => false;
	public override bool CanPrimaryAttack() => !_cycleAt.HasValue && !IsDeploying && base.CanPrimaryAttack();
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => CanPrimaryAttack() && NextSecondaryFire <= 0;
	public override bool CanReload() => !_cycleAt.HasValue && NextPrimaryFire <= 0 && base.CanReload();

	public override void PrimaryAttack() => FireScientist( false );
	public override void SecondaryAttack() => FireScientist( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void FireScientist( bool sticky )
	{
		if ( !IsActive || !HasOwner || IsDeploying || IsReloading || _nextLaunch > 0 || !TakePrimaryAmmo() ) return;
		_nextLaunch = PrimaryDelay + CycleActionTime;

		var aim = AimRay;
		var angle = Rotation.LookAt( aim.Forward ).Angles();
		angle.pitch -= LiftAngle;
		var flight = angle.ToRotation();
		if ( sticky )
			Projectile.Spawn<StickyScientistProjectile>( Attacker, Mount.GameId, aim.Position, flight.Forward * LaunchSpeed,
				ProjectileDamage, BlastRadius, ScientistProjectile.FlightModel, weapon: this, rotation: flight );
		else
			Projectile.Spawn<ScientistProjectile>( Attacker, Mount.GameId, aim.Position, flight.Forward * LaunchSpeed,
				ProjectileDamage, BlastRadius, ScientistProjectile.FlightModel, weapon: this, rotation: flight );

		FiringEffects( sticky );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void FiringEffects( bool sticky )
	{
		_cycleAt = (TimeUntil)PrimaryDelay;
		SetNextFire( PrimaryDelay );
		TimeSinceShoot = 0;
		if ( sticky )
		{
			Sounds.PlayWeaponSound( this, "double_shot" );
			if ( WeaponModel is SourceViewModel view ) view.OnAlternateAttack();
			else if ( WeaponModel is WeaponWorldModel world ) world.OnDoubleShot( null );
		}
		else
		{
			PlayAttackSound();
			WeaponModel?.OnAttack();
		}
		PostWeaponEvent( WeaponEvents.Attack );
		if ( !IsProxy ) DoRecoil();
	}

	protected override void Think()
	{
		if ( _cycleAt is { } cycle && cycle <= 0 )
		{
			_cycleAt = null;
			SetNextFire( CycleActionTime );
		}
		base.Think();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || WeaponModel is not SourceViewModel view || !view.Renderer.IsValid() ) return;
		if ( _arcView == view ) return;
		if ( view.Renderer.GetAttachmentObject( "arc_1" ) is not { IsValid: true } first
			|| view.Renderer.GetAttachmentObject( "arc_2" ) is not { IsValid: true } second ) return;

		_arcView = view;
		var start = view.EffectAnchor( first );
		var end = view.EffectAnchor( second );
		MountedEffects.Attach( "jb_weapon_scishotgun_viewmodel_arcs_glow1", start, Mount.GameId );
		MountedEffects.Attach( "jb_weapon_scishotgun_viewmodel_arcs_glow2", end, Mount.GameId );
		var arc = MountedEffects.AddBeam( start, "effects/jb/frictiongrenade/frictiongrenade_viewmodel_arcbeam1", Mount.GameId );
		if ( !arc.IsValid() ) return;
		MountedEffects.UseViewModelLayer( arc );
		view.LensApplied += ( _, _ ) =>
		{
			if ( arc.IsValid() && start.IsValid() && end.IsValid() )
				MountedEffects.SetBeam( arc, start.WorldPosition, end.WorldPosition, 0.55f,
					Game.Random.Float( 100, 220 ), new Color32( 84, 144, 255, 255 ) );
		};
	}

	protected override void OnHolstered()
	{
		_cycleAt = null;
		base.OnHolstered();
	}

	protected override void OnReloadFinished()
	{
		var duration = WeaponClips.Duration( Setup.ViewModel, "reload_end" );
		SetNextFire( (duration > 0 ? duration : 25f / 30f) / ReloadSpeed );
		base.OnReloadFinished();
	}
}
