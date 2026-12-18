namespace Source1.JabroniBrawl;

public sealed class Jammer : Weapon
{
	const float PlacementReach = 180;
	const string PlacementClip = "place";
	TimeUntil? _redrawAt;

	internal override bool ShouldPlayIdle => _redrawAt is null;
	public override bool CanPrimaryAttack() => !IsDeploying && _redrawAt is null && base.CanPrimaryAttack();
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
		if ( !IsActive || !HasOwner || IsDeploying || _redrawAt is not null || !HasPrimaryAmmo() ) return;
		var contact = Scene.Trace.Ray( AimRay, PlacementReach ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "source1_sky" ).Run();
		if ( !contact.Hit || contact.StartedSolid
			|| contact.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true
			|| contact.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true
			|| contact.GameObject?.GetComponentInParent<Projectile>().IsValid() == true ) return;

		if ( !TakePrimaryAmmo() ) return;
		PlacedJammer.Place( Attacker, contact );
		var duration = Setup.ViewModel is { } model ? WeaponClips.Duration( model, PlacementClip ) : 0;
		PresentPlacement( duration > 0 ? duration : 0.5f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentPlacement( float duration )
	{
		_redrawAt = duration;
		SetNextFire( duration );
		TimeSinceShoot = 0;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( PlacementClip );
		else WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _redrawAt is not { } redraw || redraw > 0 ) return;

		_redrawAt = null;
		if ( !HasPrimaryAmmo() )
		{
			if ( Networking.IsHost && Inventory.IsValid() ) Inventory.Remove( this );
			return;
		}
		if ( IsActive ) WeaponModel?.OnDeploy();
	}
}
