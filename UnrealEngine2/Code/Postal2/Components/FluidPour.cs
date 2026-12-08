using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal static class FluidPour
{
	public static Vector3 Velocity( Vector3 direction, Vector3 motion, float speed, float lift, float directionalLift = 30 * Units.InchesPerUnit ) =>
		direction * speed + motion * 0.8f + Vector3.Up * (lift + directionalLift * motion.Normal.Dot( direction ));

	public static void SetVelocity( ParticleEffect[] layers, Vector3 velocity, float variance )
	{
		for ( int i = 0; i < layers.Length; i++ )
		{
			float spread = i == 0 ? 0 : variance;
			layers[i].InitialVelocity = new() { X = new( velocity.x - spread, velocity.x + spread ),
				Y = new( velocity.y - spread, velocity.y + spread ), Z = new( velocity.z - spread, velocity.z + spread ) };
		}
	}
}
