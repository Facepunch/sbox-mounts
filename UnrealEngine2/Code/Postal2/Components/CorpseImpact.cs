using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CorpseImpact : Component, Component.ICollisionListener
{
	[Property] public string Effect { get; set; }
	[Property] public float Interval { get; set; }
	CorpseImpact owner;
	TimeUntil next;

	internal static void Attach( ModelPhysics physics, string effect, float interval )
	{
		if ( interval <= 0 || effect is null ) return;
		var root = physics.GameObject.AddComponent<CorpseImpact>();
		root.Flags |= ComponentFlags.NotNetworked;
		root.Effect = effect;
		root.Interval = interval;
		foreach ( var part in physics.Bodies )
		{
			part.Component.CollisionEventsEnabled = true;
			var listener = part.Component.GameObject.AddComponent<CorpseImpact>();
			listener.Flags |= ComponentFlags.NotNetworked;
			listener.owner = root;
		}
	}

	void ICollisionListener.OnCollisionStart( Collision hit )
	{
		if ( !owner.IsValid() || hit.Self.GameObject != GameObject || owner.next > 0 || hit.Other.Body?.BodyType != PhysicsBodyType.Static ) return;
		if ( hit.Contact.Speed.LengthSquared < 500 * 500 * Units.InchesPerUnit * Units.InchesPerUnit ) return;
		owner.next = owner.Interval;
		Mark( owner.Effect, hit.Contact.Point, hit.Contact.Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Mark( string effect, Vector3 point, Vector3 normal )
	{
		if ( !Application.IsDedicatedServer ) GameObject.GetPrefab( effect )?.GetComponent<PawnBlood>()?.BodyImpact.Place( point, normal );
	}
}
