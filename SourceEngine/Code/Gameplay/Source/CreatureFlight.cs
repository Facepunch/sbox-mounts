using Sandbox.Npcs.Layers;

namespace Source1;

/// <summary>Hand a flying creature's motion to physics and resume its flight with the resulting velocity.</summary>
[Hide]
public sealed class CreatureFlight : FlyingLayer
{
	internal bool BeginPhysics( Rigidbody body, Vector3 velocity )
	{
		if ( !Npc.IsValid() || Npc.PhysicsCarrier.IsValid() ) return false;
		OnPhysicsControlStarted();
		body.MotionEnabled = true;
		body.Velocity = velocity;
		return true;
	}

	internal void EndPhysics( Rigidbody body )
	{
		if ( !Npc.IsValid() || Npc.PhysicsCarrier.IsValid() ) return;
		var velocity = body.Velocity;
		OnPhysicsControlEnded();
		Velocity = velocity;
	}
}
