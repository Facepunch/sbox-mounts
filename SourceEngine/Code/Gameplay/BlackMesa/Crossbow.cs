namespace Source1.BlackMesa;

/// <summary>
/// weapon_crossbow. Holding attack2 raises the scope, which plays the viewmodel's scope clips. Once scoped, the viewmodel (whose lens would fill the
/// view) is hidden. Each shot plays its sound and then the clip that draws the next bolt.
/// </summary>
public sealed class Crossbow : ProjectileWeapon
{
	const float BoltBackDelay = 0.3f;
	// The scope-in clip lasts 0.67 seconds.
	const float ScopeInTime = 0.6f;
	TimeSince _zoomedFor;
	bool _wasZoomed;

	// Its scope clips pose the gun for the lens it was drawn with; magnifying it with the world fills the screen.
	internal override bool KeepsViewModelLens => true;

	bool ShowScope => IsZoomed && HasOwner && !Owner.ThirdPerson && _zoomedFor > ScopeInTime;

	protected override void OnStart()
	{
		base.OnStart();
		// It draws its next bolt after each shot, and only reloads once the clip is empty.
		AutoReloadDelay = 0;
	}

	// The scope is held, not toggled.
	public override bool CanSecondaryAttack() => false;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsActive && HasOwner && !IsProxy )
		{
			var raised = Input.Down( "attack2" ) && !IsReloading && !IsDeploying;
			if ( raised != IsZoomed ) SetZoomed( raised );
		}
		if ( IsZoomed != _wasZoomed )
		{
			_wasZoomed = IsZoomed;
			_zoomedFor = 0;
		}
		if ( ViewModel.IsValid() ) ViewModel.Tags.Set( "sniper_scoped", ShowScope );
	}

	public override void PrimaryAttack()
	{
		base.PrimaryAttack();
		// The next bolt has to be drawn before the next shot, however short the script's cycle is.
		if ( Clip1 > 0 && BoltBackTime() is > 0 and var draw ) SetNextFire( System.Math.Max( PrimaryDelay, BoltBackDelay + draw ) );
	}

	float BoltBackTime()
	{
		if ( Setup.ViewModel is not { } model ) return 0;
		return WeaponClips.Duration( model, ModelSequences.Of( model ).FindActivity( "ACT_CROSSBOW_BOLT_BACK" ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( shot.NoEvents || Application.IsDedicatedServer ) return;
		Sounds.PlayWeaponSound( this, "single_shot" );
		WeaponModel?.OnAttack( null, shot.Origin );
		PostWeaponEvent( WeaponEvents.Attack );
		_ = DrawNextBolt();
	}

	async Task DrawNextBolt()
	{
		await GameTask.DelaySeconds( BoltBackDelay );
		if ( !this.IsValid() || !IsActive || IsZoomed || IsReloading || !HasPrimaryAmmo() ) return;
		(WeaponModel as ViewModel)?.PlayBoltBack();
	}
}
