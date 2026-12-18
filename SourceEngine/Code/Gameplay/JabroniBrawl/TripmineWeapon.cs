namespace Source1.JabroniBrawl;

public sealed class TripmineWeapon : Weapon
{
	const float PlacementReach = 180;
	[Property] public bool Gravity { get; set; }
	string PlacementClip => Gravity ? "deploy" : "lay";
	TimeUntil _placementEnds;
	bool _placing;

	internal override bool ShouldPlayIdle => !_placing;
	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanPrimaryAttack() => !IsDeploying && !_placing && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => Place();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Place()
	{
		if ( !IsActive || IsDeploying || _placing || !HasPrimaryAmmo() || !HasOwner ) return;
		var aim = AimRay;
		var hit = Scene.Trace.Ray( aim, PlacementReach ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "source1_sky" ).Run();
		if ( !hit.Hit || hit.StartedSolid || hit.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true
			|| hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true
			|| hit.GameObject?.GetComponentInParent<PlacedTripmine>().IsValid() == true ) return;

		if ( !TakePrimaryAmmo() ) return;

		if ( Gravity ) GravityTripmine.Place( Attacker, hit );
		else ExplosiveTripmine.Place( Attacker, hit );
		var duration = Setup.ViewModel is { } model ? WeaponClips.Duration( model, PlacementClip ) : 0;
		PlayPlacement( duration > 0 ? duration : 0.5f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPlacement( float duration )
	{
		_placing = true;
		_placementEnds = duration;
		SetNextFire( duration );
		TimeSinceShoot = 0;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( PlacementClip );
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !_placing || _placementEnds > 0 ) return;
		_placing = false;
		if ( !HasPrimaryAmmo() )
		{
			if ( Networking.IsHost && Inventory.IsValid() ) Inventory.Remove( this );
			return;
		}
		if ( IsActive ) WeaponModel?.OnDeploy();
	}
}
