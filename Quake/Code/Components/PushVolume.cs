namespace Quake;

[Hide]
public sealed class PushVolume : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public Vector3 Velocity { get; set; }
	[Property] public bool Once { get; set; }
	[Property] public string WindSound { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Field.IsValid() || (Once && !Networking.IsHost) ) return;
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<Rigidbody>() is not { } body ) continue;
			if ( body.IsProxy && !Once && !Networking.IsHost ) continue;
			if ( body.GetComponent<LauncherProjectile>() is not { Grenade: true }
				&& !body.GetComponents<IDamageable>().Any( actor => actor.Health > 0 ) ) continue;

			if ( Once || !body.IsProxy ) SetVelocity( body, Velocity );

			if ( Networking.IsHost && WindSound is not null && body.GetComponent<PlayerController>().IsValid() )
				body.GetOrAddComponent<WindSoundCooldown>().Play( WindSound );
			if ( Once ) { GameObject.Destroy(); return; }
		}
	}

	internal static void SetVelocity( Rigidbody body, Vector3 velocity, bool additive = false )
	{
		if ( !body.IsProxy ) Push( body, velocity, additive );
		else if ( Networking.IsHost && body.Network.Owner is { } owner )
		{
			using var recipient = Rpc.FilterInclude( owner );
			PushOwner( body, velocity, additive );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void PushOwner( Rigidbody body, Vector3 velocity, bool additive )
	{
		if ( body.IsValid() && !body.IsProxy ) Push( body, velocity, additive );
	}

	private static void Push( Rigidbody body, Vector3 velocity, bool additive )
	{
		body.GetComponent<PlayerController>()?.PreventGrounding( Time.Delta );
		body.Velocity = additive ? body.Velocity + velocity : velocity;
	}
}

[Hide]
public sealed class WindSoundCooldown : Component
{
	private TimeUntil next;

	internal void Play( string path )
	{
		if ( next > 0 ) return;
		next = 1.5f;
		MapAudio.Play( path, WorldPosition );
	}
}
