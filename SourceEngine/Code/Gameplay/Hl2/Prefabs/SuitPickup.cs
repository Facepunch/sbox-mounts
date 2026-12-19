namespace Source1.Hl2;

/// <summary>item_suit: a player who touches it puts the HEV suit on, to the suit's logon, and it is used up.</summary>
[Title( "HL2 Suit Pickup" )]
[Category( "Half-Life 2" )]
public sealed class SuitPickup : Component, Component.ITriggerListener, Component.ICollisionListener
{
	/// <summary>The pickup's collider, it is required.</summary>
	[RequireComponent] public Collider Collider { get; set; }

	/// <summary>The suit's short logon (HEV_A0) instead of the long one, item_suit's SF_SUIT_SHORTLOGON spawnflag.</summary>
	[Property] public bool ShortLogon { get; set; }

	void ITriggerListener.OnTriggerEnter( GameObject other ) => TryPickup( other.GetComponent<PlayerController>() );

	void ICollisionListener.OnCollisionStart( Collision collision ) => TryPickup( collision.Other.GameObject?.Root.GetComponent<PlayerController>() );

	/// <summary>Host only: a player not yet in the suit puts it on.</summary>
	void TryPickup( PlayerController player )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !player.IsValid() ) return;
		if ( !HevSuit.Equip( player.GameObject, ShortLogon ) ) return;
		DestroyGameObject();
	}
}
