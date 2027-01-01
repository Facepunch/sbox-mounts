using System;
using System.Runtime.CompilerServices;

namespace Source1.Portals;

/// <summary>
/// The static world's collision as convex pieces and triangle meshes, the counterpart of the brushes and static props
/// around a portal. Cached by shape so new map collision can join the next placement without retriangulating the map.
/// Only include a brush entity while it supports an opening.
/// </summary>
internal sealed class PortalWorldGeometry
{
	public sealed class Piece
	{
		public Transform Transform;
		public Vector3[] Points;
		public int[] Indices;
		public bool Convex;
		public BBox Bounds;
	}

	public List<Piece> Pieces { get; private set; } = [];
	public List<Piece> PlayerClips { get; private set; } = [];
	public int Version { get; private set; }
	readonly ConditionalWeakTable<PhysicsShape, Piece> _shapes = new();
	readonly List<PhysicsShape> _panelShapes = [];
	readonly HashSet<Collider> _colliders = [];
	bool _dirty = true;

	public bool Contains( Collider collider ) => _colliders.Contains( collider );

	static readonly ConditionalWeakTable<PhysicsWorld, PortalWorldGeometry> Cache = new();

	public static readonly string[] ExcludedTags = ["source1_entity", "source1_playerclip", "source1_npcclip", "source1_actorclip", "trigger", "water", PortalSurface.FrameTag];

	public static PortalWorldGeometry Of( Scene scene )
	{
		var geometry = Cache.GetValue( scene.PhysicsWorld, _ => new PortalWorldGeometry() );
		if ( geometry._dirty ) geometry.Refresh( scene );
		return geometry;
	}

	public static void Invalidate( Scene scene )
	{
		if ( Cache.TryGetValue( scene.PhysicsWorld, out var geometry ) ) geometry._dirty = true;
	}

	void Refresh( Scene scene )
	{
		foreach ( var shape in _panelShapes )
			if ( shape.IsValid ) shape.Tags.Remove( PortalSurface.StaticWorldTag );
		_panelShapes.Clear();
		_colliders.Clear();
		var supports = new HashSet<PhysicsBody>();
		foreach ( var portal in scene.GetAllComponents<PortalSurface>() )
		{
			if ( !portal.Active ) continue;
			foreach ( var (body, _) in portal.Supports )
				if ( body.IsValid ) supports.Add( body );
		}

		var pieces = new List<Piece>( Pieces.Count );
		var clips = new List<Piece>( PlayerClips.Count );
		foreach ( var body in scene.PhysicsWorld.Bodies )
		{
			var panel = supports.Contains( body );
			if ( !panel && body.BodyType != PhysicsBodyType.Static ) continue;
			var go = body.GameObject;
			if ( !go.IsValid() || (!panel && ExcludedTags.Any( go.Tags.Has )) ) continue;
			var playerClip = go.Tags.Has( "playerclip" );
			if ( !playerClip && !go.Tags.Has( "world" ) ) continue;
			var transform = body.Transform;
			var target = playerClip ? clips : pieces;
			var first = target.Count;
			foreach ( var shape in body.Shapes )
			{
				if ( shape.IsTrigger || !(shape.IsHullShape || shape.IsMeshShape) ) continue;
				if ( !_shapes.TryGetValue( shape, out var piece ) || piece.Transform != transform )
				{
					piece = Read( shape, transform );
					if ( piece is null ) continue;
					_shapes.AddOrUpdate( shape, piece );
				}

				// Only ignore a shape we can reproduce. A late collider or an unsupported
				// primitive must still block travellers, even on the same game object.
				shape.Tags.Add( PortalSurface.StaticWorldTag );
				if ( panel ) _panelShapes.Add( shape );
				target.Add( piece );
			}
			if ( target.Count != first && body.Component is Collider collider ) _colliders.Add( collider );
		}

		_dirty = false;
		if ( Pieces.SequenceEqual( pieces ) && PlayerClips.SequenceEqual( clips ) ) return;
		PlayerClips = clips;
		Pieces = pieces;
		Version++;
	}

