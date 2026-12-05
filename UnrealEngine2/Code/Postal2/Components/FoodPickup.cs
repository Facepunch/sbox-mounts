using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class FoodPickup : BaseInventoryItem, Component.ICollisionListener
{
	[Property] public float NoticeRadius { get; set; }
	[Property] public bool CanBeKicked { get; set; }
	internal bool Tainted { get; set; }
	GameObject thrower;

	protected override bool OnDrop()
	{
		var player = Inventory?.GetComponent<PlayerController>();
		if ( player.IsValid() ) WorldRotation = player.EyeTransform.Rotation;
		if ( !base.OnDrop() ) return false;
		CanBeKicked = true;
		if ( player.IsValid() )
		{
			thrower = player.GameObject;
			WorldPosition = player.EyeTransform.Position + player.EyeTransform.Rotation.Forward * player.BodyRadius;
		}
		return true;
	}

	protected override void OnAdded( BaseInventoryComponent inventory ) => thrower = null;

	void ICollisionListener.OnCollisionStart( Collision collision ) => Npcs.MountedPawn.OnPickupCollision( this, collision, ref thrower );
}
