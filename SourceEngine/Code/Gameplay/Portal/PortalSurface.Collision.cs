using System;
using Sandbox.Physics;
using static Source1.Portals.PortalClip;

namespace Source1.Portals;

/// <summary>
/// An object travelling through a portal stops
/// colliding with the static world and collides with this instead: the world in front of the portal, the wall behind
/// it with a rectangular hole cut through, and the world in front of the linked portal brought round behind the wall.
/// </summary>
public sealed partial class PortalSurface
{
	/// <summary>Simulated by a portal: passes through the static world and collides with portal environments instead.</summary>
	public const string TravellerTag = "source1_portal_traveller";

	/// <summary>A portal's collision environment and shadow clones, solid only to what that portal simulates.</summary>
	public const string FrameTag = "source1_portal_frame";

	/// <summary>A simulated object's physics clone out of the linked portal: it pushes things there but ignores the world.</summary>
	public const string ShadowTag = "source1_portal_shadow";

	/// <summary>
	/// The map's static world: what a portal environment stands in for. Brush entities and props also carry "world",
	/// and since the least colliding of all tag pairs wins, ignoring "world" would let travellers through them too.
	/// </summary>
	public const string StaticWorldTag = "source1_portal_static_world";

	float HoleHalfWidth => Size.HalfWidth + 0.1f;
	float HoleHalfHeight => Size.HalfHeight + 0.1f;
	const float WallMinThickness = 0.1f;
	const float WallTubeDepth = 1f, WallTubeOffset = 0.01f;
	const float WallFarDist = 200f;
	const float WorldWallSeparation = 0.1f;
	// sv_portal_collision_sim_bounds_x/y/z: how much of the world in front of a portal is simulated.
	const float SimForward = 200, SimAcross = 200, SimUp = 252;
	static readonly Vector3 DefaultExtent = new( SimForward, SimAcross / 2, SimUp / 2 );
	Vector3 _simulationExtent = DefaultExtent;
	Vector3 _builtExtent;

	GameObject _environment;
	PortalSurface _remoteBuiltFor;
	Transform _remoteBuiltAt;

	internal static void InstallCollisionRules( Scene scene )
	{
		var world = scene.PhysicsWorld;
		if ( world?.CollisionRules is { } rules && rules is not Rules )
			world.CollisionRules = new Rules( rules );
	}

	// Two nearby openings can both be occupied. The wall cut for one of
	// them is still solid at the other, even on a single flat brush.
	sealed class PortalLayer( int index )
	{
		public readonly string Frame = $"{FrameTag}_{index}";
		public readonly string Traveller = $"{TravellerTag}_{index}";
		public readonly string Nested = $"{NestedTag}_{index}";
		public bool InUse;
	}

	PortalLayer _layer;

	sealed class Rules : CollisionRules
	{
		readonly List<PortalLayer> _layers = [];

		public PortalLayer AcquireLayer()
		{
			var layer = _layers.FirstOrDefault( l => !l.InUse );
			if ( layer is null )
			{
				layer = new PortalLayer( _layers.Count );
				// Controller sweeps check the frame default against every tag.
				Pairs[(FrameTag, layer.Traveller)] = Result.Collide;
				foreach ( var other in _layers )
				{
					Pairs[(layer.Traveller, other.Frame)] = Result.Ignore;
					Pairs[(other.Traveller, layer.Frame)] = Result.Ignore;
				}
				_layers.Add( layer );
				OnValidate();
			}

			layer.InUse = true;
			return layer;
		}

		public Rules( CollisionRules original )
		{
			Defaults = new( original.Defaults );
			Pairs = new( original.Pairs );
			// Receivers can sit behind a player-only clip brush.
			Pairs[("playerclip", EnergyPellet.ClassTag)] = Result.Ignore;
			Pairs[("playerclip", Portal.SentryMissile.ClassTag)] = Result.Ignore;
			Defaults[FrameTag] = Result.Ignore;
			Pairs[(FrameTag, TravellerTag)] = Result.Collide;
			// The static world is replaced by the environment; brush entities and props still collide as usual.
			Pairs[(TravellerTag, StaticWorldTag)] = Result.Ignore;
			Pairs[(ShadowTag, StaticWorldTag)] = Result.Ignore;
			Pairs[(ShadowTag, FrameTag)] = Result.Ignore;
			Pairs[(ShadowTag, TravellerTag)] = Result.Ignore;
			Pairs[(ShadowTag, ShadowTag)] = Result.Ignore;
			OnValidate();
		}