	static Piece Read( PhysicsShape shape, Transform transform )
	{
		shape.Triangulate( out var points, out var indices );
		if ( points is not { Length: >= 3 } || indices is not { Length: >= 3 } ) return null;
		var world = new Vector3[points.Length];
		for ( var i = 0; i < points.Length; i++ ) world[i] = transform.PointToWorld( points[i] );
		return new Piece
		{
			Transform = transform,
			Points = world,
			Indices = indices.Select( x => (int)x ).ToArray(),
			Convex = shape.IsHullShape,
			Bounds = BBox.FromPoints( world )
		};
	}
}

/// <summary>Cuts convex pieces and triangles by planes.</summary>
internal static class PortalClip
{
	internal static bool Overlaps( Transform mine, BBox bounds, Transform box, BBox extents )
	{
		// Test the six face normals first. Most detectors are nowhere near
		// either opening, and transforming an AABB needs no corner arrays.
		var local = mine.ToLocal( box );
		if ( !extents.Transform( local ).Overlaps( bounds ) ) return false;
		if ( !bounds.Transform( box.ToLocal( mine ) ).Overlaps( extents ) ) return false;

		// On sloped panels the separating plane can run along a pair of edges.
		var delta = local.PointToWorld( extents.Center ) - bounds.Center;
		var a = bounds.Extents;
		var b = extents.Extents * local.Scale.Abs();
		var rotation = local.Rotation;
		return !Separated( rotation.Forward ) && !Separated( rotation.Left ) && !Separated( rotation.Up );

		bool Separated( Vector3 edge ) => Outside( Vector3.Forward.Cross( edge ) )
			|| Outside( Vector3.Left.Cross( edge ) ) || Outside( Vector3.Up.Cross( edge ) );

		bool Outside( Vector3 axis ) => MathF.Abs( axis.Dot( delta ) ) >
			a.Dot( axis.Abs() ) + b.Dot( (rotation.Inverse * axis).Abs() );
	}

	/// <summary>A plane keeping the side where Dot( normal, point ) &lt;= distance.</summary>
	public readonly record struct Keep( Vector3 Normal, float Distance )
	{
		public float Outside( Vector3 point ) => Vector3.Dot( Normal, point ) - Distance;
	}

	/// <summary>
	/// The part of a convex piece on the kept side of every plane, as the points of its hull, or null if nothing
	/// with volume is left. The piece becomes its face planes plus the cutting planes, and the hull's corners are
	/// where three of those planes meet inside all the others, as CPolyhedron clipping produces them.
	/// </summary>
	public static List<Vector3> Convex( Vector3[] points, int[] indices, ReadOnlySpan<Keep> planes, float epsilon = 0.001f )
	{
		var faces = FacePlanes( points, indices );
		if ( faces.Count < 4 ) return null;
		foreach ( var plane in planes ) AddPlane( faces, plane );

		var corners = new List<Vector3>();
		for ( var i = 0; i < faces.Count; i++ )
			for ( var j = i + 1; j < faces.Count; j++ )
				for ( var k = j + 1; k < faces.Count; k++ )
				{
					if ( Intersect( faces[i], faces[j], faces[k] ) is not { } corner ) continue;
					var inside = true;
					foreach ( var face in faces )
					{
						if ( face.Outside( corner ) > epsilon * 10 ) { inside = false; break; }
					}
					if ( inside ) corners.Add( corner );
				}

		if ( corners.Count < 4 ) return null;
		var size = BBox.FromPoints( corners ).Size;
		if ( size.x < 0.01f || size.y < 0.01f || size.z < 0.01f ) return null;
		return Dedupe( corners );
	}

