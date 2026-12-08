using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class FoodPickup : PowerupPickup { }

public sealed class MoneyPickup : PowerupPickup
{
	[Property, Sync( SyncFlags.FromHost )] public float Amount { get; set; }
	[Property] public string FetchAnimalClass { get; set; }

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( GameObject.IsDestroyed ) return false;
		foreach ( var item in inventory.Items )
		{
			if ( item == this || item is not MoneyPickup cash ) continue;
			cash.Amount += Amount;
			cash.Tainted |= Tainted;
			GameObject.Destroy();
			return false;
		}
		return true;
	}
}

public abstract class PowerupPickup : BaseInventoryItem, Component.ICollisionListener
{
	[Property] public float NoticeRadius { get; set; }
	[Property] public bool CanBeKicked { get; set; }
	internal bool Tainted { get; set; }
	[Property] public int NoticeInterval { get; set; }
	[Property] public bool AttractsBystanders { get; set; }
	[Property] public bool RunToDesire { get; set; }
	GameObject thrower;
	bool landed;
	TimeUntil nextNotice;

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		// Inventory already disables the whole pickup. Only a dog's mouth carries it visibly.
		bool loose = !IsMouth( newParent );
		if ( loose && !IsMouth( oldParent ) ) return;
		if ( GetComponent<Rigidbody>( true ) is { } body ) body.Enabled = loose;
		if ( GetComponent<BoxCollider>( true ) is { } box ) box.Enabled = loose;
		GameObject.Network.Interpolation = loose;
	}

	static bool IsMouth( GameObject parent ) => parent.IsValid() && parent.GetComponentInParent<Npcs.MountedPawn>()?.Mouth == parent;

	protected override bool OnDrop()
	{
		var owner = Inventory?.GameObject;
		var player = owner?.GetComponent<PlayerController>();
		if ( player.IsValid() ) WorldRotation = player.EyeTransform.Rotation;
		if ( !base.OnDrop() ) return false;
		CanBeKicked = true;
		thrower = player.IsValid() || owner?.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid() == true ? owner : null;
		if ( player.IsValid() ) WorldPosition = player.EyeTransform.Position + player.EyeTransform.Rotation.Forward * player.BodyRadius;
		return true;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		thrower = null;
		landed = false;
		nextNotice = 0;
	}

	internal static bool IsLanding( Collision collision ) => !collision.Other.IsTrigger
		&& collision.Contact.Point.z < collision.Self.Collider.GetWorldBounds().Center.z && System.MathF.Abs( collision.Contact.Normal.z ) >= 0.7f;

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || landed || Inventory.IsValid() || !IsLanding( collision ) ) return;
		landed = true;
		if ( this is MoneyPickup money && thrower.IsValid() && thrower.GetComponent<PlayerController>().IsValid() )
			Npcs.MountedPawn.CallDogs( this, money.FetchAnimalClass, thrower );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !landed || NoticeInterval <= 0 || nextNotice > 0 || Inventory.IsValid() ) return;
		nextNotice = NoticeInterval;
		if ( GetComponentInParent<Npcs.MountedPawn>().IsValid() ) return;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, NoticeRadius ) ) )
		{
			if ( obj.GetComponent<Npcs.MountedPawn>() is not { } pawn ) continue;
			if ( this is FoodPickup food && pawn.Mouth.IsValid() && pawn.Health > 0 && thrower.IsValid() ) pawn.ConsiderPickup( food, thrower );
			if ( AttractsBystanders ) pawn.NoticePickup( this );
		}
	}
}
