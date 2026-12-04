namespace Source1.L4d2;

public sealed class Chainsaw : MeleeWeapon
{
	[Sync( SyncFlags.FromHost )] public bool Revving { get; private set; }

	float _fuelTime;
	bool _throttleHeld;
	bool? _audibleThrottle;
	SoundHandle _motor;

	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences =>
		[("idle2rev", false), ("rev", true), ("rev2idle", false)];

	internal override string SelectIdleClip() => Revving ? "rev" : null;
	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		body.Animation.Parameters.TrySet( "holdtype_pose", Revving ? 1f : 0f );
	}

	public override bool CanReload() => false;
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		if ( !_throttleHeld )
		{
			_throttleHeld = true;
			SetThrottle( true );
		}
		base.PrimaryAttack();
	}

	protected override void SwingEffects( ShotEffect shot )
	{
		if ( !shot.Hit ) return;
		// Contact ticks continue while the authored attack gesture plays.
		if ( WeaponModel is ViewModel view && view.IsPlayingActivity( "ACT_VM_SWINGHIT" ) ) shot.NoEvents = true;
		base.SwingEffects( shot );
	}

	// Retail uses chainsaw_damage and chainsaw_attack_force for contact, overriding the script.
	protected override void ApplySwing( SceneTraceResult contact, float damage )
	{
		if ( contact.Hit ) ShootBullet( contact, 100, 400, hitboxTags: false );
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( _throttleHeld && !Input.Down( "attack1" ) ) ReleaseThrottle();
	}

	void ReleaseThrottle()
	{
		_throttleHeld = false;
		SetThrottle( false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SetThrottle( bool throttle )
	{
		if ( throttle && (!IsActive || IsDeploying || Clip1 <= 0) ) return;
		Revving = throttle;
	}

	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack()
	{
		if ( _throttleHeld ) ReleaseThrottle();
		GetComponent<L4d.SurvivorShove>().Swing();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !Revving || !IsActive || !Inventory.IsValid() ) return;
		_fuelTime += Time.Delta;
		if ( _fuelTime < 1 ) return;
		_fuelTime -= 1;
		if ( --Clip1 <= 0 ) Inventory.Remove( this );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !IsActive || !HasOwner || _audibleThrottle == Revving ) return;
		if ( _audibleThrottle.HasValue && WeaponModel is ViewModel view ) view.OnThrow( Revving ? "idle2rev" : "rev2idle" );
		_audibleThrottle = Revving;
		_motor?.Stop();
		if ( Sounds.Sound( Revving ? "Chainsaw.FullThrottle" : "Chainsaw.Idle", "l4d2" ) is { } sound )
			_motor = Sounds.PlayWeaponSound( this, sound );
	}

	protected override void OnHolstered()
	{
		Holder?.Renderer?.Animation.Parameters.TrySet( "holdtype_pose", 0f );
		if ( Networking.IsHost ) Revving = false;
		_throttleHeld = false;
		StopMotor();
		base.OnHolstered();
	}

	void StopMotor()
	{
		_audibleThrottle = null;
		_motor?.Stop();
		_motor = null;
	}

	protected override void OnDisabled()
	{
		StopMotor();
		base.OnDisabled();
	}
}
