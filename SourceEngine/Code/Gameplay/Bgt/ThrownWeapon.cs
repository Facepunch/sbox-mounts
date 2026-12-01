namespace Source1.Bgt;

public abstract class ThrownWeapon : Weapon
{
	[Property] public float Damage { get; set; }
	[Property] public float Radius { get; set; }
	bool _thrown;
	[Sync( SyncFlags.FromHost )] protected bool Released { get; private set; }
	protected abstract Projectile.Kinds Kind { get; }
	protected virtual string Replacement => null;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );
	public override bool CanPrimaryAttack() => !_thrown && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		if ( _thrown || !HasOwner ) return;
		_thrown = true;
		SetNextFire( PrimaryDelay );
		ThrowEffects();
		Throw();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ThrowEffects()
	{
		WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
		Sounds.PlayWeaponSound( this, "special3" );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	async void Throw()
	{
		if ( Released || !Inventory.IsValid() || !Active ) return;
		var inventory = Inventory;
		var attacker = AttackInstigator;
		await GameTask.DelaySeconds( 0.2f );
		if ( !this.IsValid() || Released || Inventory != inventory || !Active || !HasOwner ) return;
		if ( !TryRelease( attacker ) )
		{
			RejectPlacement();
			return;
		}
		Released = true;

		await GameTask.DelaySeconds( System.Math.Max( 0, PrimaryDelay - 0.2f ) );
		if ( !this.IsValid() || !inventory.IsValid() || Inventory != inventory ) return;
		var next = Replacement is null ? null : inventory.GetComponentsInChildren<BaseInventoryItem>( true )
			.FirstOrDefault( item => item.GameObject.PrefabInstanceSource == Replacement );
		var prefab = Replacement is null || next.IsValid() ? null : GameObject.GetPrefab( Replacement );
		var slot = Slot;
		var wasActive = Active;
		inventory.Remove( this );
		if ( !next.IsValid() && prefab.IsValid() ) next = inventory.Pickup( prefab, slot );
		if ( wasActive && next.IsValid() ) inventory.Switch( next );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void RejectPlacement()
	{
		_thrown = false;
		Sounds.PlayWeaponSound( this, "empty" );
	}

	protected virtual bool TryRelease( GameObject attacker )
	{
		var eye = Owner.EyeTransform;
		var angles = eye.Rotation.Angles();
		angles.pitch = -10 + angles.pitch * (angles.pitch < 0 ? 8f / 9f : 10f / 9f);
		var aim = angles.ToRotation();
		var speed = System.Math.Clamp( (90 - angles.pitch) * 8, 0, 950 );
		var start = eye.Position + aim.Right * 8 - aim.Up * 20;
		var spin = new Vector3( 600, Game.Random.Int( -1200, 1200 ), 0 ) * (System.MathF.PI / 180);
		return Projectile.Launch( this, attacker, Kind, start, aim.Forward * speed, Damage, Radius, rotation: aim, spin: spin ).IsValid();
	}

	protected override bool OnDrop() => !Released && base.OnDrop();

	protected override void OnHolstered()
	{
		_thrown = false;
		base.OnHolstered();
	}
}

public abstract class ThrownProjectile : Projectile
{
	protected override float? Physical => 3;

	protected override Collider CreateCollider( float halfSize )
	{
		var model = Model.Load( $"mount://{MountName}/{ModelPath}.vmdl" );
		if ( model?.Physics?.Parts.Count is not > 0 ) return base.CreateCollider( halfSize );
		var collider = GameObject.AddComponent<ModelCollider>();
		collider.Model = model;
		return collider;
	}
}
