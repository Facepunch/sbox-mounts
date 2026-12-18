namespace Source1.JabroniBrawl;

public sealed class LandMineWeapon : Weapon
{
	const string PlacementClip = "deploy";
	const float Reach = 180;
	const float HoldDuration = 2;
	const float RedrawDelay = 1;
	bool _holding;
	TimeUntil _holdEnds;
	TimeUntil _redrawAt;
	bool _redrawing;

	public LandMineWeapon() => PrimaryDelay = 0.45f;

	internal override bool ShouldPlayIdle => !_holding && !_redrawing;
	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanPrimaryAttack() => !IsDeploying && !_holding && !_redrawing && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack()
	{
		if ( !TracePlacement().Hit ) return;
		_holding = true;
		_holdEnds = HoldDuration;
	}

	protected override void Think()
	{
		base.Think();
		if ( !_holding ) return;
		if ( !TracePlacement().Hit )
		{
			_holding = false;
			return;
		}
		if ( _holdEnds > 0 && Input.Down( "attack1" ) ) return;
		_holding = false;
		Place();
	}

	SceneTraceResult TracePlacement()
	{
		var hit = Scene.Trace.Ray( AimRay, Reach ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "source1_sky", "trigger", "projectile" ).Run();
		if ( hit.StartedSolid || hit.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true
			|| hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true ) return default;
		return hit;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Place()
	{
		if ( !IsActive || !HasOwner || IsDeploying || _redrawing ) return;
		var hit = TracePlacement();
		if ( !hit.Hit || !TakePrimaryAmmo() ) return;
		LandMine.Place( Attacker, hit, this );
		PresentPlacement();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentPlacement()
	{
		_redrawing = true;
		_redrawAt = RedrawDelay;
		SetNextFire( RedrawDelay );
		TimeSinceShoot = 0;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( PlacementClip );
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !_redrawing || _redrawAt > 0 ) return;
		_redrawing = false;
		if ( HasPrimaryAmmo() && IsActive ) WeaponModel?.OnDeploy();
	}

	protected override void OnHolstered()
	{
		_holding = false;
		base.OnHolstered();
	}
}
