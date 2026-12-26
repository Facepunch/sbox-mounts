namespace Unity;

/// <summary>Mounted maps have no baked navdata, so start generating their navmesh once the game world is ready.</summary>
public sealed class MapNavMesh : Component
{
	int frames;

	protected override void OnEnabled() => frames = 0;

	protected override void OnUpdate()
	{
		if ( ++frames < 5 ) return;
		var scene = Scene;
		var nav = scene?.NavMesh;
		if ( scene is null || nav is null || nav.IsGenerating ) return;
		// Bounds are filled as soon as a load or generation starts, even before tiles finish building.
		if ( nav.Bounds.Size.LengthSquared > 0 ) return;
		nav.IncludeStaticBodies = true;
		nav.IncludeKeyframedBodies = true;
		nav.IsEnabled = true;
		_ = nav.Generate( scene.PhysicsWorld );
	}
}
