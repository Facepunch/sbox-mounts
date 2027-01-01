using System;

namespace Source1.Portals;

/// <summary>
/// Fits a portal to the impact surface, sliding it away from edges, enclosing walls
/// and the other portals, and checking the result.
/// </summary>
internal sealed class PortalPlacement
{
	readonly PortalSize _size;
	float HalfWidth => _size.HalfWidth;
	float HalfHeight => _size.HalfHeight;
	const float BumpForgiveness = 2f;
	// Give traces a little clearance from the edge we just bumped against.
	const float FitInset = BumpForgiveness * 1.1f;
	float FitWidth => HalfWidth - FitInset;
	float FitHeight => HalfHeight - FitInset;
	float MaximumBumpDistance => 2 * (HalfWidth * HalfWidth + HalfHeight * HalfHeight);

	readonly Scene _scene;
	/// <summary>Soft bumpers already bumped off, which don't bump again.</summary>
	readonly HashSet<PortalVolume> _softBumped = [];
	readonly Func<Vector3, Vector3, SceneTrace> _trace;
	readonly IReadOnlyList<(Transform Pose, PortalSize Size)> _otherPortals;

	/// <param name="trace">A trace that sees what portal shots see.</param>
	/// <param name="size">Dimensions of this shot.</param>
	/// <param name="otherPortals">The other portals that are open, which this one has to fit around.</param>
	public PortalPlacement( Scene scene, Func<Vector3, Vector3, SceneTrace> trace, IReadOnlyList<(Transform Pose, PortalSize Size)> otherPortals, PortalSize size )
	{
		_size = size;
		_scene = scene;
		_trace = trace;
		_otherPortals = otherPortals;
	}

	/// <summary>Upright on walls, along the shot on level floors and ceilings.</summary>
	public static Rotation Orientation( Vector3 normal, Vector3 shot )
	{
		var up = Vector3.Up;
		if ( MathF.Abs( normal.x ) < 0.001f && MathF.Abs( normal.y ) < 0.001f ) up = shot;
		return Rotation.LookAt( normal, up );
	}

	public enum Result { Success, BadSurface, BadVolume, NoFit, Cleanser, Near, Overlap }

	// Check the area around the eyes before tracing into the map.
	public static PortalSurface NearPortal( Scene scene, Ray aim )
	{
		PortalSurface nearest = null;
		float limit = 48;
		foreach ( var portal in scene.GetAllComponents<PortalSurface>() )
		{
			if ( !portal.Active || !portal.Linked.IsValid() || !portal.Linked.Active ) continue;
			var normal = portal.WorldRotation.Forward;
			var dot = aim.Forward.Dot( normal );
			if ( dot >= 0 ) continue;
			var distance = (portal.WorldPosition - aim.Position).Dot( normal ) / dot;
			if ( distance < -24 || distance > limit ) continue;
			var point = portal.WorldTransform.PointToLocal( aim.Position + aim.Forward * distance );
			if ( MathF.Abs( point.y ) > portal.Size.HalfWidth || MathF.Abs( point.z ) > portal.Size.HalfHeight ) continue;
			nearest = portal;
			limit = distance;
		}
		return nearest;
	}

