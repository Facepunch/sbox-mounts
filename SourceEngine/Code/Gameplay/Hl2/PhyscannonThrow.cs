namespace Source1.Hl2;

/// <summary>Source props keep FVPHYSICS_WAS_THROWN through the first collision after a physcannon launch.</summary>
public sealed class PhyscannonThrow : Component, Component.ICollisionListener
{
	TimeSince _sinceLaunch;
	bool _collided;
	internal bool FirstImpact { get; private set; }
	internal bool RecentlyThrown => _sinceLaunch < 4;

	internal static void Mark( Rigidbody body )
	{
		var state = body.GetOrAddComponent<PhyscannonThrow>();
		state.FirstImpact = true;
		state._collided = false;
		state._sinceLaunch = 0;
	}

	void ICollisionListener.OnCollisionStart( Collision collision ) => _collided = true;

	protected override void OnFixedUpdate()
	{
		if ( _collided ) FirstImpact = false;
		if ( !FirstImpact && !RecentlyThrown ) Destroy();
	}
}
