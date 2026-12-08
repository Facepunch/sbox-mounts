using Sandbox;

namespace UnrealEngine2.Postal2;

internal readonly record struct DervishEffects( string Dust, string Mist, string MoveSound, string AttackSound, float SoundRadius )
{
	internal (GameObject Moving, GameObject Attacking) Build( GameObject root, string mount )
	{
		var radius = SoundRadius;
		return (Layer( Dust, MoveSound ), Layer( Mist, AttackSound ));

		GameObject Layer( string effect, string sound )
		{
			var layer = GameObject.GetPrefab( $"mount://{mount}/{effect}" ).Clone( new CloneConfig { Parent = root, StartEnabled = false, Transform = Transform.Zero } );
			layer.NetworkMode = NetworkMode.Snapshot;
			var loop = layer.AddComponent<SoundPointComponent>();
			loop.SoundEvent = GameResource.Load<SoundEvent>( $"mount://{mount}/{sound}" );
			loop.DistanceAttenuationOverride = true;
			loop.DistanceAttenuation = true;
			loop.Distance = radius;
			return layer;
		}
	}
}
