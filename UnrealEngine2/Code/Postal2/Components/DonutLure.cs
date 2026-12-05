using Sandbox;
using UnrealEngine2.Postal2.Npcs;

namespace UnrealEngine2.Postal2;

public sealed class DonutLure : Component, Component.ICollisionListener
{
	[Property] public int Interval { get; set; }
	FoodPickup food;
	bool landed;
	TimeUntil nextNotice;

	protected override void OnStart() => food = GetComponent<FoodPickup>();

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( Networking.IsHost && !collision.Other.IsTrigger && System.MathF.Abs( collision.Contact.Normal.z ) >= 0.7f && collision.Contact.Point.z < WorldPosition.z )
			landed = true;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !landed ) return;
		if ( food.Inventory.IsValid() )
		{
			landed = false;
			nextNotice = 0;
			return;
		}
		if ( nextNotice > 0 ) return;
		nextNotice = Interval;
		foreach ( var pawn in Scene.GetAllComponents<MountedPawn>() )
			if ( pawn.DonutLove > 0 && pawn.WorldPosition.DistanceSquared( WorldPosition ) <= food.NoticeRadius * food.NoticeRadius )
				pawn.NoticeDonut( food );
	}
}
