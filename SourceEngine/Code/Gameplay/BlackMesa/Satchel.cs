namespace Source1.BlackMesa;

/// <summary>weapon_satchel: attack1 throws a satchel charge, attack2 detonates every charge thrown.</summary>
public sealed class Satchel : Weapon
{
	const int ActiveLimit = 10;
	const float ThrowSpeed = 420;
	TimeUntil _nextAction;
	bool _showingRadio;
	bool _swapping;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool HasSecondaryAmmo() => Charges().Any();
	public override bool CanPrimaryAttack() => !IsDeploying && _nextAction <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && _nextAction <= 0 && Charges().Any();
	public override void PrimaryAttack() => Throw();
	public override void SecondaryAttack() => Detonate();

	/// <summary>Called when a thrown charge appears or is gone. With charges out the player holds the radio that detonates them.</summary>
	internal void ChargesChanged() => _ = ShowRadio();

	async Task ShowRadio()
	{
		if ( Application.IsDedicatedServer || _swapping ) return;
		// Wait for a throw to finish so the swap does not land in the middle of its clip.
		// A charge that is going away is still in the scene for this frame.
		await GameTask.DelaySeconds( System.Math.Max( 0.05f, _nextAction ) );
		if ( !this.IsValid() ) return;
		var radio = Charges().Any();
		if ( radio == _showingRadio ) return;
		var name = radio ? "satchel_radio" : "satchel";
		var source = GameObject.GetPrefab( $"mount://{MountContent.OfWeapon( this )}/entities/weapons/{name}.prefab" )?.GetComponent<Satchel>( true );
		if ( source is null || source.ViewModelPrefab is null ) return;
		_swapping = true;
		ViewModelPrefab = source.ViewModelPrefab;
		ResetWeaponSetup();
		// Keep the current view model until the new one's setup is ready, or none shows in between.
		await WeaponSetup.ConfigureWeapon( this );
		_swapping = false;
		_showingRadio = radio;
		// A holstered satchel picks the new view model up when it is next drawn.
		if ( !this.IsValid() || !IsActive ) return;
		DestroyViewModel();
		CreateViewModel();
		WeaponModel?.OnDeploy();
	}

	IEnumerable<ThrownSatchel> Charges() => Scene.GetAllComponents<ThrownSatchel>().Where( x => x.Weapon == this );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw()
	{
		if ( !IsActive || !HasOwner || _nextAction > 0 || Charges().Count() >= ActiveLimit || !TakePrimaryAmmo() ) return;
		var aim = AimRay;
		var origin = aim.Position + aim.Forward * 14;
		Projectile.Spawn<ThrownSatchel>( Attacker, MountContent.OfWeapon( this ), origin, aim.Forward * ThrowSpeed + Owner.Velocity + Vector3.Up * 60,
			150, 300, "models/weapons/w_satchel.mdl", weapon: this );
		Present( "single_shot", true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Detonate()
	{
		if ( !IsActive || !HasOwner || _nextAction > 0 ) return;
		var any = false;
		foreach ( var charge in Charges().ToArray() )
		{
			charge.Detonate();
			any = true;
		}
		if ( any ) Present( "double_shot", false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Present( string sound, bool thrown )
	{
		TimeSinceShoot = 0;
		var duration = 1f;
		if ( WeaponModel is ViewModel view )
		{
			if ( thrown ) view.OnAttack();
			if ( Setup.ViewModel is { } model && WeaponClips.Duration( model, "throw" ) is > 0 and var clip ) duration = clip;
		}
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		_nextAction = duration;
		SetNextFire( duration );
		Sounds.PlayWeaponSound( this, sound );
		PostWeaponEvent( WeaponEvents.Attack );
		// The satchel is back in hand once the throw ends.
		if ( thrown ) _ = Redraw( duration );
	}

	async Task Redraw( float after )
	{
		await GameTask.DelaySeconds( after );
		if ( !this.IsValid() || !IsActive || !HasPrimaryAmmo() ) return;
		WeaponModel?.OnDeploy();
	}

	protected override void OnDestroy()
	{
		if ( !Networking.IsHost || Scene.IsDestroyed ) return;
		foreach ( var charge in Scene.GetAllComponents<ThrownSatchel>().Where( x => x.Weapon == this ).ToArray() )
			charge.GameObject.Destroy();
	}
}

/// <summary>A thrown satchel charge: a rigid body that waits to be detonated.</summary>
public sealed class ThrownSatchel : Projectile
{
	protected override void OnStart()
	{
		base.OnStart();
		if ( Weapon is Satchel satchel ) satchel.ChargesChanged();
	}

	protected override void OnDestroy()
	{
		var satchel = Weapon as Satchel;
		base.OnDestroy();
		if ( satchel.IsValid() ) satchel.ChargesChanged();
	}

	protected override float? Physical => 5;
	protected override float Lifetime => 3600;
	protected internal override BlastMode Blast => BlastMode.Traced;

	internal void Detonate()
	{
		if ( Networking.IsHost ) Explode();
	}

	protected override void Expire() => Explode();
}