	/// <summary>The outward planes of a convex piece's triangles, without repeats.</summary>
	static List<Keep> FacePlanes( Vector3[] points, int[] indices )
	{
		var centroid = Vector3.Zero;
		foreach ( var p in points ) centroid += p;
		centroid /= points.Length;
		var faces = new List<Keep>();
		for ( var t = 0; t + 2 < indices.Length; t += 3 )
		{
			var a = points[indices[t]];
			var normal = Vector3.Cross( points[indices[t + 1]] - a, points[indices[t + 2]] - a );
			if ( normal.LengthSquared < 1e-8f ) continue;
			normal = normal.Normal;
			var distance = Vector3.Dot( normal, a );
			if ( Vector3.Dot( normal, centroid ) > distance ) { normal = -normal; distance = -distance; }
			AddPlane( faces, new Keep( normal, distance ) );
		}
		return faces;
	}

	static void AddPlane( List<Keep> planes, Keep plane )
	{
		foreach ( var existing in planes )
			if ( Vector3.Dot( existing.Normal, plane.Normal ) > 0.99999f && MathF.Abs( existing.Distance - plane.Distance ) < 0.001f ) return;
		planes.Add( plane );
	}

	static Vector3? Intersect( Keep a, Keep b, Keep c )
	{
		var bc = Vector3.Cross( b.Normal, c.Normal );
		var det = Vector3.Dot( a.Normal, bc );
		if ( MathF.Abs( det ) < 1e-6f ) return null;
		return (bc * a.Distance + Vector3.Cross( c.Normal, a.Normal ) * b.Distance + Vector3.Cross( a.Normal, b.Normal ) * c.Distance) / det;
	}

	/// <summary>Triangles of a mesh on the kept side of every plane.</summary>
	public static void Triangles( Vector3[] points, int[] indices, ReadOnlySpan<Keep> planes, List<Vector3> outPoints, List<int> outIndices, float epsilon = 0.001f )
	{
		var polygon = new List<Vector3>( 8 );
		var next = new List<Vector3>( 8 );
		for ( var t = 0; t + 2 < indices.Length; t += 3 )
		{
			polygon.Clear();
			polygon.Add( points[indices[t]] );
			polygon.Add( points[indices[t + 1]] );
			polygon.Add( points[indices[t + 2]] );
			foreach ( var plane in planes )
			{
				ClipPolygon( polygon, plane, next, epsilon );
				(polygon, next) = (next, polygon);
				if ( polygon.Count == 0 ) break;
			}
			if ( polygon.Count < 3 ) continue;
			var first = outPoints.Count;
			outPoints.AddRange( polygon );
			for ( var i = 1; i + 1 < polygon.Count; i++ )
			{
				outIndices.Add( first );
				outIndices.Add( first + i );
				outIndices.Add( first + i + 1 );
			}
		}
	}

	internal static void ClipPolygon( List<Vector3> input, Keep plane, List<Vector3> output, float epsilon )
	{
		output.Clear();
		for ( var i = 0; i < input.Count; i++ )
		{
			var a = input[i];
			var b = input[(i + 1) % input.Count];
			var da = plane.Outside( a );
			var db = plane.Outside( b );
			if ( da <= epsilon ) output.Add( a );
			if ( (da < -epsilon && db > epsilon) || (da > epsilon && db < -epsilon) )
				output.Add( Vector3.Lerp( a, b, da / (da - db) ) );
		}
	}

	static List<Vector3> Dedupe( List<Vector3> points )
	{
		var unique = new List<Vector3>( points.Count );
		foreach ( var p in points )
		{
			var seen = false;
			foreach ( var u in unique )
			{
				if ( (u - p).LengthSquared < 0.0001f ) { seen = true; break; }
			}
			if ( !seen ) unique.Add( p );
		}
		return unique;
	}

	/// <summary>Whether any of the piece's bounds could reach the kept side of every plane.</summary>
	public static bool BoundsReach( BBox bounds, ReadOnlySpan<Keep> planes )
	{
		foreach ( var plane in planes )
		{
			// The bounds corner furthest into the kept side.
			var corner = new Vector3( plane.Normal.x > 0 ? bounds.Mins.x : bounds.Maxs.x,
				plane.Normal.y > 0 ? bounds.Mins.y : bounds.Maxs.y,
				plane.Normal.z > 0 ? bounds.Mins.z : bounds.Maxs.z );
			if ( plane.Outside( corner ) > 0 ) return false;
		}
		return true;
	}
}