	/// <summary>Moves the portal to where it fits and selects the impact effect.</summary>
	public Result Verify( ref Vector3 origin, Rotation rotation, Func<SceneTraceResult, bool> portalable, float stepHeight )
	{
		var original = origin;
		var forward = rotation.Forward;
		var right = rotation.Right;
		var up = rotation.Up;

		var center = _trace( origin + forward, origin - forward ).Run();
		if ( !center.Hit || !portalable( center ) ) return Result.BadSurface;

		FitAroundOtherPortals( ref origin, forward, right, up );

		var top = up * (HalfHeight - BumpForgiveness);
		var side = right * (HalfWidth - BumpForgiveness);
		if ( !Fit( ref origin, forward, right, top, -top, side, -side, 0, null, null, 0 ) ) return Result.NoFit;
		if ( origin.DistanceSquared( original ) > MaximumBumpDistance ) return Result.NoFit;

		// Upright portals near the floor sit right on it.
		if ( up.z > 0.7f )
		{
			var small = forward * 0.05f;
			var floor = _trace( origin + small, origin + small - up * (HalfHeight + 1.5f) ).Run();
			if ( floor.Hit )
			{
				var verify = _trace( origin + small, origin + small - up * (HalfHeight - 0.1f) ).Run();
				if ( !verify.Hit ) origin = floor.EndPosition + up * HalfHeight - small;
			}
		}

		if ( IntersectsNoPortalVolume( origin, rotation ) ) return Result.BadVolume;
		if ( !OnValidSurface( origin, forward, right, up, portalable ) ) return Result.NoFit;

		// A low sill makes the walker step up and immediately back down. Lower a
		// valid wall shot only if the newly exposed bottom of the opening fits.
		if ( stepHeight > 0 && up.z > 0.9999f )
		{
			var start = origin + forward * 0.05f;
			var floor = _trace( start, start - Vector3.Up * (HalfHeight + stepHeight + 0.1f) ).Run();
			if ( floor.Hit && !floor.StartedSolid && floor.Normal.z > 0.9999f && floor.Distance > HalfHeight )
			{
				var flush = origin.WithZ( floor.EndPosition.z + HalfHeight );
				if ( flush.DistanceSquared( original ) <= MaximumBumpDistance
					&& !TraceCorner( flush, flush - top - side, forward, out _, out _, out _, out _ )
					&& !TraceCorner( flush, flush - top + side, forward, out _, out _, out _, out _ )
					&& CheckArrival( flush, rotation, Result.Success ) == Result.Success
					&& OnValidSurface( flush, forward, right, up, portalable ) )
					origin = flush;
			}
		}

		return Result.Success;
	}

	// A portal or a no-portal volume can move into the shot's path during flight.
	public Result CheckArrival( Vector3 origin, Rotation rotation, Result result )
	{
		var placement = new Transform( origin, rotation );
		var box = _size.Bounds( 1, 63, 1 );
		foreach ( var (other, size) in _otherPortals )
		{
			if ( other.Rotation.Forward.Dot( rotation.Forward ) < 0.95f ) continue;
			// Check both sets of axes in case the two portals are rotated on the same face.
			if ( PortalClip.Overlaps( placement, box, other, size.Bounds( 1, 63, 1 ) ) ) return Result.Overlap;
		}
		return IntersectsNoPortalVolume( origin, rotation ) ? Result.BadVolume : result;
	}

	/// <summary>Tests the volume's box, inset by the bump forgiveness along the surface, against the portal's rectangle.</summary>
	bool IntersectsNoPortalVolume( Vector3 origin, Rotation rotation )
	{
		var forward = rotation.Forward;
		var placement = new Transform( origin, rotation );
		var opening = _size.Bounds( 0, 0 );
		var inset = new Vector3( MathF.Abs( forward.x ) > 0.5f ? 0 : BumpForgiveness,
			MathF.Abs( forward.y ) > 0.5f ? 0 : BumpForgiveness,
			MathF.Abs( forward.z ) > 0.5f ? 0 : BumpForgiveness );
		foreach ( var volume in PortalVolume.All( _scene, PortalVolume.Kinds.NoPortal ) )
		{
			var box = volume.Bounds.Transform( volume.WorldTransform );
			box = new BBox( box.Mins + inset, box.Maxs - inset );
			if ( PortalClip.Overlaps( Transform.Zero, box, placement, opening ) ) return true;
		}
		return false;
	}

