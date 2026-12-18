namespace Source1.JabroniBrawl;

public sealed class HandGun : Weapon
{
	const float Reach = 192;
	// Jabroni converts (dot + 1) into a 0–180 score and accepts values up to 45.
	const float RearDot = -0.5f;
	const float Cycle = 0.6f;
	TimeUntil _nextStartle;

	[Sync( SyncFlags.FromHost ), Change( nameof( OnStanceChanged ) )] public bool TwoHanded { get; private set; }

	public HandGun()
	{
		PrimaryDelay = Cycle;
		AutoReload = false;
	}

	internal override bool UseDefaultMuzzleFlash => false;
	internal override bool UsesDeployedClips => TwoHanded;
	internal override string DeployedActivitySuffix => "_TWO";
	internal override string DeployActivity => "ACT_HANDGUN_TO_TWO";
	internal override string UndeployActivity => "ACT_HANDGUN_TO_ONE";

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
		UpdateReloadTime();
	}

	public override bool CanPrimaryAttack() => HasOwner && !IsDeploying && base.CanPrimaryAttack();
	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => HasOwner && !IsDeploying && !IsReloading && NextSecondaryFire <= 0;
	public override void SecondaryAttack()
	{
		SetNextFire( StanceDuration( !TwoHanded ) );
		ToggleStance();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ToggleStance()
	{
		if ( !IsActive || !HasOwner || IsDeploying || IsReloading || _nextStartle > 0 ) return;
		TwoHanded = !TwoHanded;
		_nextStartle = StanceDuration( TwoHanded );
	}

	void OnStanceChanged( bool previous, bool twoHanded )
	{
		UpdateReloadTime();
		(WeaponModel as SourceViewModel)?.OnDeployChanged( twoHanded );
	}

	void UpdateReloadTime() => ReloadTime = TwoHanded ? 0.367f : 0.533f;

	float StanceDuration( bool twoHanded )
	{
		var model = Setup.ViewModel;
		var activity = twoHanded ? DeployActivity : UndeployActivity;
		var duration = model.IsValid() ? WeaponClips.Duration( model, ModelSequences.Of( model ).FindActivity( activity ) ) : 0;
		return duration > 0 ? duration : 0.533f;
	}

	public override void PrimaryAttack()
	{
		SetNextFire( Cycle );
		Startle();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Startle()
	{
		if ( !IsActive || IsDeploying || IsReloading || _nextStartle > 0 || Owner is not { IsValid: true } player || !TakePrimaryAmmo() ) return;
		_nextStartle = Cycle;

		var aim = player.EyeTransform.ForwardRay;
		var hit = Scene.Trace.Ray( aim, Reach ).IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "trigger", "projectile" ).Run();
		var target = hit.GameObject?.GetComponentInParent<PlayerController>();
		if ( hit.Hit && !hit.StartedSolid && target.IsValid() && IsBehind( player.WorldPosition, target ) )
			HandGunStartle.Apply( target );

		PresentShot( TwoHanded );
	}

	static bool IsBehind( Vector3 from, PlayerController target )
	{
		var towardAttacker = (from - target.WorldPosition).WithZ( 0 ).Normal;
		var forward = target.EyeTransform.Forward;
		return towardAttacker.Dot( forward ) <= RearDot;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentShot( bool twoHanded )
	{
		TimeSinceShoot = 0;
		WeaponModel?.OnAttack();
		if ( !Application.IsDedicatedServer )
			PlayVoice( twoHanded ? "Alt" : "Fire" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	void PlayVoice( string role )
	{
		if ( Sounds.Sound( "JBVoice.HandGun" + role, Mount.GameId ) is { } sound )
			Sounds.PlayWeaponSound( this, sound );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( !Application.IsDedicatedServer ) PlayVoice( "Reload" );
	}

	public override void DryFire()
	{
		base.DryFire();
		SetNextFire( Cycle );
		PresentDryFire();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PresentDryFire()
	{
		if ( !Application.IsDedicatedServer ) PlayVoice( "Empty" );
	}
}