		// Player and NPC ground checks test every tag. A missing pair
		// also filters the replacement floor out of their sweeps.
		public void IncludeController( GameObject actor )
		{
			var changed = false;
			foreach ( var tag in actor.Tags )
				changed |= Pairs.TryAdd( (FrameTag, tag), Result.Collide );
			if ( changed ) OnValidate();
		}
	}

	// Travellers ignore the real world along their entire length. Either end
	// can reach a wall or rest on a support far outside the opening. Allow
	// the full hull to move across the touch box on either side of the plane.
	void IncludeHull( Vector3 size )
	{
		var reach = TouchBox.Maxs + size;
		_simulationExtent = new( Extend( _simulationExtent.x, reach.x ),
			Extend( _simulationExtent.y, reach.y ), Extend( _simulationExtent.z, reach.z ) );

		// Grow in steps so that a rotating hull doesn't rebuild the world every tick.
		static float Extend( float current, float needed ) => needed <= current ? current : MathF.Ceiling( needed / 64 ) * 64;
	}

	BBox SimulationBounds( Vector3 extent ) =>
		new BBox( new Vector3( 0, -extent.y, -extent.z ), extent ).Transform( WorldTransform );

	/// <summary>The local world (in front of the portal) as convex pieces and mesh triangles, in world space.</summary>
	void GatherFront( Vector3 extent, List<PortalWorldGeometry.Piece> pieces, List<List<Vector3>> hulls, List<Vector3> meshPoints, List<int> meshIndices )
	{
		var n = WorldRotation.Forward;
		var d = Vector3.Dot( n, WorldPosition );
		ReadOnlySpan<Keep> front = [new Keep( -n, -(d + WorldWallSeparation) )];
		var bounds = SimulationBounds( extent );
		foreach ( var piece in pieces )
		{
			if ( !piece.Bounds.Overlaps( bounds ) || !BoundsReach( piece.Bounds, front ) ) continue;
			if ( piece.Convex )
			{
				if ( Convex( piece.Points, piece.Indices, front ) is { } hull ) hulls.Add( hull );
			}
			else Triangles( piece.Points, piece.Indices, front, meshPoints, meshIndices );
		}
	}

	/// <summary>
	/// The wall behind the portal with the hole cut through it, and a thin lining around the opening.
	/// </summary>
	void GatherWall( List<PortalWorldGeometry.Piece> pieces, List<List<Vector3>> hulls, List<Vector3> meshPoints, List<int> meshIndices )
	{
		var n = WorldRotation.Forward;
		var up = WorldRotation.Up;
		var right = WorldRotation.Right;
		var c = WorldPosition;
		var d = Vector3.Dot( n, c );
		float Along( Vector3 axis, float amount ) => Vector3.Dot( axis, c ) + amount;

		// Beyond the lip the traveller is already in the other room. A deep
		// cut through the original brush would catch a diagonal exit there.
		var behind = new Keep( n, d - WallTubeOffset );
		var back = new Keep( -n, -d + WallTubeOffset + WallTubeDepth );
		var span = new Vector3( 0, MathF.Max( WallFarDist, _simulationExtent.y ), MathF.Max( WallFarDist, _simulationExtent.z ) );
		var wallBounds = new BBox( (-span).WithX( -WallTubeOffset - WallTubeDepth ), span ).Transform( WorldTransform );

		// The hole's column through the wall, and the four regions of wall around it.
		ReadOnlySpan<Keep> hole = [behind, back, new Keep( up, Along( up, HoleHalfHeight ) ), new Keep( -up, Along( -up, HoleHalfHeight ) ),
			new Keep( -right, Along( -right, HoleHalfWidth ) ), new Keep( right, Along( right, HoleHalfWidth ) )];
		var rim = HoleHalfHeight + WallMinThickness;
		var side = HoleHalfWidth + WallMinThickness;
		Keep[][] around =
		[
			[behind, back, new Keep( -up, Along( -up, -rim ) )],
			[behind, back, new Keep( up, Along( up, -rim ) )],
			[behind, back, new Keep( up, Along( up, rim ) ), new Keep( -up, Along( -up, rim ) ), new Keep( right, Along( right, -side ) )],
			[behind, back, new Keep( up, Along( up, rim ) ), new Keep( -up, Along( -up, rim ) ), new Keep( -right, Along( -right, -side ) )]
		];

		ReadOnlySpan<Keep> band = [behind, back];
		foreach ( var piece in pieces )
		{
			if ( !piece.Bounds.Overlaps( wallBounds ) || !BoundsReach( piece.Bounds, band ) ) continue;
			if ( piece.Convex )
			{
				if ( Convex( piece.Points, piece.Indices, band ) is not { } wall ) continue;
				// A brush no part of which is in the hole is kept whole.
				if ( Convex( piece.Points, piece.Indices, hole ) is null )
				{
					hulls.Add( wall );
					continue;
				}
				foreach ( var region in around )
					if ( Convex( piece.Points, piece.Indices, region ) is { } cut ) hulls.Add( cut );
			}
			else
			{
				foreach ( var region in around ) Triangles( piece.Points, piece.Indices, region, meshPoints, meshIndices );
			}
		}
	}

