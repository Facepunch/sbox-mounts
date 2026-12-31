namespace Source1.Portals;

/// <summary>
/// Portal chambers are built for Source's 600 units/s² gravity. At Sandbox
/// gravity a capped fling falls short of the next platform in chamber 18.
/// </summary>
[Hide]
public sealed class ChamberPhysics : Component, Component.IDamageable.IEvents
{
	static readonly Vector3 Gravity = Vector3.Down * 600;
	Vector3 _previous;

	// Portal players can land at full fling speed. Crushers, hazards and
	// impacts from moving props still use the normal damage rules.
	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent hit )
	{
		if ( hit.DamageInfo.Tags.Has( "fall" ) && hit.Victim.GetComponent<PlayerController>().IsValid() )
			hit.Cancelled = true;
	}

	protected override void OnEnabled()
	{
		_previous = Scene.PhysicsWorld.Gravity;
		Scene.PhysicsWorld.Gravity = Gravity;
	}

	protected override void OnDisabled()
	{
		if ( Scene.PhysicsWorld is { IsValid: true } world && world.Gravity == Gravity )
			world.Gravity = _previous;
	}
}