	/// <summary>Finds the nearest portal bumper, fizzler or no-portal volume along a segment.</summary>
	bool TraceBumpers( Vector3 from, Vector3 to, out float fraction, out Vector3 normal, out bool soft, out PortalVolume hit )
	{
		fraction = 1;
		normal = default;
		soft = false;
		hit = null;
		var length = from.Distance( to );
		foreach ( var kind in new[] { PortalVolume.Kinds.Bumper, PortalVolume.Kinds.Cleanser, PortalVolume.Kinds.NoPortal } )
		{
			foreach ( var volume in PortalVolume.All( _scene, kind ) )
			{
				if ( !volume.Intersect( from, to, out var f, out var n, out var inside ) ) continue;
				if ( kind == PortalVolume.Kinds.Bumper && (inside || _softBumped.Contains( volume )) ) continue;
				if ( kind == PortalVolume.Kinds.Cleanser && inside ) continue;
				if ( kind == PortalVolume.Kinds.NoPortal && length > 0 ) f = MathF.Max( 0, f * length - 2 ) / length;
				if ( f >= fraction ) continue;
				fraction = f;
				normal = n;
				soft = kind == PortalVolume.Kinds.Bumper;
				hit = volume;
			}
		}
		return hit is not null;
	}

	/// <summary>Slides off any portal on the same plane it overlaps.</summary>
	void FitAroundOtherPortals( ref Vector3 origin, Vector3 forward, Vector3 right, Vector3 up )
	{
		foreach ( var (other, size) in _otherPortals )
		{
			if ( Vector3.Dot( forward, other.Rotation.Forward ) < 0.95f ) continue;
			var diff = origin - other.Position;
			var acrossLength = Vector3.Dot( diff, right );
			var upLength = MathF.Abs( Vector3.Dot( diff, up ) );
			var across = acrossLength < 0 ? -right : right;
			acrossLength = MathF.Abs( acrossLength );
			if ( acrossLength < 1 ) across = right;
			if ( upLength < size.HalfHeight && acrossLength < size.HalfWidth )
				origin += across * (size.HalfWidth - acrossLength + 1);
		}
	}

	/// <summary>Checks that the corners (just inside the bump forgiveness) and the middle are all on the surface.</summary>
	bool OnValidSurface( Vector3 origin, Vector3 forward, Vector3 right, Vector3 up, Func<SceneTraceResult, bool> portalable )
	{
		for ( var corner = 0; corner < 9; corner++ )
		{
			var point = origin;
			point += up * ((corner / 3 - 1) * FitHeight);
			point += right * ((corner % 3 - 1) * FitWidth);
			var trace = _trace( point + forward, point - forward ).Run();
			if ( trace.StartedSolid ) return false;
			if ( !trace.Hit )
			{
				if ( !TraceBumpers( point + forward, point - forward, out _, out _, out _, out _ ) ) return false;
				continue;
			}
			if ( trace.Normal.Dot( forward ) < 0.999f || MathF.Abs( trace.Fraction - 0.5f ) > 0.125f || !portalable( trace ) ) return false;
		}
		return true;
	}

	// A hole or a separate moving panel can lie between the corner probes.
	// Sweep the fitted rectangle again when the shot arrives, while retaining
	// the same edge allowance as the fit.
	public static IEnumerable<SceneTraceResult> Supports( Vector3 origin, Rotation rotation, Func<Vector3, Vector3, SceneTrace> trace, PortalSize size )
	{
		var extent = new Vector3( 0.05f, size.HalfWidth - FitInset, size.HalfHeight - FitInset );
		// Stop at the face. Sweeping past it can hit bevels behind a flush joint.
		return trace( origin + rotation.Forward, origin )
			.Size( extent * 2 ).Rotated( rotation ).RunAll();
	}

