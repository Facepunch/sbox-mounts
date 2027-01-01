using System;

namespace Source1.Portals;

public sealed partial class PortalSurface : IBulletPath
{
	const int MaxBulletCrossings = 8;

	// The hull transfers at its centre. Until the eyes follow it, the gun
	// still fires from the room visible through the opening.
	internal static Ray PlayerAim( PlayerController player, Ray aim )
	{
		if ( Owners.TryGetValue( player.GameObject, out var portal ) && portal.IsValid() && portal.IsLinked )
		{
			if ( portal.Aperture.PointToLocal( aim.Position ).x < 0 )
				return portal.ThroughAim( aim );
		}
		else if ( player.IsProxy )
		{
			// Remote movement runs on the owner. On the host, test the segment
			// from the replicated hull centre to the eyes against the opening.
			var center = Bounds( null, player ).Center;
			foreach ( var candidate in player.Scene.GetAllComponents<PortalSurface>() )
			{
				if ( !candidate.IsLinked ) continue;
				var aperture = candidate.Aperture;
				var eye = aperture.PointToLocal( aim.Position );
				if ( eye.x >= 0 ) continue;
				var start = aperture.PointToLocal( center );
				if ( start.x < 0 ) continue;
				var entry = Vector3.Lerp( start, eye, start.x / (start.x - eye.x) );
				if ( candidate.InsideOpening( entry ) ) return candidate.ThroughAim( aim );
			}
		}
		return aim;
	}

	Ray ThroughAim( Ray aim ) => new( ThroughPoint( aim.Position ), ThroughDirection( aim.Forward ) );

	PortalSurface FirstIntersection( Ray ray, ref float distance )
	{
		PortalSurface nearest = null;
		foreach ( var portal in Scene.GetAllComponents<PortalSurface>() )
		{
			if ( !portal.Intersects( ray, distance, out var along ) ) continue;
			distance = along;
			nearest = portal;
		}
		return nearest;
	}

	// A grab reaches through one opening. A shot can continue through more.
	internal PortalSurface TraceOpening( SceneTrace trace, Ray ray, float range, float radius, out Vector3 entry, out Ray exit, out float travelled )
	{
		entry = default;
		exit = default;
		travelled = 0;
		var distance = range;
		var portal = FirstIntersection( ray, ref distance );
		if ( portal is null ) return null;

		entry = ray.Position + ray.Forward * distance;
		var hit = trace.FromTo( ray.Position, entry ).Run();
		var normal = portal.WorldRotation.Forward;
		if ( hit.StartedSolid || (hit.Hit && Vector3.Dot( hit.HitPosition - entry, normal ) > SurfaceOffset) ) return null;

		// Start the sweep clear of the exit wall, including at shallow angles.
		var clearance = MathF.Min( range - distance, (radius + SurfaceOffset) / -Vector3.Dot( ray.Forward, normal ) );
		var direction = portal.ThroughDirection( ray.Forward );
		exit = new Ray( portal.ThroughPoint( entry ) + direction * clearance, direction );
		travelled = distance + clearance;
		return portal;
	}

	// Leave the final segment to the weapon so pellets still use its normal hit and damage handling.
	SceneTrace IBulletPath.TraceBullet( SceneTrace trace, Ray ray, float range, float radius, out float travelled ) =>
		TraceRay( trace, ray, range, radius, out travelled, out _ );

	internal SceneTrace TraceRay( SceneTrace trace, Ray ray, float range, float radius, out float travelled, out byte crossings,
		List<(Vector3 Start, Vector3 End)> segments = null )
	{
		travelled = 0;
		crossings = 0;

		for ( int i = 0; i < MaxBulletCrossings; i++ )
		{
			if ( TraceOpening( trace, ray, range, radius, out var entry, out var exit, out var length ) is null ) break;
			crossings++;
			segments?.Add( (ray.Position, entry) );
			ray = exit;
			travelled += length;
			range -= length;
			trace = trace.FromTo( ray.Position, ray.Position + ray.Forward * range );
		}
		return trace;
	}

	// The replicated shot starts just outside its last exit. Follow it back to draw each visible segment separately.
	void IBulletPath.DrawBulletPath( Vector3 muzzle, Vector3 origin, Vector3 hit, float radius, Action<Vector3, Vector3> draw ) =>
		DrawTrace( muzzle, origin, hit, radius, draw );

	internal void DrawTrace( Vector3 muzzle, Vector3 origin, Vector3 hit, float radius, Action<Vector3, Vector3> draw, byte? crossings = null )
	{
		var ray = new Ray( origin, (origin - hit).Normal );
		var distance = float.PositiveInfinity;
		var limit = Math.Min( (int?)crossings ?? MaxBulletCrossings, MaxBulletCrossings );
		for ( int i = 0; i < limit; i++ )
		{
			var exit = FirstIntersection( ray, ref distance );
			if ( exit is null ) break;
			if ( i == 0 && Vector3.Dot( origin - exit.Aperture.Position, exit.WorldRotation.Forward ) > radius + SurfaceOffset * 2 ) break;
			var point = ray.Position + ray.Forward * distance;
			draw( point, hit );
			hit = exit.ThroughPoint( point );
			ray = new Ray( hit, exit.ThroughDirection( ray.Forward ) );
			// With facing portals the ray can pass the muzzle again on each lap.
			distance = crossings.HasValue ? float.PositiveInfinity : hit.Distance( muzzle );
		}
		draw( muzzle, hit );
	}
}
