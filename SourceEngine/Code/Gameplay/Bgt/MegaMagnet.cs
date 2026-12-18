namespace Source1.Bgt;

public sealed class MegaMagnet : Weapon
{
	[Property] public float Range { get; set; }
	BaseCombatWeapon _pulling;
	TimeUntil _nextShot;
	bool _held;
	SoundHandle _field;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	public override void PrimaryAttack()
	{
		if ( !HasOwner ) return;
		_held = true;
		SetNextFire( PrimaryDelay );
		Snatch();
	}

	protected override void Think()
	{
		base.Think();
		if ( !_held || Input.Down( "attack1" ) ) return;
		_held = false;
		Release();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Snatch()
	{
		if ( !Active || !HasOwner || _nextShot > 0 || _pulling.IsValid() || !HasPrimaryAmmo() ) return;
		_nextShot = PrimaryDelay;
		var hit = Scene.Trace.Ray( AimRay, Range ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).UseHitboxes().Run();
		var inventory = hit.GameObject?.GetComponentInParent<BaseInventoryComponent>();
		if ( inventory?.ActiveItem is not BaseCombatWeapon item || inventory == Inventory ) { Feedback( "empty" ); return; }
		inventory.Drop( item );
		if ( !item.IsValid() || item.Inventory.IsValid() ) { Feedback( "empty" ); return; }
		TakePrimaryAmmo();
		_pulling = item;
		if ( item.GetComponent<Rigidbody>() is { } body )
			body.Velocity = (CatchPoint - item.WorldPosition).Normal * 100;
		Feedback( "single_shot" );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release() => StopPull();

	Vector3 CatchPoint => Vector3.Lerp( Owner.WorldPosition, Owner.EyeTransform.Position, 0.5f );

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || _pulling is null ) return;
		if ( !_pulling.IsValid() || _pulling.Inventory.IsValid() || !Active || !HasOwner ) { StopPull(); return; }
		var offset = CatchPoint - _pulling.WorldPosition;
		if ( offset.Length <= 55 )
		{
			var caught = _pulling.CanPickup( Inventory ) && Inventory.Add( _pulling );
			StopPull();
			if ( caught ) Feedback( "special3" );
			return;
		}
		if ( _pulling.GetComponent<Rigidbody>() is not { } body || offset.Length > Range ) { StopPull(); return; }
		var direction = Vector3.Lerp( body.Velocity.Normal, offset.Normal, 0.5f ).Normal;
		body.Velocity = direction * (System.MathF.Max( 100, body.Velocity.Length ) * 1.025f);
	}

	void StopPull()
	{
		if ( _pulling is null ) return;
		_pulling = null;
		Feedback( null );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Feedback( string sound )
	{
		_field?.Stop();
		_field = null;
		if ( sound is null || Application.IsDedicatedServer ) return;
		if ( sound == "single_shot" )
		{
			WeaponModel?.OnAttack();
			PostWeaponEvent( WeaponEvents.Attack );
			Sounds.PlayWeaponSound( this, "special1" );
			if ( Sounds.WeaponSound( this, "special2" ) is { } field ) _field = Sounds.PlayWeaponSound( this, field );
		}
		else if ( sound == "empty" && WeaponModel is SourceViewModel view ) view.PlaySequence( view.DryFire );
		Sounds.PlayWeaponSound( this, sound );
	}

	protected override void OnDisabled()
	{
		_held = false;
		_pulling = null;
		_field?.Stop();
		_field = null;
		base.OnDisabled();
	}
}