	public bool HasBacking( Vector3 origin, Rotation rotation, Func<SceneTraceResult, bool> portalable )
	{
		var side = Vector3.Left * FitWidth;
		var top = Vector3.Up * FitHeight;
		List<List<Vector3>> gaps = [[-side - top, side - top, side + top, -side + top]];
		var aperture = new Transform( origin, rotation );
		foreach ( var hit in Supports( origin, rotation, _trace, _size ) )
		{
			if ( !portalable( hit ) || hit.Normal.Dot( rotation.Forward ) < 0.999f
				|| MathF.Abs( rotation.Forward.Dot( hit.HitPosition - origin ) ) > 0.25f ) return false;
			if ( gaps.Count == 0 ) continue;

			hit.Shape.Triangulate( out var points, out var indices );
			if ( points is not { Length: >= 3 } || indices is not { Length: >= 3 } ) continue;
			var local = aperture.ToLocal( hit.Body.Transform );
			for ( int i = 0; i < points.Length; i++ ) points[i] = local.PointToWorld( points[i] );
			for ( int i = 0; i + 2 < indices.Length && gaps.Count > 0; i += 3 )
			{
				var a = points[indices[i]];
				var b = points[indices[i + 1]];
				var c = points[indices[i + 2]];
				if ( MathF.Abs( a.x ) > 0.25f || MathF.Abs( b.x ) > 0.25f || MathF.Abs( c.x ) > 0.25f ) continue;
				Cover( gaps, a, b, c );
			}
		}
		return gaps.Count == 0;
	}

	// Subtract each supporting triangle from the remaining polygons. Adding
	// areas would let overlapping brushes hide a gap elsewhere in the wall.
	static void Cover( List<List<Vector3>> gaps, Vector3 a, Vector3 b, Vector3 c )
	{
		var area = (b - a).Cross( c - a ).x;
		if ( MathF.Abs( area ) < 0.0001f ) return;
		var axis = area > 0 ? Vector3.Forward : Vector3.Backward;
		Span<PortalClip.Keep> edges = stackalloc PortalClip.Keep[3] { Edge( a, b ), Edge( b, c ), Edge( c, a ) };
		for ( int i = gaps.Count - 1; i >= 0; i-- )
		{
			var inside = gaps[i];
			if ( !PortalClip.BoundsReach( BBox.FromPoints( inside ), edges ) ) continue;
			gaps.RemoveAt( i );
			foreach ( var edge in edges )
			{
				var outside = new List<Vector3>();
				PortalClip.ClipPolygon( inside, new( -edge.Normal, -edge.Distance ), outside, 0 );
				if ( outside.Count >= 3 && HasArea( outside ) ) gaps.Add( outside );
				var next = new List<Vector3>();
				PortalClip.ClipPolygon( inside, edge, next, 0 );
				if ( next.Count < 3 ) break;
				inside = next;
			}
		}

		PortalClip.Keep Edge( Vector3 from, Vector3 to )
		{
			var normal = (to - from).Cross( axis ).Normal;
			// Adjacent brushes can round to slightly different coordinates.
			return new( normal, normal.Dot( from ) + 0.001f );
		}

		static bool HasArea( List<Vector3> polygon )
		{
			var area = 0f;
			for ( int i = 2; i < polygon.Count; i++ )
				area += (polygon[i - 1] - polygon[0]).Cross( polygon[i] - polygon[0] ).x;
			return MathF.Abs( area ) > 0.0001f;
		}
	}

	struct CornerFit
	{
		public bool Intersects;
		public float Fraction;
		public Vector3 Normal;
		public Vector3 Point;
		public Vector3 Direction;
		public Vector3 Bump;
		public bool Soft;
		public PortalVolume Bumper;
	}