	int _geometryVersion;

	void EnsureEnvironment()
	{
		var geometry = PortalWorldGeometry.Of( Scene );
		if ( _environment.IsValid() && _geometryVersion == geometry.Version && _builtExtent == _simulationExtent
			&& _remoteBuiltFor == Linked && _remoteBuiltAt == Linked.WorldTransform ) return;

		DestroyEnvironment();
		_environment = new GameObject( GameObject, true, "Portal environment" );
		_environment.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_environment.NetworkMode = NetworkMode.Never;
		_environment.Tags.Add( FrameTag );
		_environment.Tags.Add( _layer.Frame );
		BuildEnvironment( geometry.Pieces, false );
		if ( geometry.PlayerClips.Count > 0 ) BuildEnvironment( geometry.PlayerClips, true );
		_geometryVersion = geometry.Version;
		_builtExtent = _simulationExtent;
		_remoteBuiltFor = Linked;
		_remoteBuiltAt = Linked.WorldTransform;
	}

	void BuildEnvironment( List<PortalWorldGeometry.Piece> pieces, bool playerClip )
	{
		var hulls = new List<List<Vector3>>();
		var meshPoints = new List<Vector3>();
		var meshIndices = new List<int>();
		Linked.GatherFront( _simulationExtent, pieces, hulls, meshPoints, meshIndices );
		var remoteCount = hulls.Count;
		var remotePoints = meshPoints.Count;
		GatherFront( _simulationExtent, pieces, hulls, meshPoints, meshIndices );
		var frontCount = hulls.Count;
		GatherWall( pieces, hulls, meshPoints, meshIndices );

		// Work in the frame of the opening. Both floors now meet at the same
		// plane, even if one of them started out as a wall or ceiling.
		var remote = WorldTransform.ToLocal( Linked.Through( global::Transform.Zero ) );
		for ( int i = 0; i < hulls.Count; i++ )
		{
			var hull = hulls[i];
			for ( int j = 0; j < hull.Count; j++ )
				hull[j] = i < remoteCount ? remote.PointToWorld( hull[j] ) : WorldTransform.PointToLocal( hull[j] );
		}
		for ( int i = 0; i < meshPoints.Count; i++ )
			meshPoints[i] = i < remotePoints ? remote.PointToWorld( meshPoints[i] ) : WorldTransform.PointToLocal( meshPoints[i] );

		if ( !playerClip ) JoinSurfaces( hulls, remoteCount, frontCount );
		AddCollider( hulls, meshPoints, meshIndices, playerClip );
	}

	const float JoinTolerance = 0.001f;

