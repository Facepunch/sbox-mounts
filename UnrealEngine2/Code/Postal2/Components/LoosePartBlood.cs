using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public abstract class LoosePartBlood : Component, Component.ICollisionListener
{
	[Property] public string Effect { get; set; }

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.Body?.BodyType != PhysicsBodyType.Static || collision.Contact.Speed.Length <= 200 * Units.InchesPerUnit ) return;
		Splat( collision.Contact.Point, collision.Contact.Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Splat( Vector3 point, Vector3 normal )
	{
		if ( !Application.IsDedicatedServer ) GameObject.GetPrefab( Effect )?.GetComponent<PawnBlood>()?.Floor.Place( point, normal );
	}
}