	bool Fit( ref Vector3 origin, Vector3 forward, Vector3 right, Vector3 topEdge, Vector3 bottomEdge, Vector3 rightEdge, Vector3 leftEdge,
		int recursions, CornerFit[] previous, int[] previousIndex, int previousCount )
	{
		if ( recursions >= 6 ) return false;

		var corners = new[] { origin + topEdge + leftEdge, origin + topEdge + rightEdge, origin + bottomEdge + leftEdge, origin + bottomEdge + rightEdge };
		var fit = previous is null ? new CornerFit[4] : previous.ToArray();
		var index = previousIndex is null ? new int[4] : previousIndex.ToArray();
		var count = previousCount;
		var oldCount = count;

		for ( var i = 0; i < 4; i++ )
		{
			if ( count >= 4 || fit[i].Intersects ) continue;
			if ( !TraceCorner( origin, corners[i], forward, out var fraction, out var normal, out var soft, out var bumper ) || normal.IsNearZeroLength ) continue;
			fit[i].Intersects = true;
			fit[i].Soft = soft;
			fit[i].Bumper = bumper;
			fit[i].Fraction = fraction;
			fit[i].Normal = normal.Normal;
			fit[i].Point = origin + (corners[i] - origin) * fraction;
			fit[i].Direction = Vector3.Cross( fit[i].Normal, forward ).Normal;
			fit[i].Bump = Vector3.Cross( forward, fit[i].Direction ).Normal;
			index[count++] = i;
		}

		for ( var i = 0; i < 4; i++ )
			if ( fit[i].Soft && fit[i].Bumper is { } bumped ) _softBumped.Add( bumped );

		if ( oldCount == count ) return true;

		CornerFit F( int k ) => fit[index[k]];
		Vector3 C( int k ) => corners[index[k]];
		bool Recurse( ref Vector3 o, int c ) => Fit( ref o, forward, right, topEdge, bottomEdge, rightEdge, leftEdge, recursions + 1, fit, index, c );
		float BumpFor( Vector3 corner, CornerFit wall ) => DistanceToLine( corner, wall.Point, wall.Point + wall.Direction ) + BumpForgiveness;

		switch ( count )
		{
			case 0:
				return true;

			case 1:
				origin += F( 0 ).Bump * BumpFor( C( 0 ), F( 0 ) );
				return Recurse( ref origin, count );

			case 2:
			{
				if ( F( 0 ).Point == F( 1 ).Point ) return false;
				var dot = Vector3.Dot( F( 0 ).Bump, F( 1 ).Bump );
				if ( dot < -0.9f )
				{
					// Squeezed between two parallel walls: slide along them.
					if ( !SlideAlong( ref origin, forward, F( 0 ).Direction ) ) return false;
					fit[index[0]].Intersects = false;
					fit[index[1]].Intersects = false;
					return Recurse( ref origin, 0 );
				}
				if ( dot > 0.9f )
				{
					var closest = origin.Distance( F( 0 ).Point ) < origin.Distance( F( 1 ).Point ) ? 0 : 1;
					var bumps = new[] { BumpFor( C( 0 ), F( closest ) ), BumpFor( C( 1 ), F( closest ) ) };
					var largest = bumps[0] > bumps[1] ? 0 : 1;
					origin += F( closest ).Bump * bumps[largest];
					if ( bumps[0] == bumps[1] )
					{
						fit[index[0]].Intersects = false;
						fit[index[1]].Intersects = false;
						return Recurse( ref origin, 0 );
					}
					if ( largest != closest ) fit[index[largest]] = fit[index[closest]];
					fit[index[largest == 0 ? 1 : 0]].Intersects = false;
					index[0] = index[largest];
					return Recurse( ref origin, 1 );
				}
				origin += BumpInCorner( C( 0 ), C( 1 ), F( 0 ), F( 1 ) );
				return Recurse( ref origin, count );
			}

			case 3:
			{
				var dots = new[]
				{
					Vector3.Dot( F( 0 ).Bump, F( 1 ).Bump ), Vector3.Dot( F( 1 ).Bump, F( 2 ).Bump ), Vector3.Dot( F( 2 ).Bump, F( 0 ).Bump )
				};
				var similar = 0;
				for ( var d = 0; d < 3; d++ )
				{
					if ( dots[d] < -0.99f )
					{
						if ( !SlideAlong( ref origin, forward, F( d ).Direction ) ) return false;
						for ( var k = 0; k < 3; k++ ) fit[index[k]].Intersects = false;
						return Recurse( ref origin, 0 );
					}
					if ( dots[d] > 0.99f ) similar++;
				}
				if ( similar == 0 )
				{
					var total = dots.Sum( d => MathF.Acos( Math.Clamp( d, -1, 1 ) ) );
					if ( MathF.PI - 0.01f < total && total < MathF.PI + 0.01f )
					{
						if ( !F( 0 ).Soft && !F( 1 ).Soft && !F( 2 ).Soft ) return false;
						for ( var k = 0; k < 3; k++ ) fit[index[k]].Intersects = false;
						return Recurse( ref origin, 0 );
					}
				}
				if ( similar == 3 )
				{
					var closest = 0;
					for ( var k = 1; k < 3; k++ )
						if ( origin.Distance( F( k ).Point ) < origin.Distance( F( closest ).Point ) ) closest = k;
					var bumps = new float[3];
					for ( var k = 0; k < 3; k++ ) bumps[k] = BumpFor( C( k ), F( closest ) );
					var largest = bumps[0] > bumps[1] ? 0 : 1;
					largest = bumps[largest] > bumps[2] ? largest : 2;
					origin += F( closest ).Bump * bumps[largest];
					var still = 0;
					var closestFit = F( closest );
					for ( var k = 0; k < 3; k++ )
					{
						if ( bumps[k] != bumps[largest] )
						{
							fit[index[k]].Intersects = false;
							count--;
						}
						else
						{
							fit[index[k]] = closestFit;
							index[still++] = index[k];
						}
					}
					return Recurse( ref origin, count );
				}

				var longest = 0;
				var longestDistance = 0f;
				for ( var k = 0; k < 3; k++ )
				{
					var distance = C( k ).Distance( C( (k + 1) % 3 ) );
					if ( longestDistance < distance ) { longestDistance = distance; longest = k; }
				}
				var (i1, i2, i3) = longest switch { 0 => (0, 1, 2), 1 => (1, 2, 0), _ => (2, 0, 1) };
				var cornerDot = Vector3.Dot( F( i1 ).Direction, F( i2 ).Direction );
				if ( MathF.Abs( cornerDot ) < 0.0001f )
				{
					var portalDot = Vector3.Dot( F( i1 ).Direction, -right );
					if ( MathF.Abs( portalDot ) < 0.0001f || MathF.Abs( portalDot ) > 0.9999f )
					{
						origin += F( i1 ).Bump * BumpFor( C( i1 ), F( i1 ) );
						origin += F( i2 ).Bump * BumpFor( C( i2 ), F( i2 ) );
						fit[index[i1]].Intersects = fit[index[i2]].Intersects = fit[index[i3]].Intersects = false;
						return Recurse( ref origin, 0 );
					}
				}
				origin += BumpInCorner( C( i1 ), C( i2 ), F( i1 ), F( i2 ) );
				fit[index[i3]].Intersects = false;
				return Recurse( ref origin, 0 );
			}

			default:
				if ( !F( 0 ).Soft && !F( 1 ).Soft && !F( 2 ).Soft && !F( 3 ).Soft ) return false;
				for ( var k = 0; k < 4; k++ ) fit[index[k]].Intersects = false;
				return Recurse( ref origin, 0 );
		}
	}

