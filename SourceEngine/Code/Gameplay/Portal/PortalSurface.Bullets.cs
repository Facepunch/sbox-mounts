using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	const int MaxBulletCrossings = 8;

	static PortalSurface FirstIntersection( Scene scene, Ray ray, ref float distance )
	{
		PortalSurface nearest = null;
		foreach ( var portal in scene.GetAllComponents<PortalSurface>() )
		{
			if ( !portal.Intersects( ray, distance, out var along ) ) continue;
			distance = along;
			nearest = portal;
		}
		return nearest;
	}

	// Leave the final segment to the weapon so pellets still use its normal hit and damage handling.
	internal static SceneTrace TraceBullet( Scene scene, SceneTrace trace, Ray ray, float range, float radius, out float travelled )
	{
		travelled = 0;
		if ( scene.Get<PortalSurface>() is null ) return trace;

		for ( int i = 0; i < MaxBulletCrossings; i++ )
		{
			var distance = range;
			var portal = FirstIntersection( scene, ray, ref distance );
			if ( portal is null ) break;

			var entry = ray.Position + ray.Forward * distance;
			var hit = trace.FromTo( ray.Position, entry ).Run();
			var normal = portal.WorldRotation.Forward;
			if ( hit.StartedSolid || (hit.Hit && Vector3.Dot( hit.HitPosition - entry, normal ) > SurfaceOffset) ) break;

			// Start the sweep clear of the exit wall, including at shallow angles.
			var clearance = MathF.Min( range - distance, (radius + SurfaceOffset) / -Vector3.Dot( ray.Forward, normal ) );
			var direction = portal.ThroughDirection( ray.Forward );
			ray = new Ray( portal.ThroughPoint( entry ) + direction * clearance, direction );
			travelled += distance + clearance;
			range -= distance + clearance;
			trace = trace.FromTo( ray.Position, ray.Position + ray.Forward * range );
		}
		return trace;
	}

	// The replicated shot starts just outside its last exit. Follow it back to draw each visible segment separately.
	internal static void DrawBulletPath( Scene scene, Vector3 muzzle, Vector3 origin, Vector3 hit, float radius, Action<Vector3, Vector3> draw )
	{
		var ray = new Ray( origin, (origin - hit).Normal );
		var distance = float.PositiveInfinity;
		for ( int i = 0; i < MaxBulletCrossings; i++ )
		{
			var exit = FirstIntersection( scene, ray, ref distance );
			if ( exit is null ) break;
			if ( i == 0 && Vector3.Dot( origin - exit.WorldPosition, exit.WorldRotation.Forward ) > radius + SurfaceOffset * 2 ) break;
			var point = ray.Position + ray.Forward * distance;
			draw( point, hit );
			hit = exit.ThroughPoint( point );
			ray = new Ray( hit, exit.ThroughDirection( ray.Forward ) );
			distance = hit.Distance( muzzle );
		}
		draw( muzzle, hit );
	}
}
