using Sandbox.Npcs.Layers;

namespace Quake;

[Hide]
public sealed class MonsterJump : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public Vector3 Velocity { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Field.IsValid() ) return;
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<Monster>() is not { Health: > 0, Movement: NavigationLayer } monster ) continue;
			if ( monster.IsOnGround ) monster.Launch( Velocity );
			else if ( monster.GetComponent<Rigidbody>() is { } body )
				body.Velocity = Velocity.WithZ( body.Velocity.z );
		}
	}
}