	/// <summary>Between two facing walls, move half a portal width toward whichever way along them is open.</summary>
	bool SlideAlong( ref Vector3 origin, Vector3 forward, Vector3 direction )
	{
		var blocked1 = TraceCorner( origin, origin + direction * HalfWidth * 2, forward, out _, out _, out var soft1, out _ );
		var blocked2 = TraceCorner( origin, origin - direction * HalfWidth * 2, forward, out _, out _, out var soft2, out _ );
		if ( blocked1 && blocked2 )
		{
			if ( soft1 ) blocked1 = false;
			else if ( soft2 ) blocked1 = true;
			else return false;
		}
		if ( !blocked1 && !blocked2 ) blocked1 = true;
		origin += direction * (blocked1 ? -HalfWidth : HalfWidth);
		return true;
	}

	/// <summary>
	/// What stops the portal reaching from its middle out to a corner. Either the surface ends
	/// (Source traces inside the solid for this; here the surface is probed just behind it along the way) or a
	/// wall, an open portal on the same plane, or anything else solid stands on the surface in between.
	/// The normal faces back toward the middle.
	/// </summary>
	bool TraceCorner( Vector3 origin, Vector3 corner, Vector3 forward, out float fraction, out Vector3 normal, out bool soft, out PortalVolume bumper )
	{
		fraction = 1;
		normal = default;
		soft = false;
		bumper = null;

		// The surface's edge.
		var edge = SurfaceEdge( origin, corner, forward, out var edgeNormal );
		if ( edge < 1 )
		{
			fraction = edge;
			normal = edgeNormal;
		}

		// An enclosing wall.
		var wall = _trace( origin + forward, corner + forward ).Run();
		if ( wall.Hit && !wall.StartedSolid && wall.Fraction < fraction )
		{
			fraction = wall.Fraction;
			normal = wall.Normal;
		}

		// Another portal facing the same way.
		foreach ( var (other, size) in _otherPortals )
		{
			if ( Vector3.Dot( forward, other.Rotation.Forward ) < 0.95f ) continue;
			if ( RayPortalBox( other, size, origin + forward, corner + forward, out var hit, out var hitNormal ) && hit < fraction )
			{
				fraction = hit;
				normal = hitNormal;
			}
		}

		// Bumpers, fizzlers and no-portal volumes.
		if ( TraceBumpers( origin + forward, corner + forward, out var bump, out var bumpNormal, out var bumpSoft, out var volume ) && bump < fraction )
		{
			fraction = bump;
			// Intersect returns the outward face normal, just like a wall trace.
			normal = bumpNormal;
			soft = bumpSoft;
			bumper = volume;
		}

		return fraction < 1;
	}

