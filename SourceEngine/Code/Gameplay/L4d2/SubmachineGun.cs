using System;

namespace Source1.L4d2;

public sealed class SubmachineGun : MagazineFirearm, Component.IPressable
{
	protected override void Think()
	{
		base.Think();
		if ( !IsActive || !Owner.IsValid() ) return;
		if ( Setup.Data is WeaponData data ) AccumulateSpread( data, 0 );
	}

	private protected override float MovementSpread( L4d.WeaponData data )
	{
		if ( !Owner.IsOnGround ) return data.Moving;

		// Retail scales ground speed by stance before interpolating toward maximum movement spread.
		var speed = Math.Min( Owner.Velocity.Length / 220f, 1f );
		var stance = Owner.IsDucking ? data.Crouching : data.Standing;
		return float.Lerp( stance, data.Moving, speed * (Owner.IsDucking ? 0.5f : 0.75f) );
	}

	protected override float RecoverSpread( float minimum, float previous, float decay, float elapsed )
	{
		// Retail removes this fraction of the excess spread each 30 Hz simulation tick.
		const float tickRate = 30f;
		var retained = Math.Clamp( 1f - decay / tickRate, 0f, 1f );
		return previous <= 0 ? minimum : minimum + (previous - minimum) * MathF.Pow( retained, Math.Max( 0, elapsed ) * tickRate );
	}

	protected override Vector2 SpreadConeForVolley( Vector2 spread ) =>
		new( MathF.Tan( spread.x.DegreeToRadian() ), MathF.Tan( spread.y.DegreeToRadian() ) );

	protected override Vector2 SampleSpread() => new( Random.Shared.Float( -1, 1 ), Random.Shared.Float( -1, 1 ) );

	bool IPressable.CanPress( IPressable.Event e )
	{
		var inventory = e.Source?.GetComponentInParent<BaseInventoryComponent>( true );
		return !Inventory.IsValid() && inventory.IsValid() && CanPickup( inventory )
			&& (inventory.PickupMode == BaseInventoryComponent.PickupBehaviour.Use || CanExchange( inventory ));
	}

	bool CanExchange( BaseInventoryComponent inventory ) =>
		inventory.PickupMode != BaseInventoryComponent.PickupBehaviour.None && inventory.ActiveItem is SubmachineGun held
		&& held.GameObject.PrefabInstanceSource != GameObject.PrefabInstanceSource;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		((IPressable)this).CanPress( e ) ? new IPressable.Tooltip( DisplayName, "touch_app", "Pick up" ) : null;

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source?.GetComponentInParent<PlayerController>( true );
		if ( !player.IsValid() ) return false;
		PickUpOrExchange( player );
		return true;
	}

	[Rpc.Host]
	void PickUpOrExchange( PlayerController player )
	{
		if ( !player.IsValid() ) return;
		if ( Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local) ) return;
		var inventory = player.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() || Inventory.IsValid() || !CanPickup( inventory ) ) return;
		var ray = player.EyeTransform.ForwardRay;
		var hit = Scene.Trace.Ray( ray.Position, ray.Project( player.ReachLength ) )
			.IgnoreGameObjectHierarchy( player.GameObject ).HitTriggers().Run();
		if ( hit.GameObject?.GetComponentInParent<SubmachineGun>( true ) != this ) return;

		if ( !CanExchange( inventory ) )
		{
			if ( inventory.PickupMode == BaseInventoryComponent.PickupBehaviour.Use ) inventory.PickupWorldItem( this );
			return;
		}

		// A second copy in a sandbox loadout would consume the pickup as a donation.
		if ( inventory.Items.Any( item => item.GameObject.PrefabInstanceSource == GameObject.PrefabInstanceSource ) ) return;
		var held = inventory.ActiveItem;
		var slot = held.Slot;
		inventory.Drop( held );
		if ( held.Inventory == inventory ) return;
		inventory.PickupWorldItem( this );
		if ( Inventory == inventory ) inventory.Switch( this );
		else if ( inventory.Add( held, slot ) ) inventory.Switch( held );
	}
}
