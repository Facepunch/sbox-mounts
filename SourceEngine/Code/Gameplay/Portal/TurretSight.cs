using Source1.Portals;

namespace Source1.Portal;

/// <summary>Find the shortest unobstructed line to a target, directly or through a linked pair.</summary>
internal struct TurretSight( GameObject owner, Vector3 eye, float range, float minDot, bool throughGlass = false )
{
	float _nearest = range * range;
	public GameObject Target { get; private set; }
	public PortalSurface Portal { get; private set; }
	public Vector3 Point { get; private set; }

	// Source excludes grates from both visibility and shot traces. The
	// solid posts around a sentry still block sight and individual barrels.
	internal static SceneTrace Trace( GameObject turret, Vector3 from, Vector3 to, bool throughGlass = false )
	{
		var trace = turret.Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( turret )
			.WithoutTags( "trigger", "playerclip", "source1_grate" );
		return throughGlass
			? trace.WithoutTags( "source1_window", ActivatorFilter.ClassTag + "func_breakable_surf" )
			: trace;
	}

	public void Consider( GameObject candidate, Vector3 point )
	{
		Check( candidate, point, null );
		foreach ( var portal in owner.Scene.GetAllComponents<PortalSurface>() )
		{
			if ( portal.IsLinked ) Check( candidate, portal.Linked.ThroughPoint( point ), portal );
		}
	}

	void Check( GameObject candidate, Vector3 point, PortalSurface portal )
	{
		var delta = point - eye;
		if ( delta.LengthSquared >= _nearest || owner.WorldRotation.Forward.Dot( delta.Normal ) < minDot ) return;
		var trace = Trace( owner, eye, point, throughGlass );
		if ( portal is not null )
		{
			// Aim at the virtual target only if its ray goes through the open oval.
			var ray = new Ray( eye, delta.Normal );
			if ( !portal.Intersects( ray, delta.Length, out _ ) ) return;
			trace = portal.TraceRay( trace, ray, delta.Length, 0, out _, out var crossings );
			if ( crossings != 1 ) return;
		}

		var sight = trace.Run();
		if ( sight.StartedSolid || (sight.Hit && sight.GameObject != candidate && !sight.GameObject.IsDescendant( candidate )) ) return;
		Target = candidate;
		Point = point;
		Portal = portal;
		_nearest = delta.LengthSquared;
	}
}

internal sealed class TurretLaser
{
	readonly List<LineRenderer> _lasers = [];
	readonly List<(Vector3 Start, Vector3 End)> _segments = [];

	public void Draw( GameObject owner, string mount, Ray ray, float range, Color color, bool active )
	{
		_segments.Clear();
		if ( active )
		{
			var trace = TurretSight.Trace( owner, ray.Position, ray.Position + ray.Forward * range );
			if ( owner.Scene.Get<PortalSurface>() is { } portal )
				trace = portal.TraceRay( trace, ray, range, 0, out _, out _, _segments );
			var hit = trace.Run();
			_segments.Add( (hit.StartPosition, hit.EndPosition) );
		}

		// Reuse one beam per visible segment so no line spans the gap between rooms.
		for ( int i = 0; i < _segments.Count; i++ )
		{
			if ( i == _lasers.Count ) _lasers.Add( MountedEffects.AddBeam( owner, "effects/laser1", mount ) );
			var (start, end) = _segments[i];
			MountedEffects.SetBeam( _lasers[i], start, end, 1, 160, color );
		}
		for ( int i = _segments.Count; i < _lasers.Count; i++ )
			if ( _lasers[i].IsValid() ) _lasers[i].Enabled = false;
	}

	public void Hide()
	{
		foreach ( var laser in _lasers )
			if ( laser.IsValid() ) laser.Enabled = false;
	}
}