	/// <summary>How far from the middle toward the corner the surface carries on, as a fraction.</summary>
	float SurfaceEdge( Vector3 origin, Vector3 corner, Vector3 forward, out Vector3 normal )
	{
		normal = default;
		bool OnSurface( Vector3 p ) => _trace( p + forward, p - forward ).Run() is { Hit: true, StartedSolid: false } t
			&& Vector3.Dot( t.Normal, forward ) > 0.99f && MathF.Abs( Vector3.Dot( t.HitPosition - origin, forward ) ) < 0.5f;

		var length = origin.Distance( corner );
		if ( length < 0.001f ) return 1;
		var steps = Math.Max( 1, (int)MathF.Ceiling( length / 2 ) );
		var inside = 0f;
		for ( var s = 1; s <= steps; s++ )
		{
			var t = s / (float)steps;
			if ( OnSurface( Vector3.Lerp( origin, corner, t ) ) ) { inside = t; continue; }
			// Narrow it down between the last point on the surface and this one.
			var outside = t;
			for ( var i = 0; i < 8; i++ )
			{
				var mid = (inside + outside) * 0.5f;
				if ( OnSurface( Vector3.Lerp( origin, corner, mid ) ) ) inside = mid;
				else outside = mid;
			}
			// The edge's face, seen from beyond it, faces out; the fit wants it facing back in.
			var beyond = Vector3.Lerp( origin, corner, outside ) - forward * 0.5f;
			var back = _trace( beyond, Vector3.Lerp( origin, corner, inside ) - forward * 0.5f ).Run();
			normal = back.Hit && !back.StartedSolid && Math.Abs( Vector3.Dot( back.Normal, forward ) ) < 0.5f
				? -back.Normal
				: (origin - corner).Normal;
			normal -= forward * Vector3.Dot( normal, forward );
			return inside;
		}
		return 1;
	}

