using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class BouncingPlagueRocketPrefab( string mesh, float radius, Rocket.FlightSettings flight, string blast, string motor, string trail,
	float damping, float gravity, string spark, string sound ) : RocketPrefab( mesh, radius, flight, blast, null, motor, null, trail, null, null )
{
	protected override Rocket CreateRocket( GameObject root )
	{
		var rocket = root.AddComponent<BouncingPlagueRocket>();
		rocket.Damping = damping;
		rocket.Gravity = gravity;
		rocket.Sparks = GameObject.GetPrefab( $"mount://{Host.Ident}/{spark}" );
		rocket.BounceSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{sound}.vsnd" );
		return rocket;
	}
}
