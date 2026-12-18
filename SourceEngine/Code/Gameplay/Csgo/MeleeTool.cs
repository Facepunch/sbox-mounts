namespace Source1.Csgo;

public sealed class MeleeTool : MeleeWeapon, Component.ICollisionListener
{
	TimeUntil? _release;
	GameObject _thrower;

	public override bool CanSecondaryAttack() => !_release.HasValue && !IsDeploying && NextPrimaryFire <= 0 && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => WindUp();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void WindUp()
	{
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this || _release.HasValue || IsDeploying || NextPrimaryFire > 0 || !Setup.ViewModel.IsValid() ) return;
		var clip = ModelSequences.Of( Setup.ViewModel ).FindActivity( "ACT_VM_SWINGHARD" );
		_release = WeaponClips.Duration( Setup.ViewModel, clip );
		PlayThrow( clip );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayThrow( string clip )
	{
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( clip );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || _release is not { } timer || timer > 0 ) return;
		_release = null;
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this ) return;
		_thrower = Inventory.GameObject;
		Inventory.Drop( this );
	}

	public override void PrimaryAttack()
	{
		if ( !_release.HasValue ) base.PrimaryAttack();
	}

	protected override void StartDrop( Vector3 velocity )
	{
		base.StartDrop( velocity );
		if ( !_thrower.IsValid() || GetComponent<Rigidbody>( true ) is not { } body ) return;
		body.Velocity = velocity * 2;
		body.AngularVelocity = WorldRotation.Right * 15;
		body.CollisionEventsEnabled = true;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !_thrower.IsValid() || !collision.Other.GameObject.IsValid() ) return;
		var target = collision.Other.GameObject;
		if ( target.Root == _thrower.Root ) return;
		var info = new DamageInfo( Damage * 3, _thrower, GameObject ) { Position = collision.Contact.Point, Origin = WorldPosition };
		info.Tags.Add( DamageTags.Melee );
		target.GetComponentInParent<IDamageable>()?.OnDamage( info );
		_thrower = null;
	}

	protected override void OnEquipped()
	{
		_thrower = null;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_release = null;
		base.OnHolstered();
	}
}