	// An internal edge between two flush brushes can launch a sliding box.
	// Join only the part of their cross sections shared by both openings.
	// Preserve the sides of either brush where the room is wider or deeper.
	void JoinSurfaces( List<List<Vector3>> hulls, int remoteCount, int frontCount )
	{
		var exits = new List<(int Index, BBox Box)>();
		var fronts = new List<BBox>();
		for ( int i = 0; i < frontCount; ++i )
		{
			var hull = hulls[i];
			if ( hull is null || hull.Count < 8 ) continue;
			var bounds = BBox.FromPoints( hull );
			var depth = i < remoteCount ? 2 * SurfaceOffset - bounds.Maxs.x : bounds.Mins.x;
			if ( MathF.Abs( depth - WorldWallSeparation ) > JoinTolerance ) continue;
			if ( !TryGetSpan( hull, bounds, out var box ) ) continue;

			if ( box.Grow( JoinTolerance ).Contains( bounds ) )
			{
				ExtendFloor( hulls, i, remoteCount, frontCount, ref box );
				hull = hulls[i];
			}

			if ( i < remoteCount )
			{
				exits.Add( (i, box) );
				continue;
			}

			fronts.Add( box );
			foreach ( var (index, other) in exits )
			{
				if ( hulls[index] is null ) continue;
				var min = Vector3.Max( box.Mins, other.Mins ).WithX( other.Mins.x );
				var max = Vector3.Min( box.Maxs, other.Maxs ).WithX( box.Maxs.x );
				if ( max.y - min.y < JoinTolerance || max.z - min.z < JoinTolerance ) continue;
				// A single continuous face must reach across the opening.
				var flat = min.y <= -Size.HalfWidth + JoinTolerance && max.y >= Size.HalfWidth - JoinTolerance
					&& (MathF.Abs( box.Maxs.z - other.Maxs.z ) < JoinTolerance || MathF.Abs( box.Mins.z - other.Mins.z ) < JoinTolerance);
				var side = min.z <= -Size.HalfHeight + JoinTolerance && max.z >= Size.HalfHeight - JoinTolerance
					&& (MathF.Abs( box.Maxs.y - other.Maxs.y ) < JoinTolerance || MathF.Abs( box.Mins.y - other.Mins.y ) < JoinTolerance);
				if ( !flat && !side ) continue;

				KeepSides( hulls, hull, box, min, max );
				KeepSides( hulls, hulls[index], other, min, max );
				hulls[i] = [.. new BBox( min, max ).Corners];
				hulls[index] = null;
				break;
			}
		}

		LineOpening( hulls, fronts );
	}

	// A BSP floor can end in a separate strip of grating. Extend the
	// rectangular brush over matching neighbours to remove internal edges.
	static void ExtendFloor( List<List<Vector3>> hulls, int index, int remoteCount, int frontCount, ref BBox box )
	{
		var remote = index < remoteCount;
		var start = remote ? 0 : remoteCount;
		var end = remote ? remoteCount : frontCount;
		for ( int i = start; i < end; i++ )
		{
			if ( i == index || hulls[i] is not { Count: 8 } hull ) continue;
			var next = BBox.FromPoints( hull );
			var gap = remote ? box.Mins.x - next.Maxs.x : next.Mins.x - box.Maxs.x;
			if ( MathF.Abs( gap ) > JoinTolerance ) continue;
			if ( !next.Mins.WithX( 0 ).AlmostEqual( box.Mins.WithX( 0 ), JoinTolerance )
				|| !next.Maxs.WithX( 0 ).AlmostEqual( box.Maxs.WithX( 0 ), JoinTolerance ) ) continue;
			if ( !TryGetSpan( hull, next, out var span ) || !span.Grow( JoinTolerance ).Contains( next ) ) continue;

			box = box.AddBBox( next );
			hulls[index] = [.. box.Corners];
			hulls[i] = null;
			i = start - 1;
		}
	}

	// A floor can taper at its outer edges. Intersect the four spans
	// parallel to Y to find the solid rectangular part of the brush.
	static bool TryGetSpan( List<Vector3> hull, BBox box, out BBox span )
	{
		span = default;
		var left = box.Mins.y;
		var right = box.Maxs.y;
		for ( int corner = 0; corner < 4; ++corner )
		{
			var x = (corner & 1) == 0 ? box.Mins.x : box.Maxs.x;
			var z = (corner & 2) == 0 ? box.Mins.z : box.Maxs.z;
			var lo = box.Maxs.y;
			var hi = box.Mins.y;
			foreach ( var p in hull )
			{
				if ( MathF.Abs( p.x - x ) > JoinTolerance || MathF.Abs( p.z - z ) > JoinTolerance ) continue;
				lo = MathF.Min( lo, p.y );
				hi = MathF.Max( hi, p.y );
			}
			left = MathF.Max( left, lo );
			right = MathF.Min( right, hi );
			if ( right - left < JoinTolerance ) return false;
		}
		span = new BBox( box.Mins.WithY( left ), box.Maxs.WithY( right ) );
		return true;
	}

