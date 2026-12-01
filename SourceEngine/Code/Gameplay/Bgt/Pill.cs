namespace Source1.Bgt;

public abstract class Pill : Weapon
{
	bool _consuming;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );
	public override bool CanSecondaryAttack() => CanPrimaryAttack();
	public override void SecondaryAttack() => PrimaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( 1.15f );
		Consume();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	async void Consume()
	{
		var inventory = Inventory;
		if ( _consuming || !inventory.IsValid() || inventory.ActiveItem != this ) return;
		_consuming = true;
		Eat();
		await GameTask.DelaySeconds( 0.5f );
		if ( !this.IsValid() ) return;
		if ( !inventory.IsValid() || Inventory != inventory || inventory.ActiveItem != this ) { _consuming = false; return; }
		Apply( inventory.GameObject );
		await GameTask.DelaySeconds( 0.65f );
		if ( !this.IsValid() ) return;
		if ( Inventory.IsValid() ) Inventory.Remove( this );
		else GameObject.Destroy();
	}

	protected abstract void Apply( GameObject target );

	protected static void Activate<T>( GameObject target ) where T : PillEffect, new()
	{
		var effect = target.GetComponent<T>();
		if ( effect.IsValid() ) effect.Refresh();
		else
		{
			effect = target.AddComponent<T>();
			effect.Refresh();
			target.Network.Refresh( effect );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Eat()
	{
		WeaponModel?.OnAttack();
		Sounds.PlayWeaponSound( this, "single_shot" );
		PostWeaponEvent( WeaponEvents.Attack );
	}
}

[Hide]
public abstract class PillEffect : Component, Component.IDamageable.IEvents
{
	[Sync( SyncFlags.FromHost )] protected TimeUntil Expires { get; private set; }

	internal void Refresh() => Expires = 30;

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && death.Victim == GameObject ) Expires = 0;
	}
}