	/// <summary>Tests a ray against another portal's box.</summary>
	static bool RayPortalBox( Transform portal, PortalSize size, Vector3 from, Vector3 to, out float fraction, out Vector3 normal )
	{
		fraction = 1;
		normal = default;
		var a = portal.PointToLocal( from );
		var b = portal.PointToLocal( to );
		var box = size.Bounds( -2, 2 );
		var delta = b - a;
		float enter = 0, exit = 1;
		var axis = -1;
		var sign = 0f;
		for ( var i = 0; i < 3; i++ )
		{
			if ( MathF.Abs( delta[i] ) < 1e-6f )
			{
				if ( a[i] < box.Mins[i] || a[i] > box.Maxs[i] ) return false;
				continue;
			}
			var t1 = (box.Mins[i] - a[i]) / delta[i];
			var t2 = (box.Maxs[i] - a[i]) / delta[i];
			var s = -1f;
			if ( t1 > t2 ) { (t1, t2) = (t2, t1); s = 1; }
			if ( t1 > enter ) { enter = t1; axis = i; sign = s; }
			exit = MathF.Min( exit, t2 );
			if ( enter > exit ) return false;
		}
		if ( axis < 0 ) return false;
		fraction = enter;
		var local = Vector3.Zero;
		local[axis] = sign;
		normal = portal.Rotation * local;
		return true;
	}

	static float DistanceToLine( Vector3 point, Vector3 a, Vector3 b )
	{
		var direction = (b - a).Normal;
		var offset = point - a;
		return (offset - direction * Vector3.Dot( offset, direction )).Length;
	}

	static Vector3 BumpInCorner( Vector3 corner1, Vector3 corner2, CornerFit fit1, CornerFit fit2 )
	{
		ClosestPoints( fit1.Point, fit1.Point + fit1.Direction, fit2.Point, fit2.Point + fit2.Direction, out var p1, out var p2 );
		var meet = (p1 + p2) * 0.5f;
		var leg = fit1.Point - meet;
		var leg2 = fit2.Point - meet;
		var legLength = leg.Length;
		var leg2Length = leg2.Length;
		if ( legLength == 0 || leg2Length == 0 ) return Vector3.Zero;
		leg /= legLength;
		leg2 /= leg2Length;
		var edge = (corner2 - corner1).Normal;
		var edgeDotLeg = Vector3.Dot( edge, leg );
		var edgeDotLeg2 = Vector3.Dot( edge, leg2 );
		if ( MathF.Abs( edgeDotLeg ) > 0.9999f || MathF.Abs( edgeDotLeg2 ) > 0.9999f )
		{
			var bump1 = DistanceToLine( corner1, fit1.Point, fit1.Point + fit1.Direction ) + BumpForgiveness;
			var bump2 = DistanceToLine( corner2, fit2.Point, fit2.Point + fit2.Direction ) + BumpForgiveness;
			return fit1.Bump * bump1 + fit2.Bump * bump2;
		}
		var legsDot = Vector3.Dot( leg, leg2 );
		var longBase = corner1.Distance( corner2 );
		var leg2Angle = MathF.Acos( Math.Clamp( Vector3.Dot( edge, -leg ), -1, 1 ) );
		var baseAngle = MathF.Acos( Math.Clamp( legsDot, -1, 1 ) );
		var legAngle = MathF.PI - baseAngle - leg2Angle;
		if ( MathF.Sin( legAngle ) == 0 ) return new Vector3( 1000 );
		var shortBase = MathF.Sin( baseAngle ) * (legLength / MathF.Sin( legAngle ));
		if ( shortBase == 0 ) return Vector3.Zero;
		var longLeg = longBase * (legLength / shortBase);
		return meet + leg * longLeg - corner1;
	}

	static void ClosestPoints( Vector3 a1, Vector3 a2, Vector3 b1, Vector3 b2, out Vector3 pa, out Vector3 pb )
	{
		var d1 = a2 - a1;
		var d2 = b2 - b1;
		var r = a1 - b1;
		var a = Vector3.Dot( d1, d1 );
		var e = Vector3.Dot( d2, d2 );
		var f = Vector3.Dot( d2, r );
		var c = Vector3.Dot( d1, r );
		var b = Vector3.Dot( d1, d2 );
		var denom = a * e - b * b;
		var s = MathF.Abs( denom ) < 1e-8f ? 0 : (b * f - c * e) / denom;
		var t = (b * s + f) / e;
		pa = a1 + d1 * s;
		pb = b1 + d2 * t;
	}
}