	static void KeepSides( List<List<Vector3>> hulls, List<Vector3> hull, BBox box, Vector3 min, Vector3 max )
	{
		var lo = box.Mins;
		var hi = box.Maxs;
		// The side pieces retain the original bevels outside the joined span.
		if ( hull.Any( p => p.y < min.y - JoinTolerance ) )
			hulls.Add( hull.Select( p => p.WithY( MathF.Min( p.y, min.y ) ) ).ToList() );
		if ( hull.Any( p => p.y > max.y + JoinTolerance ) )
			hulls.Add( hull.Select( p => p.WithY( MathF.Max( p.y, max.y ) ) ).ToList() );
		if ( min.z - lo.z > JoinTolerance ) hulls.Add( [.. new BBox( lo.WithY( min.y ), hi.WithY( max.y ).WithZ( min.z ) ).Corners] );
		if ( hi.z - max.z > JoinTolerance ) hulls.Add( [.. new BBox( lo.WithY( min.y ).WithZ( max.z ), hi.WithY( max.y ) ).Corners] );
	}

	void LineOpening( List<List<Vector3>> hulls, List<BBox> fronts )
	{
		// Line a paper-thin wall only where the edge isn't already solid.
		// An extra strip under a flush floor has a sharp leading edge.
		var height = HoleHalfHeight + WallMinThickness;
		var width = HoleHalfWidth + WallMinThickness;
		void Lip( float bottom, float top, float left, float right )
		{
			var lip = new BBox( new Vector3( -WallTubeOffset - WallTubeDepth, left, bottom ), new Vector3( -WallTubeOffset, right, top ) );
			foreach ( var box in fronts )
				if ( box.Contains( lip.Mins.WithX( box.Mins.x ), JoinTolerance )
					&& box.Contains( lip.Maxs.WithX( box.Mins.x ), JoinTolerance ) ) return;
			hulls.Add( [.. lip.Corners] );
		}
		Lip( HoleHalfHeight, height, -width, width );
		Lip( -height, -HoleHalfHeight, -width, width );
		Lip( -HoleHalfHeight, HoleHalfHeight, -width, -HoleHalfWidth );
		Lip( -HoleHalfHeight, HoleHalfHeight, HoleHalfWidth, width );
	}

	void AddCollider( List<List<Vector3>> hulls, List<Vector3> meshPoints, List<int> meshIndices, bool playerClip )
	{
		var builder = Model.Builder;
		var any = false;
		foreach ( var hull in hulls )
		{
			if ( hull is null || hull.Count < 4 ) continue;
			builder.AddCollisionHull( hull );
			any = true;
		}
		if ( meshIndices.Count >= 3 )
		{
			builder.AddCollisionMesh( meshPoints, meshIndices );
			any = true;
		}
		if ( !any ) return;

		// Player clips can extend behind a portal's supporting brush. Cut them
		// like the wall but retain their original collision rules on both sides.
		var go = _environment;
		if ( playerClip )
		{
			go = new GameObject( _environment, true, "playerclip" );
			go.NetworkMode = NetworkMode.Never;
			go.Tags.Add( "playerclip" );
		}
		var collider = go.AddComponent<ModelCollider>( false );
		collider.Model = builder.Create();
		collider.Static = true;
		collider.Enabled = true;
	}

	/// <summary>
	/// Only enable collision while an object is travelling to avoid collisions with
	/// another portal's copy of the world.
	/// </summary>
	void SetEnvironmentActive( bool active )
	{
		if ( !active ) _simulationExtent = DefaultExtent;
		if ( _environment.IsValid() && _environment.Enabled != active ) _environment.Enabled = active;
	}

	void DestroyEnvironment()
	{
		if ( _environment.IsValid() ) _environment.Destroy();
		_environment = null;
		_remoteBuiltFor = null;
	}
}
