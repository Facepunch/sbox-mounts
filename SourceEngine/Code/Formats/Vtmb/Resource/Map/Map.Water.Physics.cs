using System;

namespace Source1.Vtmb;

partial class MapLoader
{
	private void BuildWaterPhysics( GameObject parent, int modelIndex, int index, BspCollisionSolid solid, BspFluid fluid )
	{
		if ( solid.Convexes.Count == 0 )
		{
			Warn( $"fluid solid {index} of model {modelIndex} has no convex hulls" );
			return;
		}

		var origin = new Vector3( 0, 0, fluid.Height );
		var surface = Host.GetSurface( solid.SurfaceProperty, FullPath );
		var body = new PhysicsBodyBuilder { Surface = surface };
		foreach ( var hull in solid.Convexes )
			body.AddHull( hull.Select( vertex => vertex - origin ).ToArray() );

		var physics = PhysicsGroupDescription.Create( $"{ResourcePrefix}/model_{modelIndex}_water_{index}.vphys", [body], [surface] );
		_physics.Add( physics );
		var child = new GameObject( false, "water physics" ) { Parent = parent, IsStatic = parent.IsStatic, LocalPosition = origin };
		child.Tags.Add( "water" );
		var collider = child.AddComponent<PhysicsCollider>();
		collider.Static = true;
		collider.IsTrigger = true;
		collider.Physics = physics;
		collider.Surface = surface;
#pragma warning disable CS0618 // WaterVolume applies buoyancy to the imported BSP hull.
		var volume = child.AddComponent<WaterVolume>();
#pragma warning restore CS0618
		volume.FluidDensity = fluid.Density;
		volume.LinearDrag = fluid.Damping;
		volume.FluidVelocity = fluid.Current;
		child.Enabled = true;
	}
}
