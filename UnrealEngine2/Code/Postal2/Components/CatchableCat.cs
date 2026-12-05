using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CatchableCat : Component, Component.ICollisionListener
{
	[Property] public GameObject Pickup { get; set; }
	[Property] public bool FriendlyCalls { get; set; }
	[Property] public string PickupSound { get; set; }
	[Property] public string SniffSound { get; set; }
	[Property] public float SniffDuration { get; set; }
	[Property] public string[] Meows { get; set; }
	[Property] public float SitDownTime { get; set; }
	[Property] public float SitTime { get; set; }
	[Property] public float StandUpTime { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnSitChanged ) )] internal bool Sitting { get; set; }

	void OnSitChanged( bool before, bool after ) => GetComponent<MountedPawn>()?.Renderer?.Animation.Parameters.TrySet( "sitting", after );

	[Property] public string Purr { get; set; }
	[Property] public float LieDownTime { get; set; }
	[Property] public float RestTime { get; set; }
	[Property] public float GetUpTime { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnRestChanged ) )] internal bool Resting { get; set; }

	void OnRestChanged( bool before, bool after ) => GetComponent<MountedPawn>()?.Renderer?.Animation.Parameters.TrySet( "resting", after );

	[Property] public string Hiss { get; set; }
	[Property] public bool HearsDanger { get; set; }
	[Property] public float HissDuration { get; set; }

	internal static bool IsRunner( GameObject actor )
	{
		if ( actor.GetComponent<PlayerController>() is { } player )
			return Running( player.Velocity, player.RunSpeed );
		if ( actor.GetComponent<BaseNpc>() is not { } npc || !npc.Movement.IsValid() ) return false;
		var speed = npc is MountedPawn mounted ? mounted.CatScareSpeed : npc.Movement.RunSpeed;
		return Running( npc.GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero, speed );
	}

	static bool Running( Vector3 velocity, float speed )
	{
		var threshold = speed * 0.5f + Units.InchesPerUnit;
		return speed > 0 && velocity.LengthSquared > threshold * threshold;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || collision.Other.IsTrigger ) return;
		var cat = GetComponent<MountedPawn>();
		if ( cat.Health <= 0 ) return;
		var other = collision.Other.GameObject;
		if ( collision.Contact.NormalSpeed > 0 && collision.Other.Body is { Velocity.LengthSquared: > 0 }
			&& other.GetComponentInParent<BaseInventoryItem>() is { } item && !item.Inventory.IsValid() )
		{
			cat.FleePickup( item.WorldPosition );
			return;
		}
		if ( other.GetComponentInParent<BaseNpc>() is { Health: > 0 } person && person is not MountedPawn { Animal: true } )
		{
			cat.BumpedBy( person );
			return;
		}
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		if ( !cat.CanCatchCat ) return;
		if ( !CatPickup.Catch( inventory, Pickup ) ) return;
		if ( PickupSound is not null ) MountedPawn.PlaySoundAt( PickupSound, player.WorldPosition, 2 );
		GameObject.Destroy();
	}
}
